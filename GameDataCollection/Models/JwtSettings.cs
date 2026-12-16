namespace GameDataCollection.Models
{
    /// <summary>Settings from the "Jwt" config section. Every value has a default, so the section is optional.</summary>
    public class JwtSettings
    {
        public string Issuer { get; set; } = "GameDataCollection";

        public string Audience { get; set; } = "GameDataCollection";

        /// <summary>
        /// HMAC signing key (at least 32 characters). When empty, a random key is generated once and kept in
        /// App_Data/jwt-signing-key.txt, so deploys that skip App_Data keep everyone logged in.
        /// </summary>
        public string? Key { get; set; }

        /// <summary>How long an access token (JWT) is valid.</summary>
        public int AccessTokenDays { get; set; } = 30;

        /// <summary>How long a refresh token is valid. Each refresh issues a new one with a fresh lifetime.</summary>
        public int RefreshTokenDays { get; set; } = 30;

        /// <summary>Once a token is this old, the next request swaps it for a new pair.</summary>
        public int RefreshAfterHours { get; set; } = 24;
    }
}
