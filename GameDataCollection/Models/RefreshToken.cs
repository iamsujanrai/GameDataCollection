using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace GameDataCollection.Models
{
    /// <summary>
    /// A refresh token handed to one logged-in browser/device. Only a SHA-256 hash of the token is
    /// stored, so a leaked database can't be used to log in. Each refresh replaces the row with a new one.
    /// </summary>
    public class RefreshToken
    {
        public long Id { get; set; }

        [Required]
        public string UserId { get; set; } = string.Empty;

        /// <summary>Base64 SHA-256 of the token value.</summary>
        [Required, MaxLength(64)]
        public string TokenHash { get; set; } = string.Empty;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime ExpiresAt { get; set; }

        public DateTime? RevokedAt { get; set; }

        /// <summary>Hash of the token that replaced this one; null when revoked by logout or a password change.</summary>
        [MaxLength(64)]
        public string? ReplacedByTokenHash { get; set; }

        [ForeignKey(nameof(UserId))]
        public virtual User? User { get; set; }
    }
}
