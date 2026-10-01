using BeautyArtists.Data;
using BeautyArtists.Models;
using BeautyArtists.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static BeautyArtists.Models.Booking;

namespace BeautyArtists.Services
{
    /// <summary>
    /// FOCUSED BACKGROUND SERVICE — ONLY does:
    /// 1. Send confirmation prompt after appointment date passes
    /// 2. Auto-confirm + release funds after 5 hours of no response
    /// 3. Trigger referral qualification on completion
    ///
    /// Does NOT handle deposit reminders or deposit expiry — Hangfire owns those.
    /// </summary>
    public class BookingCompletionService : BackgroundService
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly ILogger<BookingCompletionService> _logger;
        private readonly TimeSpan _checkInterval = TimeSpan.FromMinutes(5);

        // Hardcoded base URL (no HttpContext inside hosted service)
        private const string BaseUrl = "https://rubior.co.za";

        public BookingCompletionService(
            IServiceProvider serviceProvider,
            ILogger<BookingCompletionService> logger)
        {
            _serviceProvider = serviceProvider;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await ProcessCompletions(stoppingToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError($"Error in BookingCompletionService: {ex.Message}");
                }

                await Task.Delay(_checkInterval, stoppingToken);
            }
        }

        private async Task ProcessCompletions(CancellationToken stoppingToken)
        {
            using var scope = _serviceProvider.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var notificationService = scope.ServiceProvider.GetRequiredService<INotificationService>();
            var commService = scope.ServiceProvider.GetRequiredService<ICommunicationService>();
            var paystackService = scope.ServiceProvider.GetRequiredService<IPaystackService>();
            var referralService = scope.ServiceProvider.GetRequiredService<IReferralService>();

            var now = DateTime.UtcNow;

            // ═══════════════════════════════════════════════════════════
            // 1. SEND CONFIRMATION PROMPT (appointment date passed, no prompt sent yet)
            // ═══════════════════════════════════════════════════════════
            var bookingsToPrompt = await context.Bookings
                .Include(b => b.UserService)
                    .ThenInclude(us => us.Service)
                .Include(b => b.UserService)
                    .ThenInclude(us => us.Artist)
                .Include(b => b.Customer)
                .Where(b => b.Status == BookingStatus.Confirmed
                            && b.AppointmentDate <= now
                            && !b.IsDisputed
                            && b.ConfirmationPromptSentAt == null
                            && !b.IsCompleted
                            && !b.IsRefunded)
                .ToListAsync(stoppingToken);

            if (bookingsToPrompt.Any())
            {
                _logger.LogInformation($"📨 Sending completion prompts for {bookingsToPrompt.Count} bookings");
            }

            foreach (var booking in bookingsToPrompt)
            {
                try
                {
                    // In-app notification
                    await notificationService.CreateNotificationAsync(
                        booking.CustomerId,
                        "Did Your Appointment Happen?",
                        $"Please confirm if {booking.UserService?.Service?.Name} was completed by {booking.UserService?.Artist?.FirstName}. You have 5 hours to respond.",
                        "confirm_completion",
                        booking.Id.ToString(),
                        "/Booking/ConfirmCompletion/" + booking.Id
                    );

                    // Email
                    if (booking.Customer != null && !string.IsNullOrEmpty(booking.Customer.Email))
                    {
                        string confirmUrl = $"{BaseUrl}/Booking/ConfirmCompletion/{booking.Id}";
                        string subject = "Did Your Appointment Happen?";
                        string body = BuildConfirmationPromptEmail(booking, confirmUrl);

                        await commService.SendDirectMessageEmailAsync(
                            booking.UserService.ArtistId,
                            booking.CustomerId,
                            subject,
                            body
                        );
                    }

                    // Set timestamps
                    booking.ConfirmationPromptSentAt = now;
                    booking.AutoConfirmAt = now.AddHours(5);
                    await context.SaveChangesAsync(stoppingToken);

                    _logger.LogInformation($"✅ Prompt sent for booking {booking.Id}");
                }
                catch (Exception ex)
                {
                    _logger.LogError($"Error sending prompt for booking {booking.Id}: {ex.Message}");
                }
            }

            // ═══════════════════════════════════════════════════════════
            // 2. AUTO-CONFIRM + RELEASE FUNDS (5 hours elapsed, no client response)
            // ═══════════════════════════════════════════════════════════
            var autoConfirmBookings = await context.Bookings
                .Include(b => b.UserService)
                    .ThenInclude(us => us.Artist)
                .Include(b => b.Customer)
                .Where(b => b.Status == BookingStatus.Confirmed
                            && !b.IsDisputed
                            && b.AutoConfirmAt != null
                            && b.AutoConfirmAt <= now
                            && !b.IsCompleted
                            && !b.IsRefunded)
                .ToListAsync(stoppingToken);

            if (autoConfirmBookings.Any())
            {
                _logger.LogInformation($"⏰ Auto-confirming {autoConfirmBookings.Count} bookings (5h timeout)");
            }

            foreach (var booking in autoConfirmBookings)
            {
                try
                {
                    // ─── Mark completed ───
                    booking.IsCompleted = true;
                    booking.CompletedAt = now;
                    booking.Status = BookingStatus.Completed;
                    booking.FundsReleasedAt = now;
                    booking.IsFundsReleased = true;

                    await context.SaveChangesAsync(stoppingToken);

                    // ─── Release funds to artist ───
                    await ReleaseFundsToArtist(context, booking, paystackService);

                    // ─── Referral qualification ───
                    try
                    {
                        var artistId = booking.UserService?.ArtistId;
                        if (!string.IsNullOrEmpty(artistId))
                        {
                            var qualified = await referralService.TryQualifyReferralAsync(
                                artistUserId: artistId,
                                bookingId: booking.Id,
                                bookingAmount: booking.TotalAmount);

                            if (qualified)
                            {
                                _logger.LogInformation($"✅ Referral qualified for artist {artistId} on booking #{booking.Id}");
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError($"❌ Referral qualification failed for booking {booking.Id}: {ex.Message}");
                    }

                    // ─── Notify client ───
                    await notificationService.CreateNotificationAsync(
                        booking.CustomerId,
                        "Appointment Auto-Confirmed",
                        $"Your appointment for {booking.UserService?.Service?.Name} was auto-confirmed since you didn't respond within 5 hours.",
                        "auto_confirmed",
                        booking.Id.ToString(),
                        "/Booking/MyBookings"
                    );

                    // ─── Notify artist ───
                    await notificationService.CreateNotificationAsync(
                        booking.UserService.ArtistId,
                        "Appointment Auto-Confirmed",
                        $"The {booking.UserService?.Service?.Name} appointment was auto-confirmed and funds have been released.",
                        "auto_confirmed",
                        booking.Id.ToString(),
                        "/Artist/MyAppointments"
                    );

                    // ─── Email client ───
                    if (booking.Customer != null && !string.IsNullOrEmpty(booking.Customer.Email))
                    {
                        string subject = "Appointment Auto-Confirmed";
                        string body = BuildAutoConfirmEmail(booking);

                        await commService.SendDirectMessageEmailAsync(
                            booking.UserService.ArtistId,
                            booking.CustomerId,
                            subject,
                            body
                        );
                    }

                    _logger.LogInformation($"✅ Auto-confirmed booking {booking.Id}");
                }
                catch (Exception ex)
                {
                    _logger.LogError($"Error auto-confirming booking {booking.Id}: {ex.Message}");
                }
            }
        }

        // ─── RELEASE FUNDS TO ARTIST (Paystack transfer) ───
        private async Task ReleaseFundsToArtist(ApplicationDbContext context, Booking booking, IPaystackService paystackService)
        {
            try
            {
                var artistProfile = await context.ArtistProfiles
                    .FirstOrDefaultAsync(p => p.UserId == booking.UserService.ArtistId);

                if (artistProfile == null || string.IsNullOrEmpty(artistProfile.RecipientCode))
                {
                    _logger.LogWarning($"⚠️ No recipient code for artist {booking.UserService.ArtistId}");
                    return;
                }

                decimal artistNetPayout = booking.ServicePrice - booking.PlatformCommission;
                if (artistNetPayout <= 0)
                {
                    _logger.LogWarning($"⚠️ Artist payout is zero or negative for booking {booking.Id}");
                    return;
                }

                int amountInCents = (int)(artistNetPayout * 100);
                string reference = $"PAYOUT_{booking.Id}_{DateTime.UtcNow:yyyyMMddHHmmss}";

                var result = await paystackService.InitiateTransferAsync(
                    recipientCode: artistProfile.RecipientCode,
                    amountInCents: amountInCents,
                    reference: reference,
                    reason: $"Payout for booking #{booking.Id} – {booking.UserService?.Service?.Name ?? "Service"}"
                );

                if (result.Success)
                {
                    booking.ArtistTotalEarned = artistNetPayout;
                    booking.FundsReleasedAt = DateTime.UtcNow;
                    booking.IsFundsReleased = true;
                    await context.SaveChangesAsync();

                    _logger.LogInformation($"✅ Transfer initiated: {result.TransferCode} for R{artistNetPayout}");
                }
                else
                {
                    _logger.LogError($"❌ Transfer failed: {result.Message} for booking {booking.Id}");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError($"ReleaseFundsToArtist error for booking {booking.Id}: {ex.Message}");
            }
        }

        // ─── EMAIL BUILDERS ───
        private string BuildConfirmationPromptEmail(Booking booking, string confirmUrl)
        {
            var serviceName = booking.UserService?.Service?.Name ?? "your service";
            var artistName = booking.UserService?.Artist?.FirstName ?? "your artist";
            var customerName = booking.Customer?.FirstName ?? "Client";

            return $@"
<div style='font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto; border: 2px solid #f0c808; border-radius: 12px; padding: 20px; background: #0a0a0a; color: #fff;'>
    <h2 style='color: #f0c808;'>Did Your Appointment Happen?</h2>
    <p>Dear {customerName},</p>
    <p>Please confirm if <strong>{serviceName}</strong> was completed by <strong>{artistName}</strong>.</p>
    <div style='background: #1a1a1a; padding: 15px; border-radius: 8px; margin: 15px 0;'>
        <p><strong>Service:</strong> {serviceName}</p>
        <p><strong>Artist:</strong> {artistName}</p>
        <p><strong>Date:</strong> {booking.AppointmentDate:dddd, MMMM dd, yyyy}</p>
        <p><strong>Time:</strong> {booking.AppointmentDate:hh:mm tt}</p>
    </div>
    <div style='text-align: center; margin: 20px 0;'>
        <a href='{confirmUrl}' style='background: #28a745; color: #fff; padding: 12px 30px; text-decoration: none; border-radius: 8px; font-weight: 700; display: inline-block;'>
            Confirm Appointment
        </a>
    </div>
    <p style='font-size: 0.8rem; color: rgba(255,255,255,0.3);'>
        If you don't respond within 5 hours, it will be automatically confirmed.
    </p>
    <hr style='border-color: #333;'>
    <p style='font-size: 12px; color: #666;'>RubiOr</p>
</div>";
        }

        private string BuildAutoConfirmEmail(Booking booking)
        {
            var serviceName = booking.UserService?.Service?.Name ?? "your service";
            var artistName = booking.UserService?.Artist?.FirstName ?? "your artist";
            var customerName = booking.Customer?.FirstName ?? "Client";

            return $@"
<div style='font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto; border: 2px solid #f0c808; border-radius: 12px; padding: 20px; background: #0a0a0a; color: #fff;'>
    <h2 style='color: #f0c808;'>Appointment Auto-Confirmed</h2>
    <p>Dear {customerName},</p>
    <p>Your appointment for <strong>{serviceName}</strong> was auto-confirmed since you didn't respond within 5 hours.</p>
    <div style='background: #1a1a1a; padding: 15px; border-radius: 8px; margin: 15px 0;'>
        <p><strong>Service:</strong> {serviceName}</p>
        <p><strong>Artist:</strong> {artistName}</p>
        <p><strong>Date:</strong> {booking.AppointmentDate:dddd, MMMM dd, yyyy}</p>
        <p><strong>Time:</strong> {booking.AppointmentDate:hh:mm tt}</p>
    </div>
    <p>Funds have been released to the artist.</p>
    <hr style='border-color: #333;'>
    <p style='font-size: 12px; color: #666;'>RubiOr</p>
</div>";
        }
    }
}