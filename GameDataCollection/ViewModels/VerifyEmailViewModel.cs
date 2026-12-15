using System.ComponentModel.DataAnnotations;

namespace GameDataCollection.ViewModels
{
    /// <summary>The "Verify your email" step after sign-up: the 6-digit code sent by email.</summary>
    public class VerifyEmailViewModel
    {
        [Required]
        public string Email { get; set; } = "";

        [Required(ErrorMessage = "Enter the 6-digit code.")]
        [RegularExpression(@"^\s*\d{3}\s?\d{3}\s*$", ErrorMessage = "The code is 6 digits.")]
        public string? Code { get; set; }

        /// <summary>Seconds until "Send a new code" is allowed again (display only).</summary>
        public int ResendInSeconds { get; set; }
    }
}
