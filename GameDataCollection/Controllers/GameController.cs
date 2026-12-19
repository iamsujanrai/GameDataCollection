using AspNetCoreHero.ToastNotification.Abstractions;
using GameDataCollection.DbContext;
using GameDataCollection.Models;
using GameDataCollection.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GameDataCollection.Controllers
{
    /// <summary>
    /// Admin → Game List: add, rename, switch Active/Inactive and delete games.
    /// A game that player records use can't be deleted (the records would lose their game);
    /// make it inactive instead, which hides it from the game choices.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [AutoValidateAntiforgeryToken]
    public class GameController : Controller
    {
        private readonly UserDbContext _db;
        private readonly INotyfService _notfy;

        public GameController(UserDbContext db, INotyfService notfy)
        {
            _db = db;
            _notfy = notfy;
        }

        public async Task<IActionResult> Index()
        {
            var games = await _db.Games.OrderByDescending(g => g.IsActive).ThenBy(g => g.Name).ToListAsync();
            var used = await _db.GamesRecord
                .GroupBy(r => r.GameId)
                .Select(g => new { GameId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.GameId, x => x.Count);
            return View(new GameIndexViewModel { Games = games, RecordCounts = used });
        }

        [HttpGet]
        public IActionResult Create() => View(new GameViewModel { IsActive = true });

        [HttpPost]
        public async Task<IActionResult> Create(GameViewModel vm)
        {
            vm.Name = vm.Name?.Trim();
            if (!await ValidateAsync(vm))
                return View(vm);

            _db.Games.Add(new Game { Name = vm.Name!, IsActive = vm.IsActive });
            await _db.SaveChangesAsync();
            _notfy.Success($"{vm.Name} added.");
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public async Task<IActionResult> Edit(long id)
        {
            var game = await _db.Games.FindAsync(id);
            if (game == null)
            {
                _notfy.Error("Game not found.");
                return RedirectToAction(nameof(Index));
            }
            return View(new GameViewModel { Id = game.Id, Name = game.Name, IsActive = game.IsActive });
        }

        [HttpPost]
        public async Task<IActionResult> Edit(GameViewModel vm)
        {
            var game = await _db.Games.FindAsync(vm.Id);
            if (game == null)
            {
                _notfy.Error("Game not found.");
                return RedirectToAction(nameof(Index));
            }
            vm.Name = vm.Name?.Trim();
            if (!await ValidateAsync(vm))
                return View(vm);

            game.Name = vm.Name!;
            game.IsActive = vm.IsActive;
            await _db.SaveChangesAsync();
            _notfy.Success($"{game.Name} saved.");
            return RedirectToAction(nameof(Index));
        }

        // One tap from the list: Active ⇄ Inactive
        [HttpPost]
        public async Task<IActionResult> ToggleActive(long id)
        {
            var game = await _db.Games.FindAsync(id);
            if (game == null)
            {
                _notfy.Error("Game not found.");
                return RedirectToAction(nameof(Index));
            }
            game.IsActive = !game.IsActive;
            await _db.SaveChangesAsync();
            _notfy.Success(game.IsActive ? $"{game.Name} is active again." : $"{game.Name} is now inactive and won't be offered as a choice.");
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        public async Task<IActionResult> Delete(long id)
        {
            var game = await _db.Games.FindAsync(id);
            if (game == null)
            {
                _notfy.Error("Game not found.");
                return RedirectToAction(nameof(Index));
            }

            // Player records point at the game: deleting it would break them
            var used = await _db.GamesRecord.CountAsync(r => r.GameId == id);
            if (used > 0)
            {
                _notfy.Warning($"{game.Name} can't be deleted: {used} player record{(used == 1 ? " uses" : "s use")} it. Make it inactive instead.");
                return RedirectToAction(nameof(Index));
            }

            // Users' usernames in this game go with it
            var usernames = await _db.UserGameAccounts.Where(a => a.GameId == id).ToListAsync();
            _db.UserGameAccounts.RemoveRange(usernames);
            _db.Games.Remove(game);
            await _db.SaveChangesAsync();
            _notfy.Success($"{game.Name} deleted{(usernames.Count > 0 ? $" (and {usernames.Count} saved username{(usernames.Count == 1 ? "" : "s")})" : "")}.");
            return RedirectToAction(nameof(Index));
        }

        private async Task<bool> ValidateAsync(GameViewModel vm)
        {
            if (string.IsNullOrWhiteSpace(vm.Name))
                ModelState.AddModelError(nameof(vm.Name), "Enter the game's name.");
            else if (vm.Name.Length > 100)
                ModelState.AddModelError(nameof(vm.Name), "Keep the name under 100 characters.");
            else if (await _db.Games.AnyAsync(g => g.Id != vm.Id && g.Name == vm.Name))
                ModelState.AddModelError(nameof(vm.Name), "There's already a game with that name.");
            return ModelState.IsValid;
        }
    }
}
