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
    /// <summary>The Profile tab of the user's Messenger-style app: account, spins and game record.</summary>
    [Authorize(Roles = "User")]
    public class ProfileController : Controller
    {
        private readonly UserManager<User> _userManager;
        private readonly ISpinService _spinService;
        private readonly UserDbContext _db;

        private readonly IPointsService _points;

        public ProfileController(UserManager<User> userManager, ISpinService spinService, UserDbContext db, IPointsService points)
        {
            _userManager = userManager;
            _spinService = spinService;
            _db = db;
            _points = points;
        }

        public async Task<IActionResult> Index()
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            var user = userId == null ? null : await _userManager.FindByIdAsync(userId);
            if (user == null)
                return RedirectToAction("Login", "Login");

            var email = (user.Email ?? "").ToLower();
            var gameRecord = await _db.GamesRecord
                .Include(g => g.Game)
                .Include(g => g.State)
                .FirstOrDefaultAsync(g => g.Email.ToLower() == email);

            var (freeSpins, grantedSpins) = await _spinService.GetSpinsRemainingAsync(user.Id);
            int total = freeSpins + grantedSpins;

            var referralCode = await Referrals.GetOrCreateCodeAsync(_userManager, _db, user);

            var vm = new UserDashboardViewModel
            {
                UserId = user.Id,
                FullName = user.FullName,
                Email = user.Email,
                EmailVerified = user.EmailConfirmed,
                AccountCreatedAt = await AccountCreatedDate.GetAsync(_userManager, _db, user),
                GameRecord = gameRecord,
                SpinHistory = await _spinService.GetSpinHistoryAsync(user.Id),
                SpinsRemainingToday = total,
                FreeSpinsRemaining = freeSpins,
                GrantedSpinsRemaining = grantedSpins,
                NextSpinAvailableAt = total == 0 ? await _spinService.GetNextSpinAvailableAtAsync(user.Id) : null,
                Points = await _points.GetBalanceAsync(user.Id),
                ReferralCode = referralCode,
                ReferralLink = $"{Request.Scheme}://{Request.Host}/GameRecord/Create?ref={Uri.EscapeDataString(referralCode)}",
                ReferredBy = await Referrals.GetReferrerAsync(_db, user.Id),
                Referred = await Referrals.GetReferredAsync(_db, user.Id)
            };
            return View(vm);
        }
    }
}
