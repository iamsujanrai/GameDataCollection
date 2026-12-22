using GameDataCollection.DbContext;
using GameDataCollection.Hubs;
using GameDataCollection.Models;
using GameDataCollection.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace GameDataCollection.Controllers
{
    /// <summary>
    /// The "Spins" popup in the admin chat: a user's spins left and spin results, and granting
    /// spins without leaving the chat. (Same grant as Admin → Grant Spins.)
    /// </summary>
    [Authorize(Roles = "Admin")]
    [AutoValidateAntiforgeryToken]
    public class AdminSpinController : Controller
    {
        private const int MaxSpinsPerGrant = 100;

        private readonly UserDbContext _db;
        private readonly UserManager<User> _userManager;
        private readonly ISpinService _spinService;
        private readonly IHubContext<ChatHub> _hub;

        public AdminSpinController(UserDbContext db, UserManager<User> userManager, ISpinService spinService, IHubContext<ChatHub> hub)
        {
            _db = db;
            _userManager = userManager;
            _spinService = spinService;
            _hub = hub;
        }

        // GET /AdminSpin/Summary?userId=…
        [HttpGet]
        public async Task<IActionResult> Summary(string userId)
        {
            var user = string.IsNullOrEmpty(userId) ? null : await _userManager.FindByIdAsync(userId);
            if (user == null)
                return NotFound(new { error = "User not found." });

            var (free, granted) = await _spinService.GetSpinsRemainingAsync(userId);
            DateTime? nextFreeAt = free == 0 ? await _spinService.GetNextSpinAvailableAtAsync(userId) : null;

            var spins = await _db.SpinHistories
                .Where(s => s.UserId == userId)
                .OrderByDescending(s => s.SpunAt)
                .Take(30)
                .Select(s => new { s.Id, s.PrizeLabel, s.PrizeAmount, s.SpunAt, s.IsGrantedSpin, s.IsGiven, s.GivenAt })
                .ToListAsync();

            // Totals over all their spins. "Total won" is dollars only: percentage prizes don't count.
            var all = await _db.SpinHistories
                .Where(s => s.UserId == userId)
                .Select(s => new { s.PrizeLabel, s.PrizeAmount, s.IsGiven })
                .ToListAsync();
            var wins = all.Where(s => SpinWins.IsWin(s.PrizeLabel, s.PrizeAmount)).ToList();
            var notGiven = wins.Count(s => !s.IsGiven);

            var grants = await _db.UserSpinGrants
                .Where(g => g.UserId == userId)
                .OrderByDescending(g => g.GrantedAt)
                .Take(10)
                .Select(g => new { g.SpinsGranted, g.SpinsUsed, g.GrantedAt, g.Note })
                .ToListAsync();

            return Json(new
            {
                name = user.FullName ?? user.Email,
                isAdmin = await _userManager.IsInRoleAsync(user, Roles.Admin),
                inactive = await AccountStatus.IsInactiveAsync(_db, userId),
                freeSpins = free,
                grantedSpins = granted,
                nextFreeSpinAtUtc = Utc(nextFreeAt),
                totalSpins = all.Count,
                totalWon = wins.Sum(s => SpinWins.Money(s.PrizeLabel, s.PrizeAmount)),
                notGivenCount = notGiven,
                spins = spins.Select(s => new
                {
                    id = s.Id,
                    label = s.PrizeLabel,
                    amount = s.PrizeAmount,
                    atUtc = Utc(s.SpunAt),
                    granted = s.IsGrantedSpin,
                    win = SpinWins.IsWin(s.PrizeLabel, s.PrizeAmount),
                    percent = SpinWins.IsPercent(s.PrizeLabel),
                    given = s.IsGiven,
                    givenAtUtc = Utc(s.GivenAt)
                }),
                grants = grants.Select(g => new { spins = g.SpinsGranted, used = g.SpinsUsed, atUtc = Utc(g.GrantedAt), note = g.Note })
            });
        }

        // POST /AdminSpin/Grant  (userId, spins, note)
        [HttpPost]
        public async Task<IActionResult> Grant(string userId, int spins, string? note)
        {
            if (spins < 1 || spins > MaxSpinsPerGrant)
                return BadRequest(new { error = $"Enter between 1 and {MaxSpinsPerGrant} spins." });

            var user = string.IsNullOrEmpty(userId) ? null : await _userManager.FindByIdAsync(userId);
            if (user == null)
                return NotFound(new { error = "User not found." });
            if (await _userManager.IsInRoleAsync(user, Roles.Admin))
                return BadRequest(new { error = "Admins don't spin, so they can't be given spins." });

            note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
            if (note?.Length > 200) note = note[..200];

            _db.UserSpinGrants.Add(new UserSpinGrant
            {
                UserId = userId,
                SpinsGranted = spins,
                SpinsUsed = 0,
                GrantedAt = DateTime.UtcNow,
                Note = note ?? "Granted from chat",
                GrantedByAdminId = User.FindFirstValue(ClaimTypes.NameIdentifier)
            });
            await _db.SaveChangesAsync();

            // Update the count on the user's open Spin page right away
            try { await _hub.Clients.User(userId).SendAsync("SpinsUpdated"); }
            catch { /* the grant is saved; the page also refreshes on its own */ }

            // Notifications tab + phone push: "You got N bonus spins!"
            await HttpContext.RequestServices.GetRequiredService<NotificationService>().NotifySpinsGrantedAsync(userId, spins);

            return Json(new { ok = true, granted = spins });
        }

        // POST /AdminSpin/MarkGiven  (id, given) — tick a spin win as handed to the user, or undo it
        [HttpPost]
        public async Task<IActionResult> MarkGiven(long id, bool given)
        {
            var spin = await _db.SpinHistories.FirstOrDefaultAsync(s => s.Id == id);
            if (spin == null)
                return NotFound(new { error = "Spin not found." });
            if (!SpinWins.IsWin(spin.PrizeLabel, spin.PrizeAmount))
                return BadRequest(new { error = "This spin didn't win anything." });

            spin.IsGiven = given;
            spin.GivenAt = given ? DateTime.UtcNow : null;
            spin.GivenByAdminId = given ? User.FindFirstValue(ClaimTypes.NameIdentifier) : null;
            await _db.SaveChangesAsync();

            return Json(new { ok = true, id, given, givenAtUtc = Utc(spin.GivenAt) });
        }

        private static DateTime? Utc(DateTime? d) => d.HasValue ? DateTime.SpecifyKind(d.Value, DateTimeKind.Utc) : null;
    }
}
