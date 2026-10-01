using System;

namespace BeautyArtists.Models
{
    public class Referral
    {
        public int Id { get; set; }

        // Who did the referring
        public string ReferrerUserId { get; set; } = "";
        public ApplicationUser? Referrer { get; set; }

        // Who was referred (the artist)
        public string ReferredUserId { get; set; } = "";
        public ApplicationUser? ReferredUser { get; set; }

        // The code they used
        public string ReferralCodeUsed { get; set; } = "";

        // Reward details
        public int PointsAwarded { get; set; } = 10;

        public ReferralStatus Status { get; set; } = ReferralStatus.Pending;

        // When the qualifying booking was completed
        public DateTime? QualifiedAt { get; set; }

        // The booking that triggered qualification (for audit)
        public int? QualifyingBookingId { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.Now;
    }

    public enum ReferralStatus
    {
        Pending = 0,     // artist registered, no qualifying booking yet
        Qualified = 1,   // booking > R250 completed → points awarded
        Expired = 2      // campaign ended, never qualified
    }
}