using System.Security.Cryptography;
using System.Text.Json;
using GameDataCollection.DbContext;
using GameDataCollection.Models;
using Microsoft.EntityFrameworkCore;

namespace GameDataCollection.Services
{
    /// <summary>A message the player should see, e.g. "Not enough points". Controllers return it as a 400.</summary>
    public class GameException : Exception
    {
        public GameException(string message) : base(message) { }
    }

    public interface IMiniGameService
    {
        Task<MiniGameSettings> GetSettingsAsync();

        Task<object> PlayScratchAsync(string userId);
        Task<object> PlayCoinFlipAsync(string userId, string side, int bet);

        Task<object?> GetActiveHiLoAsync(string userId);
        Task<object> StartHiLoAsync(string userId, int bet);
        Task<object> GuessHiLoAsync(string userId, Guid roundId, bool higher);
        Task<object> CashOutHiLoAsync(string userId, Guid roundId);

        Task<object?> GetActiveMemoryAsync(string userId);
        Task<object> StartMemoryAsync(string userId);
        Task<object> FlipMemoryAsync(string userId, Guid roundId, int index);
    }

    /// <summary>
    /// The mini games. Every result is decided here with a secure random number; the browser only shows it.
    /// Each play takes the stake and pays any win in one transaction, and is saved as a <see cref="MiniGameRound"/>.
    /// </summary>
    public class MiniGameService : IMiniGameService
    {
        private readonly UserDbContext _db;
        private readonly IPointsService _points;

        public MiniGameService(UserDbContext db, IPointsService points)
        {
            _db = db;
            _points = points;
        }

        public async Task<MiniGameSettings> GetSettingsAsync() =>
            await _db.MiniGameSettings.AsNoTracking().OrderBy(s => s.Id).FirstOrDefaultAsync() ?? new MiniGameSettings();

        // ── Shared ──────────────────────────────────────────────────────────

        private static int Roll(int exclusiveMax) => RandomNumberGenerator.GetInt32(exclusiveMax);

        private static int PayoutFor(int stake, decimal multiplier) => (int)Math.Floor(stake * multiplier);

        /// <summary>Takes the stake, saves the new round, and pays it if it's already settled with a win. Returns the balance.</summary>
        private async Task<int> SaveNewRoundAsync(MiniGameRound round, string source)
        {
            await using var tx = await _db.Database.BeginTransactionAsync();
            _db.MiniGameRounds.Add(round);
            var balance = await PointsLedger.ApplyAsync(_db, round.UserId, -round.Stake, source, null, round.Id.ToString());
            if (balance == null)
                throw new GameException("You don't have enough points.");
            if (round.Payout > 0)
                balance = await PointsLedger.ApplyAsync(_db, round.UserId, round.Payout, source, "Win", round.Id.ToString());
            await tx.CommitAsync();
            await _points.NotifyAsync(round.UserId, balance);
            return balance!.Value;
        }

        /// <summary>Saves a change to a live round, paying out if it just finished with a win. Returns the balance.</summary>
        private async Task<int> SaveRoundChangeAsync(MiniGameRound round, string source)
        {
            await using var tx = await _db.Database.BeginTransactionAsync();
            try
            {
                await _db.SaveChangesAsync();   // fails if another tap changed this round first
            }
            catch (DbUpdateConcurrencyException)
            {
                throw new GameException("That move was already made. Refresh to see the latest.");
            }
            int? balance = null;
            if (round.Status != RoundStatus.Active && round.Payout > 0)
                balance = await PointsLedger.ApplyAsync(_db, round.UserId, round.Payout, source, "Win", round.Id.ToString());
            await tx.CommitAsync();

            if (balance != null)
                await _points.NotifyAsync(round.UserId, balance);
            return balance ?? await _points.GetBalanceAsync(round.UserId);
        }

        private async Task<MiniGameRound> GetLiveRoundAsync(string userId, Guid roundId, string game)
        {
            var round = await _db.MiniGameRounds.FirstOrDefaultAsync(r => r.Id == roundId && r.UserId == userId && r.Game == game);
            if (round == null)
                throw new GameException("Game not found.");
            if (round.Status != RoundStatus.Active)
                throw new GameException("This game is already over.");
            return round;
        }

        private static void CheckBet(int bet, int min, int max)
        {
            if (bet < min || bet > max)
                throw new GameException($"Bet between {min} and {max} points.");
        }

        private static void Finish(MiniGameRound round, string status, int payout)
        {
            round.Status = status;
            round.Payout = payout;
            round.FinishedAt = DateTime.UtcNow;
        }

        // ── Scratch card ────────────────────────────────────────────────────

