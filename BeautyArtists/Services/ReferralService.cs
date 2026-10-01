using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BeautyArtists.Data;
using BeautyArtists.Models;
using BeautyArtists.Models.ViewModels;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BeautyArtists.Services
{
    public class ReferralService : IReferralService
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;

        // ─── CAMPAIGN CONSTANTS ───
        public DateTime CampaignStart => new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Local);
        public DateTime CampaignEnd => new DateTime(2026, 12, 31, 23, 59, 59, DateTimeKind.Local);
        public int PointsPerReferral => 10;
        public decimal MinBookingAmount => 250m;

        // Weekly cash prizes
        private const decimal FirstPlacePrize = 150m;
        private const decimal SecondPlacePrize = 100m;

        public ReferralService(
            ApplicationDbContext context,
            UserManager<ApplicationUser> userManager)
        {
            _context = context;
            _userManager = userManager;
        }

        // ═══════════════════════════════════════════════════════════
        // CODE GENERATION — FIRSTNAME3 + RANDOM 3 DIGITS
        // ═══════════════════════════════════════════════════════════
        public async Task<string> GenerateUniqueCodeAsync(string firstName)
        {
            var prefix = new string(
                (string.IsNullOrEmpty(firstName) ? "USER" : firstName)
                    .Where(char.IsLetter)
                    .Take(3)
                    .ToArray()
            ).ToUpper();

            if (prefix.Length < 3)
                prefix = (prefix + "XXX").Substring(0, 3);

            // Try up to 30 times to avoid collision
            for (int attempt = 0; attempt < 30; attempt++)
            {
                var code = prefix + Random.Shared.Next(100, 1000).ToString("D3");

                var exists = await _context.Users
                    .AnyAsync(u => u.ReferralCode == code);

                if (!exists) return code;
            }

            // Fallback — full random
            return "RBR" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper();
        }

        // ═══════════════════════════════════════════════════════════
        // CODE VALIDATION
        // ═══════════════════════════════════════════════════════════
        public async Task<ReferralValidationResult> ValidateCodeAsync(string code, string referredUserId)
        {
            var result = new ReferralValidationResult();

            if (string.IsNullOrWhiteSpace(code))
            {
                result.Message = "Referral code is empty.";
                return result;
            }

            var normalizedCode = code.Trim().ToUpper();

            // ─── Outside campaign period? ───
            var now = DateTime.Now;
            if (now < CampaignStart)
            {
                result.Message = "The campaign hasn't started yet.";
                return result;
            }
            if (now > CampaignEnd)
            {
                result.Message = "The campaign has ended.";
                return result;
            }

            var referrer = await _context.Users
                .FirstOrDefaultAsync(u => u.ReferralCode == normalizedCode);

            if (referrer == null)
            {
                result.Message = "Referral code not recognised.";
                return result;
            }

            // ─── Can't refer yourself ───
            if (referrer.Id == referredUserId)
            {
                result.Message = "You cannot refer yourself.";
                return result;
            }

            // ─── Referred user already has a referral? (defensive — DB unique index also blocks) ───
            var alreadyReferred = await _context.Referrals
                .AnyAsync(r => r.ReferredUserId == referredUserId);

            if (alreadyReferred)
            {
                result.Message = "This account has already been referred by someone else.";
                return result;
            }

            result.Success = true;
            result.Message = "Code accepted.";
            result.ReferrerUserId = referrer.Id;
            result.ReferrerName = $"{referrer.FirstName} {referrer.LastName}".Trim();
            return result;
        }

        // ═══════════════════════════════════════════════════════════
        // CREATE REFERRAL — CALL AFTER ARTIST REGISTRATION SUCCEEDS
        // ═══════════════════════════════════════════════════════════
        public async Task<bool> CreateReferralAsync(string referrerUserId, string referredUserId, string codeUsed)
        {
            try
            {
                var referral = new Referral
                {
                    ReferrerUserId = referrerUserId,
                    ReferredUserId = referredUserId,
                    ReferralCodeUsed = codeUsed.Trim().ToUpper(),
                    PointsAwarded = PointsPerReferral,
                    Status = ReferralStatus.Pending,
                    CreatedAt = DateTime.Now
                };

                _context.Referrals.Add(referral);
                await _context.SaveChangesAsync();
                return true;
            }
            catch (DbUpdateException)
            {
                // Unique index on ReferredUserId caught a duplicate
                return false;
            }
        }

        // ═══════════════════════════════════════════════════════════
        // QUALIFICATION — CALL WHEN A BOOKING COMPLETES
        // ═══════════════════════════════════════════════════════════
        public async Task<bool> TryQualifyReferralAsync(string artistUserId, int bookingId, decimal bookingAmount)
        {
            // ─── Booking threshold ───
            if (bookingAmount <= MinBookingAmount)
                return false;

            // ─── Campaign period ───
            var now = DateTime.Now;
            if (now < CampaignStart || now > CampaignEnd)
                return false;

            // ─── Does this artist have a pending referral? ───
            var referral = await _context.Referrals
                .FirstOrDefaultAsync(r => r.ReferredUserId == artistUserId
                                       && r.Status == ReferralStatus.Pending);

            if (referral == null)
                return false;

            // ─── Wrap in transaction so points + referral update stay in sync ───
            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                referral.Status = ReferralStatus.Qualified;
                referral.QualifiedAt = now;
                referral.QualifyingBookingId = bookingId;

                var referrer = await _context.Users
                    .FirstOrDefaultAsync(u => u.Id == referral.ReferrerUserId);

                if (referrer == null)
                {
                    await transaction.RollbackAsync();
                    return false;
                }

                referrer.ReferralPoints += referral.PointsAwarded;

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
                return true;
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        // ═══════════════════════════════════════════════════════════
        // WEEKLY LEADERBOARD
        // ═══════════════════════════════════════════════════════════
        public async Task<List<LeaderboardEntry>> GetWeeklyLeaderboardAsync(DateTime weekStart)
        {
            var start = weekStart.Date;
            var end = start.AddDays(7);

            // Group qualified referrals by referrer within the week
            var grouped = await _context.Referrals
                .Where(r => r.Status == ReferralStatus.Qualified
                         && r.QualifiedAt != null
                         && r.QualifiedAt >= start
                         && r.QualifiedAt < end)
                .GroupBy(r => r.ReferrerUserId)
                .Select(g => new
                {
                    UserId = g.Key,
                    Points = g.Sum(r => r.PointsAwarded),
                    EarliestQualifiedAt = g.Min(r => r.QualifiedAt)
                })
                .OrderByDescending(x => x.Points)
                .ThenBy(x => x.EarliestQualifiedAt)   // tiebreaker: earliest wins
                .ToListAsync();

            if (!grouped.Any()) return new List<LeaderboardEntry>();

            // Fetch user details for those referrers
            var userIds = grouped.Select(g => g.UserId).ToList();
            var users = await _context.Users
                .Where(u => userIds.Contains(u.Id))
                .Select(u => new
                {
                    u.Id,
                    u.FirstName,
                    u.LastName,
                    u.Email,
                    u.UserName
                })
                .ToListAsync();

            var userMap = users.ToDictionary(u => u.Id);

            var entries = new List<LeaderboardEntry>();
            int rank = 1;
            foreach (var g in grouped)
            {
                var u = userMap.GetValueOrDefault(g.UserId);
                var fullName = u == null ? "Unknown" :
                    (!string.IsNullOrEmpty(u.FirstName)
                        ? $"{u.FirstName} {u.LastName}".Trim()
                        : u.UserName ?? u.Email ?? "Unknown");

                entries.Add(new LeaderboardEntry
                {
                    UserId = g.UserId,
                    DisplayName = fullName,
                    Email = u?.Email ?? "",
                    Points = g.Points,
                    Rank = rank++,
                    EarliestQualifiedAt = g.EarliestQualifiedAt
                });
            }

            return entries;
        }

        public Task<List<LeaderboardEntry>> GetCurrentWeekLeaderboardAsync()
        {
            return GetWeeklyLeaderboardAsync(GetMondayOfWeek(DateTime.Now));
        }

        public async Task<int?> GetUserRankForWeekAsync(string userId, DateTime weekStart)
        {
            var leaderboard = await GetWeeklyLeaderboardAsync(weekStart);
            var entry = leaderboard.FirstOrDefault(e => e.UserId == userId);
            return entry?.Rank;
        }

        // ═══════════════════════════════════════════════════════════
        // WEEKLY WINNERS — CALL AT END OF EACH WEEK (or manually)
        // ═══════════════════════════════════════════════════════════
        public async Task<int> RecordWeeklyWinnersAsync(DateTime weekStart)
        {
            var start = weekStart.Date;
            var end = start.AddDays(7);
            var leaderboard = await GetWeeklyLeaderboardAsync(start);

            if (!leaderboard.Any()) return 0;

            // Only top 2
            var winners = leaderboard.Take(2).ToList();

            int recorded = 0;
            foreach (var w in winners)
            {
                // Already recorded? (unique index would also block)
                var exists = await _context.ReferralCampaignWinners
                    .AnyAsync(x => x.WeekStartDate == start && x.Rank == w.Rank);

                if (exists) continue;

                _context.ReferralCampaignWinners.Add(new ReferralCampaignWinner
                {
                    WeekStartDate = start,
                    WeekEndDate = end.AddSeconds(-1),
                    UserId = w.UserId,
                    Rank = w.Rank,
                    PointsEarned = w.Points,
                    PrizeAmount = w.Rank == 1 ? FirstPlacePrize : SecondPlacePrize
                });
                recorded++;
            }

            if (recorded > 0)
                await _context.SaveChangesAsync();

            return recorded;
        }

        public async Task<List<ReferralCampaignWinner>> GetAllWinnersAsync()
        {
            return await _context.ReferralCampaignWinners
                .Include(w => w.User)
                .OrderByDescending(w => w.WeekStartDate)
                .ThenBy(w => w.Rank)
                .ToListAsync();
        }

        // ═══════════════════════════════════════════════════════════
        // USER STATS
        // ═══════════════════════════════════════════════════════════
        public async Task<ReferralStats> GetUserStatsAsync(string userId)
        {
            var user = await _context.Users.FindAsync(userId);
            if (user == null) return new ReferralStats();

            var referrals = await _context.Referrals
                .Where(r => r.ReferrerUserId == userId)
                .ToListAsync();

            var qualified = referrals.Count(r => r.Status == ReferralStatus.Qualified);
            var pending = referrals.Count(r => r.Status == ReferralStatus.Pending);

            var weekStart = GetMondayOfWeek(DateTime.Now);
            var weekRank = await GetUserRankForWeekAsync(userId, weekStart);

            var weekPoints = referrals
                .Where(r => r.Status == ReferralStatus.Qualified
                         && r.QualifiedAt >= weekStart
                         && r.QualifiedAt < weekStart.AddDays(7))
                .Sum(r => r.PointsAwarded);

            return new ReferralStats
            {
                ReferralCode = user.ReferralCode ?? "",
                TotalReferrals = referrals.Count,
                QualifiedReferrals = qualified,
                PendingReferrals = pending,
                TotalPoints = user.ReferralPoints,
                CurrentWeekRank = weekRank,
                CurrentWeekPoints = weekPoints
            };
        }

        public async Task<List<Referral>> GetUserReferralsAsync(string userId)
        {
            return await _context.Referrals
                .Include(r => r.ReferredUser)
                .Where(r => r.ReferrerUserId == userId)
                .OrderByDescending(r => r.CreatedAt)
                .ToListAsync();
        }

        // ═══════════════════════════════════════════════════════════
        // HELPERS
        // ═══════════════════════════════════════════════════════════
        private static DateTime GetMondayOfWeek(DateTime date)
        {
            int diff = (7 + (date.DayOfWeek - DayOfWeek.Monday)) % 7;
            return date.AddDays(-1 * diff).Date;
        }
    }
}