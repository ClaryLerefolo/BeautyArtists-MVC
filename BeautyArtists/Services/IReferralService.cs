using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BeautyArtists.Models;
using BeautyArtists.Models.ViewModels;

namespace BeautyArtists.Services
{
    public interface IReferralService
    {
        // Campaign constants exposed for views
        DateTime CampaignStart { get; }
        DateTime CampaignEnd { get; }
        int PointsPerReferral { get; }
        decimal MinBookingAmount { get; }

        // Code generation
        Task<string> GenerateUniqueCodeAsync(string firstName);

        // Code validation & referral creation
        Task<ReferralValidationResult> ValidateCodeAsync(string code, string referredUserId);
        Task<bool> CreateReferralAsync(string referrerUserId, string referredUserId, string codeUsed);

        // Qualification trigger — call this when a booking completes
        Task<bool> TryQualifyReferralAsync(string artistUserId, int bookingId, decimal bookingAmount);

        // Leaderboard
        Task<List<LeaderboardEntry>> GetWeeklyLeaderboardAsync(DateTime weekStart);
        Task<List<LeaderboardEntry>> GetCurrentWeekLeaderboardAsync();
        Task<int?> GetUserRankForWeekAsync(string userId, DateTime weekStart);

        // Winners
        Task<int> RecordWeeklyWinnersAsync(DateTime weekStart);
        Task<List<ReferralCampaignWinner>> GetAllWinnersAsync();

        // User stats
        Task<ReferralStats> GetUserStatsAsync(string userId);
        Task<List<Referral>> GetUserReferralsAsync(string userId);
    }
}