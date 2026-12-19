using System.ComponentModel.DataAnnotations;

namespace GameDataCollection.Models
{
    /// <summary>
    /// A way to pay (Chime, Venmo, Cash App, …). When a user's chat message mentions one of its
    /// keywords, the chat automatically replies with its link/note and QR image.
    /// Set up by the admin on Admin → Payment Methods.
    /// </summary>
    public class PaymentMethod
    {
        public int Id { get; set; }

        [Required, MaxLength(50)]
        public string Name { get; set; } = string.Empty;

        /// <summary>Comma-separated words that trigger the reply, e.g. "cash app, cashapp". Case doesn't matter.</summary>
        [MaxLength(300)]
        public string? Keywords { get; set; }

        /// <summary>The account's tag/handle sent to the user, e.g. $AliyaLounge or @Aliya-Lounge.</summary>
        [MaxLength(100)]
        public string? TagName { get; set; }

        /// <summary>Payment link, e.g. https://cash.app/$AliyaLounge</summary>
        [MaxLength(500)]
        public string? Link { get; set; }

        /// <summary>Extra text sent with the link, e.g. "Add your username in the note".</summary>
        [MaxLength(500)]
        public string? Note { get; set; }

        /// <summary>/uploads/payments/{guid}.png, or null.</summary>
        [MaxLength(300)]
        public string? QrImagePath { get; set; }

        public bool IsActive { get; set; }

        public int SortOrder { get; set; }

        public DateTime? UpdatedAt { get; set; }
    }
}
