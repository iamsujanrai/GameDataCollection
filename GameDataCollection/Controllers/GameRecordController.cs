using AspNetCoreHero.ToastNotification.Abstractions;
using GameDataCollection.DbContext;
using GameDataCollection.Extension;
using GameDataCollection.Models;
using GameDataCollection.Services;
using GameDataCollection.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Text.Json;

namespace GameDataCollection.Controllers
{
    public class GameRecordController : Controller
    {
        private readonly UserDbContext _context;
        private readonly IGameRecordService _gameRecordService;
        private readonly INotyfService _notyf;
        private readonly IEmailSetupService _emailSetupService;
        private readonly IHttpClientFactory _clientFactory;
        private readonly UserManager<User> _userManager;
        private readonly SignInManager<User> _signInManager;
        private readonly IEmailVerificationService _emailVerification;

        public GameRecordController(UserDbContext context, IGameRecordService gameRecordService, INotyfService notyf,IEmailSetupService emailSetupService, IHttpClientFactory clientFactory, UserManager<User> userManager, SignInManager<User> signInManager, IEmailVerificationService emailVerification)
        {
            _signInManager = signInManager;
            _emailVerification = emailVerification;
            _context = context;
            _gameRecordService = gameRecordService;
            _notyf = notyf;
            _emailSetupService = emailSetupService;
            _clientFactory = clientFactory;
            _userManager = userManager;
        }

        [HttpGet]
        [AllowAnonymous]
        public IActionResult Index()
        {
            return View(Create());
        }

        [HttpGet]
        [AllowAnonymous]

        public IActionResult Create(string? @ref = null)
        {
            // Already logged in: nothing to sign up for
            if (User.Identity?.IsAuthenticated == true)
                return User.IsInRole("Admin") ? Redirect("/Chat/AdminChat") : Redirect("/Chat/Index");

            // An invite link (/GameRecord/Create?ref=CODE) fills in the referral code
            return View(new RegisterViewModel { ReferralCode = @ref?.Trim() });
        }

        // Sign-up: full name, email and any password the user chooses. Creates the account
        // (email not verified yet), signs the user in and opens the chat. Verifying the email
        // is up to the user: Profile → Verify email sends a 6-digit code.
        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(RegisterViewModel vm)
        {
            // The login page's sign-up popup sends this in the background and wants JSON back
            var wantsJson = Request.Headers["X-Requested-With"] == "fetch";
            IActionResult Fail()
            {
                if (!wantsJson) return View(vm);
                var errors = ModelState.Where(kv => kv.Value != null && kv.Value.Errors.Count > 0)
                    .ToDictionary(kv => kv.Key.Length == 0 ? "_" : kv.Key, kv => kv.Value!.Errors[0].ErrorMessage);
                return BadRequest(new { errors, existingEmail = ViewBag.ExistingEmail as string });
            }

            vm.FullName = vm.FullName?.Trim() ?? "";
            vm.Email = vm.Email?.Trim() ?? "";
            vm.Username = vm.Username?.Trim() ?? "";
            vm.ReferralCode = string.IsNullOrWhiteSpace(vm.ReferralCode) ? null : vm.ReferralCode.Trim();
            if (!ModelState.IsValid)
                return Fail();

            // Username: right characters, and nobody else has it
            var nameProblem = Usernames.FormatProblem(vm.Username);
            if (nameProblem == null && await Usernames.IsTakenAsync(_userManager, vm.Username))
                nameProblem = $"That username is taken. Try {await Usernames.MakeUniqueAsync(_userManager, vm.Username)}.";
            if (nameProblem != null)
            {
                ModelState.AddModelError(nameof(RegisterViewModel.Username), nameProblem);
                return Fail();
            }

            // Referral code is optional, but if one is typed it has to belong to someone
            User? referrer = null;
            if (vm.ReferralCode != null)
            {
                referrer = await Referrals.FindReferrerAsync(_userManager, _context, vm.ReferralCode);
                if (referrer == null)
                {
                    ModelState.AddModelError(nameof(RegisterViewModel.ReferralCode),
                        "We couldn't find that referral code. Check it, or leave it empty.");
                    return Fail();
                }
            }

            try
            {
                var normalized = _userManager.NormalizeEmail(vm.Email);
                var exists = await _userManager.Users
                    .AnyAsync(u => u.NormalizedEmail == normalized || u.NormalizedUserName == normalized);
                if (exists)
                {
                    // The page offers to log in or reset the password for this email
                    ViewBag.ExistingEmail = vm.Email;
                    return Fail();
                }

                var user = new User
                {
                    UserName = vm.Username,
                    Email = vm.Email,
                    FullName = vm.FullName,
                    EmailConfirmed = false   // until they choose to verify it from their profile
                };
                var result = await _userManager.CreateAsync(user, vm.Password);
                if (!result.Succeeded)
                {
                    foreach (var error in result.Errors)
                    {
                        var key = error.Code.StartsWith("Password") ? nameof(RegisterViewModel.Password) : string.Empty;
                        ModelState.AddModelError(key, error.Description);
                    }
                    return Fail();
                }

                await _userManager.AddToRoleAsync(user, Roles.User);
                await AccountCreatedDate.StampAsync(_userManager, user, DateTime.UtcNow);
                if (referrer != null)
                    await Referrals.SetReferredByAsync(_userManager, user, referrer);
                await Referrals.GetOrCreateCodeAsync(_userManager, _context, user);

                // Straight in: verifying the email is optional (Profile → Verify email)
                await HttpContext.RequestServices.GetRequiredService<GameDataCollection.Auth.TokenService>().SignInAsync(HttpContext, user);

                // Tell whoever referred them (Notifications tab + phone push)
                await HttpContext.RequestServices.GetRequiredService<NotificationService>().NotifyReferrerAsync(user);

                _notyf.Success($"Welcome, {user.FullName}!");
                return wantsJson ? Json(new { ok = true, redirect = "/Chat/Index" }) : Redirect("/Chat/Index");
            }
            catch (Exception)
            {
                ModelState.AddModelError(string.Empty, "Something went wrong. Please try again.");
                return Fail();
            }
        }

