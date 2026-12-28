using GameDataCollection.Auth;
using GameDataCollection.DbContext;
using GameDataCollection.Extension;
using GameDataCollection.Models;
using GameDataCollection.Services;
using GameDataCollection.ViewModels;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using System.ComponentModel;
using System.Security.Claims;
using AspNetCoreHero.ToastNotification.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.SignalR;
using GameDataCollection.Hubs;

namespace GameDataCollection.Controllers
{
    [Authorize(Roles = "Admin")]
    public class AdminController : Controller
    {
        private readonly SignInManager<User> _signInManager;
        private readonly UserManager<User> _userManager;
        private readonly IGameRecordService _gameRecordService;
        private readonly INotyfService _notyf;
        private readonly UserDbContext _db;
        private readonly TokenService _tokens;

        public AdminController(SignInManager<User> signInManager, UserManager<User> userManager, IGameRecordService gameRecordService, INotyfService notyf, UserDbContext db, TokenService tokens)
        {
            _signInManager = signInManager;
            _userManager = userManager;
            _gameRecordService = gameRecordService;
            _notyf = notyf;
            _db = db;
            _tokens = tokens;
        }
        public IActionResult Index()
        {
            var vm = new ReportViewModel
            {
                GameRecords = _gameRecordService.GetTodayRecordsAsync().Result.ToList()
            };
            return View(vm);
        }

        public IActionResult ExpiredReport()
        {
            var vm = new ReportViewModel
            {
                GameRecords = _gameRecordService.GetExpiredGameRecordsAsync().Result.ToList()
            };
            return View(vm);
        }
        public IActionResult AllReport()
        {
            var vm = new ReportViewModel
            {
                GameRecords = _gameRecordService.GetAll().Result.OrderByDescending(a => a.Id).ToList()
            };
            return View(vm);
        }
        [HttpGet]
        public IActionResult Register()
        {
            return View();
        }

