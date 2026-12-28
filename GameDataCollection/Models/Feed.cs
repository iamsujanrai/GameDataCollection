using System.ComponentModel.DataAnnotations;

namespace GameDataCollection.Models
{
    /// <summary>A post the admin writes for the users' Home tab. An offer is a post shown with an "Offer" badge.</summary>
    public class Post
    {
        public const string KindPost = "Post";
        public const string KindOffer = "Offer";

        public int Id { get; set; }

        [Required, MaxLength(20)]
        public string Kind { get; set; } = KindPost;

        [MaxLength(150)]
        public string? Title { get; set; }

        [MaxLength(4000)]
        public string? Body { get; set; }

        /// <summary>/uploads/posts/{guid}.ext, or null.</summary>
        [MaxLength(300)]
        public string? ImagePath { get; set; }

        /// <summary>Pinned posts stay at the top of the Home tab.</summary>
        public bool IsPinned { get; set; }

        /// <summary>Hidden posts stay saved (admin can show them again) but users don't see them.</summary>
        public bool IsActive { get; set; } = true;

        /// <summary>Its picture (flyer) slides in the banner at the top of the login page's "Chat with us".</summary>
        public bool ShowInBanner { get; set; }

        [MaxLength(450)]
        public string? AuthorId { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAt { get; set; }

        public bool IsOffer => Kind == KindOffer;
    }

    /// <summary>
    /// One line in a user's Notifications tab. UserId null = for everyone (new offers and posts);
    /// otherwise for that user only (e.g. "Sam joined with your referral code").
    /// </summary>
    public class Notification
    {
        public const string KindReferral = "Referral";
        public const string KindOffer = "Offer";
        public const string KindPost = "Post";
        public const string KindSpin = "Spin";

        public long Id { get; set; }

        [MaxLength(450)]
        public string? UserId { get; set; }

        [Required, MaxLength(20)]
        public string Kind { get; set; } = KindPost;

        [Required, MaxLength(150)]
        public string Title { get; set; } = string.Empty;

        [MaxLength(300)]
        public string? Body { get; set; }

        /// <summary>Where tapping it goes, e.g. /Feed#post-12 or /Profile/Index#referred.</summary>
        [MaxLength(300)]
        public string? Url { get; set; }

        /// <summary>The post it announces, so deleting the post removes it too.</summary>
        public int? PostId { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
