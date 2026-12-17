using GameDataCollection.DbContext;
using GameDataCollection.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Globalization;

namespace GameDataCollection.Services
{
    /// <summary>
    /// Monthly bonus: every user is due one each month on the day of the month they joined
    /// (joined on the 15th → the 15th of every month), counted in Nepal time like the old
    /// "Monthly Bonus User list" email. Someone who joined on the 29th–31st is due on the last
    /// day of shorter months. The first bonus is one month after joining; inactive accounts are left out.
    /// Shown to the admin only, at the top of the admin chat list.
    /// </summary>
    public static class MonthlyBonus
    {
        public record Due(string UserId, string Name, string? Email, DateTime JoinedUtc, int Months);

        private static readonly TimeZoneInfo Nepal = FindNepal();

        private static TimeZoneInfo FindNepal()
        {
            foreach (var id in new[] { "Nepal Standard Time", "Asia/Kathmandu" })
            {
                try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch { }
            }
            return TimeZoneInfo.CreateCustomTimeZone("Nepal", new TimeSpan(5, 45, 0), "Nepal", "Nepal");
        }

        public static DateTime TodayNepal() => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Nepal).Date;

        /// <summary>Is a user who joined on <paramref name="joinedLocal"/> due on <paramref name="today"/>?</summary>
        public static bool IsDue(DateTime joinedLocal, DateTime today, out int months)
        {
            months = (today.Year - joinedLocal.Year) * 12 + today.Month - joinedLocal.Month;
            if (months < 1 || joinedLocal.Date >= today) return false;
            var lastDay = DateTime.DaysInMonth(today.Year, today.Month);
            return joinedLocal.Day == today.Day || (joinedLocal.Day > lastDay && today.Day == lastDay);
        }

        public static async Task<List<Due>> DueTodayAsync(UserManager<User> userManager, UserDbContext db)
        {
            var today = TodayNepal();

            var users = await userManager.GetUsersInRoleAsync(Roles.User);
            var inactive = await AccountStatus.InactiveUserIdsAsync(db);
            var ids = users.Select(u => u.Id).ToList();
            var stamped = await db.UserClaims
                .Where(c => c.ClaimType == AccountCreatedDate.ClaimType && ids.Contains(c.UserId))
                .Select(c => new { c.UserId, c.ClaimValue })
                .ToListAsync();
            var joinedById = new Dictionary<string, DateTime>();
            foreach (var c in stamped)
            {
                if (DateTime.TryParse(c.ClaimValue, CultureInfo.InvariantCulture,
                        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d))
                    joinedById[c.UserId] = DateTime.SpecifyKind(d, DateTimeKind.Utc);
            }

            var due = new List<Due>();
            foreach (var u in users)
            {
                if (inactive.Contains(u.Id)) continue;
                // Older accounts without a saved join date get it worked out once and saved
                if (!joinedById.TryGetValue(u.Id, out var joinedUtc))
                    joinedUtc = await AccountCreatedDate.GetAsync(userManager, db, u);

                var joinedLocal = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(joinedUtc, DateTimeKind.Utc), Nepal);
                if (IsDue(joinedLocal, today, out var months))
                    due.Add(new Due(u.Id, u.FullName ?? u.Email ?? "User", u.Email, DateTime.SpecifyKind(joinedUtc, DateTimeKind.Utc), months));
            }
            return due.OrderBy(d => d.Name).ToList();
        }
    }
}
