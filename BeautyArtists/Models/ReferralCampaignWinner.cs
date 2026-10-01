using System;

namespace BeautyArtists.Models
{
    public class ReferralCampaignWinner
    {
        public int Id { get; set; }

        // Which week of the campaign
        public DateTime WeekStartDate { get; set; }   // Monday
        public DateTime WeekEndDate { get; set; }     // Sunday

        // Who won
        public string UserId { get; set; } = "";
        public ApplicationUser? User { get; set; }

        // 1 = first place, 2 = second place
        public int Rank { get; set; }

        // Points they earned that week
        public int PointsEarned { get; set; }

        // Cash prize
        public decimal PrizeAmount { get; set; }

        // Fulfilment tracking
        public DateTime? PaidAt { get; set; }
        public string? PaidByAdminId { get; set; }
        public string? PaymentReference { get; set; }   // EFT ref / note

        public DateTime RecordedAt { get; set; } = DateTime.Now;
    }
}