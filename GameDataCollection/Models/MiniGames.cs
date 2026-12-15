using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace GameDataCollection.Models
{
    public static class MiniGameNames
    {
        public const string Scratch = "Scratch";
        public const string CoinFlip = "CoinFlip";
        public const string HiLo = "HiLo";
        public const string Memory = "Memory";
    }

    public static class RoundStatus
    {
        public const string Active = "Active";
        public const string Won = "Won";
        public const string Lost = "Lost";
        public const string CashedOut = "CashedOut";
        public const string Expired = "Expired";
    }

    /// <summary>
    /// One play of a mini game. Hi-Lo and Memory keep their live state (cards, layout) here on the
    /// server, so the browser only ever sees what has been revealed.
    /// </summary>
    public class MiniGameRound
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required]
        public string UserId { get; set; } = string.Empty;

        [Required, MaxLength(16)]
        public string Game { get; set; } = string.Empty;

        public int Stake { get; set; }
        public int Payout { get; set; }

        [Required, MaxLength(16)]
        public string Status { get; set; } = RoundStatus.Active;

        public string? StateJson { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? FinishedAt { get; set; }

        /// <summary>Stops two taps at once (e.g. a double-clicked Cash out) from both changing the round.</summary>
        [Timestamp]
        public byte[]? RowVersion { get; set; }

        [ForeignKey(nameof(UserId))]
        public virtual User? User { get; set; }
    }

    /// <summary>Costs, bet limits and odds for the mini games. A single row, edited from Admin → Mini Game Settings.</summary>
    public class MiniGameSettings
    {
        public int Id { get; set; }

        // Scratch card: pay the cost, win chance %, then a prize of 2× / 5× / 20× the cost (60/30/10% of wins)
        public bool ScratchEnabled { get; set; } = true;
        public int ScratchCost { get; set; } = 10;
        public int ScratchWinChancePercent { get; set; } = 18;

        // Coin flip: 50/50, a win pays bet × multiplier
        public bool CoinFlipEnabled { get; set; } = true;
        public int CoinFlipMinBet { get; set; } = 5;
        public int CoinFlipMaxBet { get; set; } = 500;
        [Column(TypeName = "decimal(5,2)")]
        public decimal CoinFlipPayoutMultiplier { get; set; } = 1.90m;

        // Hi-Lo: each right guess multiplies the pot by (1 − edge) / chance of that guess
        public bool HiLoEnabled { get; set; } = true;
        public int HiLoMinBet { get; set; } = 5;
        public int HiLoMaxBet { get; set; } = 500;
        public int HiLoHouseEdgePercent { get; set; } = 5;
        public int HiLoMaxSteps { get; set; } = 10;

        // Memory match: pay to play, find all 6 pairs in time; fewer misses pays more.
        // It's a skill game, so keep the top reward modest or good players can farm points.
        public bool MemoryEnabled { get; set; } = true;
        public int MemoryCost { get; set; } = 20;
        public int MemoryTimeLimitSeconds { get; set; } = 90;
        [Column(TypeName = "decimal(5,2)")]
        public decimal MemoryGreatMultiplier { get; set; } = 2.0m;   // 0–4 misses
        [Column(TypeName = "decimal(5,2)")]
        public decimal MemoryGoodMultiplier { get; set; } = 1.2m;    // 5–8 misses
        [Column(TypeName = "decimal(5,2)")]
        public decimal MemoryFinishMultiplier { get; set; } = 0.5m;  // 9+ misses

        public bool ShopEnabled { get; set; } = true;
    }

    public static class ShopItemKinds
    {
        /// <summary>Adds bonus spins straight away.</summary>
        public const string BonusSpins = "BonusSpins";
        /// <summary>Anything else; makes an order an admin fulfills or refunds.</summary>
        public const string Custom = "Custom";
    }

    public class ShopItem
    {
        public int Id { get; set; }

        [Required, MaxLength(80)]
        public string Title { get; set; } = string.Empty;

        [MaxLength(300)]
        public string? Description { get; set; }

        public int Cost { get; set; }

        [Required, MaxLength(16)]
        public string Kind { get; set; } = ShopItemKinds.BonusSpins;

        /// <summary>Spins given by a BonusSpins item.</summary>
        public int? SpinCount { get; set; }

        /// <summary>How many are left; null means unlimited.</summary>
        public int? Stock { get; set; }

        public bool IsActive { get; set; } = true;
        public int SortOrder { get; set; }
    }

    public static class ShopOrderStatus
    {
        public const string Pending = "Pending";
        public const string Fulfilled = "Fulfilled";
        public const string Refunded = "Refunded";
    }

    public class ShopOrder
    {
        public long Id { get; set; }

        [Required]
        public string UserId { get; set; } = string.Empty;

        public int ShopItemId { get; set; }

        /// <summary>The item's title when bought, so renaming the item later doesn't change old orders.</summary>
        [Required, MaxLength(80)]
        public string Title { get; set; } = string.Empty;

        public int Cost { get; set; }

        [Required, MaxLength(16)]
        public string Status { get; set; } = ShopOrderStatus.Pending;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? ResolvedAt { get; set; }
        public string? ResolvedByAdminId { get; set; }

        [ForeignKey(nameof(UserId))]
        public virtual User? User { get; set; }

        [ForeignKey(nameof(ShopItemId))]
        public virtual ShopItem? Item { get; set; }
    }
}
