using System.ComponentModel.DataAnnotations;

namespace GameDataCollection.ViewModels
{
    public class PaymentMethodViewModel
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Give it a name, e.g. Chime."), StringLength(50)]
        public string Name { get; set; } = string.Empty;

        [StringLength(300)]
        [Display(Name = "Words that trigger the reply")]
        public string? Keywords { get; set; }

        [StringLength(100)]
        [Display(Name = "Tag name")]
        public string? TagName { get; set; }

        [StringLength(500)]
        public string? Link { get; set; }

        [StringLength(500)]
        public string? Note { get; set; }

        [Display(Name = "QR code image")]
        public IFormFile? Qr { get; set; }

        public string? QrImagePath { get; set; }
        public bool RemoveQr { get; set; }

        public bool IsActive { get; set; }

        [Range(0, 999)]
        [Display(Name = "Order")]
        public int SortOrder { get; set; }
    }
}
