using GameDataCollection.DbContext;
using GameDataCollection.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;

namespace GameDataCollection.Services
{
    /// <summary>
    /// Referrals, kept as Identity user claims (AspNetUserClaims) so no new database column is needed:
    ///   referral_code — the user's own code to share (e.g. "K7QM2X"), made the first time it's needed
    ///   referred_by   — the Id of the user whose code was entered at sign-up
    ///   referral_bonus_given — on the referred user: when the admin marked the referrer's bonus for them as given (UTC, ISO)
    /// </summary>
    public static class Referrals
    {
        public const string CodeClaim = "referral_code";
        public const string ReferredByClaim = "referred_by";
        public const string BonusGivenClaim = "referral_bonus_given";

        // No 0/O or 1/I/L, so a code read out loud or copied by hand still works
        private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
        private const int CodeLength = 6;

        /// <param name="BonusGivenUtc">For referred people: when the referral bonus was marked given (null = not yet).</param>
        public record Person(string UserId, string Name, DateTime? JoinedUtc, DateTime? BonusGivenUtc = null)
        {
            public bool BonusGiven => BonusGivenUtc.HasValue;
        }

        /// <summary>The user's referral code, made and saved the first time.</summary>
        public static async Task<string> GetOrCreateCodeAsync(UserManager<User> users, UserDbContext db, User user)
        {
            var existing = await db.UserClaims
                .Where(c => c.UserId == user.Id && c.ClaimType == CodeClaim)
                .Select(c => c.ClaimValue)
                .FirstOrDefaultAsync();
            if (!string.IsNullOrEmpty(existing))
                return existing;

            string code;
            do
            {
                code = new string(Enumerable.Range(0, CodeLength)
                    .Select(_ => Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]).ToArray());
            }
            while (await db.UserClaims.AnyAsync(c => c.ClaimType == CodeClaim && c.ClaimValue == code));

            await users.AddClaimAsync(user, new Claim(CodeClaim, code));
            return code;
        }

        /// <summary>
        /// Finds who a sign-up was referred by, from what they typed: a referral code
        /// (any case, spaces ignored) or the referrer's email. Null when nobody matches.
        /// </summary>
        public static async Task<User?> FindReferrerAsync(UserManager<User> users, UserDbContext db, string? entered)
        {
            var text = (entered ?? "").Trim();
            if (text.Length == 0)
                return null;

            if (text.Contains('@'))
                return await users.FindByEmailAsync(text);

            var code = new string(text.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
            if (code.Length == 0)
                return null;
            var userId = await db.UserClaims
                .Where(c => c.ClaimType == CodeClaim && c.ClaimValue == code)
                .Select(c => c.UserId)
                .FirstOrDefaultAsync();
            return userId == null ? null : await users.FindByIdAsync(userId);
        }

        public static Task SetReferredByAsync(UserManager<User> users, User user, User referrer) =>
            users.AddClaimAsync(user, new Claim(ReferredByClaim, referrer.Id));

        /// <summary>The person who referred this user, if any.</summary>
        public static async Task<Person?> GetReferrerAsync(UserDbContext db, string userId)
        {
            var referrerId = await db.UserClaims
                .Where(c => c.UserId == userId && c.ClaimType == ReferredByClaim)
                .Select(c => c.ClaimValue)
                .FirstOrDefaultAsync();
            if (referrerId == null)
                return null;

            var u = await db.Users.Where(x => x.Id == referrerId)
                .Select(x => new { x.Id, x.FullName, x.Email })
                .FirstOrDefaultAsync();
            return u == null ? null : new Person(u.Id, DisplayName(u.FullName, u.Email), null);
        }

        /// <summary>Everyone who signed up with this user's code, newest first.</summary>
        public static async Task<List<Person>> GetReferredAsync(UserDbContext db, string userId)
        {
            var ids = db.UserClaims
                .Where(c => c.ClaimType == ReferredByClaim && c.ClaimValue == userId)
                .Select(c => c.UserId);

            var people = await db.Users.Where(u => ids.Contains(u.Id))
                .Select(u => new { u.Id, u.FullName, u.Email })
                .ToListAsync();
            var dates = await db.UserClaims
                .Where(c => (c.ClaimType == AccountCreatedDate.ClaimType || c.ClaimType == BonusGivenClaim) && ids.Contains(c.UserId))
                .Select(c => new { c.UserId, c.ClaimType, c.ClaimValue })
                .ToListAsync();

            DateTime? DateOf(string id, string type) =>
                ParseUtc(dates.FirstOrDefault(j => j.UserId == id && j.ClaimType == type)?.ClaimValue);

            return people
                .Select(p => new Person(p.Id, DisplayName(p.FullName, p.Email),
                    DateOf(p.Id, AccountCreatedDate.ClaimType), DateOf(p.Id, BonusGivenClaim)))
                .OrderByDescending(p => p.JoinedUtc ?? DateTime.MinValue)
                .ToList();
        }

        /// <summary>
        /// Marks (or un-marks) the referral bonus for this referred user as given.
        /// Returns when it was marked, or null when un-marked.
        /// </summary>
        public static async Task<DateTime?> SetBonusGivenAsync(UserDbContext db, string referredUserId, bool given)
        {
            var old = await db.UserClaims
                .Where(c => c.UserId == referredUserId && c.ClaimType == BonusGivenClaim)
                .ToListAsync();
            db.UserClaims.RemoveRange(old);

            DateTime? at = null;
            if (given)
            {
                at = DateTime.UtcNow;
                db.UserClaims.Add(new IdentityUserClaim<string>
                {
                    UserId = referredUserId,
                    ClaimType = BonusGivenClaim,
                    ClaimValue = at.Value.ToString("o", CultureInfo.InvariantCulture)
                });
            }
            await db.SaveChangesAsync();
            return at;
        }

        private static DateTime? ParseUtc(string? v) =>
            v != null && DateTime.TryParse(v, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d)
                ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : null;

        // Full name; otherwise a masked email ("jo•••@gmail.com") so people's addresses aren't shown
        private static string DisplayName(string? fullName, string? email)
        {
            if (!string.IsNullOrWhiteSpace(fullName))
                return fullName.Trim();
            if (string.IsNullOrEmpty(email))
                return "Player";
            var at = email.IndexOf('@');
            if (at <= 0)
                return "Player";
            return email[..Math.Min(2, at)] + "•••" + email[at..];
        }
    }
}
