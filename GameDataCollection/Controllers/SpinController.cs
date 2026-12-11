using GameDataCollection.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace GameDataCollection.Controllers
{
    [Authorize(Roles = "User")]
    [AutoValidateAntiforgeryToken]
    public class SpinController : Controller
    {
        private readonly ISpinService _spinService;

        public SpinController(ISpinService spinService)
        {
            _spinService = spinService;
        }

        public async Task<IActionResult> Index()
        {
            var prizes = await _spinService.GetActiveSpinPrizesAsync();
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userId != null)
                ViewBag.SpinStatus = await GetStatusAsync(userId);
            return View(prizes);
        }

        /// <summary>How many spins the user can use right now; the spin page polls this after a grant or a spin.</summary>
        [HttpGet]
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
