using BeautyArtists.Data;
using BeautyArtists.Models;
using BeautyArtists.Models.ViewModels;
using BeautyArtists.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Net.Mail;
using System.Security.Claims;
using SkiaSharp;
using static BeautyArtists.Models.Booking;

namespace BeautyArtists.Controllers
{
    [Authorize(Roles = "Artist")]
    public class ArtistController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IWebHostEnvironment _env;
        private readonly ICommunicationService _commService;
        private readonly INotificationService _notificationService;
        private readonly IPaystackService _paystackService;
        private readonly IConfiguration _configuration;
        private readonly IReferralService _referralService;

        // ─── PRICING CONSTANTS ───
        private const decimal CLIENT_MARKUP_RATE = 0.04m;
        private const decimal NEW_CLIENT_COMMISSION = 0.10m;
        private const decimal REPEAT_CLIENT_FLAT_FEE = 15.00m;
        private const decimal MIN_PLATFORM_FEE = 8.00m;
        private const decimal BOOKING_FEE = 5.00m;

        public ArtistController(
            ApplicationDbContext context,
            UserManager<ApplicationUser> userManager,
            IWebHostEnvironment env,
            ICommunicationService communicationService,
            INotificationService notificationService,
            IPaystackService paystackService,
            IConfiguration configuration,
            IReferralService referralService)
        {
            _context = context;
            _userManager = userManager;
            _env = env;
            _commService = communicationService;
            _notificationService = notificationService;
            _paystackService = paystackService;
            _configuration = configuration;
            _referralService = referralService;
        }

        // ═══════════════════════════════════════════════════════════
        // DASHBOARD
        // ═══════════════════════════════════════════════════════════
        public async Task<IActionResult> Dashboard()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Challenge();

            var artistId = user.Id;

            var portfolioCount = await _context.PortfolioItems
                .Where(p => p.ArtistId == artistId)
                .AsNoTracking()
                .CountAsync();

            var servicesCount = await _context.UserServices
                .Where(us => us.ArtistId == artistId)
                .AsNoTracking()
                .CountAsync();

            var upcomingCount = await _context.Bookings
                .Where(b => b.UserService.ArtistId == artistId
                            && b.AppointmentDate > DateTime.Now
                            && b.Status == BookingStatus.Confirmed)
                .AsNoTracking()
                .CountAsync();

            var disputedCount = await _context.Bookings
                .Where(b => b.UserService.ArtistId == artistId
                            && (b.Status == BookingStatus.Disputed || b.Status == BookingStatus.InReview))
                .CountAsync();

            var resolvedCount = await _context.Bookings
                .Where(b => b.UserService.ArtistId == artistId
                            && b.Status == BookingStatus.Resolved)
                .CountAsync();

            var sixMonthsAgo = DateTime.Now.AddMonths(-5);
            var monthlyEarnings = await _context.Bookings
                .Where(b => b.UserService.ArtistId == artistId
                            && b.Status == BookingStatus.Confirmed
                            && b.AppointmentDate >= sixMonthsAgo)
                .GroupBy(b => new { b.AppointmentDate.Year, b.AppointmentDate.Month })
                .Select(g => new
                {
                    Month = g.Key.Month,
                    Year = g.Key.Year,
                    Total = g.Sum(b => (decimal?)b.UserService.Price) ?? 0
                })
                .ToDictionaryAsync(k => $"{k.Year}-{k.Month:D2}", v => v.Total);

            var recentAppointments = await _context.Bookings
                .Where(b => b.UserService.ArtistId == artistId)
                .OrderByDescending(b => b.AppointmentDate)
                .Take(4)
                .Select(b => new AppointmentSummary
                {
                    ClientName = b.Customer != null
                        ? (!string.IsNullOrEmpty(b.Customer.FirstName)
                            ? $"{b.Customer.FirstName} {b.Customer.LastName}"
                            : b.Customer.Email ?? "Unknown Client")
                        : "Unknown Client",
                    ServiceName = b.UserService != null && b.UserService.Service != null
                        ? b.UserService.Service.Name
                        : "Unknown Service",
                    AppointmentDate = b.AppointmentDate,
                    Status = b.Status.ToString()
                })
                .ToListAsync();

            var chartData = new List<decimal>();
            var chartLabels = new List<string>();
            for (int i = 5; i >= 0; i--)
            {
                var monthDate = DateTime.Now.AddMonths(-i);
                var key = $"{monthDate.Year}-{monthDate.Month:D2}";
                chartData.Add(monthlyEarnings.GetValueOrDefault(key, 0));
                chartLabels.Add(monthDate.ToString("MMM"));
            }

            // ─── TESTIMONIALS ABOUT THIS ARTIST ───
            var artistTestimonials = await _context.Testimonials
                .Where(t => t.ArtistId == artistId)
                .OrderByDescending(t => t.CreatedAt)
                .Take(3)
                .AsNoTracking()
                .ToListAsync();

            ViewBag.ArtistTestimonials = artistTestimonials;
            ViewBag.TotalTestimonials = await _context.Testimonials
                .CountAsync(t => t.ArtistId == artistId);

            var model = new ArtistDashboardViewModel
            {
                ArtistName = user.FullName ?? $"{user.FirstName} {user.LastName}".Trim() ?? user.Email ?? "Artist",
                PortfolioItemsCount = portfolioCount,
                ServicesCount = servicesCount,
                UpcomingAppointments = upcomingCount,
                DisputedBookings = disputedCount,
                ResolvedDisputes = resolvedCount,
                MonthlyEarnings = chartData.Sum(),
                RecentAppointments = recentAppointments,
                MonthlyEarningsGraph = chartData,
                MonthlyLabels = chartLabels
            };

