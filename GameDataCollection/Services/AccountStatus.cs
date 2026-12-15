using GameDataCollection.DbContext;
using GameDataCollection.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace GameDataCollection.Services
{
    /// <summary>
    /// Active / inactive accounts. An admin can make a user inactive: they can't log in or send
    /// messages until made active again. Kept as an Identity user claim (AspNetUserClaims), so no
    /// new database column is needed. (Identity's lockout isn't used for this because a password
    /// reset clears it.)
    /// </summary>
    public static class AccountStatus
    {
        public const string InactiveClaimType = "account_inactive";
        public const string InactiveMessage = "Your account is inactive. Please contact us to activate it.";

        public static async Task<bool> IsInactiveAsync(UserDbContext db, string userId) =>
            await db.UserClaims.AnyAsync(c => c.UserId == userId && c.ClaimType == InactiveClaimType);

        public static async Task<bool> IsInactiveAsync(UserManager<User> users, User user) =>
            (await users.GetClaimsAsync(user)).Any(c => c.Type == InactiveClaimType);

        /// <summary>Ids of every inactive account (for the admin user list).</summary>
        public static async Task<HashSet<string>> InactiveUserIdsAsync(UserDbContext db) =>
            (await db.UserClaims.Where(c => c.ClaimType == InactiveClaimType).Select(c => c.UserId).ToListAsync())
            .ToHashSet();

        /// <summary>
        /// Makes the account inactive or active. Changing the security stamp signs the user out of
        /// devices where they are already logged in (cookies are re-checked within 30 minutes).
        /// </summary>
        public static async Task SetInactiveAsync(UserManager<User> users, User user, bool inactive)
        {
            var existing = (await users.GetClaimsAsync(user)).Where(c => c.Type == InactiveClaimType).ToList();
            if (inactive && existing.Count == 0)
                await users.AddClaimAsync(user, new Claim(InactiveClaimType, DateTime.UtcNow.ToString("o")));
            else if (!inactive && existing.Count > 0)
                await users.RemoveClaimsAsync(user, existing);

            if (inactive)
                await users.UpdateSecurityStampAsync(user);
        }
    }
}
