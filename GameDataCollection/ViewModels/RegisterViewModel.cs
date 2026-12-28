using System.ComponentModel.DataAnnotations;

namespace GameDataCollection.ViewModels
{
    public class RegisterViewModel
    {
        [Required]
        [Display(Name = "Full Name")]
        public string FullName { get; set; }

        /// <summary>3–20 letters, numbers, _ or . — no spaces; unique (see Services/Usernames).</summary>
        [Required(ErrorMessage = "Choose a username.")]
        [StringLength(20, MinimumLength = 3, ErrorMessage = "Use 3–20 characters.")]
        [RegularExpression("^[A-Za-z0-9_.]+$", ErrorMessage = "Only letters, numbers, _ and . — no spaces.")]
        [Display(Name = "Username")]
        public string Username { get; set; }

        [Required]
        [EmailAddress]
        public string Email { get; set; }

        [Required]
        [StringLength(100)]
        [DataType(DataType.Password)]
        public string Password { get; set; }

        [Required]
        [Compare("Password", ErrorMessage = "Passwords do not match.")]
        [DataType(DataType.Password)]
        [Display(Name = "Confirm Password")]
        public string ConfirmPassword { get; set; }

        /// <summary>Optional: the referral code (or email) of the person who invited them.</summary>
        [StringLength(256)]
        [Display(Name = "Referral code")]
        public string? ReferralCode { get; set; }
    }
}
