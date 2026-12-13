using GameDataCollection.DbContext;
using GameDataCollection.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Security.Claims;

namespace GameDataCollection.Services
{
    /// <summary>
    /// When an account was created, kept as an Identity user claim (AspNetUserClaims),
    /// so no new database column is needed.
    /// New sign-ups are stamped when they register. Accounts made before this existed get
    /// their earliest known activity (game registration, first message, first spin or
    /// notification sign-up), saved the first time it's asked for so it never changes.
    /// </summary>
    public static class AccountCreatedDate
    {
        public const string ClaimType = "account_created_utc";

        public static Task StampAsync(UserManager<User> users, User user, DateTime createdUtc) =>
            users.AddClaimAsync(user, new Claim(ClaimType, DateTime.SpecifyKind(createdUtc, DateTimeKind.Utc).ToString("o", CultureInfo.InvariantCulture)));

        public static async Task<DateTime> GetAsync(UserManager<User> users, UserDbContext db, User user)
        {
            var claim = (await users.GetClaimsAsync(user)).FirstOrDefault(c => c.Type == ClaimType);
            if (claim != null && DateTime.TryParse(claim.Value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var stored))
                return DateTime.SpecifyKind(stored, DateTimeKind.Utc);

            var estimate = await EstimateAsync(db, user);
            await StampAsync(users, user, estimate);
            return estimate;
        }

        private static async Task<DateTime> EstimateAsync(UserDbContext db, User user)
        {
            var candidates = new List<DateTime>();
            var email = (user.Email ?? "").ToLower();

            if (email.Length > 0)
            {
                var registered = await db.GamesRecord
                    .Where(g => g.Email.ToLower() == email)
                    .OrderBy(g => g.CreatedDateTime)
                    .Select(g => (DateTime?)g.CreatedDateTime)
                    .FirstOrDefaultAsync();
                if (registered.HasValue) candidates.Add(registered.Value);
            }

            var firstMessage = await db.ChatMessages
                .Where(m => m.SenderId == user.Id || m.ReceiverId == user.Id)
                .OrderBy(m => m.SentAt)
                .Select(m => (DateTime?)m.SentAt)
                .FirstOrDefaultAsync();
            if (firstMessage.HasValue) candidates.Add(firstMessage.Value);

            var firstSpin = await db.SpinHistories
                .Where(s => s.UserId == user.Id)
                .OrderBy(s => s.SpunAt)
                .Select(s => (DateTime?)s.SpunAt)
                .FirstOrDefaultAsync();
            if (firstSpin.HasValue) candidates.Add(firstSpin.Value);

            var firstPush = await db.PushSubscriptions
                .Where(p => p.UserId == user.Id)
                .OrderBy(p => p.CreatedAt)
                .Select(p => (DateTime?)p.CreatedAt)
                .FirstOrDefaultAsync();
            if (firstPush.HasValue) candidates.Add(firstPush.Value);

            var now = DateTime.UtcNow;
            return candidates.Where(d => d > new DateTime(2000, 1, 1) && d <= now).DefaultIfEmpty(now).Min();
        }
    }
}
