using AspNetCoreHero.ToastNotification.Abstractions;
using GameDataCollection.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GameDataCollection.Controllers
{
    /// <summary>Admin page for choosing the Spin page's theme (Spin Setup → Theme).</summary>
    [Authorize(Roles = "Admin")]
    public class SpinThemeController : Controller
    {
        private readonly ISpinThemeStore _themes;
        private readonly INotyfService _notyf;

        public SpinThemeController(ISpinThemeStore themes, INotyfService notyf)
        {
            _themes = themes;
            _notyf = notyf;
        }

        [HttpGet]
        public IActionResult Index()
        {
            ViewBag.Setting = _themes.GetSetting();
            ViewBag.Active = _themes.GetActiveTheme();
            return View("~/Views/Admin/SpinTheme.cshtml");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Index(string theme)
        {
            if (!SpinThemes.Choices.Contains(theme))
            {
                _notyf.Error("Please choose a theme.");
                return RedirectToAction(nameof(Index));
            }

            try
            {
                _themes.SaveSetting(theme);
                _notyf.Success(theme == SpinThemes.Auto
                    ? $"Spin theme set to Automatic (showing {Name(_themes.GetActiveTheme())} now)."
                    : $"Spin theme set to {Name(theme)}.");
            }
            catch (Exception)
            {
                _notyf.Error("Could not save the theme. Please try again.");
            }
            return RedirectToAction(nameof(Index));
        }

        private static string Name(string theme) => theme switch
        {
            SpinThemes.Christmas => "Christmas",
            SpinThemes.Auto => "Automatic",
            _ => "Classic"
        };
    }
}
