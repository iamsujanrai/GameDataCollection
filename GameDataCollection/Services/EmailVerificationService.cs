using GameDataCollection.Extension;
using GameDataCollection.Models;
using Microsoft.AspNetCore.Identity;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace GameDataCollection.Services
{
    public enum OtpCheck { Verified, Invalid, LockedOut, AlreadyVerified }

    public record OtpVerifyResult(OtpCheck Status, int AttemptsLeft = 0, int LockedMinutes = 0);

    /// <summary>
    /// One-time 6-digit codes that prove a new user owns their email. A random code is emailed and
    /// only its hash is kept (AspNetUserTokens, provider "EmailOtp"), valid for 24 hours. Sending a
    /// new code replaces the old one. Wrong codes count toward the normal account lockout, and a code
    /// is thrown away after <see cref="MaxWrongTriesPerCode"/> wrong tries, so a day-long code can't be guessed.
    /// </summary>
    public interface IEmailVerificationService
    {
        /// <summary>Emails a code. Returns 0 when sent, or the seconds to wait before another can be sent.</summary>
        Task<int> SendCodeAsync(User user);

        /// <summary>Seconds left before another code can be sent (0 = now).</summary>
        Task<int> SecondsUntilResendAsync(User user);

        Task<OtpVerifyResult> VerifyAsync(User user, string? code);
    }

    public class EmailVerificationService : IEmailVerificationService
    {
        public const int ResendCooldownSeconds = 60;
        public static readonly TimeSpan CodeValidFor = TimeSpan.FromDays(1);
        public const string CodeValidForText = "24 hours";
        public const int MaxWrongTriesPerCode = 10;

        private const string TokenLoginProvider = "EmailOtp";
        private const string LastSentTokenName = "LastSentUtc";
        private const string CodeHashTokenName = "CodeHash";
        private const string ExpiresTokenName = "ExpiresUtc";
        private const string WrongTriesTokenName = "WrongTries";

        private readonly UserManager<User> _userManager;

        public EmailVerificationService(UserManager<User> userManager)
        {
            _userManager = userManager;
        }

        public async Task<int> SecondsUntilResendAsync(User user)
        {
            var raw = await _userManager.GetAuthenticationTokenAsync(user, TokenLoginProvider, LastSentTokenName);
            if (!long.TryParse(raw, out var ticks)) return 0;
            var wait = ResendCooldownSeconds - (DateTime.UtcNow - new DateTime(ticks, DateTimeKind.Utc)).TotalSeconds;
            return wait > 0 ? (int)Math.Ceiling(wait) : 0;
        }

        public async Task<int> SendCodeAsync(User user)
        {
            var wait = await SecondsUntilResendAsync(user);
            if (wait > 0) return wait;

            var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
            var now = DateTime.UtcNow;
            await SetTokenAsync(user, CodeHashTokenName, Hash(user, code));
            await SetTokenAsync(user, ExpiresTokenName, now.Add(CodeValidFor).Ticks.ToString(CultureInfo.InvariantCulture));
            await SetTokenAsync(user, WrongTriesTokenName, "0");
            await SetTokenAsync(user, LastSentTokenName, now.Ticks.ToString(CultureInfo.InvariantCulture));

            var to = user.Email!;
            var body = EmailSender.VerifyCodeTemplate(user.FullName, code, CodeValidForText);
            // In the background so the page doesn't wait on the mail server
            _ = Task.Run(() => EmailSender.EmailSend(to, $"{code} is your Aliyah Lounge code", body));
            return 0;
        }

        public async Task<OtpVerifyResult> VerifyAsync(User user, string? code)
        {
            if (user.EmailConfirmed)
                return new OtpVerifyResult(OtpCheck.AlreadyVerified);

            if (await _userManager.IsLockedOutAsync(user))
                return new OtpVerifyResult(OtpCheck.LockedOut, LockedMinutes: await LockedMinutesAsync(user));

            var storedHash = await GetTokenAsync(user, CodeHashTokenName);
            var expires = long.TryParse(await GetTokenAsync(user, ExpiresTokenName), out var t) ? new DateTime(t, DateTimeKind.Utc) : DateTime.MinValue;
            if (string.IsNullOrEmpty(storedHash) || expires <= DateTime.UtcNow)
                return new OtpVerifyResult(OtpCheck.Invalid);   // no live code: they need a new one

            code = new string((code ?? "").Where(char.IsDigit).ToArray());
            var ok = code.Length == 6 && CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(Hash(user, code)), Encoding.ASCII.GetBytes(storedHash));

            if (!ok)
            {
                // Throw the code away after too many wrong tries
                var wrong = (int.TryParse(await GetTokenAsync(user, WrongTriesTokenName), out var w) ? w : 0) + 1;
                if (wrong >= MaxWrongTriesPerCode) await ClearCodeAsync(user);
                else await SetTokenAsync(user, WrongTriesTokenName, wrong.ToString(CultureInfo.InvariantCulture));

                await _userManager.AccessFailedAsync(user);
                if (await _userManager.IsLockedOutAsync(user))
                    return new OtpVerifyResult(OtpCheck.LockedOut, LockedMinutes: await LockedMinutesAsync(user));
                if (wrong >= MaxWrongTriesPerCode)
                    return new OtpVerifyResult(OtpCheck.Invalid);
                var left = _userManager.Options.Lockout.MaxFailedAccessAttempts - await _userManager.GetAccessFailedCountAsync(user);
                return new OtpVerifyResult(OtpCheck.Invalid, AttemptsLeft: Math.Max(left, 0));
            }

            user.EmailConfirmed = true;
            await _userManager.UpdateAsync(user);
            await _userManager.ResetAccessFailedCountAsync(user);
            await ClearCodeAsync(user);
            await _userManager.RemoveAuthenticationTokenAsync(user, TokenLoginProvider, LastSentTokenName);
            return new OtpVerifyResult(OtpCheck.Verified);
        }

        // The code is stored hashed (with the user id), never as the code itself
        private static string Hash(User user, string code) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(user.Id + ":" + code)));

        private Task<string?> GetTokenAsync(User user, string name) =>
            _userManager.GetAuthenticationTokenAsync(user, TokenLoginProvider, name);

        private Task SetTokenAsync(User user, string name, string value) =>
            _userManager.SetAuthenticationTokenAsync(user, TokenLoginProvider, name, value);

        private async Task ClearCodeAsync(User user)
        {
            foreach (var name in new[] { CodeHashTokenName, ExpiresTokenName, WrongTriesTokenName })
                await _userManager.RemoveAuthenticationTokenAsync(user, TokenLoginProvider, name);
        }

        private async Task<int> LockedMinutesAsync(User user)
        {
            var end = await _userManager.GetLockoutEndDateAsync(user);
            if (end == null) return 0;
            return Math.Max(1, (int)Math.Ceiling((end.Value - DateTimeOffset.UtcNow).TotalMinutes));
        }
    }
}