        [HttpPost]
        public async Task<IActionResult> Register(RegisterViewModel model)
        {
            model.Username = model.Username?.Trim() ?? "";
            if (ModelState.IsValid)
            {
                var problem = Usernames.FormatProblem(model.Username);
                if (problem == null && await Usernames.IsTakenAsync(_userManager, model.Username))
                    problem = $"That username is taken. Try {await Usernames.MakeUniqueAsync(_userManager, model.Username)}.";
                if (problem != null)
                {
                    ModelState.AddModelError(nameof(RegisterViewModel.Username), problem);
                    return View(model);
                }
            }
            if (ModelState.IsValid)
            {
                var user = new User
                {
                    UserName = model.Username,
                    Email = model.Email,
                    FullName = model.FullName,
                    EmailConfirmed = true
                };

                var result = await _userManager.CreateAsync(user, model.Password);

                if (result.Succeeded)
                {
                    await _userManager.AddToRoleAsync(user, Roles.User);
                    _notyf.Success("User registered successfully.");
                    return RedirectToAction("UserList", "Admin");
                }

                foreach (var error in result.Errors)
                {
                    ModelState.AddModelError("", error.Description);
                }
            }

            return View(model);
        }
        // ── Edit a user's username / full name / email (admin: any number of times) ──
        [HttpGet]
        public async Task<IActionResult> EditUserDetails(string id, int page = 1, string? search = null)
        {
            var user = await _userManager.FindByIdAsync(id ?? "");
            if (user == null) return NotFound();
            ViewBag.Page = page; ViewBag.Search = search;
            ViewBag.SelfEdited = !await AccountDetails.CanSelfEditAsync(_db, user.Id);
            return View(new EditDetailsViewModel { UserId = user.Id, Username = user.UserName, FullName = user.FullName, Email = user.Email });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditUserDetails(EditDetailsViewModel vm, int page = 1, string? search = null)
        {
            var user = await _userManager.FindByIdAsync(vm.UserId ?? "");
            if (user == null) return NotFound();
            vm.Username = vm.Username?.Trim();
            vm.FullName = vm.FullName?.Trim();
            vm.Email = vm.Email?.Trim();
            ViewBag.Page = page; ViewBag.Search = search;
            ViewBag.SelfEdited = !await AccountDetails.CanSelfEditAsync(_db, user.Id);

            // Email can stay empty for a guest who hasn't added one yet
            foreach (var (field, error) in await AccountDetails.ValidateAsync(_userManager, user.Id, vm.Username, vm.FullName, vm.Email, emailRequired: !string.IsNullOrEmpty(user.Email)))
                ModelState.AddModelError(field, error);
            if (!ModelState.IsValid) return View(vm);

            var result = await AccountDetails.ApplyAsync(_userManager, user, vm.Username!, vm.FullName!, vm.Email);
            if (!result.Succeeded)
            {
                foreach (var e in result.Errors) ModelState.AddModelError(string.Empty, e.Description);
                return View(vm);
            }
            _notyf.Success("Details saved.");
            return RedirectToAction(nameof(UserList), new { page, search });
        }

        public async Task<IActionResult> UserList(int page = 1, string? search = null)
        {
            int pageSize = 10;

            var query = _userManager.Users.AsQueryable();

            if (!string.IsNullOrWhiteSpace(search))
                query = query.Where(u => u.FullName.Contains(search) || u.Email.Contains(search) || u.UserName.Contains(search));

            var totalUsers = await query.CountAsync();

            var users = await query
                .OrderBy(u => u.Email)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            // Batch-compute spins remaining for each user on this page
            var setting = await _db.SpinSettings.FirstOrDefaultAsync()
                ?? new SpinSetting { CooldownHours = 24, MaxSpinsPerPeriod = 1 };

            var userIds = users.Select(u => u.Id).ToList();

            // Only count free spins (not granted) for cooldown calculation
            var lastSpins = await _db.SpinHistories
                .Where(s => userIds.Contains(s.UserId) && !s.IsGrantedSpin)
                .GroupBy(s => s.UserId)
                .Select(g => new { UserId = g.Key, LastSpun = g.Max(s => s.SpunAt) })
                .ToListAsync();
            var lastSpinDict = lastSpins.ToDictionary(x => x.UserId, x => x.LastSpun);

            // Load all grants for this page's users into memory, sum in C#
            var allGrantRows = await _db.UserSpinGrants
                .Where(g => userIds.Contains(g.UserId))
                .ToListAsync();
            var grantsDict = allGrantRows
                .GroupBy(g => g.UserId)
                .ToDictionary(
                    grp => grp.Key,
                    grp => grp.Sum(g => Math.Max(0, g.SpinsGranted - g.SpinsUsed))
                );

            var now = DateTime.UtcNow;
            var spinsRemaining = users.ToDictionary(u => u.Id, u =>
            {
                bool lastSpinFound = lastSpinDict.TryGetValue(u.Id, out var lastSpun);
                bool regularAvailable = !lastSpinFound || lastSpun.AddHours(setting.CooldownHours) <= now;
                int granted = grantsDict.TryGetValue(u.Id, out var g) ? g : 0;
                return (regularAvailable ? 1 : 0) + granted;
            });

            // Password reset is offered for ordinary users only, never for admin accounts.
            // Accounts created before roles existed have no role, so "not an admin" is the test.
            var adminRoleIds = (await _userManager.GetUsersInRoleAsync(Roles.Admin))
                .Select(u => u.Id)
                .ToHashSet();

            var model = new UserListViewModel
            {
                Users = users,
                CurrentPage = page,
                TotalPages = (int)Math.Ceiling(totalUsers / (double)pageSize),
                Search = search,
                SpinsRemainingByUserId = spinsRemaining,
                PointsByUserId = await _db.PointBalances
                    .Where(b => userIds.Contains(b.UserId))
                    .ToDictionaryAsync(b => b.UserId, b => b.Balance),
                ResettableUserIds = users
                    .Where(u => !adminRoleIds.Contains(u.Id))
                    .Select(u => u.Id)
                    .ToHashSet(),
                InactiveUserIds = await AccountStatus.InactiveUserIdsAsync(_db)
            };

            return View(model);
        }

        // ── Reset a user's password ────────────────────────────────────
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetUserPassword(string id, int page = 1, string? search = null)
        {
            var back = RedirectToAction(nameof(UserList), new { page, search });

            var user = await _userManager.FindByIdAsync(id);
            if (user == null)
            {
                _notyf.Error("User not found.");
                return back;
            }

            // Users only — an admin account can't be reset from this list
            if (await _userManager.IsInRoleAsync(user, Roles.Admin))
            {
                _notyf.Error("Admin passwords cannot be reset from the user list.");
                return back;
            }

            var password = PasswordGenerator.Generate();
            var token = await _userManager.GeneratePasswordResetTokenAsync(user);
            var result = await _userManager.ResetPasswordAsync(user, token, password);

            if (!result.Succeeded)
            {
                _notyf.Error("Could not reset password: " + string.Join(" ", result.Errors.Select(e => e.Description)));
                return back;
            }

            // Clear any lockout from earlier failed logins
            await _userManager.SetLockoutEndDateAsync(user, null);
            await _userManager.ResetAccessFailedCountAsync(user);

            // Log the user out of every device that used the old password
            await _tokens.RevokeAllAsync(user.Id);

            if (!string.IsNullOrEmpty(user.Email))
            {
                var loginUrl = Url.Action("Login", "Login", null, Request.Scheme);
                var to = user.Email;
                var body = EmailSender.PasswordResetByAdminTemplate(user.FullName, to, password, loginUrl);

                // Send in the background so a slow mail server doesn't hold up the page
                _ = Task.Run(() => EmailSender.EmailSend(to, "Your Aliyah Lounge password has been reset", body));
            }

            // Shown once on the user list so the admin can pass it on if the email doesn't arrive
            TempData["ResetUserName"] = user.FullName;
            TempData["ResetUserEmail"] = user.Email;
            TempData["ResetPassword"] = password;
            return back;
        }

        // ── Make a user active or inactive ─────────────────────────────
        // Inactive users can't log in or send messages until made active again.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetUserActive(string id, bool active, int page = 1, string? search = null)
        {
            var back = RedirectToAction(nameof(UserList), new { page, search });

            var user = await _userManager.FindByIdAsync(id);
            if (user == null)
            {
                _notyf.Error("User not found.");
                return back;
            }
            if (await _userManager.IsInRoleAsync(user, Roles.Admin))
            {
                _notyf.Error("Admin accounts can't be made inactive.");
                return back;
            }

            await AccountStatus.SetInactiveAsync(_userManager, user, inactive: !active);
            if (!active)
                await _tokens.RevokeAllAsync(user.Id);   // log them out everywhere

            _notyf.Success(active ? $"{user.FullName} is active again." : $"{user.FullName} is now inactive.");
            return back;
        }

        // ── Spin Grants List ───────────────────────────────────────────
        public async Task<IActionResult> SpinGrants()
        {
            var grants = await _db.UserSpinGrants
                .Include(g => g.User)
                .OrderByDescending(g => g.GrantedAt)
                .ToListAsync();
            return View(grants);
        }

        // ── Spin Records ───────────────────────────────────────────────
        public async Task<IActionResult> SpinRecords()
        {
            var records = await _db.SpinHistories
                .Include(s => s.User)
                .OrderByDescending(s => s.SpunAt)
                .ToListAsync();
            return View(records);
        }

        // ── Spin Settings ──────────────────────────────────────────────
        [HttpGet]
        public async Task<IActionResult> SpinSettings()
        {
            var setting = await _db.SpinSettings.FirstOrDefaultAsync()
                ?? new SpinSetting { CooldownHours = 24, MaxSpinsPerPeriod = 5 };

            var vm = new SpinSettingViewModel
            {
                Id = setting.Id,
                CooldownHours = setting.CooldownHours,
                MaxSpinsPerPeriod = setting.MaxSpinsPerPeriod,
                RulesText = setting.RulesText
            };
            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SpinSettings(SpinSettingViewModel vm)
        {
            if (!ModelState.IsValid) return View(vm);

            var setting = await _db.SpinSettings.FirstOrDefaultAsync();
            if (setting == null)
            {
                setting = new SpinSetting();
                _db.SpinSettings.Add(setting);
            }
            setting.CooldownHours = vm.CooldownHours;
            setting.MaxSpinsPerPeriod = vm.MaxSpinsPerPeriod;
            setting.RulesText = string.IsNullOrWhiteSpace(vm.RulesText) ? null : vm.RulesText.Trim();
            await _db.SaveChangesAsync();

            _notyf.Success("Spin settings saved.");
            return RedirectToAction(nameof(SpinSettings));
        }

        // ── Spin Prizes ────────────────────────────────────────────────
        [HttpGet]
        public async Task<IActionResult> SpinPrizes()
        {
            var prizes = await _db.SpinPrizes.OrderBy(p => p.SortOrder).ToListAsync();
            return View(prizes);
        }

        [HttpGet]
        public IActionResult CreateSpinPrize() => View(new SpinPrizeViewModel());

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateSpinPrize(SpinPrizeViewModel vm)
        {
            CheckCashoutRange(vm);
            if (!ModelState.IsValid) return View(vm);

            _db.SpinPrizes.Add(new SpinPrize
            {
                Label = vm.Label,
                Amount = vm.Amount,
                Points = vm.Points,
                BonusSpins = vm.BonusSpins,
                MinCashout = vm.MinCashout,
                MaxCashout = vm.MaxCashout,
                Weight = vm.Weight,
                SortOrder = vm.SortOrder,
                IsActive = vm.IsActive
            });
            await _db.SaveChangesAsync();
            _notyf.Success("Prize added.");
            return RedirectToAction(nameof(SpinPrizes));
        }

        [HttpGet]
        public async Task<IActionResult> EditSpinPrize(int id)
        {
            var prize = await _db.SpinPrizes.FindAsync(id);
            if (prize == null) return NotFound();

            var vm = new SpinPrizeViewModel
            {
                Id = prize.Id,
                Label = prize.Label,
                Amount = prize.Amount,
                Points = prize.Points,
                BonusSpins = prize.BonusSpins,
                MinCashout = prize.MinCashout,
                MaxCashout = prize.MaxCashout,
                Weight = prize.Weight,
                SortOrder = prize.SortOrder,
                IsActive = prize.IsActive
            };
            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditSpinPrize(SpinPrizeViewModel vm)
        {
            CheckCashoutRange(vm);
            if (!ModelState.IsValid) return View(vm);

            var prize = await _db.SpinPrizes.FindAsync(vm.Id);
            if (prize == null) return NotFound();

            prize.Label = vm.Label;
            prize.Amount = vm.Amount;
            prize.Points = vm.Points;
            prize.BonusSpins = vm.BonusSpins;
            prize.MinCashout = vm.MinCashout;
            prize.MaxCashout = vm.MaxCashout;
            prize.Weight = vm.Weight;
            prize.SortOrder = vm.SortOrder;
            prize.IsActive = vm.IsActive;
            await _db.SaveChangesAsync();

            _notyf.Success("Prize updated.");
            return RedirectToAction(nameof(SpinPrizes));
        }

        private void CheckCashoutRange(SpinPrizeViewModel vm)
        {
            if (vm.MinCashout.HasValue && vm.MaxCashout.HasValue && vm.MaxCashout < vm.MinCashout)
                ModelState.AddModelError(nameof(vm.MaxCashout), "Max cashout can't be less than min cashout.");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteSpinPrize(int id)
        {
            var prize = await _db.SpinPrizes.FindAsync(id);
            if (prize != null)
            {
                _db.SpinPrizes.Remove(prize);
                await _db.SaveChangesAsync();
                _notyf.Success("Prize deleted.");
            }
            return RedirectToAction(nameof(SpinPrizes));
        }

        // ── Grant Spins ────────────────────────────────────────────────
        [HttpGet]
        public async Task<IActionResult> GrantSpins(string? userId = null)
        {
            var vm = new GrantSpinsViewModel
            {
                UserId = userId,
                Users = await _userManager.Users.OrderBy(u => u.FullName).ToListAsync()
            };
            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> GrantSpins(GrantSpinsViewModel vm)
        {
            vm.Users = await _userManager.Users.OrderBy(u => u.FullName).ToListAsync();
            if (!ModelState.IsValid) return View(vm);

            var adminId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            _db.UserSpinGrants.Add(new UserSpinGrant
            {
                UserId = vm.UserId,
                SpinsGranted = vm.SpinsToGrant,
                SpinsUsed = 0,
                GrantedAt = DateTime.UtcNow,
                Note = vm.Note,
                GrantedByAdminId = adminId
            });
            await _db.SaveChangesAsync();

            var user = await _userManager.FindByIdAsync(vm.UserId);
            // Update the count on the user's open Spin page right away
            try
            {
                var hub = HttpContext.RequestServices.GetRequiredService<IHubContext<ChatHub>>();
                await hub.Clients.User(vm.UserId).SendAsync("SpinsUpdated");
            }
            catch { /* the grant is saved; the page also refreshes on its own */ }

            // Notifications tab + phone push: "You got N bonus spins!"
            await HttpContext.RequestServices.GetRequiredService<NotificationService>().NotifySpinsGrantedAsync(vm.UserId, vm.SpinsToGrant);

            _notyf.Success($"Granted {vm.SpinsToGrant} spin(s) to {user?.FullName ?? user?.Email}.");
            return RedirectToAction(nameof(GrantSpins));
        }
        //[AllowAnonymous]
        //public IActionResult Login()
        //{
        //    return View();
        //}

        //[AllowAnonymous]
        //[HttpPost]
        //[ValidateAntiForgeryToken]
        //public async Task<IActionResult> Login(LoginViewModel vm)
        //{
        //    if (!ModelState.IsValid)
        //    {
        //        _notyf.Error("Internal Error Occurred!!");
        //        return View(vm);
        //    }

        //    var user = await _userManager.FindByNameAsync(vm.Username);
        //    if (user == null)
        //    {
        //        _notyf.Error("Invalid username or password!!");
        //        return View(vm);
        //    }

        //    var result = await _signInManager.PasswordSignInAsync(
        //        vm.Username,
        //        vm.Password,
        //        isPersistent: true,
        //        lockoutOnFailure: true
        //    );
        //    if (result.IsLockedOut)
        //    {
        //        _notyf.Error("Account locked out.");
        //        return View(vm);
        //    }

        //    if (result.IsNotAllowed)
        //    {
        //        _notyf.Error("Login not allowed (email not confirmed or disabled).");
        //        return View(vm);
        //    }

        //    if (result.RequiresTwoFactor)
        //    {
        //        _notyf.Warning("Two-factor authentication required.");
        //        return View(vm);
        //    }

        //    if (!result.Succeeded)
        //    {
        //        _notyf.Error("Invalid username or password.");
        //        return View(vm);
        //    }

        //    // 🔐 ROLE-BASED REDIRECT
        //    if (await _userManager.IsInRoleAsync(user, "Admin"))
        //        return RedirectToAction("Index", "Admin");

        //    return RedirectToAction("Index", "UserDashboard");
        //}
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AccessDenied()
        {
            return View();
        }
        [BlockWhenAdminPasswordLocked]   // demo site: admin password stays fixed
        public IActionResult ChangePassword()
        {
            return View();
        }

        [BlockWhenAdminPasswordLocked]
        [HttpPost]
        public async Task<IActionResult> ChangePassword(ChangePasswordViewModel vm)
        {
            if (!ModelState.IsValid)
            {
                IEnumerable<ModelError> allErrors = ModelState.Values.SelectMany(v => v.Errors);
            }
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier) as string;
            if (userId == null)
            {
                _notyf.Error("Cannot find logged in user id!!");
                return View(vm);
            }

            var user = await _userManager.FindByIdAsync(userId) ?? throw new Exception("User not found");
            var result = await _userManager.ChangePasswordAsync(user, vm.OldPassword, vm.NewPassword);

            if (!result.Succeeded)
            {
                _notyf.Error("Password mismatch!!");
                return View(vm);
            }
            // Log out other devices; keep this one logged in with fresh tokens
            await _tokens.RevokeAllAsync(user.Id);
            await _tokens.SignInAsync(HttpContext, user);
            _notyf.Success("Password changed successfully.");
            return View();
        }
    }
}
