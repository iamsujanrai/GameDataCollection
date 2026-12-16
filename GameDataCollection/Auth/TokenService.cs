using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using GameDataCollection.DbContext;
using GameDataCollection.Models;
using GameDataCollection.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace GameDataCollection.Auth
{
    public record TokenPair(
        string AccessToken,
        DateTime AccessTokenExpiresAt,
        string RefreshToken,
        DateTime RefreshTokenExpiresAt,
        ClaimsPrincipal Principal);

    public enum RefreshStatus
    {
        /// <summary>A new token pair was issued.</summary>
        Refreshed,
        /// <summary>Another request refreshed this token moments ago (e.g. several requests at once). Keep the current session.</summary>
        AlreadyRefreshed,
        /// <summary>Unknown, expired or revoked token, or the user can no longer log in.</summary>
        Invalid,
    }

    /// <summary>
    /// Issues JWT access tokens and rotating refresh tokens, and keeps them in HttpOnly cookies for the browser.
    /// </summary>
    public class TokenService
    {
        public const string AccessCookie = "AG.AccessToken";
        public const string RefreshCookie = "AG.RefreshToken";

        /// <summary>How long a token that was just rotated is still accepted as "already refreshed" instead of invalid.</summary>
        private static readonly TimeSpan RotationGrace = TimeSpan.FromMinutes(2);

        private readonly UserManager<User> _userManager;
        private readonly UserDbContext _db;
        private readonly JwtKeyProvider _keys;
        private readonly JwtSettings _settings;

        public TokenService(UserManager<User> userManager, UserDbContext db, JwtKeyProvider keys, IOptions<JwtSettings> settings)
        {
            _userManager = userManager;
            _db = db;
            _keys = keys;
            _settings = settings.Value;
        }

        public TimeSpan RefreshAfter => TimeSpan.FromHours(_settings.RefreshAfterHours);

        /// <summary>Create a new access token and refresh token for the user.</summary>
        public async Task<TokenPair> IssueAsync(User user)
        {
            var now = DateTime.UtcNow;
            var pair = await CreatePairAsync(user, now);

            // Drop this user's old rows so the table doesn't grow forever
            var stale = await _db.RefreshTokens
                .Where(t => t.UserId == user.Id && (t.ExpiresAt < now || t.RevokedAt < now.AddDays(-1)))
                .ToListAsync();
            _db.RefreshTokens.RemoveRange(stale);

            await _db.SaveChangesAsync();
            return pair.Tokens;
        }

        /// <summary>Swap a refresh token for a new pair. The old refresh token stops working.</summary>
        public async Task<(RefreshStatus Status, TokenPair? Tokens)> RefreshAsync(string refreshToken)
        {
            if (string.IsNullOrWhiteSpace(refreshToken))
                return (RefreshStatus.Invalid, null);

            var now = DateTime.UtcNow;
            var hash = Hash(refreshToken);
            var row = await _db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash);
            if (row == null)
                return (RefreshStatus.Invalid, null);

            if (row.RevokedAt != null)
            {
                var justRotated = row.ReplacedByTokenHash != null && now - row.RevokedAt.Value < RotationGrace;
                return (justRotated ? RefreshStatus.AlreadyRefreshed : RefreshStatus.Invalid, null);
            }

            if (row.ExpiresAt <= now)
                return (RefreshStatus.Invalid, null);

            var user = await _userManager.FindByIdAsync(row.UserId);
            if (user == null || await _userManager.IsLockedOutAsync(user) || await AccountStatus.IsInactiveAsync(_userManager, user))
            {
                row.RevokedAt = now;
                await _db.SaveChangesAsync();
                return (RefreshStatus.Invalid, null);
            }

            var pair = await CreatePairAsync(user, now);
            row.RevokedAt = now;
            row.ReplacedByTokenHash = pair.Row.TokenHash;
            await _db.SaveChangesAsync();
            return (RefreshStatus.Refreshed, pair.Tokens);
        }

        /// <summary>Revoke one refresh token (logout on one device).</summary>
        public async Task RevokeAsync(string? refreshToken)
        {
            if (string.IsNullOrWhiteSpace(refreshToken)) return;
            var hash = Hash(refreshToken);
            var row = await _db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash && t.RevokedAt == null);
            if (row == null) return;
            row.RevokedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
        }

        /// <summary>
        /// Revoke every refresh token of a user (after a password change or reset). Other devices are logged out
        /// at their next refresh, which is at most <see cref="JwtSettings.RefreshAfterHours"/> away.
        /// </summary>
        public async Task RevokeAllAsync(string userId)
        {
            var now = DateTime.UtcNow;
            var rows = await _db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null).ToListAsync();
            foreach (var row in rows) row.RevokedAt = now;
            await _db.SaveChangesAsync();
        }

        // ---------- Browser (cookie) helpers ----------

        /// <summary>Log the user in on this browser: issue tokens and store them in cookies.</summary>
        public async Task<TokenPair> SignInAsync(HttpContext http, User user)
        {
            var pair = await IssueAsync(user);
            WriteCookies(http, pair);
            http.User = pair.Principal;
            return pair;
        }

        /// <summary>Log out this browser: revoke its refresh token and remove the cookies.</summary>
        public async Task SignOutAsync(HttpContext http)
        {
            await RevokeAsync(http.Request.Cookies[RefreshCookie]);
            ClearCookies(http);
        }

        public static void WriteCookies(HttpContext http, TokenPair pair)
        {
            http.Response.Cookies.Append(AccessCookie, pair.AccessToken, CookieOptions(http, pair.AccessTokenExpiresAt));
            http.Response.Cookies.Append(RefreshCookie, pair.RefreshToken, CookieOptions(http, pair.RefreshTokenExpiresAt));
        }

        public static void ClearCookies(HttpContext http)
        {
            http.Response.Cookies.Delete(AccessCookie, CookieOptions(http, null));
            http.Response.Cookies.Delete(RefreshCookie, CookieOptions(http, null));
        }

        private static CookieOptions CookieOptions(HttpContext http, DateTime? expires) => new()
        {
            HttpOnly = true,
            Secure = http.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Path = "/",
            IsEssential = true,
            Expires = expires,
        };

        // ---------- Internals ----------

        private async Task<(TokenPair Tokens, RefreshToken Row)> CreatePairAsync(User user, DateTime now)
        {
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, user.Id),
                new(ClaimTypes.Name, user.UserName ?? string.Empty),
                new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            };
            if (!string.IsNullOrEmpty(user.Email))
                claims.Add(new Claim(ClaimTypes.Email, user.Email));
            foreach (var role in await _userManager.GetRolesAsync(user))
                claims.Add(new Claim(ClaimTypes.Role, role));

            var accessExpires = now.AddDays(_settings.AccessTokenDays);
            var handler = new JsonWebTokenHandler();

            var accessToken = handler.CreateToken(new SecurityTokenDescriptor
            {
                Issuer = _settings.Issuer,
                Audience = _settings.Audience,
                Subject = new ClaimsIdentity(claims),
                IssuedAt = now,
                NotBefore = now,
                Expires = accessExpires,
                SigningCredentials = _keys.SigningCredentials,
            });

            // Build the principal for the current request by reading the token back, so its claims (issuer, "iat")
            // match exactly what the JWT handler produces on later requests. Anti-forgery tokens depend on that.
            var validated = await handler.ValidateTokenAsync(accessToken, _keys.ValidationParameters);
            if (!validated.IsValid)
                throw new InvalidOperationException("Freshly issued access token failed validation.", validated.Exception);

            var refreshToken = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(64));
            var row = new RefreshToken
            {
                UserId = user.Id,
                TokenHash = Hash(refreshToken),
                CreatedAt = now,
                ExpiresAt = now.AddDays(_settings.RefreshTokenDays),
            };
            _db.RefreshTokens.Add(row);

            var pair = new TokenPair(accessToken, accessExpires, refreshToken, row.ExpiresAt, new ClaimsPrincipal(validated.ClaimsIdentity));
            return (pair, row);
        }

        private static string Hash(string token) =>
            Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }
}
