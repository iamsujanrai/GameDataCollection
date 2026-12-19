using AspNetCoreHero.ToastNotification.Abstractions;
using GameDataCollection.DbContext;
using GameDataCollection.Models;
using GameDataCollection.Services;
using GameDataCollection.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GameDataCollection.Controllers
{
    /// <summary>
    /// Admin → Payment Methods: the QR image, link and note for Chime, Venmo, Cash App, …
    /// When a user's chat message mentions an active one, the chat replies with it automatically.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [AutoValidateAntiforgeryToken]
    public class AdminPaymentsController : Controller
    {
        private static readonly string[] ImageTypes = { ".jpg", ".jpeg", ".png", ".gif", ".webp" };
        private const long MaxImageBytes = 5 * 1024 * 1024;

        private readonly UserDbContext _db;
        private readonly IWebHostEnvironment _env;
        private readonly INotyfService _notyf;

        public AdminPaymentsController(UserDbContext db, IWebHostEnvironment env, INotyfService notyf)
        {
            _db = db;
            _env = env;
            _notyf = notyf;
        }

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            // First visit: Chime, Venmo and Cash App ready to fill in (inactive until set up)
            if (!await _db.PaymentMethods.AnyAsync())
            {
                _db.PaymentMethods.AddRange(PaymentAutoReply.Defaults());
                await _db.SaveChangesAsync();
            }
            var methods = await _db.PaymentMethods.OrderBy(p => p.SortOrder).ThenBy(p => p.Name).ToListAsync();
            return View(methods);
        }

        [HttpGet]
        public async Task<IActionResult> Create()
        {
            var next = (await _db.PaymentMethods.MaxAsync(p => (int?)p.SortOrder) ?? 0) + 1;
            return View("Edit", new PaymentMethodViewModel { IsActive = true, SortOrder = next });
        }

        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var m = await _db.PaymentMethods.FindAsync(id);
            if (m == null) return NotFound();
            return View(new PaymentMethodViewModel
            {
                Id = m.Id, Name = m.Name, Keywords = m.Keywords, TagName = m.TagName, Link = m.Link, Note = m.Note,
                QrImagePath = m.QrImagePath, IsActive = m.IsActive, SortOrder = m.SortOrder
            });
        }

        [HttpPost]
        public async Task<IActionResult> Save(PaymentMethodViewModel vm)
        {
            vm.Name = vm.Name?.Trim() ?? "";
            vm.TagName = string.IsNullOrWhiteSpace(vm.TagName) ? null : vm.TagName.Trim();
            vm.Link = string.IsNullOrWhiteSpace(vm.Link) ? null : vm.Link.Trim();
            vm.Note = string.IsNullOrWhiteSpace(vm.Note) ? null : vm.Note.Trim();
            vm.Keywords = string.Join(", ", PaymentAutoReply.SplitKeywords(vm.Keywords));
            if (vm.Keywords.Length == 0) vm.Keywords = null;

            PaymentMethod? m = null;
            if (vm.Id != 0)
            {
                m = await _db.PaymentMethods.FindAsync(vm.Id);
                if (m == null) return NotFound();
                vm.QrImagePath = m.QrImagePath;
            }

            if (vm.Qr != null && vm.Qr.Length > 0)
            {
                var ext = Path.GetExtension(vm.Qr.FileName).ToLowerInvariant();
                if (!ImageTypes.Contains(ext))
                    ModelState.AddModelError(nameof(vm.Qr), "Use a JPG, PNG, GIF or WEBP picture.");
                else if (vm.Qr.Length > MaxImageBytes)
                    ModelState.AddModelError(nameof(vm.Qr), "The picture is too big (5 MB max).");
            }

            var willHaveQr = (vm.Qr != null && vm.Qr.Length > 0) || (!vm.RemoveQr && vm.QrImagePath != null);
            if (vm.IsActive && vm.TagName == null && vm.Link == null && vm.Note == null && !willHaveQr)
                ModelState.AddModelError(string.Empty, "Add a tag name, QR image, link or note before turning it on — otherwise there's nothing to send.");

            if (!ModelState.IsValid)
                return View("Edit", vm);

            m ??= new PaymentMethod();
            m.Name = vm.Name;
            m.Keywords = vm.Keywords;
            m.TagName = vm.TagName;
            m.Link = vm.Link;
            m.Note = vm.Note;
            m.IsActive = vm.IsActive;
            m.SortOrder = vm.SortOrder;
            m.UpdatedAt = DateTime.UtcNow;

            // Old QR files are kept: earlier chat messages still show them
            if (vm.Qr != null && vm.Qr.Length > 0)
                m.QrImagePath = await SaveImageAsync(vm.Qr);
            else if (vm.RemoveQr)
                m.QrImagePath = null;

            if (m.Id == 0) _db.PaymentMethods.Add(m);
            await _db.SaveChangesAsync();
            PaymentAutoReply.ForgetSent(m.Id);   // changed: the next mention replies right away
            _notyf.Success($"{m.Name} saved{(m.IsActive ? " — it's active" : " (inactive)")}.");
            return RedirectToAction(nameof(Index));
        }

        // One tap from the list: Active ⇄ Inactive
        [HttpPost]
        public async Task<IActionResult> ToggleActive(int id)
        {
            var m = await _db.PaymentMethods.FindAsync(id);
            if (m == null) return NotFound();
            if (!m.IsActive && m.TagName == null && m.Link == null && m.Note == null && m.QrImagePath == null)
            {
                _notyf.Warning($"Add a tag name, QR image or link to {m.Name} first.");
                return RedirectToAction(nameof(Edit), new { id });
            }
            m.IsActive = !m.IsActive;
            m.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            PaymentAutoReply.ForgetSent(m.Id);
            _notyf.Success($"{m.Name} is now {(m.IsActive ? "active" : "inactive")}.");
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        public async Task<IActionResult> Delete(int id)
        {
            var m = await _db.PaymentMethods.FindAsync(id);
            if (m != null)
            {
                _db.PaymentMethods.Remove(m);
                await _db.SaveChangesAsync();
                PaymentAutoReply.ForgetSent(id);
                _notyf.Success($"{m.Name} deleted.");
            }
            return RedirectToAction(nameof(Index));
        }

        private string QrDir => Path.Combine(_env.WebRootPath ?? Path.Combine(_env.ContentRootPath, "wwwroot"), "uploads", "payments");

        private async Task<string> SaveImageAsync(IFormFile file)
        {
            var dir = QrDir;
            Directory.CreateDirectory(dir);
            var name = $"{Guid.NewGuid()}{Path.GetExtension(file.FileName).ToLowerInvariant()}";
            await using (var stream = new FileStream(Path.Combine(dir, name), FileMode.Create))
                await file.CopyToAsync(stream);
            return "/uploads/payments/" + name;
        }
    }
}