        // 3 of a kind wins. Index into these from the page: 0 🍒 2×, 1 🔔 5×, 2 💎 20×; 3+ only appear on losing cards.
        private static readonly (int Symbol, decimal Multiplier, int Weight)[] ScratchTiers =
        {
            (0, 2m, 60), (1, 5m, 30), (2, 20m, 10)
        };
        private const int ScratchSymbolCount = 6;

        public async Task<object> PlayScratchAsync(string userId)
        {
            var s = await GetSettingsAsync();
            if (!s.ScratchEnabled) throw new GameException("Scratch cards are closed right now.");

            int[] tiles;
            decimal multiplier = 0;
            if (Roll(100) < s.ScratchWinChancePercent)
            {
                int pick = Roll(ScratchTiers.Sum(t => t.Weight));
                var tier = ScratchTiers.First(t => (pick -= t.Weight) < 0);
                multiplier = tier.Multiplier;
                tiles = new[] { tier.Symbol, tier.Symbol, tier.Symbol };
            }
            else
            {
                // A losing card, often a near miss (two the same)
                int a = Roll(ScratchSymbolCount), b = Roll(ScratchSymbolCount), c;
                if (Roll(2) == 0) b = a;
                do c = Roll(ScratchSymbolCount); while (c == a && c == b);
                tiles = new[] { a, b, c };
                // Shuffle so the odd one out isn't always last
                for (int i = tiles.Length - 1; i > 0; i--) { int j = Roll(i + 1); (tiles[i], tiles[j]) = (tiles[j], tiles[i]); }
            }

            var round = new MiniGameRound
            {
                UserId = userId,
                Game = MiniGameNames.Scratch,
                Stake = s.ScratchCost,
                Payout = PayoutFor(s.ScratchCost, multiplier),
                StateJson = JsonSerializer.Serialize(tiles),
                FinishedAt = DateTime.UtcNow
            };
            round.Status = round.Payout > 0 ? RoundStatus.Won : RoundStatus.Lost;
            int balance = await SaveNewRoundAsync(round, PointSources.Scratch);

            return new { tiles, multiplier, payout = round.Payout, cost = round.Stake, balance };
        }

        // ── Coin flip ───────────────────────────────────────────────────────

        public async Task<object> PlayCoinFlipAsync(string userId, string side, int bet)
        {
            var s = await GetSettingsAsync();
            if (!s.CoinFlipEnabled) throw new GameException("Coin flip is closed right now.");
            side = (side ?? "").ToLowerInvariant();
            if (side != "heads" && side != "tails") throw new GameException("Pick heads or tails.");
            CheckBet(bet, s.CoinFlipMinBet, s.CoinFlipMaxBet);

            string landed = Roll(2) == 0 ? "heads" : "tails";
            bool won = landed == side;
            var round = new MiniGameRound
            {
                UserId = userId,
                Game = MiniGameNames.CoinFlip,
                Stake = bet,
                Payout = won ? PayoutFor(bet, s.CoinFlipPayoutMultiplier) : 0,
                Status = won ? RoundStatus.Won : RoundStatus.Lost,
                StateJson = JsonSerializer.Serialize(new { side, landed }),
                FinishedAt = DateTime.UtcNow
            };
            int balance = await SaveNewRoundAsync(round, PointSources.CoinFlip);

            return new { landed, won, payout = round.Payout, bet, balance };
        }

        // ── Hi-Lo ───────────────────────────────────────────────────────────
        // Cards are 1 (Ace, low) to 13 (King) from an endless deck. A tie is a push: the new card
        // becomes the current one and the pot stays the same.

        private class HiLoState
        {
            public int Card { get; set; }
            public int Suit { get; set; }
            public int Step { get; set; }
            public decimal Pot { get; set; }
            public List<int[]> History { get; set; } = new();   // [rank, suit] of every card dealt
        }

        /// <summary>What a right guess would multiply the pot by; null when that guess can't win.</summary>
        private static decimal? HiLoFactor(int card, bool higher, int edgePercent)
        {
            int winners = higher ? 13 - card : card - 1;
            if (winners == 0) return null;
            decimal chance = winners / 12m;   // 12 = every rank except a tie
            return Math.Round((1 - edgePercent / 100m) / chance, 2);
        }

        private object HiLoView(MiniGameRound round, HiLoState st, MiniGameSettings s, int balance, string? outcome = null) => new
        {
            roundId = round.Id,
            status = round.Status,
            outcome,                                  // "win", "lose", "push" after a guess
            card = new[] { st.Card, st.Suit },
            history = st.History,
            step = st.Step,
            maxSteps = s.HiLoMaxSteps,
            stake = round.Stake,
            pot = (int)Math.Floor(st.Pot),
            payout = round.Payout,
            higherFactor = HiLoFactor(st.Card, true, s.HiLoHouseEdgePercent),
            lowerFactor = HiLoFactor(st.Card, false, s.HiLoHouseEdgePercent),
            balance
        };