            return View(model);
        }

        // ═══════════════════════════════════════════════════════════
        // PROFILE
        // ═══════════════════════════════════════════════════════════
        public async Task<IActionResult> Profile()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Challenge();

            ViewData["Title"] = "Profile";

            var profile = await _context.ArtistProfiles.FirstOrDefaultAsync(p => p.UserId == user.Id);
            if (profile == null)
            {
                profile = new ArtistProfile
                {
                    UserId = user.Id,
                    FullName = $"{user.FirstName} {user.LastName}".Trim(),
                    Bio = "Professional Artist",
                    YearsExperience = 0,
                    Province = "Gauteng",
                    City = "Johannesburg",
                    ContactInfo = "000-000-0000",
                    InstagramUrl = "",
                    ProfilePictureUrl = "/images/default-profile.png"
                };
                _context.ArtistProfiles.Add(profile);
                await _context.SaveChangesAsync();
            }
            return View(profile);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditProfile(ArtistProfile updatedProfile, IFormFile? ProfilePicture)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Challenge();

            var profile = await _context.ArtistProfiles.FirstOrDefaultAsync(p => p.UserId == user.Id);
            if (profile == null) return NotFound();

            profile.FullName = updatedProfile.FullName ?? profile.FullName;
            profile.Bio = updatedProfile.Bio ?? profile.Bio;
            profile.YearsExperience = updatedProfile.YearsExperience;
            profile.Province = updatedProfile.Province ?? profile.Province;
            profile.City = updatedProfile.City ?? profile.City;
            profile.ContactInfo = updatedProfile.ContactInfo ?? profile.ContactInfo;
            profile.InstagramUrl = updatedProfile.InstagramUrl ?? profile.InstagramUrl;
            profile.FacebookUrl = updatedProfile.FacebookUrl ?? profile.FacebookUrl;
            profile.TwitterUrl = updatedProfile.TwitterUrl ?? profile.TwitterUrl;
            profile.TikTokUrl = updatedProfile.TikTokUrl ?? profile.TikTokUrl;

            profile.StudioAddress = updatedProfile.StudioAddress ?? profile.StudioAddress;
            profile.StudioCity = updatedProfile.StudioCity ?? profile.StudioCity;
            profile.StudioProvince = updatedProfile.StudioProvince ?? profile.StudioProvince;
            profile.StudioPostalCode = updatedProfile.StudioPostalCode ?? profile.StudioPostalCode;
            profile.StudioLatitude = updatedProfile.StudioLatitude ?? profile.StudioLatitude;
            profile.StudioLongitude = updatedProfile.StudioLongitude ?? profile.StudioLongitude;

            if (ProfilePicture != null && ProfilePicture.Length > 0)
            {
                var uploadsFolder = Path.Combine(_env.WebRootPath, "uploads/profile_pictures");
                if (!Directory.Exists(uploadsFolder))
                    Directory.CreateDirectory(uploadsFolder);

                if (!string.IsNullOrEmpty(profile.ProfilePictureUrl) && !profile.ProfilePictureUrl.StartsWith("/images/"))
                {
                    var oldPath = Path.Combine(_env.WebRootPath, profile.ProfilePictureUrl.TrimStart('/'));
                    if (System.IO.File.Exists(oldPath))
                        System.IO.File.Delete(oldPath);
                }

                var uniqueFileName = Guid.NewGuid().ToString() + Path.GetExtension(ProfilePicture.FileName);
                var filePath = Path.Combine(uploadsFolder, uniqueFileName);
                using (var fileStream = new FileStream(filePath, FileMode.Create))
                {
                    await ProfilePicture.CopyToAsync(fileStream);
                }
                profile.ProfilePictureUrl = "/uploads/profile_pictures/" + uniqueFileName;
            }

            _context.Entry(profile).State = EntityState.Modified;
            await _context.SaveChangesAsync();

            TempData["Success"] = "Profile updated successfully!";
            return RedirectToAction(nameof(Profile));
        }

        [HttpPost]
        public async Task<IActionResult> UpdatePicture(IFormFile ProfilePicture)
        {
            var user = await _userManager.GetUserAsync(User);
            var profile = await _context.ArtistProfiles.FirstOrDefaultAsync(p => p.UserId == user.Id);
            if (profile == null || ProfilePicture == null || ProfilePicture.Length == 0)
                return RedirectToAction(nameof(Profile));

            var uploadsFolder = Path.Combine(_env.WebRootPath, "uploads/profile_pictures");
            if (!Directory.Exists(uploadsFolder)) Directory.CreateDirectory(uploadsFolder);

            if (!string.IsNullOrEmpty(profile.ProfilePictureUrl) && !profile.ProfilePictureUrl.StartsWith("/images/"))
            {
                var oldPath = Path.Combine(_env.WebRootPath, profile.ProfilePictureUrl.TrimStart('/'));
                if (System.IO.File.Exists(oldPath))
                    System.IO.File.Delete(oldPath);
            }

            var uniqueFileName = Guid.NewGuid().ToString() + Path.GetExtension(ProfilePicture.FileName);
            var filePath = Path.Combine(uploadsFolder, uniqueFileName);
            using (var stream = new FileStream(filePath, FileMode.Create))
                await ProfilePicture.CopyToAsync(stream);

            profile.ProfilePictureUrl = "/uploads/profile_pictures/" + uniqueFileName;
            _context.ArtistProfiles.Update(profile);
            await _context.SaveChangesAsync();

            return RedirectToAction(nameof(Profile));
        }

        // ═══════════════════════════════════════════════════════════
        // ARTIST SERVICE DETAIL
        // ═══════════════════════════════════════════════════════════
        public async Task<IActionResult> ArtistServiceDetail(int id)
        {
            var userId = _userManager.GetUserId(User);
            var userService = await _context.UserServices
                .Include(us => us.Service)
                    .ThenInclude(s => s.ServiceCategory)
                .Include(us => us.Artist)
                .FirstOrDefaultAsync(us => us.Id == id && us.ArtistId == userId);
            if (userService == null) return NotFound();

            var portfolioItems = await _context.PortfolioItems
                .Where(p => p.UserServiceId == id && p.ArtistId == userId)
                .OrderBy(p => p.DisplayOrder)
                .ToListAsync();

            var defaultPortfolio = await _context.Portfolios
                .FirstOrDefaultAsync(p => p.ArtistId == userId);
            var defaultPortfolioId = defaultPortfolio?.Id ?? 0;
            if (defaultPortfolio == null)
            {
                defaultPortfolio = new Portfolio
                {
                    Name = "General Portfolio",
                    Description = "Auto-created portfolio.",
                    ArtistId = userId,
                    CreatedAt = DateTime.UtcNow
                };
                _context.Portfolios.Add(defaultPortfolio);
                await _context.SaveChangesAsync();
                defaultPortfolioId = defaultPortfolio.Id;
            }

            var vm = new ArtistServiceDetailViewModel
            {
                UserService = userService,
                PortfolioItems = portfolioItems,
                DefaultPortfolioId = defaultPortfolioId
            };

            ViewBag.Categories = await _context.ServiceCategories
                .Select(c => new SelectListItem { Value = c.Id.ToString(), Text = c.Name })
                .ToListAsync();

            return View(vm);
        }

        // ═══════════════════════════════════════════════════════════
        // MANAGE SERVICES
        // ═══════════════════════════════════════════════════════════
        public async Task<IActionResult> ManageServices()
        {
            var userId = _userManager.GetUserId(User);

            var userServices = await _context.UserServices
                .Include(us => us.Service)
                    .ThenInclude(s => s.ServiceCategory)
                .Where(us => us.ArtistId == userId)
                .ToListAsync();

            var available = await _context.Services
                .Include(s => s.ServiceCategory)
                .ToListAsync();

            ViewBag.AvailableServices = available.Select(s => new SelectListItem
            {
                Value = s.Id.ToString(),
                Text = s.Name
            }).ToList();

            ViewBag.RawServices = available.Select(s => new
            {
                id = s.Id,
                name = s.Name,
                serviceCategory = new { name = s.ServiceCategory?.Name ?? "General" },
                basePrice = s.BasePrice,
                duration = s.Duration,
                description = s.Description
            }).ToList();

            var portfolioItems = await _context.PortfolioItems
                .Where(p => p.ArtistId == userId)
                .ToListAsync();

            var portfolioItemsByService = portfolioItems
                .Where(p => p.UserServiceId.HasValue)
                .GroupBy(p => p.UserServiceId.Value)
                .ToDictionary(g => g.Key, g => g.ToList());

            ViewBag.PortfolioItemsByService = portfolioItemsByService;

            var defaultPortfolio = await _context.Portfolios
                .FirstOrDefaultAsync(p => p.ArtistId == userId);
            if (defaultPortfolio == null)
            {
                defaultPortfolio = new Portfolio
                {
                    Name = "General Portfolio",
                    Description = "Auto-created portfolio for service items.",
                    ArtistId = userId,
                    CreatedAt = DateTime.UtcNow
                };
                _context.Portfolios.Add(defaultPortfolio);
                await _context.SaveChangesAsync();
            }
            ViewBag.DefaultPortfolioId = defaultPortfolio.Id;

            ViewBag.Categories = await _context.ServiceCategories
                .Select(c => new SelectListItem { Value = c.Id.ToString(), Text = c.Name })
                .ToListAsync();

            return View(userServices);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddService(UserService model, IFormFile? ImageFile)
        {
            var userId = _userManager.GetUserId(User);
            if (string.IsNullOrEmpty(userId)) return Challenge();

            var baseService = await _context.Services.FindAsync(model.ServiceId);
            if (baseService == null)
            {
                TempData["Error"] = "Invalid Service Selection. Please try again.";
                return RedirectToAction(nameof(ManageServices));
            }

            model.ArtistId = userId;
            model.IsActive = true;

            ModelState.Clear();

            if (model.Price <= 0 || model.Duration <= 0)
            {
                TempData["Error"] = "Price and Duration must be greater than zero.";
                return RedirectToAction(nameof(ManageServices));
            }

            try
            {
                if (ImageFile != null && ImageFile.Length > 0)
                {
                    model.ImagePath = await SaveServiceImageAsync(ImageFile);
                }

                _context.UserServices.Add(model);
                await _context.SaveChangesAsync();
                TempData["Success"] = "Service added successfully!";
                return RedirectToAction(nameof(ManageServices));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ AddService ERROR: {ex.Message}");
                TempData["Error"] = $"Failed to add service: {ex.Message}";
                return RedirectToAction(nameof(ManageServices));
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditUserService(UserService model, IFormFile? ImageFile)
        {
            var existingService = await _context.UserServices.FindAsync(model.Id);
            if (existingService == null) return NotFound();

            ModelState.Remove("ArtistId");
            ModelState.Remove("ServiceId");
            ModelState.Remove("Artist");
            ModelState.Remove("Service");
            ModelState.Remove("ImagePath");

            var isActiveForm = Request.Form["IsActive"].FirstOrDefault();
            model.IsActive = !string.IsNullOrEmpty(isActiveForm) && isActiveForm == "true";

            existingService.Price = model.Price;
            existingService.Duration = model.Duration;
            existingService.CustomDescription = model.CustomDescription;
            existingService.IsActive = model.IsActive;

            if (ImageFile != null && ImageFile.Length > 0)
            {
                var oldImagePath = existingService.ImagePath;

                var newImagePath = await SaveServiceImageAsync(ImageFile);

                if (!string.IsNullOrEmpty(oldImagePath))
                {
                    var oldPath = Path.Combine(
                        _env.WebRootPath,
                        oldImagePath.TrimStart('/')
                    );

                    if (System.IO.File.Exists(oldPath))
                    {
                        System.IO.File.Delete(oldPath);
                    }
                }

                existingService.ImagePath = newImagePath;
            }

            await _context.SaveChangesAsync();
            TempData["Success"] = "Service updated successfully!";
            return RedirectToAction(nameof(ManageServices));
        }

        [HttpPost]
        public async Task<IActionResult> DeleteUserService(int id)
        {
            var userService = await _context.UserServices.FindAsync(id);
            if (userService == null) return NotFound();

            try
            {
                if (!string.IsNullOrEmpty(userService.ImagePath))
                {
                    var filePath = Path.Combine(_env.WebRootPath, userService.ImagePath.TrimStart('/'));
                    if (System.IO.File.Exists(filePath))
                    {
                        System.IO.File.Delete(filePath);
                    }
                }

                _context.UserServices.Remove(userService);
                await _context.SaveChangesAsync();
                return Ok();
            }
            catch (Exception)
            {
                return BadRequest("Could not delete service.");
            }
        }
        private async Task<string> SaveServiceImageAsync(IFormFile imageFile)
        {
            var uploadDir = Path.Combine(_env.WebRootPath, "uploads", "services");
            Directory.CreateDirectory(uploadDir);

            var fileName = $"{Guid.NewGuid():N}.jpg";
            var filePath = Path.Combine(uploadDir, fileName);

            using var inputStream = imageFile.OpenReadStream();
            using var codec = SKCodec.Create(inputStream)
                ?? throw new InvalidDataException("The uploaded file is not a supported image format.");
            using var sourceImage = SKBitmap.Decode(codec)
                ?? throw new InvalidDataException("The uploaded image could not be decoded.");
            using var orientedImage = ApplyExifOrientation(sourceImage, codec.EncodedOrigin);

            var scale = Math.Min(1f, 1200f / Math.Max(orientedImage.Width, orientedImage.Height));
            var width = Math.Max(1, (int)Math.Round(orientedImage.Width * scale));
            var height = Math.Max(1, (int)Math.Round(orientedImage.Height * scale));

            using var resizedImage = new SKBitmap(width, height);
            using (var canvas = new SKCanvas(resizedImage))
            {
                canvas.Clear(SKColors.White);
                canvas.DrawBitmap(
                    orientedImage,
                    new SKRect(0, 0, width, height),
                    new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            }

            using var jpegData = resizedImage.Encode(SKEncodedImageFormat.Jpeg, 80)
                ?? throw new InvalidOperationException("The uploaded image could not be encoded as JPEG.");
            await using var outputStream = new FileStream(
                filePath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                useAsync: true);
            await outputStream.WriteAsync(jpegData.ToArray());

            return "/uploads/services/" + fileName;
        }

        private static SKBitmap ApplyExifOrientation(SKBitmap sourceImage, SKEncodedOrigin origin)
        {
            var swapsDimensions = origin is SKEncodedOrigin.LeftTop
                or SKEncodedOrigin.RightTop
                or SKEncodedOrigin.RightBottom
                or SKEncodedOrigin.LeftBottom;
            var orientedImage = new SKBitmap(
                swapsDimensions ? sourceImage.Height : sourceImage.Width,
                swapsDimensions ? sourceImage.Width : sourceImage.Height);

            var matrix = origin switch
            {
                SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, sourceImage.Width, 0, 1, 0, 0, 0, 1),
                SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, sourceImage.Width, 0, -1, sourceImage.Height, 0, 0, 1),
                SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, sourceImage.Height, 0, 0, 1),
                SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
                SKEncodedOrigin.RightTop => new SKMatrix(0, -1, sourceImage.Height, 1, 0, 0, 0, 0, 1),
                SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, sourceImage.Height, -1, 0, sourceImage.Width, 0, 0, 1),
                SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, sourceImage.Width, 0, 0, 1),
                _ => SKMatrix.Identity
            };

            using var canvas = new SKCanvas(orientedImage);
            canvas.SetMatrix(matrix);
            canvas.DrawBitmap(sourceImage, 0, 0, new SKSamplingOptions(SKFilterMode.Linear));
            return orientedImage;
        }
        private async Task LogActivity(string artistId, string message)
        {
            var log = new ActivityLog
            {
                ArtistId = artistId,
                Action = message,
                Description = $"Log generated at {DateTime.Now}",
                Timestamp = DateTime.Now
            };

            _context.ActivityLogs.Add(log);
            await _context.SaveChangesAsync();
        }

        // ═══════════════════════════════════════════════════════════
        // MY APPOINTMENTS
        // ═══════════════════════════════════════════════════════════
        public async Task<IActionResult> MyAppointments(
            int page = 1,
            int pageSize = 10,
            string filterStatus = null,
            string filterFrom = null,
            string filterTo = null,
            string filterMonth = null)
        {
            var artistId = _userManager.GetUserId(User);
            if (string.IsNullOrEmpty(artistId)) return Challenge();

            var query = _context.Bookings
                .Include(b => b.Customer)
                .Include(b => b.UserService)
                    .ThenInclude(us => us.Service)
                .Include(b => b.UserService.Artist)
                .Where(b => b.UserService.ArtistId == artistId);

            if (!string.IsNullOrEmpty(filterStatus) && filterStatus != "all")
            {
                if (Enum.TryParse<BookingStatus>(filterStatus, true, out var statusEnum))
                    query = query.Where(b => b.Status == statusEnum);
            }

            if (!string.IsNullOrEmpty(filterFrom) && DateTime.TryParse(filterFrom, out var fromDate))
                query = query.Where(b => b.AppointmentDate >= fromDate);

            if (!string.IsNullOrEmpty(filterTo) && DateTime.TryParse(filterTo, out var toDate))
                query = query.Where(b => b.AppointmentDate <= toDate);

            if (!string.IsNullOrEmpty(filterMonth) && int.TryParse(filterMonth, out int month))
            {
                query = query.Where(b => b.AppointmentDate.Month == month);
            }

            var totalCount = await query.CountAsync();

            var bookings = await query
                .OrderByDescending(b => b.AppointmentDate)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            ViewBag.CurrentPage = page;
            ViewBag.TotalPages = (int)Math.Ceiling((double)totalCount / pageSize);
            ViewBag.TotalCount = totalCount;
            ViewBag.SelectedStatus = filterStatus;
            ViewBag.FromDate = filterFrom;
            ViewBag.ToDate = filterTo;
            ViewBag.SelectedMonth = filterMonth;

            return View(bookings);
        }

        // ═══════════════════════════════════════════════════════════
        // UPDATE TRANSPORT COST
        // ═══════════════════════════════════════════════════════════
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateTransportCost(int bookingId, decimal transportCost)
        {
            var artistId = _userManager.GetUserId(User);

            var booking = await _context.Bookings
                .Include(b => b.UserService)
                .Include(b => b.Customer)
                .FirstOrDefaultAsync(b => b.Id == bookingId && b.UserService.ArtistId == artistId);

            if (booking == null)
                return NotFound();

            if (booking.Status == BookingStatus.Disputed || booking.Status == BookingStatus.InReview)
            {
                TempData["Error"] = "This booking is under dispute. You cannot update transport cost.";
                return RedirectToAction("MyAppointments");
            }

            if (booking.Status == BookingStatus.Resolved)
            {
                TempData["Error"] = "This booking has been resolved. No further changes allowed.";
                return RedirectToAction("MyAppointments");
            }

            if (booking.SelectedLocationType != LocationType.HouseCall)
            {
                TempData["Error"] = "Transport costs only apply to House Call bookings.";
                return RedirectToAction("MyAppointments");
            }

            if (booking.Status != BookingStatus.Pending && booking.Status != BookingStatus.Confirmed)
            {
                TempData["Error"] = "Transport cost can only be set for pending or confirmed bookings.";
                return RedirectToAction("MyAppointments");
            }

            booking.TransportCost = transportCost;
            booking.TotalAmount = (booking.UserService?.Price ?? 0) + transportCost;

            await _context.SaveChangesAsync();

            if (booking.Customer != null && !string.IsNullOrEmpty(booking.Customer.Email))
            {
                string subject = "🚗 Transport Cost Added to Your Booking";
                string body = $@"
                <div style='font-family: Arial, sans-serif; max-width: 600px;'>
                    <h2 style='color: #f0c808;'>Transport Cost Update</h2>
                    <p>Dear {booking.Customer.FirstName},</p>
                    <p>The artist has added <strong>R{transportCost:N2}</strong> for transport to your location.</p>
                    <p><strong>New Total Amount:</strong> R{booking.TotalAmount:N2}</p>
                    <p>The artist will review and confirm your booking shortly.</p>
                </div>";

                await _commService.SendDirectMessageEmailAsync(artistId, booking.CustomerId, subject, body);
            }

            TempData["Success"] = $"Transport cost of R{transportCost:N2} added successfully!";
            return RedirectToAction("MyAppointments");
        }

        // ═══════════════════════════════════════════════════════════
        // BANKING
        // ═══════════════════════════════════════════════════════════

        [HttpGet]
        public async Task<IActionResult> Banking()
        {
            var user = await _userManager.GetUserAsync(User);
            var profile = await _context.ArtistProfiles
                .FirstOrDefaultAsync(p => p.UserId == user.Id);

            if (profile == null) return NotFound();

            var banks = await GetBanksAsync();

            var model = new BankingViewModel
            {
                BankName = profile.BankName ?? "",
                BankCode = profile.BankCode ?? "",
                AccountHolderName = profile.AccountHolderName ?? "",
                IsBankAccountVerified = profile.IsBankAccountVerified,
                SubaccountCode = profile.SubaccountCode ?? "",
                RecipientCode = profile.RecipientCode ?? "",
                Banks = banks.Select(b => new SelectListItem
                {
                    Value = b.Code,
                    Text = b.Name
                }).ToList()
            };

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Banking(BankingViewModel model)
        {
            var banks = await GetBanksAsync();
            model.Banks = banks.Select(b => new SelectListItem
            {
                Value = b.Code,
                Text = b.Name
            }).ToList();

            if (!ModelState.IsValid)
                return View(model);

            var user = await _userManager.GetUserAsync(User);
            var profile = await _context.ArtistProfiles
                .FirstOrDefaultAsync(p => p.UserId == user.Id);

            if (profile == null) return NotFound();

            var validationResult = await _paystackService.ValidateBankAccountAsync(
                model.BankCode, model.AccountNumber);

            if (!validationResult.Success)
            {
                ModelState.AddModelError("AccountNumber", validationResult.Message);
                return View(model);
            }

            string accountHolderName = string.IsNullOrEmpty(validationResult.AccountHolderName)
                ? model.AccountHolderName
                : validationResult.AccountHolderName;

            if (string.IsNullOrEmpty(accountHolderName))
            {
                ModelState.AddModelError("AccountHolderName", "Account holder name is required.");
                return View(model);
            }

            var bankName = banks.FirstOrDefault(b => b.Code == model.BankCode)?.Name ?? "";

            profile.BankName = bankName;
            profile.BankCode = model.BankCode;
            profile.AccountHolderName = accountHolderName;
            profile.IsBankAccountVerified = true;
            profile.BankAccountVerifiedDate = DateTime.UtcNow;

            bool isTestMode = _configuration["Paystack:Mode"]?.ToLower() == "test";

            if (isTestMode)
            {
                profile.RecipientCode = "RCP_TEST_" + Guid.NewGuid().ToString().Substring(0, 8);
                await _context.SaveChangesAsync();

                TempData["Success"] = "✅ Test mode: Bank account verified! (Recipient created for testing)";
                return RedirectToAction(nameof(Banking));
            }

            string businessName = profile.FullName ?? user.Email ?? "Artist";

            var recipientResult = await _paystackService.CreateTransferRecipientAsync(
                name: businessName,
                accountNumber: model.AccountNumber,
                bankCode: model.BankCode,
                email: user.Email
            );

            if (!recipientResult.Success)
            {
                ModelState.AddModelError("", $"Failed to create transfer recipient: {recipientResult.Message}");
                return View(model);
            }

            profile.RecipientCode = recipientResult.RecipientCode;

            await _context.SaveChangesAsync();

            TempData["Success"] = $"✅ Bank account verified! Transfer recipient created for {accountHolderName}.";
            return RedirectToAction("Profile", "Artist");
        }

        private async Task<List<Bank>> GetBanksAsync()
        {
            try
            {
                var banks = await _paystackService.GetBanksAsync();
                if (banks != null && banks.Any())
                    return banks;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"⚠️ Failed to fetch banks from API: {ex.Message}");
            }

            bool isTestMode = _configuration["Paystack:Mode"]?.ToLower() == "test";

            if (isTestMode)
            {
                return new List<Bank>
                {
                    new Bank { Name = "ABSA (Test)", Code = "000003" },
                    new Bank { Name = "Capitec (Test)", Code = "000002" },
                    new Bank { Name = "FNB (Test)", Code = "000001" },
                    new Bank { Name = "Standard Bank (Test)", Code = "000004" }
                };
            }

            return new List<Bank>
            {
                new Bank { Name = "ABSA", Code = "632005" },
                new Bank { Name = "Capitec", Code = "470010" },
                new Bank { Name = "FNB", Code = "250655" },
                new Bank { Name = "Nedbank", Code = "198765" },
                new Bank { Name = "Standard Bank", Code = "051001" },
                new Bank { Name = "Bank Zero", Code = "679000" },
                new Bank { Name = "Discovery Bank", Code = "679000" },
                new Bank { Name = "TymeBank", Code = "678910" },
                new Bank { Name = "African Bank", Code = "430000" },
                new Bank { Name = "Investec", Code = "580105" }
            };
        }

        [HttpGet]
        public async Task<IActionResult> ValidateAccount(string bankCode, string accountNumber)
        {
            if (string.IsNullOrEmpty(bankCode) || string.IsNullOrEmpty(accountNumber))
                return Json(new { success = false, message = "Bank and account number are required." });

            var result = await _paystackService.ValidateBankAccountAsync(bankCode, accountNumber);

            return Json(new
            {
                success = result.Success,
                message = result.Message,
                accountHolderName = result.AccountHolderName
            });
        }

        // ═══════════════════════════════════════════════════════════
        // ARTIST UPDATE STATUS
        // ═══════════════════════════════════════════════════════════
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ArtistUpdateStatus(int bookingId, BookingStatus newStatus, string artistNotes, decimal transportCost = 0)
        {
            try
            {
                var artistId = _userManager.GetUserId(User);

                var booking = await _context.Bookings
                    .Include(b => b.UserService)
                        .ThenInclude(us => us.Service)
                    .Include(b => b.UserService)
                        .ThenInclude(us => us.Artist)
                    .Include(b => b.Customer)
                    .Include(b => b.AvailabilitySlot)
                    .FirstOrDefaultAsync(b => b.Id == bookingId && b.UserService.ArtistId == artistId);

                if (booking == null)
                {
                    TempData["Error"] = "Booking not found or you don't have permission.";
                    return RedirectToAction(nameof(MyAppointments));
                }

                if (booking.Status == BookingStatus.Disputed || booking.Status == BookingStatus.InReview)
                {
                    TempData["Error"] = "This booking is under dispute. Please wait for admin resolution.";
                    return RedirectToAction(nameof(MyAppointments));
                }

                if (booking.Status == BookingStatus.Resolved)
                {
                    TempData["Error"] = "This booking has been resolved by admin. No further changes allowed.";
                    return RedirectToAction(nameof(MyAppointments));
                }

                if (booking.UserService == null)
                {
                    TempData["Error"] = "This booking has missing service details. Please contact support.";
                    return RedirectToAction(nameof(MyAppointments));
                }

                booking.ArtistNotes = artistNotes;

                if (newStatus == BookingStatus.Accepted && booking.SelectedLocationType == LocationType.WalkIn)
                {
                    return RedirectToAction(nameof(ConfirmAcceptWalkIn), new { bookingId = bookingId });
                }

                if (newStatus == BookingStatus.Accepted)
                {
                    if (booking.SelectedLocationType == LocationType.HouseCall && transportCost > 0)
                    {
                        booking.TransportCost = transportCost;
                        booking.TotalAmount = (booking.UserService?.Price ?? 0) + transportCost + booking.BookingFee;
                    }

                    if (booking.IsDepositPaid || booking.Status == BookingStatus.Confirmed)
                    {
                        TempData["Error"] = "This booking is already confirmed or paid.";
                        return RedirectToAction(nameof(MyAppointments));
                    }

                    booking.Status = BookingStatus.Accepted;

                    booking.PaymentWindowOpen = true;
                    booking.DepositDueDate = DateTime.UtcNow.AddHours(12);
                    booking.PaymentReminder1SentAt = null;
                    booking.PaymentReminder2SentAt = null;
                    booking.PaymentReminder3SentAt = null;

                    if (booking.AvailabilitySlot != null)
                        booking.AvailabilitySlot.IsBooked = true;

                    await _context.SaveChangesAsync();

                    try
                    {
                        if (!string.IsNullOrEmpty(booking.CustomerId))
                        {
                            await _notificationService.CreateNotificationAsync(
                                booking.CustomerId,
                                "Appointment Accepted! ✅",
                                $"Great news! {booking.UserService?.Artist?.FirstName ?? "The artist"} has ACCEPTED your appointment for {booking.UserService?.Service?.Name ?? "your service"} on {booking.AppointmentDate:MMM dd}. You have 12 hours to pay your deposit!",
                                "booking_accepted",
                                booking.Id.ToString(),
                                Url.Action("CheckoutDeposit", "Booking", new { id = booking.Id })
                            );
                        }
                    }
                    catch (Exception ex) { Console.WriteLine($"In-app notification error: {ex.Message}"); }

                    if (!string.IsNullOrEmpty(booking.Customer?.Email))
                    {
                        try
                        {
                            var depositUrl = Url.Action("CheckoutDeposit", "Booking", new { id = booking.Id }, Request.Scheme);
                            string subject = "💰 Deposit Required Within 12 Hours";
                            string emailBody = BuildDepositRequiredEmail(booking, depositUrl);
                            await SendBookingStatusEmail(booking, subject, emailBody);
                        }
                        catch (Exception ex) { Console.WriteLine($"Email error: {ex.Message}"); }
                    }

                    TempData["Success"] = "Appointment accepted! Client has 12 hours to pay the deposit.";
                }
                else if (newStatus == BookingStatus.Rejected)
                {
                    decimal totalPaid = booking.DepositPaid + booking.FinalPaymentPaid;

                    booking.Status = BookingStatus.Rejected;
                    if (booking.AvailabilitySlot != null) booking.AvailabilitySlot.IsBooked = false;

                    if (totalPaid > 0)
                    {
                        try
                        {
                            booking.RefundAmount = totalPaid;
                            booking.RefundDate = DateTime.UtcNow;
                            booking.IsRefunded = true;

                            booking.DepositPaid = 0m;
                            booking.FinalPaymentPaid = 0m;
                            booking.IsDepositPaid = false;

                            await _context.SaveChangesAsync();

                            await _notificationService.CreateNotificationAsync(
                                booking.CustomerId,
                                "Refund Processed 💰",
                                $"Your payment of R{totalPaid:N2} has been fully refunded because the artist rejected your booking.",
                                "refund_processed",
                                booking.Id.ToString(),
                                Url.Action("MyBookings", "Booking")
                            );

                            if (!string.IsNullOrEmpty(booking.Customer?.Email))
                            {
                                string refundSubject = "💰 Refund Processed - Booking Rejected";
                                string refundBody = $@"
                                <div style='font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto; border: 2px solid #28a745; border-radius: 12px; padding: 20px; background: #0a0a0a; color: #fff;'>
                                    <h2 style='color: #28a745;'>💰 Refund Processed</h2>
                                    <p>Dear {booking.Customer.FirstName ?? "Client"},</p>
                                    <p>Your booking for <strong>{booking.UserService?.Service?.Name ?? "your service"}</strong> was rejected by the artist.</p>
                                    <div style='background: #1a1a1a; padding: 15px; border-radius: 8px; margin: 15px 0;'>
                                        <p><strong>Refund Amount:</strong> R{totalPaid:N2}</p>
                                        <p><strong>Booking:</strong> #{booking.Id}</p>
                                        <p><strong>Date:</strong> {booking.AppointmentDate:MMMM dd, yyyy} at {booking.AppointmentDate:hh:mm tt}</p>
                                    </div>
                                    <p>The refund will reflect in your account within 5-7 business days.</p>
                                    <p>We apologize for any inconvenience.</p>
                                    <hr style='border-color: #333;'>
                                    <p style='font-size: 0.8rem; color: rgba(255,255,255,0.3); text-align: center;'>
                                        Thank you for choosing RubiOr! ✨
                                    </p>
                                </div>";

                                await _commService.SendDirectMessageEmailAsync(artistId, booking.CustomerId, refundSubject, refundBody);
                            }

                            TempData["Success"] = $"Booking rejected. Client has been refunded R{totalPaid:N2}.";
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"❌ Refund error: {ex.Message}");
                            TempData["Error"] = "Booking rejected but refund failed. Please contact support.";
                        }
                    }
                    else
                    {
                        await _context.SaveChangesAsync();
                        TempData["Success"] = "Appointment request rejected. Client has been notified (no payment was made).";
                    }
                }
                else if (newStatus == BookingStatus.Completed)
                {
                    decimal totalPaid = booking.DepositPaid + booking.FinalPaymentPaid;
                    if (totalPaid < booking.TotalAmount)
                    {
                        TempData["Error"] = "Client must pay the full amount before you can mark this as completed.";
                        return RedirectToAction(nameof(MyAppointments));
                    }

                    if (booking.Status != BookingStatus.Confirmed)
                    {
                        TempData["Error"] = "Booking must be confirmed before it can be marked as completed.";
                        return RedirectToAction(nameof(MyAppointments));
                    }

                    booking.Status = BookingStatus.Completed;
                    await _context.SaveChangesAsync();

                    // ═══════════════════════════════════════════════════════════
                    // REFERRAL QUALIFICATION
                    // If this artist was referred, credit the referrer now
                    // ═══════════════════════════════════════════════════════════
                    try
                    {
                        var qualified = await _referralService.TryQualifyReferralAsync(
                            artistUserId: artistId,
                            bookingId: booking.Id,
                            bookingAmount: booking.TotalAmount);

                        if (qualified)
                        {
                            Console.WriteLine($"✅ Referral qualified for artist {artistId} on booking #{booking.Id}");
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"❌ Referral qualification failed for booking {booking.Id}: {ex.Message}");
                    }

                    try
                    {
                        if (!string.IsNullOrEmpty(booking.CustomerId))
                        {
                            await _notificationService.CreateNotificationAsync(
                                booking.CustomerId,
                                "Service Completed! ⭐",
                                $"Your {booking.UserService?.Service?.Name ?? "service"} appointment has been completed. Thank you for choosing us!",
                                "booking_completed",
                                booking.Id.ToString(),
                                Url.Action("MyBookings", "Booking")
                            );
                        }
                    }
                    catch (Exception ex) { Console.WriteLine($"In-app notification error: {ex.Message}"); }

                    TempData["Success"] = "Service marked as completed! Client has been notified.";
                }

                return RedirectToAction(nameof(MyAppointments));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ ArtistUpdateStatus error: {ex.Message}");
                Console.WriteLine($"❌ Stack: {ex.StackTrace}");
                TempData["Error"] = "An error occurred while updating the booking status. Please try again.";
                return RedirectToAction(nameof(MyAppointments));
            }
        }

        // ═══════════════════════════════════════════════════════════
        // CONFIRM WALK-IN ACCEPTANCE
        // ═══════════════════════════════════════════════════════════
        [HttpGet]
        public async Task<IActionResult> ConfirmAcceptWalkIn(int bookingId)
        {
            var artistId = _userManager.GetUserId(User);
            var booking = await _context.Bookings
                .Include(b => b.UserService)
                    .ThenInclude(us => us.Artist)
                        .ThenInclude(a => a.ArtistProfile)
                .FirstOrDefaultAsync(b => b.Id == bookingId && b.UserService.ArtistId == artistId);

            if (booking == null || booking.SelectedLocationType != LocationType.WalkIn)
                return NotFound();

            if (booking.Status == BookingStatus.Disputed || booking.Status == BookingStatus.InReview)
            {
                TempData["Error"] = "This booking is under dispute. You cannot accept it.";
                return RedirectToAction("MyAppointments");
            }

            if (booking.Status == BookingStatus.Resolved)
            {
                TempData["Error"] = "This booking has been resolved by admin. No further changes allowed.";
                return RedirectToAction("MyAppointments");
            }

            var model = new ConfirmAcceptWalkInViewModel
            {
                BookingId = booking.Id,
                ServiceName = booking.UserService?.Service?.Name ?? "Service",
                HasStudioAddress = !string.IsNullOrEmpty(booking.UserService?.Artist?.ArtistProfile?.StudioAddress)
            };

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ConfirmAcceptWalkIn(int bookingId, bool shareLocation)
        {
            var artistId = _userManager.GetUserId(User);
            var booking = await _context.Bookings
                .Include(b => b.UserService)
                    .ThenInclude(us => us.Artist)
                        .ThenInclude(a => a.ArtistProfile)
                .Include(b => b.Customer)
                .FirstOrDefaultAsync(b => b.Id == bookingId && b.UserService.ArtistId == artistId);

            if (booking == null)
                return NotFound();

            if (booking.Status == BookingStatus.Disputed || booking.Status == BookingStatus.InReview)
            {
                TempData["Error"] = "This booking is under dispute. You cannot accept it.";
                return RedirectToAction("MyAppointments");
            }

            if (booking.Status == BookingStatus.Resolved)
            {
                TempData["Error"] = "This booking has been resolved by admin. No further changes allowed.";
                return RedirectToAction("MyAppointments");
            }

            booking.IsLocationShared = shareLocation;
            booking.Status = BookingStatus.Accepted;

            booking.PaymentWindowOpen = true;
            booking.DepositDueDate = DateTime.UtcNow.AddHours(12);
            booking.PaymentReminder1SentAt = null;
            booking.PaymentReminder2SentAt = null;
            booking.PaymentReminder3SentAt = null;

            booking.ArtistNotes = "Accepted with location sharing: " + (shareLocation ? "Yes" : "No");

            if (booking.AvailabilitySlot != null)
                booking.AvailabilitySlot.IsBooked = true;

            await _context.SaveChangesAsync();

            try
            {
                await _notificationService.CreateNotificationAsync(
                    booking.CustomerId,
                    "Appointment Accepted! ✅",
                    $"Great news! {booking.UserService?.Artist?.FirstName} has ACCEPTED your walk‑in appointment for {booking.UserService?.Service?.Name} on {booking.AppointmentDate:MMM dd}. You have 12 hours to pay your deposit!",
                    "booking_accepted",
                    booking.Id.ToString(),
                    Url.Action("MyBookings", "Booking")
                );
            }
            catch (Exception ex) { Console.WriteLine($"In-app notification error: {ex.Message}"); }

            if (!string.IsNullOrEmpty(booking.Customer?.Email))
            {
                string subject = "💰 Deposit Required - Walk-in Appointment Accepted!";
                string emailBody = BuildDepositRequiredEmail(booking, Url.Action("CheckoutDeposit", "Booking", new { id = booking.Id }, Request.Scheme));
                await _commService.SendDirectMessageEmailAsync(artistId, booking.CustomerId, subject, emailBody);
            }

            TempData["Success"] = "Walk‑in appointment accepted successfully! Client has 12 hours to pay the deposit. " + (shareLocation ? "Location sharing enabled." : "Location sharing disabled.");
            return RedirectToAction(nameof(MyAppointments));
        }

        // ═══════════════════════════════════════════════════════════
        // REVIEWS
        // ═══════════════════════════════════════════════════════════
        public async Task<IActionResult> Reviews(int page = 1, int pageSize = 10)
        {
            string rating = Request.Query["rating"].ToString();

            Console.WriteLine($"🔍 Reviews filter - rating: '{rating}', page: {page}");

            var artistId = _userManager.GetUserId(User);
            if (string.IsNullOrEmpty(artistId)) return Challenge();

            var query = _context.Reviews
                .Include(r => r.Customer)
                .Include(r => r.Booking)
                    .ThenInclude(b => b.UserService)
                        .ThenInclude(us => us.Service)
                .Where(r => r.Booking.UserService.ArtistId == artistId);

            if (!string.IsNullOrEmpty(rating) && int.TryParse(rating, out int ratingValue))
            {
                query = query.Where(r => r.Rating == ratingValue);
            }

            var totalCount = await query.CountAsync();

            var reviewData = await query
                .OrderByDescending(r => r.CreatedAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            var allReviews = await _context.Reviews
                .Include(r => r.Booking)
                .Where(r => r.Booking.UserService.ArtistId == artistId)
                .ToListAsync();

            var stats = new
            {
                Total = allReviews.Count,
                Average = allReviews.Any() ? allReviews.Average(r => r.Rating) : 0,
                FiveStar = allReviews.Count(r => r.Rating == 5),
                FourStar = allReviews.Count(r => r.Rating == 4),
                ThreeStar = allReviews.Count(r => r.Rating == 3),
                TwoStar = allReviews.Count(r => r.Rating == 2),
                OneStar = allReviews.Count(r => r.Rating == 1)
            };

            ViewBag.Stats = stats;
            ViewBag.CurrentPage = page;
            ViewBag.TotalPages = (int)Math.Ceiling((double)totalCount / pageSize);
            ViewBag.TotalCount = totalCount;
            ViewBag.SelectedRating = rating;

            return View(reviewData);
        }

        // ═══════════════════════════════════════════════════════════
        // SUPPORT (Artist)
        // ═══════════════════════════════════════════════════════════
        [HttpGet]
        public IActionResult Support()
        {
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SubmitSupportReport(string category, string description, string email, List<IFormFile> attachments)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(category))
                {
                    TempData["Error"] = "Please select a category.";
                    return RedirectToAction(nameof(Support));
                }

                if (string.IsNullOrWhiteSpace(description))
                {
                    TempData["Error"] = "Please describe the issue.";
                    return RedirectToAction(nameof(Support));
                }

                if (string.IsNullOrWhiteSpace(email))
                {
                    TempData["Error"] = "Email address is required. Please enter your email so we can follow up.";
                    return RedirectToAction(nameof(Support));
                }

                if (!IsValidEmail(email))
                {
                    TempData["Error"] = "Please enter a valid email address.";
                    return RedirectToAction(nameof(Support));
                }

                var report = new SupportReport
                {
                    Category = category,
                    Description = description,
                    Email = email,
                    SubmittedAt = DateTime.UtcNow.AddHours(2)
                };
                _context.SupportReports.Add(report);
                await _context.SaveChangesAsync();

                var uploadedFilePaths = new List<string>();
                var uploadedFileUrls = new List<string>();

                if (attachments != null && attachments.Any())
                {
                    long totalSize = attachments.Sum(f => f.Length);
                    if (totalSize > 10_000_000)
                    {
                        TempData["Error"] = "Total file size exceeds 10MB. Please reduce the size and try again.";
                        return RedirectToAction(nameof(Support));
                    }

                    var uploadDir = Path.Combine(_env.WebRootPath, "uploads", "support");
                    if (!Directory.Exists(uploadDir))
                        Directory.CreateDirectory(uploadDir);

                    foreach (var file in attachments)
                    {
                        if (file.Length == 0) continue;
                        var fileName = $"{Guid.NewGuid():N}_{file.FileName}";
                        var filePath = Path.Combine(uploadDir, fileName);
                        using (var stream = new FileStream(filePath, FileMode.Create))
                        {
                            await file.CopyToAsync(stream);
                        }
                        uploadedFilePaths.Add(filePath);
                        uploadedFileUrls.Add($"/uploads/support/{fileName}");
                    }
                }

                string subject = $"New Artist Support Report: {category}";
                string body = $@"
            <h2>New Artist Support Report</h2>
            <p><strong>Category:</strong> {category}</p>
            <p><strong>Artist Email:</strong> {email}</p>
            <p><strong>Description:</strong></p>
            <p>{description}</p>
            <p><strong>Submitted at:</strong> {DateTime.UtcNow.AddHours(2):yyyy-MM-dd HH:mm:ss}</p>
            {(uploadedFileUrls.Any() ? $"<p><strong>Attachments:</strong> {string.Join(", ", uploadedFileUrls)}</p>" : "")}
            <hr />
            <p style='color:#888;'>This report was submitted via the RubiOr artist support page.</p>
        ";

                string[] stakeholderEmails = new string[]
                {
                    "ignatiuslerefolo07101999@gmail.com",
                    "neo305mofokeng@gmail.com"
                };

                await SendEmailToMultipleAsync(stakeholderEmails, subject, body, uploadedFilePaths);

                TempData["Success"] = "Thank you! Your report has been submitted. We'll review it within 24 hours.";
                return RedirectToAction(nameof(Support));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"SubmitSupportReport Error: {ex.Message}\n{ex.StackTrace}");
                TempData["Error"] = "There was an issue submitting your report. Please try again or contact us directly.";
                return RedirectToAction(nameof(Support));
            }
        }

        // ─── HELPERS ───

        private async Task SendBookingStatusEmail(Booking booking, string subject, string emailBody)
        {
            if (string.IsNullOrEmpty(booking.Customer?.Email)) return;

            try
            {
                await _commService.SendDirectMessageEmailAsync(
                    booking.UserService.ArtistId,
                    booking.CustomerId,
                    subject,
                    emailBody
                );
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Email error for booking {booking.Id}: {ex.Message}");
            }
        }

        // ══════════════════════════════════
        //  POST: Artist/CancelByArtist
        // ══════════════════════════════════
        [Authorize(Roles = "Artist")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CancelByArtist(int id, string artistNotes)
        {
            var currentUser = await _userManager.GetUserAsync(User);
            if (currentUser == null) return Challenge();

            var booking = await _context.Bookings
                .Include(b => b.UserService)
                    .ThenInclude(us => us.Artist)
                .Include(b => b.UserService)
                    .ThenInclude(us => us.Service)
                .Include(b => b.Customer)
                .FirstOrDefaultAsync(b => b.Id == id && b.UserService.ArtistId == currentUser.Id);

            if (booking == null)
            {
                TempData["Error"] = "Booking not found.";
                return RedirectToAction("MyAppointments");
            }

            if (booking.Status == BookingStatus.Disputed || booking.Status == BookingStatus.InReview)
            {
                TempData["Error"] = "This booking is under dispute. You cannot cancel it.";
                return RedirectToAction("MyAppointments");
            }

            if (booking.Status == BookingStatus.Resolved)
            {
                TempData["Error"] = "This booking has been resolved by admin. No further changes allowed.";
                return RedirectToAction("MyAppointments");
            }

            if (booking.Status == BookingStatus.Completed)
            {
                TempData["Error"] = "This booking is already completed and cannot be cancelled.";
                return RedirectToAction("MyAppointments");
            }

            booking.Status = BookingStatus.Cancelled;
            booking.ArtistNotes = artistNotes ?? "Booking cancelled by artist.";

            if (booking.AvailabilitySlotId.HasValue)
            {
                var slot = await _context.ArtistAvailabilities
                    .FirstOrDefaultAsync(a => a.Id == booking.AvailabilitySlotId.Value);
                if (slot != null) slot.IsBooked = false;
            }

            decimal totalPaid = booking.DepositPaid + booking.FinalPaymentPaid;

            if (totalPaid > 0)
            {
                booking.RefundAmount = totalPaid;
                booking.RefundDate = DateTime.UtcNow;
                booking.IsRefunded = true;

                booking.DepositPaid = 0m;
                booking.FinalPaymentPaid = 0m;
                booking.IsDepositPaid = false;

                await _context.SaveChangesAsync();

                try
                {
                    await _notificationService.CreateNotificationAsync(
                        booking.CustomerId,
                        "Booking Cancelled - Refund Processed 💰",
                        $"The artist has cancelled your booking #{booking.Id}. A full refund of R{totalPaid:N2} has been processed.",
                        "booking_cancelled_refund",
                        booking.Id.ToString(),
                        Url.Action("MyBookings", "Booking")
                    );

                    if (booking.Customer != null && !string.IsNullOrEmpty(booking.Customer.Email))
                    {
                        string subject = "💰 Booking Cancelled - Refund Processed";
                        string body = $@"
                <div style='font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto; border: 2px solid #28a745; border-radius: 12px; padding: 20px; background: #0a0a0a; color: #fff;'>
                    <h2 style='color: #28a745;'>💰 Refund Processed</h2>
                    <p>Dear {booking.Customer.FirstName},</p>
                    <p>The artist has cancelled your booking <strong>#{booking.Id}</strong>.</p>
                    <div style='background: #1a1a1a; padding: 15px; border-radius: 8px; margin: 15px 0;'>
                        <p><strong>Service:</strong> {booking.UserService?.Service?.Name ?? "your service"}</p>
                        <p><strong>Refund Amount:</strong> R{totalPaid:N2}</p>
                        <p><strong>Reason:</strong> {booking.ArtistNotes}</p>
                    </div>
                    <p>The refund will reflect in your account within 5-7 business days.</p>
                    <p>We apologize for any inconvenience.</p>
                    <hr style='border-color: #333;'>
                    <p style='font-size: 12px; color: #666;'>RubiOr</p>
                </div>";

                        await _commService.SendDirectMessageEmailAsync(currentUser.Id, booking.CustomerId, subject, body);
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"⚠️ Refund notification error: {ex.Message}");
                }

                TempData["Success"] = $"Booking cancelled. Client has been refunded R{totalPaid:N2}.";
            }
            else
            {
                await _context.SaveChangesAsync();
                TempData["Success"] = "Booking cancelled. No payment was made.";
            }

            return RedirectToAction("MyAppointments", "Artist");
        }

        // ─── BUILD ACCEPTANCE EMAIL ───
        private string BuildAcceptanceEmail(Booking booking, string depositUrl)
        {
            var fullBooking = _context.Bookings
                .Include(b => b.UserService)
                    .ThenInclude(us => us.Service)
                .Include(b => b.UserService)
                    .ThenInclude(us => us.Artist)
                .Include(b => b.Customer)
                .FirstOrDefault(b => b.Id == booking.Id) ?? booking;

            var serviceName = fullBooking.UserService?.Service?.Name ?? "Unknown Service";
            var artistFirstName = fullBooking.UserService?.Artist?.FirstName ??
                                  fullBooking.UserService?.Artist?.UserName?.Split('@')[0] ??
                                  "The artist";
            var artistLastName = fullBooking.UserService?.Artist?.LastName ?? "";
            var artistFullName = $"{artistFirstName} {artistLastName}".Trim();
            if (string.IsNullOrEmpty(artistFullName)) artistFullName = "The artist";

            var servicePrice = fullBooking.ServicePrice;
            var cardFee = fullBooking.CardProcessingFee;
            var bookingFee = fullBooking.BookingFee;
            var clientTotal = fullBooking.TotalAmount;
            var depositAmount = fullBooking.DepositAmount;
            var finalAmount = fullBooking.FinalAmount;

            var formattedDate = fullBooking.AppointmentDate.ToString("dddd, MMMM dd, yyyy");
            var formattedTime = fullBooking.AppointmentDate.ToString("hh:mm tt");
            var locationDisplay = fullBooking.SelectedLocationType == LocationType.WalkIn
                ? "📍 Walk-In (at artist's studio)"
                : "🏠 House Call (artist comes to you)";
            var customerName = fullBooking.Customer?.FirstName ??
                                  fullBooking.Customer?.UserName?.Split('@')[0] ??
                                  "Client";

            return $@"
<div style='font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto; border: 2px solid #f0c808; border-radius: 12px; padding: 24px; background: #0a0a0a; color: #fff;'>
    <h2 style='color: #f0c808; margin-top: 0; font-size: 24px;'>✨ Appointment Accepted! ✨</h2>
    <p style='color: rgba(255,255,255,0.7);'>Dear {customerName},</p>
    <p style='color: rgba(255,255,255,0.8);'>Great news! <strong style='color: #FFD700;'>{artistFullName}</strong> has ACCEPTED your appointment request.</p>
    
    <div style='background: #1a1a1a; padding: 16px; border-radius: 10px; margin: 16px 0; border-left: 4px solid #f0c808;'>
        <p style='margin: 6px 0; color: rgba(255,255,255,0.6);'><strong style='color: #f0c808;'>Service:</strong> <span style='color: #fff;'>{serviceName}</span></p>
        <p style='margin: 6px 0; color: rgba(255,255,255,0.6);'><strong style='color: #f0c808;'>Artist:</strong> <span style='color: #fff;'>{artistFullName}</span></p>
        <p style='margin: 6px 0; color: rgba(255,255,255,0.6);'><strong style='color: #f0c808;'>Date:</strong> <span style='color: #fff;'>{formattedDate}</span></p>
        <p style='margin: 6px 0; color: rgba(255,255,255,0.6);'><strong style='color: #f0c808;'>Time:</strong> <span style='color: #fff;'>{formattedTime}</span></p>
        <p style='margin: 6px 0; color: rgba(255,255,255,0.6);'><strong style='color: #f0c808;'>{locationDisplay}</strong></p>
    </div>
    
    <div style='background: #1a1a1a; padding: 16px; border-radius: 10px; margin: 16px 0;'>
        <p style='margin: 0 0 10px 0; color: rgba(255,255,255,0.4); font-size: 11px; text-transform: uppercase; letter-spacing: 1px; font-weight: 700;'>Price Breakdown</p>
        <p style='margin: 6px 0; display: flex; justify-content: space-between;'>
            <span style='color: rgba(255,255,255,0.6);'>Service Price:</span>
            <span style='color: #fff; font-weight: 600;'>R {servicePrice:N2}</span>
        </p>
        <p style='margin: 6px 0; display: flex; justify-content: space-between;'>
            <span style='color: rgba(255,255,255,0.6);'>Card Processing Fee (4%):</span>
            <span style='color: #fff; font-weight: 600;'>R {cardFee:N2}</span>
        </p>
        <p style='margin: 6px 0; display: flex; justify-content: space-between; border-bottom: 1px solid #2a2a2a; padding-bottom: 10px;'>
            <span style='color: rgba(255,255,255,0.6);'>Booking Fee:</span>
            <span style='color: #fff; font-weight: 600;'>R {bookingFee:N2}</span>
        </p>
        {(fullBooking.TransportCost > 0 ? $@"
        <p style='margin: 6px 0; display: flex; justify-content: space-between; border-bottom: 1px solid #2a2a2a; padding-bottom: 10px;'>
            <span style='color: rgba(255,255,255,0.6);'>Transport Cost:</span>
            <span style='color: #FFD700; font-weight: 600;'>R {fullBooking.TransportCost:N2}</span>
        </p>" : "")}
        <p style='margin: 10px 0 0 0; display: flex; justify-content: space-between; font-size: 18px; border-top: 2px solid #f0c808; padding-top: 12px;'>
            <strong style='color: #f0c808;'>Total:</strong>
            <strong style='color: #FFD700;'>R {clientTotal:N2}</strong>
        </p>
    </div>

    <div style='background: #1a1a1a; padding: 16px; border-radius: 10px; margin: 16px 0; border-left: 4px solid #FFD700;'>
        <p style='margin: 0 0 4px 0; color: rgba(255,255,255,0.4); font-size: 11px; text-transform: uppercase; letter-spacing: 1px; font-weight: 700;'>Payment Schedule</p>
        <p style='margin: 6px 0; display: flex; justify-content: space-between;'>
            <span style='color: rgba(255,255,255,0.7);'>💰 Deposit Required:</span>
            <span style='color: #FFD700; font-weight: 700; font-size: 18px;'>R {depositAmount:N2}</span>
        </p>
        <p style='margin: 6px 0 0 0; display: flex; justify-content: space-between; border-top: 1px solid #2a2a2a; padding-top: 8px;'>
            <span style='color: rgba(255,255,255,0.4); font-size: 13px;'>Remaining balance:</span>
            <span style='color: #fff; font-weight: 600; font-size: 15px;'>R {finalAmount:N2}</span>
        </p>
    </div>
    
    <div style='background: rgba(229, 9, 20, 0.1); padding: 12px; border-radius: 8px; margin: 16px 0; border-left: 4px solid #e50914;'>
        <p style='margin: 0; font-size: 13px; color: #ff8888;'>
            <strong>⚠️ IMPORTANT:</strong> You have <strong style='color: #f0c808;'>12 hours</strong> to pay your deposit. If you don't pay within 12 hours, your booking will be <strong style='color: #ff5555;'>automatically cancelled</strong>.
        </p>
        <p style='margin: 6px 0 0 0; font-size: 12px; color: rgba(255,255,255,0.3);'>
            Reminder emails will be sent every 4 hours.
        </p>
    </div>
    
    <div style='text-align: center; margin: 25px 0 15px 0;'>
        <a href='{depositUrl}' style='background: linear-gradient(135deg, #f0c808, #e50914); color: #000; padding: 14px 40px; text-decoration: none; border-radius: 50px; font-weight: 800; font-size: 16px; display: inline-block; letter-spacing: 0.5px; text-transform: uppercase; border: none; cursor: pointer;'>
            💰 Pay Deposit Now
        </a>
    </div>
    
    <hr style='border-color: #2a2a2a; margin-top: 20px;'>
    <p style='font-size: 12px; color: rgba(255,255,255,0.2); text-align: center; margin: 8px 0;'>
        Thank you for choosing RubiOr! ✨
    </p>
    <p style='font-size: 10px; color: rgba(255,255,255,0.12); text-align: center; margin: 4px 0;'>
        This is an automated message. Please do not reply to this email.
    </p>
</div>";
        }

        // ─── BUILD DEPOSIT REQUIRED EMAIL ───
        private string BuildDepositRequiredEmail(Booking booking, string depositUrl)
        {
            var fullBooking = _context.Bookings
                .Include(b => b.UserService)
                    .ThenInclude(us => us.Service)
                .Include(b => b.UserService)
                    .ThenInclude(us => us.Artist)
                .Include(b => b.Customer)
                .FirstOrDefault(b => b.Id == booking.Id) ?? booking;

            var serviceName = fullBooking.UserService?.Service?.Name ?? "your service";
            var artistFullName = $"{fullBooking.UserService?.Artist?.FirstName ?? ""} {fullBooking.UserService?.Artist?.LastName ?? ""}".Trim() ?? "The artist";
            var formattedDate = fullBooking.AppointmentDate.ToString("dddd, MMMM dd, yyyy");
            var formattedTime = fullBooking.AppointmentDate.ToString("hh:mm tt");
            var depositAmount = fullBooking.DepositAmount;
            var totalAmount = fullBooking.TotalAmount;
            var customerName = fullBooking.Customer?.FirstName ?? "Client";
            var deadline = DateTime.UtcNow.AddHours(12).ToString("dddd, MMMM dd, yyyy 'at' hh:mm tt");

            return $@"
<div style='font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto; border: 2px solid #f0c808; border-radius: 12px; padding: 24px; background: #0a0a0a; color: #fff;'>
    <h2 style='color: #f0c808; margin-top: 0;'>💰 Deposit Required Within 12 Hours</h2>
    
    <p>Dear <strong>{customerName}</strong>,</p>
    
    <p>Your appointment with <strong style='color: #FFD700;'>{artistFullName}</strong> has been <strong style='color: #f0c808;'>ACCEPTED</strong>!</p>
    
    <p>To confirm your booking, you must pay the deposit of <strong style='color: #FFD700;'>R{depositAmount:N2}</strong> within <strong style='color: #FFD700;'>12 hours</strong>.</p>
    
    <div style='background: #1a1a1a; padding: 16px; border-radius: 10px; margin: 16px 0; border-left: 4px solid #e50914;'>
        <p style='margin: 6px 0;'><strong style='color: #f0c808;'>⏰ Deadline:</strong> <span style='color: #fff;'>{deadline}</span></p>
        <p style='margin: 6px 0;'><strong style='color: #f0c808;'>💰 Deposit Amount:</strong> <span style='color: #FFD700;'>R{depositAmount:N2}</span></p>
        <p style='margin: 6px 0;'><strong style='color: #f0c808;'>📋 Service:</strong> <span style='color: #fff;'>{serviceName}</span></p>
        <p style='margin: 6px 0;'><strong style='color: #f0c808;'>📅 Date:</strong> <span style='color: #fff;'>{formattedDate}</span></p>
        <p style='margin: 6px 0;'><strong style='color: #f0c808;'>⏰ Time:</strong> <span style='color: #fff;'>{formattedTime}</span></p>
        <p style='margin: 6px 0;'><strong style='color: #f0c808;'>💳 Total:</strong> <span style='color: #FFD700;'>R{totalAmount:N2}</span></p>
    </div>
    
    <div style='background: rgba(229, 9, 20, 0.12); padding: 12px 16px; border-radius: 8px; margin: 16px 0; border-left: 4px solid #e50914;'>
        <p style='margin: 0; font-size: 13px; color: #ff8888;'>
            <strong>⚠️ Important:</strong> If you don't pay within 12 hours, your booking will be <strong style='color: #ff5555;'>automatically cancelled</strong> and the slot will be released.
        </p>
        <p style='margin: 6px 0 0 0; font-size: 12px; color: rgba(255,255,255,0.3);'>
            You will receive reminder emails every 4 hours.
        </p>
    </div>
    
    <div style='text-align: center; margin: 25px 0;'>
        <a href='{depositUrl}' style='background: linear-gradient(135deg, #f0c808, #e50914); color: #000; padding: 14px 40px; text-decoration: none; border-radius: 50px; font-weight: 800; font-size: 16px; display: inline-block; letter-spacing: 1px;'>
            💰 Pay Deposit Now
        </a>
    </div>
    
    <hr style='border-color: #2a2a2a;'>
    <p style='font-size: 11px; color: rgba(255,255,255,0.2); text-align: center;'>
        © {DateTime.Now.Year} RubiOr
    </p>
</div>";
        }

        // ─── IsNewClient based on SPECIFIC SERVICE (UserServiceId) ───
        private async Task<bool> IsNewClient(string customerId, int userServiceId)
        {
            var existingBookings = await _context.Bookings
                .Where(b => b.CustomerId == customerId
                            && b.UserServiceId == userServiceId
                            && b.Status != BookingStatus.Cancelled
                            && b.Status != BookingStatus.Rejected)
                .AnyAsync();

            return !existingBookings;
        }

        private decimal CalculateArtistPayout(decimal artistPrice, bool isNewClient)
        {
            decimal platformFee = isNewClient
                ? artistPrice * NEW_CLIENT_COMMISSION
                : REPEAT_CLIENT_FLAT_FEE;

            platformFee = Math.Max(platformFee, MIN_PLATFORM_FEE);

            return artistPrice - platformFee;
        }

        private bool IsValidEmail(string email)
        {
            try
            {
                var addr = new System.Net.Mail.MailAddress(email);
                return addr.Address == email;
            }
            catch
            {
                return false;
            }
        }

        private async Task SendEmailToMultipleAsync(string[] toEmails, string subject, string body, List<string> attachmentPaths = null)
        {
            var smtpClient = new SmtpClient
            {
                Host = _configuration["SmtpSettings:Host"],
                Port = int.Parse(_configuration["SmtpSettings:Port"]),
                Credentials = new NetworkCredential(
                    _configuration["SmtpSettings:Username"],
                    _configuration["SmtpSettings:Password"]
                ),
                EnableSsl = true,
                UseDefaultCredentials = false
            };

            using (var mailMessage = new MailMessage
            {
                From = new MailAddress(_configuration["SmtpSettings:FromAddress"], "RubiOr Support"),
                Subject = subject,
                Body = body,
                IsBodyHtml = true
            })
            {
                foreach (var email in toEmails)
                {
                    mailMessage.To.Add(email);
                }

                if (attachmentPaths != null && attachmentPaths.Any())
                {
                    foreach (var path in attachmentPaths)
                    {
                        if (System.IO.File.Exists(path))
                        {
                            var attachment = new Attachment(path);
                            mailMessage.Attachments.Add(attachment);
                        }
                    }
                }

                await smtpClient.SendMailAsync(mailMessage);
            }
        }

        // ═══════════════════════════════════════════════════════════
        // MY TESTIMONIAL — artist writes their own
        // ═══════════════════════════════════════════════════════════
        [HttpGet]
        public async Task<IActionResult> MyTestimonial()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Challenge();

            var existing = await _context.Testimonials
                .FirstOrDefaultAsync(t => t.ArtistId == user.Id);

            ViewBag.ArtistName = $"{user.FirstName} {user.LastName}".Trim();
            return View(existing ?? new Testimonial());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MyTestimonial(Testimonial model, IFormFile? PhotoFile)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Challenge();

            if (string.IsNullOrWhiteSpace(model.Message))
            {
                ModelState.AddModelError("Message", "Please write your testimonial.");
                ViewBag.ArtistName = $"{user.FirstName} {user.LastName}".Trim();
                return View(model);
            }

            var existing = await _context.Testimonials
                .FirstOrDefaultAsync(t => t.ArtistId == user.Id);

            if (existing == null)
            {
                existing = new Testimonial
                {
                    ArtistId = user.Id,
                    CustomerName = $"{user.FirstName} {user.LastName}".Trim(),
                    PhotoUrl = "",
                    IsFeatured = true,
                    CreatedAt = DateTime.Now
                };
                _context.Testimonials.Add(existing);
            }

            existing.Message = model.Message;
            existing.CustomerName = $"{user.FirstName} {user.LastName}".Trim();

            if (PhotoFile != null && PhotoFile.Length > 0)
            {
                var uploadDir = Path.Combine(_env.WebRootPath, "uploads", "testimonials");
                if (!Directory.Exists(uploadDir)) Directory.CreateDirectory(uploadDir);

                if (!string.IsNullOrEmpty(existing.PhotoUrl))
                {
                    var oldPath = Path.Combine(_env.WebRootPath, existing.PhotoUrl.TrimStart('/'));
                    if (System.IO.File.Exists(oldPath)) System.IO.File.Delete(oldPath);
                }

                var fileName = Guid.NewGuid().ToString("N") + Path.GetExtension(PhotoFile.FileName);
                var filePath = Path.Combine(uploadDir, fileName);

                using var stream = new FileStream(filePath, FileMode.Create);
                await PhotoFile.CopyToAsync(stream);

                existing.PhotoUrl = "/uploads/testimonials/" + fileName;
            }

            await _context.SaveChangesAsync();

            TempData["Success"] = existing.Id == 0
                ? "Your testimonial has been published!"
                : "Your testimonial has been updated!";

            return RedirectToAction(nameof(MyTestimonial));
        }

        [HttpGet]
        public async Task<IActionResult> TestEmail()
        {
            try
            {
                Console.WriteLine("📧 [Test] Starting email test...");
                await _commService.SendDirectMessageEmailAsync(
                    "test-sender-id",
                    "ignatiuslerefolo07101999@gmail.com",
                    "Test Email from RubiOr",
                    "<h1>Test Email</h1><p>This is a test email to verify SMTP is working.</p>"
                );
                Console.WriteLine("✅ [Test] Email sent!");
                return Content("Email sent! Check your inbox.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ [Test] Email failed: {ex.Message}");
                return Content($"Error: {ex.Message}");
            }
        }
        // ═══════════════════════════════════════════════════════════
        // MY REFERRALS — artist's referral dashboard
        // ═══════════════════════════════════════════════════════════
        [HttpGet]
        public async Task<IActionResult> MyReferrals()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Challenge();

            // ─── SELF-HEAL: generate code if missing ───
            if (string.IsNullOrEmpty(user.ReferralCode))
            {
                try
                {
                    var newCode = await _referralService.GenerateUniqueCodeAsync(
                        string.IsNullOrEmpty(user.FirstName) ? "USER" : user.FirstName);

                    user.ReferralCode = newCode;
                    await _userManager.UpdateAsync(user);

                    Console.WriteLine($"✅ Auto-generated referral code {newCode} for {user.Email}");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"❌ Failed to auto-generate referral code: {ex.Message}");
                }
            }

            var stats = await _referralService.GetUserStatsAsync(user.Id);
            var referrals = await _referralService.GetUserReferralsAsync(user.Id);
            var leaderboard = await _referralService.GetCurrentWeekLeaderboardAsync();

            ViewBag.Stats = stats;
            ViewBag.Referrals = referrals;
            ViewBag.Leaderboard = leaderboard;

            return View();
        }
    }
}