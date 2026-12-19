using AspNetCoreHero.ToastNotification.Abstractions;
using GameDataCollection.DbContext;
using GameDataCollection.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace GameDataCollection.Controllers
{
    /// <summary>
    /// Each user's username in each game (Juwa, Orion, …). Admin only: the "Games" popup in the
    /// admin chat (JSON) and the "Game usernames" page from Admin → User List.
    /// Active games are listed; an inactive game is listed only if the user already has a username in it.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [AutoValidateAntiforgeryToken]
    public class AdminGameAccountsController : Controller
    {
        public const int MaxUsernameLength = 100;

        private readonly UserDbContext _db;
        private readonly UserManager<User> _userManager;
        private readonly INotyfService _notyf;

        public AdminGameAccountsController(UserDbContext db, UserManager<User> userManager, INotyfService notyf)
        {
            _db = db;
            _userManager = userManager;
            _notyf = notyf;
        }

        public record Row(long GameId, string Game, bool GameActive, string? Username, DateTime? UpdatedAtUtc);
        public class SaveRequest
        {
            public string UserId { get; set; } = string.Empty;
            public List<Item> Accounts { get; set; } = new();
            public class Item { public long GameId { get; set; } public string? Username { get; set; } }
        }

        // GET /AdminGameAccounts/ForUser?userId=… (admin chat popup)
        [HttpGet]
        public async Task<IActionResult> ForUser(string userId)
        {
            var user = string.IsNullOrEmpty(userId) ? null : await _userManager.FindByIdAsync(userId);
            if (user == null) return NotFound(new { error = "User not found." });
            return Json(new { name = user.FullName ?? user.Email, isAdmin = await _userManager.IsInRoleAsync(user, Roles.Admin), games = await RowsAsync(userId) });
        }

        // POST /AdminGameAccounts/Save (JSON; admin chat popup)
        [HttpPost]
        public async Task<IActionResult> Save([FromBody] SaveRequest req)
        {
            var user = string.IsNullOrEmpty(req?.UserId) ? null : await _userManager.FindByIdAsync(req.UserId);
            if (user == null) return NotFound(new { error = "User not found." });
            var error = await SaveAsync(req.UserId, req.Accounts.Select(a => (a.GameId, a.Username)));
            if (error != null) return BadRequest(new { error });
            return Json(new { ok = true, games = await RowsAsync(req.UserId) });
        }

        // GET /AdminGameAccounts/Edit?userId=… (from Admin → User List)
        [HttpGet]
        public async Task<IActionResult> Edit(string userId, int page = 1, string? search = null)
        {
            var user = string.IsNullOrEmpty(userId) ? null : await _userManager.FindByIdAsync(userId);
            if (user == null)
            {
                _notyf.Error("User not found.");
                return RedirectToAction("UserList", "Admin", new { page, search });
            }
            ViewBag.User = user;
            ViewBag.Page = page;
            ViewBag.Search = search;
            return View(await RowsAsync(userId));
        }

        [HttpPost]
        [ActionName("Edit")]
        public async Task<IActionResult> EditPost(string userId, List<long> gameIds, List<string?> usernames, int page = 1, string? search = null)
        {
            var user = string.IsNullOrEmpty(userId) ? null : await _userManager.FindByIdAsync(userId);
            if (user == null)
            {
                _notyf.Error("User not found.");
                return RedirectToAction("UserList", "Admin", new { page, search });
            }
            var pairs = gameIds.Select((id, i) => (id, i < usernames.Count ? usernames[i] : null));
            var error = await SaveAsync(userId, pairs);
            if (error != null)
            {
                _notyf.Error(error);
                return RedirectToAction(nameof(Edit), new { userId, page, search });
            }
            _notyf.Success($"Game usernames saved for {user.FullName ?? user.Email}.");
            return RedirectToAction("UserList", "Admin", new { page, search });
        }

        private async Task<List<Row>> RowsAsync(string userId)
        {
            var accounts = await _db.UserGameAccounts.Where(a => a.UserId == userId).ToListAsync();
            var byGame = accounts.ToDictionary(a => a.GameId);
            var games = await _db.Games
                .Where(g => g.IsActive || _db.UserGameAccounts.Any(a => a.UserId == userId && a.GameId == g.Id))
                .OrderBy(g => g.Name)
                .ToListAsync();
            return games.Select(g => byGame.TryGetValue(g.Id, out var a)
                    ? new Row(g.Id, g.Name, g.IsActive, a.Username, DateTime.SpecifyKind(a.UpdatedAt, DateTimeKind.Utc))
                    : new Row(g.Id, g.Name, g.IsActive, null, null))
                .ToList();
        }

        /// <summary>Saves the given usernames (empty = remove). Returns an error message, or null.</summary>
        private async Task<string?> SaveAsync(string userId, IEnumerable<(long GameId, string? Username)> items)
        {
            var wanted = items
                .GroupBy(i => i.GameId)
                .ToDictionary(g => g.Key, g => (g.Last().Username ?? "").Trim());
            if (wanted.Values.Any(u => u.Length > MaxUsernameLength))
                return $"Keep usernames under {MaxUsernameLength} characters.";

            var gameIds = wanted.Keys.ToList();
            var knownGames = await _db.Games.Where(g => gameIds.Contains(g.Id)).Select(g => g.Id).ToListAsync();
            var existing = await _db.UserGameAccounts.Where(a => a.UserId == userId && gameIds.Contains(a.GameId)).ToListAsync();
            var adminId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            var now = DateTime.UtcNow;

            foreach (var (gameId, username) in wanted)
            {
                if (!knownGames.Contains(gameId)) continue;
                var row = existing.FirstOrDefault(a => a.GameId == gameId);
                if (username.Length == 0)
                {
                    if (row != null) _db.UserGameAccounts.Remove(row);
                }
                else if (row == null)
                {
                    _db.UserGameAccounts.Add(new UserGameAccount { UserId = userId, GameId = gameId, Username = username, UpdatedAt = now, UpdatedById = adminId });
                }
                else if (row.Username != username)
                {
                    row.Username = username;
                    row.UpdatedAt = now;
                    row.UpdatedById = adminId;
                }
            }
            await _db.SaveChangesAsync();
            return null;
        }
    }
}
