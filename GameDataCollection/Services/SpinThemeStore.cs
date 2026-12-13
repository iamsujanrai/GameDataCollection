using System.Text.Json;

namespace GameDataCollection.Services
{
    /// <summary>Which look the user's Spin page uses; picked by the admin.</summary>
    public interface ISpinThemeStore
    {
        /// <summary>The admin's choice: one of <see cref="SpinThemes.Choices"/>.</summary>
        string GetSetting();
        void SaveSetting(string setting);
        /// <summary>The theme to show right now ("auto" resolved by date).</summary>
        string GetActiveTheme();
    }

    public static class SpinThemes
    {
        public const string Classic = "classic";
        public const string Christmas = "christmas";
        public const string Auto = "auto";

        /// <summary>Themes the Spin page can draw.</summary>
        public static readonly string[] Themes = { Classic, Christmas };
        /// <summary>What the admin can pick.</summary>
        public static readonly string[] Choices = { Classic, Christmas, Auto };

        public static bool IsTheme(string? t) => t != null && Themes.Contains(t);

        /// <summary>Automatic: Christmas from 1 to 31 December, Classic the rest of the year.</summary>
        public static string ForDate(DateTime date) => date.Month == 12 ? Christmas : Classic;
    }

    /// <summary>
    /// Kept in App_Data/spin-theme.json, which deploys don't overwrite, so no database
    /// change is needed. Registered automatically by the Scrutor scan in Program.cs.
    /// </summary>
    public class SpinThemeStore : ISpinThemeStore
    {
        private static readonly object Gate = new();
        private static string? _cached;          // shared across requests; the file is the source of truth
        private readonly string _path;
        private readonly ILogger<SpinThemeStore> _log;

        public SpinThemeStore(IWebHostEnvironment env, ILogger<SpinThemeStore> log)
        {
            _path = Path.Combine(env.ContentRootPath, "App_Data", "spin-theme.json");
            _log = log;
        }

        public string GetSetting()
        {
            lock (Gate)
            {
                if (_cached != null) return _cached;
                _cached = SpinThemes.Classic;
                try
                {
                    if (File.Exists(_path))
                    {
                        var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(_path));
                        if (saved?.Theme != null && SpinThemes.Choices.Contains(saved.Theme))
                            _cached = saved.Theme;
                    }
                }
                catch (Exception ex) { _log.LogWarning(ex, "Could not read {Path}", _path); }
                return _cached;
            }
        }

        public void SaveSetting(string setting)
        {
            if (!SpinThemes.Choices.Contains(setting))
                throw new ArgumentException("Unknown spin theme.", nameof(setting));

            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                File.WriteAllText(_path, JsonSerializer.Serialize(new Saved { Theme = setting }));
                _cached = setting;
            }
        }

        public string GetActiveTheme()
        {
            var setting = GetSetting();
            return setting == SpinThemes.Auto ? SpinThemes.ForDate(DateTime.UtcNow) : setting;
        }

        private class Saved
        {
            public string? Theme { get; set; }
        }
    }
}
