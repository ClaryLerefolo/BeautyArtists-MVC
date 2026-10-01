using BeautyArtists.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BeautyArtists.Services
{
    /// <summary>
    /// Runs every 6 hours. Checks if the previous week's winners need to be recorded.
    /// Idempotent — safe to run multiple times (won't duplicate).
    /// </summary>
    public class ReferralWeeklyWinnerService : BackgroundService
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly ILogger<ReferralWeeklyWinnerService> _logger;
        private readonly TimeSpan _checkInterval = TimeSpan.FromHours(6);

        public ReferralWeeklyWinnerService(
            IServiceProvider serviceProvider,
            ILogger<ReferralWeeklyWinnerService> logger)
        {
            _serviceProvider = serviceProvider;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            // Small initial delay so it doesn't fire during app startup
            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await ProcessWeeklyWinners(stoppingToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError($"Error in ReferralWeeklyWinnerService: {ex.Message}");
                }

                await Task.Delay(_checkInterval, stoppingToken);
            }
        }

        private async Task ProcessWeeklyWinners(CancellationToken stoppingToken)
        {
            using var scope = _serviceProvider.CreateScope();
            var referralService = scope.ServiceProvider.GetRequiredService<IReferralService>();

            var now = DateTime.Now;

            // Only record winners on Mondays (or any day after last week ended)
            // We check the PREVIOUS week: Mon-Sun that just passed
            var todayMonday = GetMondayOfWeek(now);
            var lastWeekMonday = todayMonday.AddDays(-7);

            // Campaign bounds check
            var campaignStart = referralService.CampaignStart;
            var campaignEnd = referralService.CampaignEnd;

            // Don't record for weeks before the campaign started
            if (lastWeekMonday < campaignStart.AddDays(-7))
            {
                _logger.LogDebug($"Skipping — last week is before campaign start");
                return;
            }

            // Don't record for weeks after campaign ended (+grace period for the last week)
            if (lastWeekMonday > campaignEnd)
            {
                _logger.LogDebug($"Skipping — last week is after campaign end");
                return;
            }

            // Record winners for last week
            try
            {
                var recorded = await referralService.RecordWeeklyWinnersAsync(lastWeekMonday);

                if (recorded > 0)
                {
                    _logger.LogInformation($"✅ Recorded {recorded} winners for week starting {lastWeekMonday:yyyy-MM-dd}");
                }
                else
                {
                    _logger.LogDebug($"No new winners to record for week starting {lastWeekMonday:yyyy-MM-dd}");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError($"Failed to record winners for week {lastWeekMonday:yyyy-MM-dd}: {ex.Message}");
            }
        }

        private static DateTime GetMondayOfWeek(DateTime date)
        {
            int diff = (7 + (date.DayOfWeek - DayOfWeek.Monday)) % 7;
            return date.AddDays(-1 * diff).Date;
        }
    }
}