using GameDataCollection.Extension;
using GameDataCollection.Models;
using Microsoft.AspNetCore.Identity;

namespace GameDataCollection.Services
{
    public enum OtpCheck { Verified, Invalid, LockedOut, AlreadyVerified }

    public record OtpVerifyResult(OtpCheck Status, int AttemptsLeft = 0, int LockedMinutes = 0);

    /// <summary>
    /// One-time 6-digit codes that prove a new user owns their email. Codes come from Identity's
    /// email token provider (time-based, tied to the user's security stamp), so nothing new is
    /// stored except when the last code was sent. Wrong codes count toward the normal account lockout.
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
        public const int CodeValidMinutes = 5;   // the provider accepts a code for 6–9 minutes; tell users 5

        private const string Purpose = "VerifyEmail";
        private const string TokenLoginProvider = "EmailOtp";
        private const string LastSentTokenName = "LastSentUtc";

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

            var code = await _userManager.GenerateUserTokenAsync(user, TokenOptions.DefaultEmailProvider, Purpose);
            await _userManager.SetAuthenticationTokenAsync(user, TokenLoginProvider, LastSentTokenName,
                DateTime.UtcNow.Ticks.ToString());

            var to = user.Email!;
            var body = EmailSender.VerifyCodeTemplate(user.FullName, code, CodeValidMinutes);
            // In the background so the page doesn't wait on the mail server
            _ = Task.Run(() => EmailSender.EmailSend(to, $"{code} is your Aliya Gaming code", body));
            return 0;
        }

        public async Task<OtpVerifyResult> VerifyAsync(User user, string? code)
        {
            if (user.EmailConfirmed)
                return new OtpVerifyResult(OtpCheck.AlreadyVerified);

            if (await _userManager.IsLockedOutAsync(user))
                return new OtpVerifyResult(OtpCheck.LockedOut, LockedMinutes: await LockedMinutesAsync(user));

            code = new string((code ?? "").Where(char.IsDigit).ToArray());
            var ok = code.Length == 6 &&
                     await _userManager.VerifyUserTokenAsync(user, TokenOptions.DefaultEmailProvider, Purpose, code);

            if (!ok)
            {
                await _userManager.AccessFailedAsync(user);
                if (await _userManager.IsLockedOutAsync(user))
                    return new OtpVerifyResult(OtpCheck.LockedOut, LockedMinutes: await LockedMinutesAsync(user));
                var left = _userManager.Options.Lockout.MaxFailedAccessAttempts - await _userManager.GetAccessFailedCountAsync(user);
                return new OtpVerifyResult(OtpCheck.Invalid, AttemptsLeft: Math.Max(left, 0));
            }

            user.EmailConfirmed = true;
            await _userManager.UpdateAsync(user);
            await _userManager.ResetAccessFailedCountAsync(user);
            await _userManager.RemoveAuthenticationTokenAsync(user, TokenLoginProvider, LastSentTokenName);
            return new OtpVerifyResult(OtpCheck.Verified);
        }

        private async Task<int> LockedMinutesAsync(User user)
        {
            var end = await _userManager.GetLockoutEndDateAsync(user);
            if (end == null) return 0;
            return Math.Max(1, (int)Math.Ceiling((end.Value - DateTimeOffset.UtcNow).TotalMinutes));
        }
    }
}
