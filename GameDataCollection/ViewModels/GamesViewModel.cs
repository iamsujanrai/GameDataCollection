using GameDataCollection.Models;

namespace GameDataCollection.ViewModels
{
    /// <summary>What the Games pages need: balance, current settings and, per page, a little extra.</summary>
    public class GamesViewModel
    {
        public int Balance { get; set; }
        public MiniGameSettings Settings { get; set; } = new();

        /// <summary>Hi-Lo or Memory game still in progress, to carry on with (serialized to the page).</summary>
        public object? ActiveRound { get; set; }

        public List<PointTransaction> Recent { get; set; } = new();
        public List<ShopItem> ShopItems { get; set; } = new();
        public List<ShopOrder> Orders { get; set; } = new();
    }

    public class CoinFlipRequest
    {
        public string Side { get; set; } = "";
        public int Bet { get; set; }
    }

    public class BetRequest
    {
        public int Bet { get; set; }
    }

    public class HiLoGuessRequest
    {
        public Guid RoundId { get; set; }
        public bool Higher { get; set; }
    }

    public class RoundRequest
    {
        public Guid RoundId { get; set; }
    }

    public class MemoryFlipRequest
    {
        public Guid RoundId { get; set; }
        public int Index { get; set; }
    }

    public class ShopBuyRequest
    {
        public int ItemId { get; set; }
    }
}
