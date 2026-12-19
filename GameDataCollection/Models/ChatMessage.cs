using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace GameDataCollection.Models
{
    public class ChatMessage
    {
        public long Id { get; set; }

        [Required]
        public string SenderId { get; set; }

        [Required]
        public string ReceiverId { get; set; }

        public string? Message { get; set; }

        public string? ImagePath { get; set; }

        public DateTime SentAt { get; set; } = DateTime.UtcNow;

        public bool IsRead { get; set; }

        /// <summary>The message this one replies to (same conversation), if any. No foreign key.</summary>
        public long? ReplyToId { get; set; }

        /// <summary>When the admin last edited this message; the old text is kept in ChatMessageEdits.</summary>
        public DateTime? EditedAt { get; set; }

        /// <summary>Sent automatically (payment-method reply), not typed by the admin.</summary>
        public bool IsAutoReply { get; set; }

        [ForeignKey(nameof(SenderId))]
        public virtual User? Sender { get; set; }

        [ForeignKey(nameof(ReceiverId))]
        public virtual User? Receiver { get; set; }
    }
}