        [HttpGet]
        [Authorize(Roles = "Admin")]
        public IActionResult Edit(int id)
        {
            var record = _gameRecordService.getById(id);
            var vm=Copy(record);
            return View(vm);
        }
        private GameRecordViewModel Copy(GameRecord record)
        {
            var gameRecordVm = new GameRecordViewModel()
            {
                Id=record.Id,
                Email = record.Email,
                FacebookName=record.FacebookName,
                FullName=record.FullName,
                GameId=record.GameId,
                GameUserId=record.GameUserId,
                PhoneNumber=record.PhoneNumber,
                RefferedBy=record.RefferedBy,
                StateId=record.StateId,
                CreatedDateTime=record.CreatedDateTime,
                ExpiryDateTime=record.ExpiryDateTime,
                Games=GetGames(record.GameId),
                States=GetStates()
            };
            return gameRecordVm;
        }
        private void CopyFromGameRecordViewModel(GameRecordViewModel vm, GameRecord record)
        {
            record.Id = (int)vm.Id;
            record.FullName = vm.FullName;
            record.PhoneNumber = vm.PhoneNumber;
            record.RefferedBy = vm.RefferedBy;
            record.Email = vm.Email;
            record.FacebookName = vm.FacebookName;
            record.GameUserId = vm.GameUserId;
            record.GameId = vm.GameId;
            record.StateId = vm.StateId;
            record.CreatedDateTime=Convert.ToDateTime(vm.CreatedDateTime);
            record.ExpiryDateTime=Convert.ToDateTime(vm.ExpiryDateTime);
        }

        [HttpPost]
        [Authorize(Roles = "Admin")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(GameRecordViewModel vm)
        {
            try
            {
                if (!ModelState.IsValid)
                {
                    _notyf.Error("Internal Error Occurred!!");
                }
                var record = _gameRecordService.getById((int)vm.Id);
                CopyFromGameRecordViewModel(vm,record);
                _gameRecordService.Edit(record);
                _notyf.Success("Edit Sucessfully");
                return Redirect("/admin/index");
            }
            catch (Exception)
            {
                throw;
            }
        }
        [HttpGet]
        [Authorize(Roles = "Admin")]
        public IActionResult Delete(int id)
        {
            var vm = new GameRecordViewModel
            {
                Games = GetGames(),
                States = GetStates()
            };
            var record = _gameRecordService.getById(id);
            _gameRecordService.Delete(record);
            _notyf.Success("Deleted sucessfully");
            return Redirect("/admin/index");
        }

        private List<SelectListItem> GetStates()
        {
            return [.. _context.States.Select(s => new SelectListItem
            {
                Value = s.Id.ToString(),
                Text = s.Name
            })];
        }

        // Active games only, plus the record's current game even if it was made inactive
        private List<SelectListItem> GetGames(long? keepGameId = null)
        {
            return [.. _context.Games
                .Where(g => g.IsActive || g.Id == keepGameId)
                .OrderBy(g => g.Name)
                .Select(g => new SelectListItem
                {
                    Value = g.Id.ToString(),
                    Text = g.IsActive ? g.Name : g.Name + " (inactive)"
                })];
        }
        [HttpGet]
        [AllowAnonymous]
        public IActionResult Congratulation()
        {
            return View();
        }
    }
    public class GoogleCaptchaResponse
    {
        public bool success { get; set; }
        public string challenge_ts { get; set; }
        public string hostname { get; set; }
        public List<string> errorCodes { get; set; }
    }
}
