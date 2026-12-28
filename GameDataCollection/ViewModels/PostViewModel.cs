using GameDataCollection.Models;
using System.ComponentModel.DataAnnotations;

namespace GameDataCollection.ViewModels
{
    public class PostViewModel
    {
        public int Id { get; set; }

        public string Kind { get; set; } = Post.KindPost;

        [MaxLength(150, ErrorMessage = "Keep the title to 150 characters or fewer.")]
        public string? Title { get; set; }

        [MaxLength(4000, ErrorMessage = "Keep the text to 4,000 characters or fewer.")]
        public string? Body { get; set; }

        public IFormFile? Image { get; set; }

        /// <summary>The picture already on the post (edit only).</summary>
        public string? ImagePath { get; set; }

        public bool RemoveImage { get; set; }

        [Display(Name = "Pin to the top")]
        public bool IsPinned { get; set; }

        [Display(Name = "Active")]
        public bool IsActive { get; set; } = true;

        [Display(Name = "Show in banner")]
        public bool ShowInBanner { get; set; }

        /// <summary>New posts only: add it to everyone's Notifications tab and send a phone push.</summary>
        public bool Notify { get; set; }
    }
}
