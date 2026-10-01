using System;
using System.Collections.Generic;

namespace BeautyArtists.Models.ViewModels
{
    public class ReferralValidationResult
    {
        public bool Success { get; set; }
        public string Message { get; set; } = "";
        public string? ReferrerUserId { get; set; }
        public string? ReferrerName { get; set; }
    }

    public class LeaderboardEntry
    {
        public string UserId { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string Email { get; set; } = "";
        public int Points { get; set; }
        public int Rank { get; set; }
        public DateTime? EarliestQualifiedAt { get; set; }
    }

    public class ReferralStats
    {
        public string ReferralCode { get; set; } = "";
        public int TotalReferrals { get; set; }
        public int QualifiedReferrals { get; set; }
        public int PendingReferrals { get; set; }
        public int TotalPoints { get; set; }
        public int? CurrentWeekRank { get; set; }
        public int CurrentWeekPoints { get; set; }
    }
}