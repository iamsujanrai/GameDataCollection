using System.ComponentModel.DataAnnotations;
using GameDataCollection.Models;

namespace GameDataCollection.ViewModels
{
    public class GrantPointsViewModel
    {
        [Required]
        [Display(Name = "User")]
        public string UserId { get; set; } = string.Empty;

        [Required]
        [Range(-1_000_000, 1_000_000, ErrorMessage = "Enter between -1,000,000 and 1,000,000.")]
        [Display(Name = "Points")]
        public int Amount { get; set; } = 100;

        [MaxLength(200)]
        [Display(Name = "Note (optional)")]
        public string? Note { get; set; }

        public List<User> Users { get; set; } = new();
    }

    public class PointsLedgerViewModel
    {
        public List<PointTransaction> Transactions { get; set; } = new();
        public Dictionary<string, User> Users { get; set; } = new();
        public string? UserId { get; set; }
        public List<User> AllUsers { get; set; } = new();
        public int TotalPoints { get; set; }
        public int PlayersWithPoints { get; set; }
    }

    public class MiniGameSettingsViewModel : IValidatableObject
    {
        [Display(Name = "Scratch card open")] public bool ScratchEnabled { get; set; }
        [Range(1, 100000)] [Display(Name = "Card cost (points)")] public int ScratchCost { get; set; }
        [Range(0, 100)] [Display(Name = "Win chance (%)")] public int ScratchWinChancePercent { get; set; }

        [Display(Name = "Coin flip open")] public bool CoinFlipEnabled { get; set; }
        [Range(1, 1000000)] [Display(Name = "Min bet")] public int CoinFlipMinBet { get; set; }
        [Range(1, 1000000)] [Display(Name = "Max bet")] public int CoinFlipMaxBet { get; set; }
        [Range(typeof(decimal), "1", "10")] [Display(Name = "Win pays (× bet)")] public decimal CoinFlipPayoutMultiplier { get; set; }

        [Display(Name = "Hi-Lo open")] public bool HiLoEnabled { get; set; }
        [Range(1, 1000000)] [Display(Name = "Min bet")] public int HiLoMinBet { get; set; }
        [Range(1, 1000000)] [Display(Name = "Max bet")] public int HiLoMaxBet { get; set; }
        [Range(1, 50)] [Display(Name = "House edge per guess (%)")] public int HiLoHouseEdgePercent { get; set; }
        [Range(1, 50)] [Display(Name = "Max right guesses (auto cash out)")] public int HiLoMaxSteps { get; set; }

        [Display(Name = "Memory match open")] public bool MemoryEnabled { get; set; }
        [Range(1, 100000)] [Display(Name = "Entry cost (points)")] public int MemoryCost { get; set; }
        [Range(15, 600)] [Display(Name = "Time limit (seconds)")] public int MemoryTimeLimitSeconds { get; set; }
        [Range(typeof(decimal), "0", "20")] [Display(Name = "0–4 misses pays (× cost)")] public decimal MemoryGreatMultiplier { get; set; }
        [Range(typeof(decimal), "0", "20")] [Display(Name = "5–8 misses pays (× cost)")] public decimal MemoryGoodMultiplier { get; set; }
        [Range(typeof(decimal), "0", "20")] [Display(Name = "9+ misses pays (× cost)")] public decimal MemoryFinishMultiplier { get; set; }

        [Display(Name = "Shop open")] public bool ShopEnabled { get; set; }

        /// <summary>Average a scratch card pays back for every point spent (2×/5×/20× at 60/30/10% of wins).</summary>
        public static decimal ScratchReturn(int chancePercent) => chancePercent / 100m * 4.7m;

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (CoinFlipMinBet > CoinFlipMaxBet)
                yield return new ValidationResult("Min bet can't be more than max bet.", new[] { nameof(CoinFlipMinBet) });
            if (HiLoMinBet > HiLoMaxBet)
                yield return new ValidationResult("Min bet can't be more than max bet.", new[] { nameof(HiLoMinBet) });
            if (ScratchReturn(ScratchWinChancePercent) >= 1)
                yield return new ValidationResult("At this win chance players win more points than they spend. Keep it at 21% or less.", new[] { nameof(ScratchWinChancePercent) });
            if (CoinFlipPayoutMultiplier >= 2)
                yield return new ValidationResult("A 50/50 flip paying 2× or more gives away points. Keep it below 2.", new[] { nameof(CoinFlipPayoutMultiplier) });
            if (!(MemoryGreatMultiplier >= MemoryGoodMultiplier && MemoryGoodMultiplier >= MemoryFinishMultiplier))
                yield return new ValidationResult("Fewer misses should pay at least as much as more misses.", new[] { nameof(MemoryGreatMultiplier) });
        }

