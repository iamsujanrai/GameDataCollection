using AspNetCoreHero.ToastNotification.Abstractions;
using GameDataCollection.Models;
using GameDataCollection.Services;
using GameDataCollection.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GameDataCollection.Controllers
{
    /// <summary>
    /// Admin → Email List: the addresses that get the daily report email.
    /// Add, edit, and switch each address on (active) or off (inactive).
    /// </summary>
    [Authorize(Roles = "Admin")]
    [AutoValidateAntiforgeryToken]
    public class EmailSetupController : Controller
    {
        private readonly IEmailSetupService _emailService;
        private readonly INotyfService _notyf;

        public EmailSetupController(IEmailSetupService emailService, INotyfService notyf)
        {
            _emailService = emailService;
            _notyf = notyf;
        }

        public async Task<IActionResult> Index()
        {
            var vm = new EmailIndexViewModel
            {
                Emails = (await _emailService.GetAll())
                    .OrderByDescending(e => e.IsActive)
                    .ThenBy(e => e.MemberEmail)
                    .ToList()
            };
            return View(vm);
        }

        [HttpGet]
        public IActionResult Create()
        {
            return View("Edit", new EmailSetupViewModel());
        }

        [HttpPost]
        public async Task<IActionResult> Create(EmailSetupViewModel vm)
        {
            vm.Id = 0;
            if (!await ValidateAsync(vm))
                return View("Edit", vm);

            await _emailService.Save(new Email { MemberEmail = vm.MemberEmail!, IsActive = vm.IsActive });
            _notyf.Success($"{vm.MemberEmail} added to the email list.");
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public IActionResult Edit(long id)
        {
            var email = _emailService.GetById(id);
            if (email is null)
            {
                _notyf.Error("Email not found.");
                return RedirectToAction(nameof(Index));
            }
            return View(new EmailSetupViewModel { Id = email.Id, MemberEmail = email.MemberEmail, IsActive = email.IsActive });
        }

        [HttpPost]
        public async Task<IActionResult> Edit(EmailSetupViewModel vm)
        {
            var email = _emailService.GetById(vm.Id);
            if (email is null)
            {
                _notyf.Error("Email not found.");
                return RedirectToAction(nameof(Index));
            }
            if (!await ValidateAsync(vm))
                return View(vm);

            email.MemberEmail = vm.MemberEmail!;
            email.IsActive = vm.IsActive;
            _emailService.Update(email);
            _notyf.Success("Email updated.");
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        public IActionResult ToggleStatus(long id)
        {
            var email = _emailService.GetById(id);
            if (email is null)
            {
                _notyf.Error("Email not found.");
                return RedirectToAction(nameof(Index));
            }

            _emailService.ToggleStatus(email);
            _notyf.Success(email.IsActive
                ? $"{email.MemberEmail} is active and will get the daily report."
                : $"{email.MemberEmail} is inactive and won't get the daily report.");
            return RedirectToAction(nameof(Index));
        }

        // Trims the address and checks it isn't already on the list (another row with the same address)
        private async Task<bool> ValidateAsync(EmailSetupViewModel vm)
        {
            vm.MemberEmail = vm.MemberEmail?.Trim();
            ModelState.Remove(nameof(vm.MemberEmail));
            TryValidateModel(vm);
            if (!ModelState.IsValid)
                return false;

            var duplicate = (await _emailService.GetAll()).Any(e =>
                e.Id != vm.Id && string.Equals(e.MemberEmail.Trim(), vm.MemberEmail, StringComparison.OrdinalIgnoreCase));
            if (duplicate)
            {
                ModelState.AddModelError(nameof(vm.MemberEmail), "This email is already on the list.");
                return false;
            }
            return true;
        }
    }
}
