using GameDataCollection.Models;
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

        /// <summary>Only users who verified their email may spin (they can still open the page and see their spins).</summary>
        private async Task<(bool Verified, bool HasEmail)> VerificationAsync(string userId)
        {
            var users = HttpContext.RequestServices.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<GameDataCollection.Models.User>>();
            var user = await users.FindByIdAsync(userId);
            return (user?.EmailConfirmed == true, !string.IsNullOrEmpty(user?.Email));
        }

        private async Task<object> GetStatusAsync(string userId)
        {
            var (free, granted) = await _spinService.GetSpinsRemainingAsync(userId);
            int total = free + granted;
            DateTime? nextAt = total == 0 ? await _spinService.GetNextSpinAvailableAtAsync(userId) : null;
            var (verified, hasEmail) = await VerificationAsync(userId);
            return new
            {
                total,
                free,
                granted,
                verified,
                hasEmail,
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

            // Unverified accounts can't spin (the page shows them how to verify)
            var (verified, hasEmail) = await VerificationAsync(userId);
            if (!verified)
                return BadRequest(new SpinResult
                {
                    Success = false,
                    Message = hasEmail ? "Verify your email to spin." : "Set up your account and verify your email to spin."
                });

            var result = await _spinService.SpinAsync(userId);

            if (!result.Success)
                return BadRequest(result);

            return Json(result);
        }
    }
}
