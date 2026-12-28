using GameDataCollection.DbContext;
using GameDataCollection.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace GameDataCollection.Services
{
    /// <summary>
    /// Username, full name and email. A user may change them ONCE themselves (Profile → Edit details);
    /// the admin can change them any time. Kept as Identity user claims, so no new database columns:
    ///   guest_account      — made from the login page's "Chat with us" (no password/email until they edit)
    ///   details_edited_utc — the user has used their one-time edit
    /// </summary>
    public static class AccountDetails
    {
        public const string GuestClaim = "guest_account";
        public const string EditedClaim = "details_edited_utc";

        public static Task<bool> IsGuestAsync(UserDbContext db, string userId) =>
            db.UserClaims.AnyAsync(c => c.UserId == userId && c.ClaimType == GuestClaim);

        public static async Task<bool> CanSelfEditAsync(UserDbContext db, string userId) =>
            !await db.UserClaims.AnyAsync(c => c.UserId == userId && c.ClaimType == EditedClaim);

        /// <summary>Problems with the new details, by field name ("Username", "FullName", "Email"). Empty = fine.</summary>
        public static async Task<Dictionary<string, string>> ValidateAsync(
            UserManager<User> users, string userId, string? username, string? fullName, string? email, bool emailRequired)
        {
            var errors = new Dictionary<string, string>();

            var nameProblem = Usernames.FormatProblem(username);
            if (nameProblem == null && await Usernames.IsTakenAsync(users, username!, userId))
                nameProblem = $"That username is taken. Try {await Usernames.MakeUniqueAsync(users, username!, userId)}.";
            if (nameProblem != null) errors["Username"] = nameProblem;

            if (string.IsNullOrWhiteSpace(fullName)) errors["FullName"] = "Enter a full name.";
            else if (fullName.Length > 100) errors["FullName"] = "Keep the name to 100 characters or fewer.";

            if (string.IsNullOrWhiteSpace(email))
            {
                if (emailRequired) errors["Email"] = "Enter an email address.";
            }
            else if (!new EmailAddressAttribute().IsValid(email) || email.Length > 256)
                errors["Email"] = "Enter a valid email address.";
            else
            {
                var normalized = users.NormalizeEmail(email);
                if (await users.Users.AnyAsync(u => u.Id != userId && u.NormalizedEmail == normalized))
                    errors["Email"] = "Another account already uses this email.";
            }
            return errors;
        }

        /// <summary>
        /// Saves the details. A changed email has to be verified again. Returns Identity's errors, if any.
        /// </summary>
        public static async Task<IdentityResult> ApplyAsync(UserManager<User> users, User user, string username, string fullName, string? email)
        {
            email = string.IsNullOrWhiteSpace(email) ? null : email.Trim();

            if (!string.Equals(user.UserName, username, StringComparison.Ordinal))
            {
                var r = await users.SetUserNameAsync(user, username);
                if (!r.Succeeded) return r;
            }
            if (!string.Equals(user.Email ?? "", email ?? "", StringComparison.OrdinalIgnoreCase))
            {
                var r = await users.SetEmailAsync(user, email);   // also marks it not verified
                if (!r.Succeeded) return r;
            }
            else if (email != null && user.Email != email)
            {
                user.Email = email;                               // only the capitals changed
            }
            user.FullName = fullName.Trim();
            return await users.UpdateAsync(user);
        }

        /// <summary>The user has used their one-time edit (a guest also stops being a guest).</summary>
        public static async Task MarkSelfEditedAsync(UserDbContext db, string userId)
        {
            db.UserClaims.RemoveRange(await db.UserClaims
                .Where(c => c.UserId == userId && (c.ClaimType == EditedClaim || c.ClaimType == GuestClaim)).ToListAsync());
            db.UserClaims.Add(new IdentityUserClaim<string>
            {
                UserId = userId,
                ClaimType = EditedClaim,
                ClaimValue = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)
            });
            await db.SaveChangesAsync();
        }
    }
}
