using System.ComponentModel.DataAnnotations;

namespace GameDataCollection.Models
{
    /// <summary>
    /// A user's username in one game (e.g. their Juwa username). Set by the admin only,
    /// from the admin chat's "Games" button or Admin → User List. One per user per game.
    /// </summary>
    public class UserGameAccount
    {
        public long Id { get; set; }

        [Required, MaxLength(450)]
        public string UserId { get; set; } = string.Empty;

        public long GameId { get; set; }

        [Required, MaxLength(100)]
        public string Username { get; set; } = string.Empty;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        [MaxLength(450)]
        public string? UpdatedById { get; set; }
    }
}
