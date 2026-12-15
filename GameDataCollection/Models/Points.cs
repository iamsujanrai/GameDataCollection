using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace GameDataCollection.Models
{
    /// <summary>A user's current points. One row per user, made the first time they get points.</summary>
    public class PointBalance
    {
        [Key]
        public string UserId { get; set; } = string.Empty;

        public int Balance { get; set; }

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        [ForeignKey(nameof(UserId))]
        public virtual User? User { get; set; }
    }

    /// <summary>Every change to a balance: + for points in, − for points out.</summary>
    public class PointTransaction
    {
        public long Id { get; set; }

        [Required]
        public string UserId { get; set; } = string.Empty;

        public int Amount { get; set; }
        public int BalanceAfter { get; set; }

        /// <summary>One of <see cref="PointSources"/>.</summary>
        [Required, MaxLength(32)]
        public string Source { get; set; } = string.Empty;

        [MaxLength(200)]
        public string? Note { get; set; }

        /// <summary>The game round or shop order this came from, if any.</summary>
        [MaxLength(64)]
        public string? RefId { get; set; }

        public string? AdminId { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [ForeignKey(nameof(UserId))]
        public virtual User? User { get; set; }
    }

    public static class PointSources
    {
        public const string AdminGrant = "AdminGrant";
        public const string AdminDeduct = "AdminDeduct";
        public const string SpinPrize = "SpinPrize";
        public const string Scratch = "Scratch";
        public const string CoinFlip = "CoinFlip";
        public const string HiLo = "HiLo";
        public const string Memory = "Memory";
        public const string Shop = "Shop";
        public const string ShopRefund = "ShopRefund";

        /// <summary>Friendly name for lists and the admin ledger.</summary>
        public static string Describe(string source) => source switch
        {
            AdminGrant => "Gift from admin",
            AdminDeduct => "Removed by admin",
            SpinPrize => "Wheel prize",
            Scratch => "Scratch card",
            CoinFlip => "Coin flip",
            HiLo => "Hi-Lo",
            Memory => "Memory match",
            Shop => "Shop",
            ShopRefund => "Shop refund",
            _ => source
        };
    }
}