        public static MiniGameSettingsViewModel From(MiniGameSettings s) => new()
        {
            ScratchEnabled = s.ScratchEnabled, ScratchCost = s.ScratchCost, ScratchWinChancePercent = s.ScratchWinChancePercent,
            CoinFlipEnabled = s.CoinFlipEnabled, CoinFlipMinBet = s.CoinFlipMinBet, CoinFlipMaxBet = s.CoinFlipMaxBet, CoinFlipPayoutMultiplier = s.CoinFlipPayoutMultiplier,
            HiLoEnabled = s.HiLoEnabled, HiLoMinBet = s.HiLoMinBet, HiLoMaxBet = s.HiLoMaxBet, HiLoHouseEdgePercent = s.HiLoHouseEdgePercent, HiLoMaxSteps = s.HiLoMaxSteps,
            MemoryEnabled = s.MemoryEnabled, MemoryCost = s.MemoryCost, MemoryTimeLimitSeconds = s.MemoryTimeLimitSeconds,
            MemoryGreatMultiplier = s.MemoryGreatMultiplier, MemoryGoodMultiplier = s.MemoryGoodMultiplier, MemoryFinishMultiplier = s.MemoryFinishMultiplier,
            ShopEnabled = s.ShopEnabled
        };

        public void CopyTo(MiniGameSettings s)
        {
            s.ScratchEnabled = ScratchEnabled; s.ScratchCost = ScratchCost; s.ScratchWinChancePercent = ScratchWinChancePercent;
            s.CoinFlipEnabled = CoinFlipEnabled; s.CoinFlipMinBet = CoinFlipMinBet; s.CoinFlipMaxBet = CoinFlipMaxBet; s.CoinFlipPayoutMultiplier = CoinFlipPayoutMultiplier;
            s.HiLoEnabled = HiLoEnabled; s.HiLoMinBet = HiLoMinBet; s.HiLoMaxBet = HiLoMaxBet; s.HiLoHouseEdgePercent = HiLoHouseEdgePercent; s.HiLoMaxSteps = HiLoMaxSteps;
            s.MemoryEnabled = MemoryEnabled; s.MemoryCost = MemoryCost; s.MemoryTimeLimitSeconds = MemoryTimeLimitSeconds;
            s.MemoryGreatMultiplier = MemoryGreatMultiplier; s.MemoryGoodMultiplier = MemoryGoodMultiplier; s.MemoryFinishMultiplier = MemoryFinishMultiplier;
            s.ShopEnabled = ShopEnabled;
        }
    }

    public class ShopItemViewModel : IValidatableObject
    {
        public int Id { get; set; }

        [Required, MaxLength(80)]
        [Display(Name = "Title")]
        public string Title { get; set; } = string.Empty;

        [MaxLength(300)]
        [Display(Name = "Description (optional)")]
        public string? Description { get; set; }

        [Range(1, 10_000_000)]
        [Display(Name = "Price (points)")]
        public int Cost { get; set; } = 100;

        [Required]
        [Display(Name = "Type")]
        public string Kind { get; set; } = ShopItemKinds.BonusSpins;

        [Range(1, 100)]
        [Display(Name = "Spins given")]
        public int? SpinCount { get; set; } = 1;

        [Range(0, 1_000_000)]
        [Display(Name = "Stock (leave empty for unlimited)")]
        public int? Stock { get; set; }

        [Display(Name = "Active (shown in the shop)")]
        public bool IsActive { get; set; } = true;

        [Display(Name = "Sort order")]
        public int SortOrder { get; set; }

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (Kind != ShopItemKinds.BonusSpins && Kind != ShopItemKinds.Custom)
                yield return new ValidationResult("Pick a type.", new[] { nameof(Kind) });
            if (Kind == ShopItemKinds.BonusSpins && (SpinCount ?? 0) < 1)
                yield return new ValidationResult("Enter how many spins this gives.", new[] { nameof(SpinCount) });
        }
    }
}
