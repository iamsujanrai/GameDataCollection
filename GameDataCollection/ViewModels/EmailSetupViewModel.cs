using System.ComponentModel.DataAnnotations;

namespace GameDataCollection.ViewModels
{
    /// <summary>Add / edit one address on the email list (who gets the daily report email).</summary>
    public class EmailSetupViewModel
    {
        public long Id { get; set; }

        [Required(ErrorMessage = "Enter an email address.")]
        [EmailAddress(ErrorMessage = "Enter a valid email address.")]
        [StringLength(256)]
        [Display(Name = "Email address")]
        public string? MemberEmail { get; set; }

        [Display(Name = "Active (receives the daily report)")]
        public bool IsActive { get; set; } = true;
    }
}
