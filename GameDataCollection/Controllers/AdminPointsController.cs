using AspNetCoreHero.ToastNotification.Abstractions;
using GameDataCollection.DbContext;
using GameDataCollection.Models;
using GameDataCollection.Services;
using GameDataCollection.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace GameDataCollection.Controllers
{
    /// <summary>Admin → Points &amp; Games: grant points, the points ledger, mini game settings, the shop and its orders.</summary>
    [Authorize(Roles = "Admin")]
    [RequiresMiniGames]
    public class AdminPointsController : Controller
    {
        private readonly UserDbContext _db;
        private readonly UserManager<User> _users;
        private readonly IPointsService _points;
        private readonly IShopService _shop;
        private readonly INotyfService _notyf;

        public AdminPointsController(UserDbContext db, UserManager<User> users, IPointsService points, IShopService shop, INotyfService notyf)
        {
            _db = db;
            _users = users;
            _points = points;
            _shop = shop;
            _notyf = notyf;
        }

        private string AdminId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

        private Task<List<User>> AllUsersAsync() => _users.Users.OrderBy(u => u.FullName).ToListAsync();

        // ── Grant points ────────────────────────────────────────────────────

        [HttpGet]
        public async Task<IActionResult> GrantPoints(string? userId = null) =>
            View(new GrantPointsViewModel { UserId = userId ?? "", Users = await AllUsersAsync() });

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> GrantPoints(GrantPointsViewModel vm)
        {
            vm.Users = await AllUsersAsync();
            if (vm.Amount == 0)
                ModelState.AddModelError(nameof(vm.Amount), "Enter a number above 0 to add, or below 0 to remove.");
            var user = string.IsNullOrEmpty(vm.UserId) ? null : await _users.FindByIdAsync(vm.UserId);
            if (user == null)
                ModelState.AddModelError(nameof(vm.UserId), "Pick a user.");
            if (!ModelState.IsValid)
                return View(vm);

            var balance = await _points.AdjustByAdminAsync(user!.Id, vm.Amount, vm.Note, AdminId);
            var who = user.FullName ?? user.Email;
            if (balance == null)
            {
                var has = await _points.GetBalanceAsync(user.Id);
                ModelState.AddModelError(nameof(vm.Amount), $"{who} only has {has:N0} points, so you can remove at most {has:N0}.");
                return View(vm);
            }

            _notyf.Success(vm.Amount > 0
                ? $"Gave {vm.Amount:N0} points to {who}. New balance: {balance:N0}."
                : $"Removed {-vm.Amount:N0} points from {who}. New balance: {balance:N0}.");
            return RedirectToAction(nameof(GrantPoints));
        }

        // ── Ledger ──────────────────────────────────────────────────────────

        public async Task<IActionResult> Ledger(string? userId = null)
        {
            var q = _db.PointTransactions.AsNoTracking();
            if (!string.IsNullOrEmpty(userId))
                q = q.Where(t => t.UserId == userId);
            var rows = await q.OrderByDescending(t => t.Id).Take(2000).ToListAsync();

            var all = await AllUsersAsync();
            var vm = new PointsLedgerViewModel
            {
                Transactions = rows,
                Users = all.ToDictionary(u => u.Id),
                AllUsers = all,
                UserId = userId,
                TotalPoints = await _db.PointBalances.SumAsync(b => (int?)b.Balance) ?? 0,
                PlayersWithPoints = await _db.PointBalances.CountAsync(b => b.Balance > 0)
            };
            return View(vm);
        }

        // ── Settings ────────────────────────────────────────────────────────

        [HttpGet]
        public async Task<IActionResult> Settings()
        {
            var s = await _db.MiniGameSettings.AsNoTracking().OrderBy(x => x.Id).FirstOrDefaultAsync() ?? new MiniGameSettings();
            return View(MiniGameSettingsViewModel.From(s));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Settings(MiniGameSettingsViewModel vm)
        {
            if (!ModelState.IsValid)
                return View(vm);

            var s = await _db.MiniGameSettings.OrderBy(x => x.Id).FirstOrDefaultAsync();
            if (s == null)
            {
                s = new MiniGameSettings();
                _db.MiniGameSettings.Add(s);
            }
            vm.CopyTo(s);
            await _db.SaveChangesAsync();
            _notyf.Success("Mini game settings saved.");
            return RedirectToAction(nameof(Settings));
        }

        // ── Shop items ──────────────────────────────────────────────────────

        public async Task<IActionResult> ShopItems()
        {
            ViewBag.SoldCounts = await _db.ShopOrders
                .Where(o => o.Status != ShopOrderStatus.Refunded)
                .GroupBy(o => o.ShopItemId)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.Count);
            return View(await _shop.GetItemsAsync(activeOnly: false));
        }

        [HttpGet]
        public IActionResult CreateShopItem() => View("EditShopItem", new ShopItemViewModel());

        [HttpGet]
        public async Task<IActionResult> EditShopItem(int id)
        {
            var i = await _db.ShopItems.FindAsync(id);
            if (i == null) return NotFound();
            return View(new ShopItemViewModel
            {
                Id = i.Id, Title = i.Title, Description = i.Description, Cost = i.Cost, Kind = i.Kind,
                SpinCount = i.SpinCount, Stock = i.Stock, IsActive = i.IsActive, SortOrder = i.SortOrder
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditShopItem(ShopItemViewModel vm)
        {
            if (vm.Kind == ShopItemKinds.Custom)
                ModelState.Remove(nameof(vm.SpinCount));
            if (!ModelState.IsValid)
                return View(vm);

            ShopItem? item;
            if (vm.Id == 0)
            {
                item = new ShopItem();
                _db.ShopItems.Add(item);
            }
            else
            {
                item = await _db.ShopItems.FindAsync(vm.Id);
                if (item == null) return NotFound();
            }

            item.Title = vm.Title.Trim();
            item.Description = string.IsNullOrWhiteSpace(vm.Description) ? null : vm.Description.Trim();
            item.Cost = vm.Cost;
            item.Kind = vm.Kind;
            item.SpinCount = vm.Kind == ShopItemKinds.BonusSpins ? vm.SpinCount : null;
            item.Stock = vm.Stock;
            item.IsActive = vm.IsActive;
            item.SortOrder = vm.SortOrder;
            await _db.SaveChangesAsync();

            _notyf.Success(vm.Id == 0 ? "Shop item added." : "Shop item updated.");
            return RedirectToAction(nameof(ShopItems));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteShopItem(int id)
        {
            var item = await _db.ShopItems.FindAsync(id);
            if (item != null)
            {
                if (await _db.ShopOrders.AnyAsync(o => o.ShopItemId == id))
                {
                    // Orders point at it, so hide it instead of deleting
                    item.IsActive = false;
                    await _db.SaveChangesAsync();
                    _notyf.Information("This item has orders, so it was hidden from the shop instead of deleted.");
                }
                else
                {
                    _db.ShopItems.Remove(item);
                    await _db.SaveChangesAsync();
                    _notyf.Success("Shop item deleted.");
                }
            }
            return RedirectToAction(nameof(ShopItems));
        }

        // ── Shop orders ─────────────────────────────────────────────────────

        public async Task<IActionResult> ShopOrders(string? status = ShopOrderStatus.Pending)
        {
            if (status == "All") status = null;
            ViewBag.Status = status ?? "All";
            ViewBag.PendingCount = await _db.ShopOrders.CountAsync(o => o.Status == ShopOrderStatus.Pending);
            return View(await _shop.GetOrdersAsync(status));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> FulfillOrder(long id, string? status)
        {
            if (await _shop.FulfillAsync(id, AdminId)) _notyf.Success("Order marked as sent.");
            else _notyf.Warning("That order was already handled.");
            return RedirectToAction(nameof(ShopOrders), new { status });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RefundOrder(long id, string? status)
        {
            if (await _shop.RefundAsync(id, AdminId)) _notyf.Success("Order refunded; the points are back with the user.");
            else _notyf.Warning("That order was already handled.");
            return RedirectToAction(nameof(ShopOrders), new { status });
        }
    }
}
