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

        public GameRecordController(UserDbContext context, IGameRecordService gameRecordService, INotyfService notyf,IEmailSetupService emailSetupService, IHttpClientFactory clientFactory, UserManager<User> userManager, SignInManager<User> signInManager)
        {
            _signInManager = signInManager;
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

        // Sign-up: full name, email and a password the user chooses. Creates the login
        // account, signs the user in and opens the chat.
        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(RegisterViewModel vm)
        {
            vm.FullName = vm.FullName?.Trim() ?? "";
            vm.Email = vm.Email?.Trim() ?? "";
            vm.ReferralCode = string.IsNullOrWhiteSpace(vm.ReferralCode) ? null : vm.ReferralCode.Trim();
            if (!ModelState.IsValid)
                return View(vm);

            // Referral code is optional, but if one is typed it has to belong to someone
            User? referrer = null;
            if (vm.ReferralCode != null)
            {
                referrer = await Referrals.FindReferrerAsync(_userManager, _context, vm.ReferralCode);
                if (referrer == null)
                {
                    ModelState.AddModelError(nameof(RegisterViewModel.ReferralCode),
                        "We couldn't find that referral code. Check it, or leave it empty.");
                    return View(vm);
                }
            }

            try
            {
                // CAPTCHA Verification
                var recaptchaResponse = Request.Form["g-recaptcha-response"];
                var secretKey = "6LeK_i0rAAAAAK69ipD4G4a2mE1dMsdnrMEzd3ne"; // Replace this with your actual key

                var client = _clientFactory.CreateClient();
                var response = await client.PostAsync($"https://www.google.com/recaptcha/api/siteverify?secret={secretKey}&response={Uri.EscapeDataString(recaptchaResponse.ToString())}", null);
                var jsonString = await response.Content.ReadAsStringAsync();
                var captchaResult = JsonSerializer.Deserialize<GoogleCaptchaResponse>(jsonString);

                if (captchaResult == null || !captchaResult.success)
                {
                    ModelState.AddModelError(string.Empty, "Please tick \"I'm not a robot\" and try again.");
                    return View(vm);
                }

                var normalized = _userManager.NormalizeEmail(vm.Email);
                var exists = await _userManager.Users
                    .AnyAsync(u => u.NormalizedEmail == normalized || u.NormalizedUserName == normalized);
                if (exists)
                {
                    // The page offers to log in or reset the password for this email
                    ViewBag.ExistingEmail = vm.Email;
                    return View(vm);
                }

                var user = new User
                {
                    UserName = vm.Email,
                    Email = vm.Email,
                    FullName = vm.FullName,
                    EmailConfirmed = true
                };
                var result = await _userManager.CreateAsync(user, vm.Password);
                if (!result.Succeeded)
                {
                    foreach (var error in result.Errors)
                    {
                        var key = error.Code.StartsWith("Password") ? nameof(RegisterViewModel.Password) : string.Empty;
                        ModelState.AddModelError(key, error.Description);
                    }
                    return View(vm);
                }

                await _userManager.AddToRoleAsync(user, Roles.User);
                await AccountCreatedDate.StampAsync(_userManager, user, DateTime.UtcNow);
                if (referrer != null)
                    await Referrals.SetReferredByAsync(_userManager, user, referrer);
                await Referrals.GetOrCreateCodeAsync(_userManager, _context, user);
                await _signInManager.SignInAsync(user, isPersistent: true);

                // Welcome email in the background so the page doesn't wait on the mail server
                var welcome = $"<p>{System.Net.WebUtility.HtmlEncode(EmailSender.RegisterTemplate(vm.FullName))}</p>";
                var to = vm.Email;
                _ = Task.Run(() => EmailSender.EmailSend(to, "Welcome to Aliya Gaming", welcome));

                _notyf.Success($"Welcome, {vm.FullName}!");
                return Redirect("/Chat/Index");
            }
            catch (Exception)
            {
                ModelState.AddModelError(string.Empty, "Something went wrong. Please try again.");
                return View(vm);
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
                Games=GetGames(),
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

        private List<SelectListItem> GetGames()
        {
            return [.. _context.Games.Select(g => new SelectListItem
            {
                Value = g.Id.ToString(),
                Text = g.Name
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
