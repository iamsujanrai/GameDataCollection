using System.Security.Claims;
using GameDataCollection.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.JsonWebTokens;

namespace GameDataCollection.Auth
{
    /// <summary>
    /// Keeps browser sessions alive. Runs after authentication on every request that has the refresh cookie:
    /// - access token older than RefreshAfterHours (1 day): swap both tokens for new ones, so an active user's
    ///   30-day window keeps moving forward and never runs out;
    /// - access token missing/expired/unreadable but refresh token valid: issue new tokens and let this request through;
    /// - refresh token revoked (logout elsewhere, password change): log this browser out.
    /// Also moves anyone still holding the old Identity login cookie over to JWT without making them log in again.
    /// </summary>
    public class JwtRefreshMiddleware
    {
        private readonly RequestDelegate _next;
        private readonly ILogger<JwtRefreshMiddleware> _log;

        public JwtRefreshMiddleware(RequestDelegate next, ILogger<JwtRefreshMiddleware> log)
        {
            _next = next;
            _log = log;
        }

        public async Task InvokeAsync(HttpContext http, TokenService tokens)
        {
            // API clients sending "Authorization: Bearer" manage their own tokens via /api/auth/refresh
            if (!http.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    await RefreshIfNeededAsync(http, tokens);
                }
                catch (Exception ex)
                {
                    // A database hiccup must not log anyone out; the current access token is still checked as usual
                    _log.LogWarning(ex, "Token refresh failed");
                }
            }

            await _next(http);
        }

        private async Task RefreshIfNeededAsync(HttpContext http, TokenService tokens)
        {
            var authenticated = http.User.Identity?.IsAuthenticated == true;
            var refreshToken = http.Request.Cookies[TokenService.RefreshCookie];

            if (string.IsNullOrEmpty(refreshToken))
            {
                if (!authenticated)
                    await MigrateIdentityCookieAsync(http, tokens);
                return;
            }

            if (authenticated && !IsDueForRefresh(http.User, tokens.RefreshAfter))
                return;

            var (status, pair) = await tokens.RefreshAsync(refreshToken);
            switch (status)
            {
                case RefreshStatus.Refreshed:
                    TokenService.WriteCookies(http, pair!);
                    http.User = pair!.Principal;
                    break;

                case RefreshStatus.AlreadyRefreshed:
                    // A parallel request already rotated it and set new cookies; this one carries on as it is
                    break;

                case RefreshStatus.Invalid:
                    TokenService.ClearCookies(http);
                    http.User = new ClaimsPrincipal(new ClaimsIdentity());
                    break;
            }
        }

        private static bool IsDueForRefresh(ClaimsPrincipal user, TimeSpan refreshAfter)
        {
            var iat = user.FindFirst(JwtRegisteredClaimNames.Iat)?.Value;
            if (!long.TryParse(iat, out var seconds))
                return true;
            return DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(seconds) >= refreshAfter;
        }

        /// <summary>Someone logged in before the switch to JWT: give them tokens and drop the old cookie.</summary>
        private static async Task MigrateIdentityCookieAsync(HttpContext http, TokenService tokens)
        {
            var hasOldCookie = http.Request.Cookies.Keys.Any(k => k.StartsWith(".AspNetCore.Identity.Application", StringComparison.Ordinal));
            if (!hasOldCookie) return;

            var old = await http.AuthenticateAsync(IdentityConstants.ApplicationScheme);
            if (old.Succeeded)
            {
                var userManager = http.RequestServices.GetRequiredService<UserManager<User>>();
                var user = await userManager.GetUserAsync(old.Principal!);
                if (user != null)
                    await tokens.SignInAsync(http, user);
            }

            await http.SignOutAsync(IdentityConstants.ApplicationScheme);
        }
    }
}
