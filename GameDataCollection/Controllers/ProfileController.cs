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
            // (no email yet, e.g. a guest: don't match records that have an empty email)
            var gameRecord = email.Length == 0 ? null : await _db.GamesRecord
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
                Username = user.UserName,
                IsGuest = await AccountDetails.IsGuestAsync(_db, user.Id),
                CanEditDetails = await AccountDetails.CanSelfEditAsync(_db, user.Id),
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

        // ── One-time edit of username / full name / email (guests also set a password here) ──
        [HttpGet]
        public async Task<IActionResult> EditDetails()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return RedirectToAction("Login", "Login");
            if (!await AccountDetails.CanSelfEditAsync(_db, user.Id)) return RedirectToAction(nameof(Index));

            var isGuest = await AccountDetails.IsGuestAsync(_db, user.Id);
            return View(new EditDetailsViewModel
            {
                // A guest's made-up name and username are just placeholders: start them empty
                Username = isGuest ? null : user.UserName,
                // Older guests got a made-up "Guest 1234"; newer ones gave their real name
                FullName = isGuest && (user.FullName ?? "").StartsWith("Guest ") ? null : user.FullName,
                Email = user.Email,
                NeedsPassword = !await _userManager.HasPasswordAsync(user),
                IsGuest = isGuest
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditDetails(EditDetailsViewModel vm)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return RedirectToAction("Login", "Login");
            if (!await AccountDetails.CanSelfEditAsync(_db, user.Id)) return RedirectToAction(nameof(Index));

            vm.Username = vm.Username?.Trim();
            vm.FullName = vm.FullName?.Trim();
            vm.Email = vm.Email?.Trim();
            vm.NeedsPassword = !await _userManager.HasPasswordAsync(user);
            vm.IsGuest = await AccountDetails.IsGuestAsync(_db, user.Id);

            foreach (var (field, error) in await AccountDetails.ValidateAsync(_userManager, user.Id, vm.Username, vm.FullName, vm.Email, emailRequired: true))
                ModelState.AddModelError(field, error);
            if (vm.NeedsPassword)
            {
                if (string.IsNullOrEmpty(vm.Password)) ModelState.AddModelError(nameof(vm.Password), "Choose a password.");
                else if (vm.Password != vm.ConfirmPassword) ModelState.AddModelError(nameof(vm.ConfirmPassword), "Passwords don't match.");
            }
            if (!ModelState.IsValid) return View(vm);

            var result = await AccountDetails.ApplyAsync(_userManager, user, vm.Username!, vm.FullName!, vm.Email);
            if (result.Succeeded && vm.NeedsPassword)
                result = await _userManager.AddPasswordAsync(user, vm.Password!);
            if (!result.Succeeded)
            {
                foreach (var e in result.Errors) ModelState.AddModelError(string.Empty, e.Description);
                return View(vm);
            }

            await AccountDetails.MarkSelfEditedAsync(_db, user.Id);
            // Fresh login cookies so the new username is used straight away
            await HttpContext.RequestServices.GetRequiredService<GameDataCollection.Auth.TokenService>().SignInAsync(HttpContext, user);
            TempData["ProfileToast"] = "Saved. Your details are updated.";
            return RedirectToAction(nameof(Index));
        }
    }
}