        public async Task<object?> GetActiveHiLoAsync(string userId)
        {
            var round = await _db.MiniGameRounds.AsNoTracking()
                .Where(r => r.UserId == userId && r.Game == MiniGameNames.HiLo && r.Status == RoundStatus.Active)
                .OrderByDescending(r => r.CreatedAt).FirstOrDefaultAsync();
            if (round == null) return null;
            var s = await GetSettingsAsync();
            return HiLoView(round, JsonSerializer.Deserialize<HiLoState>(round.StateJson!)!, s, await _points.GetBalanceAsync(userId));
        }

        public async Task<object> StartHiLoAsync(string userId, int bet)
        {
            var s = await GetSettingsAsync();
            if (!s.HiLoEnabled) throw new GameException("Hi-Lo is closed right now.");

            // One game at a time: carry on with the open one
            var open = await GetActiveHiLoAsync(userId);
            if (open != null) return open;

            CheckBet(bet, s.HiLoMinBet, s.HiLoMaxBet);
            var st = new HiLoState { Card = Roll(13) + 1, Suit = Roll(4), Pot = bet };
            st.History.Add(new[] { st.Card, st.Suit });
            var round = new MiniGameRound
            {
                UserId = userId,
                Game = MiniGameNames.HiLo,
                Stake = bet,
                StateJson = JsonSerializer.Serialize(st)
            };
            int balance = await SaveNewRoundAsync(round, PointSources.HiLo);
            return HiLoView(round, st, s, balance);
        }

        public async Task<object> GuessHiLoAsync(string userId, Guid roundId, bool higher)
        {
            var s = await GetSettingsAsync();
            var round = await GetLiveRoundAsync(userId, roundId, MiniGameNames.HiLo);
            var st = JsonSerializer.Deserialize<HiLoState>(round.StateJson!)!;

            var factor = HiLoFactor(st.Card, higher, s.HiLoHouseEdgePercent)
                ?? throw new GameException(higher ? "Nothing is higher than a King." : "Nothing is lower than an Ace.");

            int next = Roll(13) + 1;
            int prev = st.Card;
            st.Card = next;
            st.Suit = Roll(4);
            st.History.Add(new[] { st.Card, st.Suit });

            string outcome;
            if (next == prev)
            {
                outcome = "push";
            }
            else if (higher ? next > prev : next < prev)
            {
                outcome = "win";
                st.Pot *= factor;
                st.Step++;
                if (st.Step >= s.HiLoMaxSteps)
                    Finish(round, RoundStatus.Won, (int)Math.Floor(st.Pot));   // top of the ladder: paid automatically
            }
            else
            {
                outcome = "lose";
                Finish(round, RoundStatus.Lost, 0);
            }

            round.StateJson = JsonSerializer.Serialize(st);
            int balance = await SaveRoundChangeAsync(round, PointSources.HiLo);
            return HiLoView(round, st, s, balance, outcome);
        }

        public async Task<object> CashOutHiLoAsync(string userId, Guid roundId)
        {
            var s = await GetSettingsAsync();
            var round = await GetLiveRoundAsync(userId, roundId, MiniGameNames.HiLo);
            var st = JsonSerializer.Deserialize<HiLoState>(round.StateJson!)!;
            if (st.Step == 0)
                throw new GameException("Make at least one right guess before cashing out.");

            Finish(round, RoundStatus.CashedOut, (int)Math.Floor(st.Pot));
            int balance = await SaveRoundChangeAsync(round, PointSources.HiLo);
            return HiLoView(round, st, s, balance, "cashout");
        }

        // ── Memory match ────────────────────────────────────────────────────
        // 6 pairs on 12 cards. The layout stays here; each flip reveals one card.

        private const int MemoryPairs = 6;

        private class MemoryState
        {
            public int[] Layout { get; set; } = Array.Empty<int>();
            public bool[] Matched { get; set; } = Array.Empty<bool>();
            public int? Open { get; set; }
            public int Misses { get; set; }
            public int Pairs { get; set; }
            public DateTime Deadline { get; set; }
        }

        private static (decimal Multiplier, string Tier) MemoryTier(MiniGameSettings s, int misses) =>
            misses <= 4 ? (s.MemoryGreatMultiplier, "great")
            : misses <= 8 ? (s.MemoryGoodMultiplier, "good")
            : (s.MemoryFinishMultiplier, "finished");

