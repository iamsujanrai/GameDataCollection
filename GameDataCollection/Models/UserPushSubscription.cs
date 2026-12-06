using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace GameDataCollection.Models
{
    /// <summary>A browser/phone that asked for push notifications for a user's chat messages.</summary>
    public class UserPushSubscription
    {
        public long Id { get; set; }

        [Required]
        public string UserId { get; set; } = string.Empty;

        /// <summary>The push service URL for this browser. Unique per browser install.</summary>
        [Required, MaxLength(2048)]
        public string Endpoint { get; set; } = string.Empty;

        [Required, MaxLength(256)]
        public string P256dh { get; set; } = string.Empty;

        [Required, MaxLength(256)]
        public string Auth { get; set; } = string.Empty;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [ForeignKey(nameof(UserId))]
        public virtual User? User { get; set; }
    }
}
