using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace GameDataCollection.Models
{
    public class SpinPrize
    {
        public int Id { get; set; }

        [Required]
        public string Label { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal Amount { get; set; }

        /// <summary>Points added to the winner's balance (0 = none).</summary>
        public int Points { get; set; }

        /// <summary>Free spins given straight away when this slice is hit (e.g. "Try Again" = 1). 0 = none.</summary>
        public int BonusSpins { get; set; }

        /// <summary>Rules popup on the Spin page: the least / most a user can cash out from this prize (null = not shown).</summary>
        [Column(TypeName = "decimal(18,2)")]
        public decimal? MinCashout { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal? MaxCashout { get; set; }

        public int Weight { get; set; } = 10;
        public int SortOrder { get; set; }
        public bool IsActive { get; set; } = true;
    }
}
