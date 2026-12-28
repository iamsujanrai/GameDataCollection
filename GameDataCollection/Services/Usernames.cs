using GameDataCollection.DbContext;
using GameDataCollection.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Text;
using System.Text.RegularExpressions;

namespace GameDataCollection.Services
{
    /// <summary>
    /// Usernames: 3–20 letters, numbers, "_" or "." — no spaces or other characters — unique (not case-sensitive).
    /// Accounts made before usernames existed used their email as the username; <see cref="FixLegacyAsync"/>
    /// gives them one made from their full name (spaces → "_").
    /// </summary>
    public static class Usernames
    {
        public const int MinLength = 3;
        public const int MaxLength = 20;
        public const string Rule = "3–20 letters, numbers, _ or . (no spaces)";

        private static readonly Regex ValidPattern = new("^[A-Za-z0-9_.]{3,20}$", RegexOptions.CultureInvariant);

        public static bool IsValid(string? username) => username != null && ValidPattern.IsMatch(username);

        /// <summary>Why this username can't be used, or null when it's fine (format only; see <see cref="IsTakenAsync"/>).</summary>
        public static string? FormatProblem(string? username)
        {
            if (string.IsNullOrWhiteSpace(username)) return "Choose a username.";
            if (username.Any(char.IsWhiteSpace)) return "Usernames can't have spaces. Use _ instead.";
            if (username.Length < MinLength || username.Length > MaxLength) return $"Use {MinLength}–{MaxLength} characters.";
            if (!IsValid(username)) return "Only letters, numbers, _ and . are allowed.";
            return null;
        }

        /// <summary>Someone else already has this username (or it's someone else's email).</summary>
        public static Task<bool> IsTakenAsync(UserManager<User> users, string username, string? exceptUserId = null)
        {
            var normalized = users.NormalizeName(username);
            return users.Users.AnyAsync(u => u.Id != exceptUserId && u.NormalizedUserName == normalized);
        }

        /// <summary>A valid username made from a name ("Rojin Bastola" → "Rojin_Bastola"), or the email before @.</summary>
        public static string Suggest(string? fullName, string? email)
        {
            // Some people typed their email as their name: use the part before @
            var nameAt = (fullName ?? "").IndexOf('@');
            if (nameAt > 0) fullName = fullName![..nameAt];
            var fromName = Clean(fullName);
            if (fromName.Length >= MinLength) return fromName;
            var at = (email ?? "").IndexOf('@');
            var fromEmail = Clean(at > 0 ? email![..at] : email);
            if (fromEmail.Length >= MinLength) return fromEmail;
            return "player";
        }

        /// <summary>The base name, or base2, base3… — whichever is free.</summary>
        public static async Task<string> MakeUniqueAsync(UserManager<User> users, string baseName, string? exceptUserId = null)
        {
            var candidate = baseName;
            for (var n = 2; await IsTakenAsync(users, candidate, exceptUserId); n++)
            {
                var suffix = n.ToString();
                candidate = baseName[..Math.Min(baseName.Length, MaxLength - suffix.Length)] + suffix;
            }
            return candidate;
        }

        /// <summary>
        /// Gives every account whose username isn't valid (e.g. an email) a new one from their full name.
        /// Only UserName/NormalizedUserName change — sessions stay signed in. Login still accepts the email.
        /// </summary>
        public static async Task<int> FixLegacyAsync(UserManager<User> users, UserDbContext db, ILogger logger)
        {
            var all = await db.Users.Select(u => new { u.Id, u.UserName, u.FullName, u.Email }).ToListAsync();
            var bad = all.Where(u => !IsValid(u.UserName)).ToList();
            if (bad.Count == 0) return 0;

            var taken = new HashSet<string>(all.Where(u => IsValid(u.UserName)).Select(u => u.UserName!.ToUpperInvariant()));
            var changed = 0;
            foreach (var u in bad)
            {
                var baseName = Suggest(u.FullName, u.Email);
                var name = baseName;
                for (var n = 2; taken.Contains(name.ToUpperInvariant()); n++)
                {
                    var suffix = n.ToString();
                    name = baseName[..Math.Min(baseName.Length, MaxLength - suffix.Length)] + suffix;
                }
                taken.Add(name.ToUpperInvariant());

                var entity = await db.Users.FirstAsync(x => x.Id == u.Id);
                entity.UserName = name;
                entity.NormalizedUserName = users.NormalizeName(name);
                changed++;
            }
            await db.SaveChangesAsync();
            logger.LogInformation("Gave {Count} older accounts a username", changed);
            return changed;
        }

        // Spaces → "_", drop anything that isn't a letter, number, "_" or "."; trimmed to the max length
        private static string Clean(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            var sb = new StringBuilder();
            foreach (var ch in text.Trim().Normalize(NormalizationForm.FormD))
            {
                if (ch is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '.') sb.Append(ch);
                else if (char.IsWhiteSpace(ch) || ch == '-') sb.Append('_');
            }
            var s = Regex.Replace(sb.ToString(), "_{2,}", "_").Trim('_', '.');
            if (s.Length <= MaxLength) return s;

            // Too long: keep whole words from the start ("Christopher_Alexander_Smith" → "Christopher"),
            // or cut a single long word
            var kept = "";
            foreach (var word in s.Split('_', StringSplitOptions.RemoveEmptyEntries))
            {
                var next = kept.Length == 0 ? word : kept + "_" + word;
                if (next.Length > MaxLength) break;
                kept = next;
            }
            return kept.Length >= MinLength ? kept : s[..MaxLength].TrimEnd('_', '.');
        }
    }
}
