using GameDataCollection.Services;
using GameDataCollection.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace GameDataCollection.Controllers
{
    /// <summary>
    /// Mini games and the points shop. Pages are full-screen with the bottom tab bar (Games tab);
    /// the play endpoints take JSON and return the result decided on the server.
    /// </summary>
    [Authorize(Roles = "User")]
    [AutoValidateAntiforgeryToken]
    [RequiresMiniGames]
    public class GamesController : Controller
    {
        private readonly IPointsService _points;
        private readonly IMiniGameService _games;
        private readonly IShopService _shop;
        private readonly ILogger<GamesController> _log;

        public GamesController(IPointsService points, IMiniGameService games, IShopService shop, ILogger<GamesController> log)
        {
            _points = points;
            _games = games;
            _shop = shop;
            _log = log;
        }

        private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

        private async Task<GamesViewModel> BaseModelAsync() => new()
        {
            Balance = await _points.GetBalanceAsync(UserId),
            Settings = await _games.GetSettingsAsync()
        };

        // ── Pages ───────────────────────────────────────────────────────────

        public async Task<IActionResult> Index()
        {
            var vm = await BaseModelAsync();
            vm.Recent = await _points.GetRecentAsync(UserId, 8);
            return View(vm);
        }

        public async Task<IActionResult> Scratch() => View(await BaseModelAsync());

        public async Task<IActionResult> CoinFlip() => View(await BaseModelAsync());

        public async Task<IActionResult> HiLo()
        {
            var vm = await BaseModelAsync();
            vm.ActiveRound = await _games.GetActiveHiLoAsync(UserId);
            return View(vm);
        }

        public async Task<IActionResult> Memory()
        {
            var vm = await BaseModelAsync();
            vm.ActiveRound = await _games.GetActiveMemoryAsync(UserId);
            return View(vm);
        }

        public async Task<IActionResult> Shop()
        {
            var vm = await BaseModelAsync();
            vm.ShopItems = await _shop.GetItemsAsync(activeOnly: true);
            vm.Orders = await _shop.GetUserOrdersAsync(UserId);
            return View(vm);
        }

        // ── Data ────────────────────────────────────────────────────────────

        [HttpGet]
        public async Task<IActionResult> Balance() => Json(new { balance = await _points.GetBalanceAsync(UserId) });

        [HttpPost]
        public Task<IActionResult> ScratchPlay() => Run(() => _games.PlayScratchAsync(UserId));

        [HttpPost]
        public Task<IActionResult> CoinFlipPlay([FromBody] CoinFlipRequest req) => Run(() => _games.PlayCoinFlipAsync(UserId, req.Side, req.Bet));

        [HttpPost]
        public Task<IActionResult> HiLoStart([FromBody] BetRequest req) => Run(() => _games.StartHiLoAsync(UserId, req.Bet));

        [HttpPost]
        public Task<IActionResult> HiLoGuess([FromBody] HiLoGuessRequest req) => Run(() => _games.GuessHiLoAsync(UserId, req.RoundId, req.Higher));

        [HttpPost]
        public Task<IActionResult> HiLoCashOut([FromBody] RoundRequest req) => Run(() => _games.CashOutHiLoAsync(UserId, req.RoundId));

        [HttpPost]
        public Task<IActionResult> MemoryStart() => Run(() => _games.StartMemoryAsync(UserId));

        [HttpPost]
        public Task<IActionResult> MemoryFlip([FromBody] MemoryFlipRequest req) => Run(() => _games.FlipMemoryAsync(UserId, req.RoundId, req.Index));

        [HttpPost]
        public Task<IActionResult> ShopBuy([FromBody] ShopBuyRequest req) => Run(async () =>
        {
            var (order, balance) = await _shop.BuyAsync(UserId, req.ItemId);
            return new { orderId = order.Id, title = order.Title, status = order.Status, balance };
        });

        private async Task<IActionResult> Run(Func<Task<object>> play)
        {
            try
            {
                return Json(await play());
            }
            catch (GameException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Mini game request failed for {UserId}", UserId);
                return StatusCode(500, new { error = "Something went wrong. Your points are safe. Please try again." });
            }
        }
    }
}
