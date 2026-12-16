using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using GameDataCollection.Models;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace GameDataCollection.Auth
{
    /// <summary>
    /// Holds the key that signs and checks JWTs. It comes from Jwt:Key when set; otherwise it is generated
    /// once and kept in App_Data/jwt-signing-key.txt (deploys skip App_Data, so tokens survive a deploy).
    /// </summary>
    public class JwtKeyProvider
    {
        private readonly JwtSettings _settings;

        public JwtKeyProvider(IOptions<JwtSettings> settings, IWebHostEnvironment env)
        {
            _settings = settings.Value;
            SigningKey = new SymmetricSecurityKey(LoadKey(_settings, env));
        }

        public SymmetricSecurityKey SigningKey { get; }

        public SigningCredentials SigningCredentials => new(SigningKey, SecurityAlgorithms.HmacSha256);

        public TokenValidationParameters ValidationParameters => new()
        {
            ValidateIssuer = true,
            ValidIssuer = _settings.Issuer,
            ValidateAudience = true,
            ValidAudience = _settings.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = SigningKey,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(2),
            // Tokens carry the full ClaimTypes URIs, so User.IsInRole / ClaimTypes.NameIdentifier work as before
            NameClaimType = ClaimTypes.Name,
            RoleClaimType = ClaimTypes.Role,
        };

        private static byte[] LoadKey(JwtSettings settings, IWebHostEnvironment env)
        {
            if (!string.IsNullOrWhiteSpace(settings.Key))
            {
                var configured = Encoding.UTF8.GetBytes(settings.Key);
                if (configured.Length < 32)
                    throw new InvalidOperationException("Jwt:Key must be at least 32 characters long.");
                return configured;
            }

            var path = Path.Combine(env.ContentRootPath, "App_Data", "jwt-signing-key.txt");
            if (File.Exists(path))
            {
                var saved = Convert.FromBase64String(File.ReadAllText(path).Trim());
                if (saved.Length >= 32) return saved;
            }

            var key = RandomNumberGenerator.GetBytes(64);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, Convert.ToBase64String(key));
            return key;
        }
    }
}