        private object MemoryView(MiniGameRound round, MemoryState st, MiniGameSettings s, int balance, object? flip = null)
        {
            // Only cards that are matched (or the one waiting for its pair) are shown
            var shown = st.Layout.Select((sym, i) => st.Matched[i] || st.Open == i ? sym : -1).ToArray();
            return new
            {
                roundId = round.Id,
                status = round.Status,
                cards = shown,
                open = st.Open,
                misses = st.Misses,
                pairs = st.Pairs,
                totalPairs = MemoryPairs,
                secondsLeft = round.Status == RoundStatus.Active ? Math.Max(0, (int)Math.Ceiling((st.Deadline - DateTime.UtcNow).TotalSeconds)) : 0,
                cost = round.Stake,
                payout = round.Payout,
                tier = round.Status == RoundStatus.Won ? MemoryTier(s, st.Misses).Tier : null,
                flip,
                balance
            };
        }

        /// <summary>Marks the round lost if its time is up. True when it just ran out.</summary>
        private static bool ExpireIfLate(MiniGameRound round, MemoryState st)
        {
            if (round.Status != RoundStatus.Active || DateTime.UtcNow <= st.Deadline) return false;
            Finish(round, RoundStatus.Expired, 0);
            return true;
        }

        public async Task<object?> GetActiveMemoryAsync(string userId)
        {
            var round = await _db.MiniGameRounds
                .Where(r => r.UserId == userId && r.Game == MiniGameNames.Memory && r.Status == RoundStatus.Active)
                .OrderByDescending(r => r.CreatedAt).FirstOrDefaultAsync();
            if (round == null) return null;

            var s = await GetSettingsAsync();
            var st = JsonSerializer.Deserialize<MemoryState>(round.StateJson!)!;
            if (ExpireIfLate(round, st))
            {
                try { await _db.SaveChangesAsync(); } catch (DbUpdateConcurrencyException) { }
                return null;
            }
            return MemoryView(round, st, s, await _points.GetBalanceAsync(userId));
        }

        public async Task<object> StartMemoryAsync(string userId)
        {
            var s = await GetSettingsAsync();
            if (!s.MemoryEnabled) throw new GameException("Memory match is closed right now.");

            var open = await GetActiveMemoryAsync(userId);
            if (open != null) return open;

            var layout = Enumerable.Range(0, MemoryPairs).SelectMany(i => new[] { i, i }).ToArray();
            for (int i = layout.Length - 1; i > 0; i--) { int j = Roll(i + 1); (layout[i], layout[j]) = (layout[j], layout[i]); }

            var st = new MemoryState
            {
                Layout = layout,
                Matched = new bool[layout.Length],
                // A couple of seconds' grace for the page to load the board
                Deadline = DateTime.UtcNow.AddSeconds(s.MemoryTimeLimitSeconds + 2)
            };
            var round = new MiniGameRound
            {
                UserId = userId,
                Game = MiniGameNames.Memory,
                Stake = s.MemoryCost,
                StateJson = JsonSerializer.Serialize(st)
            };
            int balance = await SaveNewRoundAsync(round, PointSources.Memory);
            return MemoryView(round, st, s, balance);
        }

        public async Task<object> FlipMemoryAsync(string userId, Guid roundId, int index)
        {
            var s = await GetSettingsAsync();
            var round = await GetLiveRoundAsync(userId, roundId, MiniGameNames.Memory);
            var st = JsonSerializer.Deserialize<MemoryState>(round.StateJson!)!;

            if (ExpireIfLate(round, st))
            {
                round.StateJson = JsonSerializer.Serialize(st);
                int b = await SaveRoundChangeAsync(round, PointSources.Memory);
                return MemoryView(round, st, s, b);
            }
            if (index < 0 || index >= st.Layout.Length || st.Matched[index] || st.Open == index)
                throw new GameException("Pick another card.");

            object flip;
            if (st.Open == null)
            {
                st.Open = index;
                flip = new { index, symbol = st.Layout[index] };
            }
            else
            {
                int first = st.Open.Value;
                bool match = st.Layout[first] == st.Layout[index];
                if (match)
                {
                    st.Matched[first] = st.Matched[index] = true;
                    st.Pairs++;
                }
                else
                {
                    st.Misses++;
                }
                st.Open = null;
                flip = new { index, symbol = st.Layout[index], other = first, otherSymbol = st.Layout[first], match };

                if (st.Pairs == MemoryPairs)
                    Finish(round, RoundStatus.Won, PayoutFor(round.Stake, MemoryTier(s, st.Misses).Multiplier));
            }

            round.StateJson = JsonSerializer.Serialize(st);
            int balance = await SaveRoundChangeAsync(round, PointSources.Memory);
            return MemoryView(round, st, s, balance, flip);
        }
    }
}
