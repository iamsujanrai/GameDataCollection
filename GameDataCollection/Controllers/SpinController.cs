using GameDataCollection.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace GameDataCollection.Controllers
{
    // Users spin; an admin may only open the page to preview a theme (see Index).
    [Authorize]
    [AutoValidateAntiforgeryToken]
    public class SpinController : Controller
    {
        private readonly ISpinService _spinService;
        private readonly ISpinThemeStore _themes;

        public SpinController(ISpinService spinService, ISpinThemeStore themes)
        {
            _spinService = spinService;
            _themes = themes;
        }

        // ?theme=christmas lets the admin preview a theme from Spin Setup → Theme
        [Authorize(Roles = "User,Admin")]
        public async Task<IActionResult> Index(string? theme = null)
        {
            var prizes = await _spinService.GetActiveSpinPrizesAsync();

            // "Rules" popup: the admin's rules text (Spin Settings); each prize's min/max comes with the prizes
            var db = HttpContext.RequestServices.GetRequiredService<GameDataCollection.DbContext.UserDbContext>();
            ViewBag.SpinRules = await db.SpinSettings.Select(s => s.RulesText).FirstOrDefaultAsync();

            if (User.IsInRole("Admin"))
            {
                ViewBag.Preview = true;
                ViewBag.Theme = SpinThemes.IsTheme(theme) ? theme : _themes.GetActiveTheme();
                return View(prizes);
            }

            ViewBag.Theme = _themes.GetActiveTheme();
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userId != null)
                ViewBag.SpinStatus = await GetStatusAsync(userId);
            return View(prizes);
        }

        /// <summary>How many spins the user can use right now; the spin page polls this after a grant or a spin.</summary>
        [HttpGet]
        [Authorize(Roles = "User")]
        public async Task<IActionResult> Status()
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userId == null)
                return Unauthorized();
            return Json(await GetStatusAsync(userId));
        }

        private async Task<object> GetStatusAsync(string userId)
        {
            var (free, granted) = await _spinService.GetSpinsRemainingAsync(userId);
            int total = free + granted;
            DateTime? nextAt = total == 0 ? await _spinService.GetNextSpinAvailableAtAsync(userId) : null;
            return new
            {
                total,
                free,
                granted,
                nextFreeSpinAtUtc = nextAt.HasValue ? DateTime.SpecifyKind(nextAt.Value, DateTimeKind.Utc) : (DateTime?)null
            };
        }

        [HttpPost]
        [Authorize(Roles = "User")]
        public async Task<IActionResult> Spin()
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userId == null)
                return Unauthorized();

            var result = await _spinService.SpinAsync(userId);

            if (!result.Success)
                return BadRequest(result);

            return Json(result);
        }
    }
}
