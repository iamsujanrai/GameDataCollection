using GameDataCollection.DbContext;
using GameDataCollection.Hubs;
using GameDataCollection.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace GameDataCollection.Services
{
    /// <summary>
    /// The one place points are added or taken. A balance can never go below zero: the change is a single
    /// conditional UPDATE, so two taps or two tabs at once can't spend the same points twice.
    /// </summary>
    public static class PointsLedger
    {
        /// <summary>
        /// Adds <paramref name="amount"/> (negative to take) and writes the ledger row, saving any other pending
        /// changes on <paramref name="db"/> with it. Returns the new balance, or null when there aren't enough points.
        /// Run it inside a transaction on <paramref name="db"/> when it's part of something bigger.
        /// </summary>
        public static async Task<int?> ApplyAsync(UserDbContext db, string userId, int amount, string source,
            string? note = null, string? refId = null, string? adminId = null)
        {
            // Make the balance row if this is the user's first time (locked, so two at once can't both insert)
            await db.Database.ExecuteSqlInterpolatedAsync($@"
IF NOT EXISTS (SELECT 1 FROM PointBalances WITH (UPDLOCK, HOLDLOCK) WHERE UserId = {userId})
    INSERT INTO PointBalances (UserId, Balance, UpdatedAt) VALUES ({userId}, 0, SYSUTCDATETIME())");

            var now = DateTime.UtcNow;
            int rows = await db.PointBalances
                .Where(b => b.UserId == userId && b.Balance + amount >= 0)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(b => b.Balance, b => b.Balance + amount)
                    .SetProperty(b => b.UpdatedAt, now));
            if (rows == 0)
                return null;

            int balance = await db.PointBalances.Where(b => b.UserId == userId).Select(b => b.Balance).FirstAsync();

            db.PointTransactions.Add(new PointTransaction
            {
                UserId = userId,
                Amount = amount,
                BalanceAfter = balance,
                Source = source,
                Note = note?.Length > 200 ? note[..200] : note,
                RefId = refId,
                AdminId = adminId,
                CreatedAt = now
            });
            await db.SaveChangesAsync();
            return balance;
        }
    }

    public interface IPointsService
    {
        Task<int> GetBalanceAsync(string userId);
        Task<Dictionary<string, int>> GetBalancesAsync(IEnumerable<string> userIds);
        Task<List<PointTransaction>> GetRecentAsync(string userId, int take = 10);

        /// <summary>Adds points; returns the new balance.</summary>
        Task<int> CreditAsync(string userId, int amount, string source, string? note = null, string? refId = null, string? adminId = null);

        /// <summary>Admin add (+) or remove (−). Null when removing more than the user has.</summary>
        Task<int?> AdjustByAdminAsync(string userId, int amount, string? note, string adminId);

        /// <summary>Tells the user's open pages their balance changed.</summary>
        Task NotifyAsync(string userId, int? balance = null);
    }

    public class PointsService : IPointsService
    {
        private readonly UserDbContext _db;
        private readonly IHubContext<ChatHub> _hub;
        private readonly ILogger<PointsService> _log;

        public PointsService(UserDbContext db, IHubContext<ChatHub> hub, ILogger<PointsService> log)
        {
            _db = db;
            _hub = hub;
            _log = log;
        }

        public async Task<int> GetBalanceAsync(string userId) =>
            await _db.PointBalances.Where(b => b.UserId == userId).Select(b => (int?)b.Balance).FirstOrDefaultAsync() ?? 0;

        public async Task<Dictionary<string, int>> GetBalancesAsync(IEnumerable<string> userIds)
        {
            var ids = userIds.ToList();
            return await _db.PointBalances.Where(b => ids.Contains(b.UserId))
                .ToDictionaryAsync(b => b.UserId, b => b.Balance);
        }

        public Task<List<PointTransaction>> GetRecentAsync(string userId, int take = 10) =>
            _db.PointTransactions.AsNoTracking()
                .Where(t => t.UserId == userId)
                .OrderByDescending(t => t.Id)
                .Take(take)
                .ToListAsync();

        public async Task<int> CreditAsync(string userId, int amount, string source, string? note = null, string? refId = null, string? adminId = null)
        {
            if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount));
            await using var tx = await _db.Database.BeginTransactionAsync();
            var balance = await PointsLedger.ApplyAsync(_db, userId, amount, source, note, refId, adminId);
            await tx.CommitAsync();
            await NotifyAsync(userId, balance);
            return balance!.Value;
        }

        public async Task<int?> AdjustByAdminAsync(string userId, int amount, string? note, string adminId)
        {
            if (amount == 0) throw new ArgumentOutOfRangeException(nameof(amount));
            await using var tx = await _db.Database.BeginTransactionAsync();
            var balance = await PointsLedger.ApplyAsync(_db, userId, amount,
                amount > 0 ? PointSources.AdminGrant : PointSources.AdminDeduct, note, null, adminId);
            if (balance == null)
                return null;
            await tx.CommitAsync();
            await NotifyAsync(userId, balance);
            return balance;
        }

        public async Task NotifyAsync(string userId, int? balance = null)
        {
            try
            {
                balance ??= await GetBalanceAsync(userId);
                await _hub.Clients.User(userId).SendAsync("PointsUpdated", balance);
            }
            catch (Exception ex)
            {
                // The change is saved; the page also refreshes its balance on its own
                _log.LogWarning(ex, "Couldn't send PointsUpdated to {UserId}", userId);
            }
        }
    }
}
