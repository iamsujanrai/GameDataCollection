using AspNetCoreHero.ToastNotification.Abstractions;
using GameDataCollection.Auth;
using GameDataCollection.Extension;
using GameDataCollection.Models;
using GameDataCollection.Services;
using GameDataCollection.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace GameDataCollection.Controllers
{
    [Route("Account")]
    public class LoginController : Controller
    {
        private readonly SignInManager<User> _signInManager;
        private readonly UserManager<User> _userManager;
        private readonly IGameRecordService _gameRecordService;
        private readonly INotyfService _notyf;
        private readonly TokenService _tokens;
        private readonly IEmailVerificationService _emailVerification;

        public LoginController(SignInManager<User> signInManager, UserManager<User> userManager, IGameRecordService gameRecordService, INotyfService notyf, TokenService tokens, IEmailVerificationService emailVerification)
        {
            _signInManager = signInManager;
            _userManager = userManager;
            _gameRecordService = gameRecordService;
            _notyf = notyf;
            _tokens = tokens;
            _emailVerification = emailVerification;
        }
        [Authorize(Roles = "Admin")]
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
        [AllowAnonymous]
        [Route("Login")]
        public IActionResult Login()
        {
            return View();
        }
        [AllowAnonymous]
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Route("Login")]
        public async Task<IActionResult> Login(LoginViewModel vm)
        {
            if (!ModelState.IsValid)
            {
                _notyf.Error("Internal Error Occurred!!");
                return View(vm);
            }

            var user = await _userManager.FindByNameAsync(vm.Username);
            if (user == null)
            {
                _notyf.Error("Invalid username or password!!");
                return View(vm);
            }

            // Checks the password, lockout and confirmed email without setting the old Identity cookie
            var result = await _signInManager.CheckPasswordSignInAsync(user, vm.Password, lockoutOnFailure: true);
            if (result.IsLockedOut)
            {
                _notyf.Error("Account locked out.");
                return View(vm);
            }

            if (result.IsNotAllowed)
            {
                // Signed up but never entered the emailed code: check the password, then send a code
                if (!user.EmailConfirmed && !string.IsNullOrEmpty(user.Email))
                {
                    if (await _userManager.IsLockedOutAsync(user))
                    {
                        _notyf.Error("Account locked out.");
                        return View(vm);
                    }
                    if (!await _userManager.CheckPasswordAsync(user, vm.Password))
                    {
                        await _userManager.AccessFailedAsync(user);
                        _notyf.Error("Invalid username or password.");
                        return View(vm);
                    }
                    await _userManager.ResetAccessFailedCountAsync(user);
                    await _emailVerification.SendCodeAsync(user);   // skipped if one was sent under a minute ago
                    _notyf.Information("Please verify your email first. We've sent you a code.");
                    return RedirectToAction(nameof(VerifyEmail), new { email = user.Email });
                }

                _notyf.Error("Login not allowed (email not confirmed or disabled).");
                return View(vm);
            }

            if (result.RequiresTwoFactor)
            {
                _notyf.Warning("Two-factor authentication required.");
                return View(vm);
            }

            if (!result.Succeeded)
            {
                _notyf.Error("Invalid username or password.");
                return View(vm);
            }

            if (await AccountStatus.IsInactiveAsync(_userManager, user))
            {
                _notyf.Error(AccountStatus.InactiveMessage);
                return View(vm);
            }

            // Issue the JWT + refresh token cookies
            await _tokens.SignInAsync(HttpContext, user);

            // 🔐 ROLE-BASED REDIRECT
            if (await _userManager.IsInRoleAsync(user, "Admin"))
                return RedirectToAction("Index", "Admin");

            return RedirectToAction("Index", "Chat");   // users open on the Chats tab
        }
        [HttpPost]
        [Route("Logout")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            await _tokens.SignOutAsync(HttpContext);
            await _signInManager.SignOutAsync(); // also clears any old Identity cookie
            return RedirectToAction("Login");
        }

        [AllowAnonymous]
        [HttpGet]
        [Route("ForgotPassword")]
        public IActionResult ForgotPassword()
        {
            return View();
        }

        [AllowAnonymous]
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Route("ForgotPassword")]
        public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel vm)
        {
            if (!ModelState.IsValid)
            {
                _notyf.Error("Please enter a valid email address.");
                return View(vm);
            }

            var normalized = _userManager.NormalizeEmail(vm.Email.Trim());
            var user = await _userManager.Users
                .FirstOrDefaultAsync(u => u.NormalizedEmail == normalized || u.NormalizedUserName == normalized);

            if (user != null && !string.IsNullOrEmpty(user.Email) && !await IsLockedAdminAsync(user))
            {
                var token = await _userManager.GeneratePasswordResetTokenAsync(user);
                var resetUrl = Url.Action("ResetPassword", "Login", new { userId = user.Id, token }, Request.Scheme);
                var to = user.Email;
                var body = EmailSender.PasswordResetTemplate(user.FullName, resetUrl);

                // Send in the background so the response time doesn't reveal whether the account exists
                _ = Task.Run(() => EmailSender.EmailSend(to, "Reset your Aliya Lounge password", body));
            }

            // Same message whether or not the account exists, so this page can't be used to find registered emails
            ViewBag.Sent = true;
            return View();
        }

        // Demo site only: the shared admin account's password can't be reset by email
        private async Task<bool> IsLockedAdminAsync(User user) =>
            HttpContext.RequestServices.GetRequiredService<IConfiguration>().AdminPasswordLocked()
            && await _userManager.IsInRoleAsync(user, Roles.Admin);

        [AllowAnonymous]
        [HttpGet]
        [Route("ResetPassword")]
        public IActionResult ResetPassword(string? userId, string? token)
        {
            if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(token))
            {
                _notyf.Error("This password reset link is invalid.");
                return RedirectToAction(nameof(ForgotPassword));
            }
            return View(new ResetPasswordViewModel { UserId = userId, Token = token });
        }

        [AllowAnonymous]
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Route("ResetPassword")]
        public async Task<IActionResult> ResetPassword(ResetPasswordViewModel vm)
        {
            if (!ModelState.IsValid)
                return View(vm);

            var user = await _userManager.FindByIdAsync(vm.UserId);
            // Demo site: the shared admin password can't be reset (Demo:LockAdminPassword)
            if (user != null && await IsLockedAdminAsync(user))
            {
                _notyf.Error(FeatureFlags.AdminPasswordLockedMessage);
                return RedirectToAction(nameof(Login));
            }
            var result = user == null
                ? IdentityResult.Failed(new IdentityError { Code = "InvalidToken" })
                : await _userManager.ResetPasswordAsync(user, vm.Token, vm.NewPassword);

            if (!result.Succeeded)
            {
                if (result.Errors.Any(e => e.Code == "InvalidToken"))
                {
                    _notyf.Error("This password reset link is invalid or has expired. Please request a new one.");
                    return RedirectToAction(nameof(ForgotPassword));
                }
                foreach (var error in result.Errors)
                    ModelState.AddModelError(string.Empty, error.Description);
                return View(vm);
            }

            // Unlock the account in case it was locked by earlier failed logins
            await _userManager.SetLockoutEndDateAsync(user!, null);
            await _userManager.ResetAccessFailedCountAsync(user!);

            // The reset link arrived by email, which proves they own it
            if (!user!.EmailConfirmed)
            {
                user.EmailConfirmed = true;
                await _userManager.UpdateAsync(user);
            }

            // Log out every device that was signed in with the old password
            await _tokens.RevokeAllAsync(user!.Id);

            _notyf.Success("Your password has been reset. Please log in.");
            return RedirectToAction(nameof(Login));
        }

        // ---- Email verification (OTP) after sign-up ----

        private async Task<User?> FindUnverifiedAsync(string? email)
        {
            if (string.IsNullOrWhiteSpace(email)) return null;
            var normalized = _userManager.NormalizeEmail(email.Trim());
            var user = await _userManager.Users.FirstOrDefaultAsync(u => u.NormalizedEmail == normalized);
            return user is { EmailConfirmed: false } ? user : null;
        }

        [AllowAnonymous]
        [HttpGet]
        [Route("VerifyEmail")]
        public async Task<IActionResult> VerifyEmail(string? email)
        {
            var user = await FindUnverifiedAsync(email);
            if (user == null)
                return RedirectToAction(nameof(Login));   // unknown, or already verified

            return View(new VerifyEmailViewModel
            {
                Email = user.Email!,
                ResendInSeconds = await _emailVerification.SecondsUntilResendAsync(user)
            });
        }

        [AllowAnonymous]
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Route("VerifyEmail")]
        public async Task<IActionResult> VerifyEmail(VerifyEmailViewModel vm)
        {
            var user = await FindUnverifiedAsync(vm.Email);
            if (user == null)
            {
                _notyf.Information("Your email is already verified. Please log in.");
                return RedirectToAction(nameof(Login));
            }

            vm.ResendInSeconds = await _emailVerification.SecondsUntilResendAsync(user);
            if (!ModelState.IsValid)
                return View(vm);

            var result = await _emailVerification.VerifyAsync(user, vm.Code);
            switch (result.Status)
            {
                case OtpCheck.LockedOut:
                    ModelState.AddModelError(nameof(vm.Code),
                        $"Too many wrong codes. Try again in {result.LockedMinutes} minute{(result.LockedMinutes == 1 ? "" : "s")}.");
                    return View(vm);
                case OtpCheck.Invalid:
                    ModelState.AddModelError(nameof(vm.Code), result.AttemptsLeft > 0
                        ? $"That code isn't right or has expired. {result.AttemptsLeft} attempt{(result.AttemptsLeft == 1 ? "" : "s")} left."
                        : "That code isn't right or has expired.");
                    return View(vm);
                case OtpCheck.AlreadyVerified:
                    return RedirectToAction(nameof(Login));
            }

            if (await AccountStatus.IsInactiveAsync(_userManager, user))
            {
                _notyf.Error(AccountStatus.InactiveMessage);
                return RedirectToAction(nameof(Login));
            }

            // Verified: log them in and send the welcome email
            await _tokens.SignInAsync(HttpContext, user);
            var welcome = $"<p>{System.Net.WebUtility.HtmlEncode(EmailSender.RegisterTemplate(user.FullName))}</p>";
            var to = user.Email!;
            _ = Task.Run(() => EmailSender.EmailSend(to, "Welcome to Aliya Lounge", welcome));

            _notyf.Success($"Welcome, {user.FullName}!");
            return Redirect("/Chat/Index");
        }

        [AllowAnonymous]
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Route("ResendCode")]
        public async Task<IActionResult> ResendCode(string? email)
        {
            var user = await FindUnverifiedAsync(email);
            if (user == null)
                return RedirectToAction(nameof(Login));

            var wait = await _emailVerification.SendCodeAsync(user);
            if (wait > 0)
                _notyf.Warning($"Please wait {wait} seconds before asking for another code.");
            else
                _notyf.Success("We've sent you a new code.");
            return RedirectToAction(nameof(VerifyEmail), new { email = user.Email });
        }

        [AllowAnonymous]
        [Route("AccessDenied")]
        public IActionResult AccessDenied()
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
