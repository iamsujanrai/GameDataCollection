using System.ComponentModel.DataAnnotations;

namespace GameDataCollection.Models
{
    /// <summary>
    /// Log of an edit to a chat message: the text it had before the edit and when it was changed.
    /// The chat shows "Edited" under the message; the admin can see every earlier version.
    /// </summary>
    public class ChatMessageEdit
    {
        public long Id { get; set; }

        public long MessageId { get; set; }

        /// <summary>The message's text before this edit.</summary>
        public string? OldMessage { get; set; }

        public DateTime EditedAt { get; set; } = DateTime.UtcNow;

        [MaxLength(450)]
        public string? EditedById { get; set; }
    }
}
