using GameDataCollection.DbContext;
using GameDataCollection.Hubs;
using GameDataCollection.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace GameDataCollection.Services
{
    public interface IShopService
    {
        Task<List<ShopItem>> GetItemsAsync(bool activeOnly);
        Task<List<ShopOrder>> GetUserOrdersAsync(string userId, int take = 20);
        Task<List<ShopOrder>> GetOrdersAsync(string? status);

        /// <summary>Buys an item; returns the order and the new balance.</summary>
        Task<(ShopOrder Order, int Balance)> BuyAsync(string userId, int itemId);

        Task<bool> FulfillAsync(long orderId, string adminId);
        Task<bool> RefundAsync(long orderId, string adminId);
    }

    /// <summary>
    /// The points shop. Bonus-spin items are added to the user's spins straight away;
    /// custom items wait as Pending orders until an admin fulfills or refunds them.
    /// </summary>
    public class ShopService : IShopService
    {
        private readonly UserDbContext _db;
        private readonly IPointsService _points;
        private readonly IHubContext<ChatHub> _hub;
        private readonly UserManager<User> _users;
        private readonly PushNotifier _push;

        public ShopService(UserDbContext db, IPointsService points, IHubContext<ChatHub> hub, UserManager<User> users, PushNotifier push)
        {
            _db = db;
            _points = points;
            _hub = hub;
            _users = users;
            _push = push;
        }

        public Task<List<ShopItem>> GetItemsAsync(bool activeOnly) =>
            _db.ShopItems.AsNoTracking()
                .Where(i => !activeOnly || i.IsActive)
                .OrderBy(i => i.SortOrder).ThenBy(i => i.Cost)
                .ToListAsync();

        public Task<List<ShopOrder>> GetUserOrdersAsync(string userId, int take = 20) =>
            _db.ShopOrders.AsNoTracking()
                .Where(o => o.UserId == userId)
                .OrderByDescending(o => o.Id)
                .Take(take)
                .ToListAsync();

        public Task<List<ShopOrder>> GetOrdersAsync(string? status) =>
            _db.ShopOrders.Include(o => o.User)
                .Where(o => status == null || o.Status == status)
                .OrderBy(o => o.Status == ShopOrderStatus.Pending ? 0 : 1)
                .ThenByDescending(o => o.Id)
                .Take(500)
                .ToListAsync();

        public async Task<(ShopOrder Order, int Balance)> BuyAsync(string userId, int itemId)
        {
            var settings = await _db.MiniGameSettings.AsNoTracking().FirstOrDefaultAsync() ?? new MiniGameSettings();
            if (!settings.ShopEnabled)
                throw new GameException("The shop is closed right now.");

            var item = await _db.ShopItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId && i.IsActive)
                ?? throw new GameException("That item isn't available.");
            bool isSpins = item.Kind == ShopItemKinds.BonusSpins;
            if (isSpins && (item.SpinCount ?? 0) <= 0)
                throw new GameException("That item isn't available.");

            await using var tx = await _db.Database.BeginTransactionAsync();

            if (item.Stock != null)
            {
                int taken = await _db.ShopItems.Where(i => i.Id == itemId && i.Stock > 0)
                    .ExecuteUpdateAsync(s => s.SetProperty(i => i.Stock, i => i.Stock - 1));
                if (taken == 0)
                    throw new GameException("Sorry, that item is sold out.");
            }

            var now = DateTime.UtcNow;
            var order = new ShopOrder
            {
                UserId = userId,
                ShopItemId = item.Id,
                Title = item.Title,
                Cost = item.Cost,
                Status = isSpins ? ShopOrderStatus.Fulfilled : ShopOrderStatus.Pending,
                CreatedAt = now,
                ResolvedAt = isSpins ? now : null
            };
            _db.ShopOrders.Add(order);
            if (isSpins)
            {
                _db.UserSpinGrants.Add(new UserSpinGrant
                {
                    UserId = userId,
                    SpinsGranted = item.SpinCount!.Value,
                    SpinsUsed = 0,
                    GrantedAt = now,
                    Note = $"Bought in shop: {item.Title}"
                });
            }
            await _db.SaveChangesAsync();

            var balance = await PointsLedger.ApplyAsync(_db, userId, -item.Cost, PointSources.Shop, item.Title, order.Id.ToString());
            if (balance == null)
                throw new GameException("You don't have enough points.");
            await tx.CommitAsync();

            await _points.NotifyAsync(userId, balance);
            if (isSpins)
            {
                try { await _hub.Clients.User(userId).SendAsync("SpinsUpdated"); } catch { /* the spin page refreshes on its own */ }
            }
            else
            {
                await NotifyAdminsAsync(userId, item.Title);
            }
            return (order, balance.Value);
        }

        private async Task NotifyAdminsAsync(string userId, string title)
        {
            try
            {
                var buyer = await _users.FindByIdAsync(userId);
                var admins = (await _users.GetUsersInRoleAsync(Roles.Admin)).Select(a => a.Id).ToList();
                if (admins.Count > 0)
                    _push.QueueToUsers(admins, "New shop order", $"{buyer?.FullName ?? buyer?.Email ?? "A player"} bought {title}", "/AdminPoints/ShopOrders");
            }
            catch { /* the order is saved and listed on the Shop Orders page */ }
        }

        public async Task<bool> FulfillAsync(long orderId, string adminId)
        {
            var now = DateTime.UtcNow;
            int rows = await _db.ShopOrders.Where(o => o.Id == orderId && o.Status == ShopOrderStatus.Pending)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(o => o.Status, ShopOrderStatus.Fulfilled)
                    .SetProperty(o => o.ResolvedAt, now)
                    .SetProperty(o => o.ResolvedByAdminId, adminId));
            return rows == 1;
        }

        public async Task<bool> RefundAsync(long orderId, string adminId)
        {
            var now = DateTime.UtcNow;
            await using var tx = await _db.Database.BeginTransactionAsync();
            int rows = await _db.ShopOrders.Where(o => o.Id == orderId && o.Status == ShopOrderStatus.Pending)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(o => o.Status, ShopOrderStatus.Refunded)
                    .SetProperty(o => o.ResolvedAt, now)
                    .SetProperty(o => o.ResolvedByAdminId, adminId));
            if (rows == 0)
                return false;

            var order = await _db.ShopOrders.AsNoTracking().FirstAsync(o => o.Id == orderId);
            // Put it back on the shelf if the item counts stock
            await _db.ShopItems.Where(i => i.Id == order.ShopItemId && i.Stock != null)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.Stock, i => i.Stock + 1));
            var balance = order.Cost > 0
                ? await PointsLedger.ApplyAsync(_db, order.UserId, order.Cost, PointSources.ShopRefund, order.Title, order.Id.ToString(), adminId)
                : null;
            await tx.CommitAsync();

            if (balance != null)
                await _points.NotifyAsync(order.UserId, balance);
            return true;
        }
    }
}
