using System.ComponentModel.DataAnnotations;

namespace GameDataCollection.ViewModels
{
    /// <summary>Username, full name and email: the user's one-time edit (Profile) or the admin's edit (User List).</summary>
    public class EditDetailsViewModel
    {
        /// <summary>Admin edit: whose details. Ignored on the user's own page.</summary>
        public string? UserId { get; set; }

        [Display(Name = "Username")]
        public string? Username { get; set; }

        [Display(Name = "Full name")]
        public string? FullName { get; set; }

        [Display(Name = "Email")]
        public string? Email { get; set; }

        /// <summary>Only asked when the account has no password yet (a guest from "Chat with us").</summary>
        [DataType(DataType.Password)]
        public string? Password { get; set; }

        [DataType(DataType.Password)]
        [Display(Name = "Confirm password")]
        public string? ConfirmPassword { get; set; }

        // For the page
        public bool NeedsPassword { get; set; }
        public bool IsGuest { get; set; }
    }
}
