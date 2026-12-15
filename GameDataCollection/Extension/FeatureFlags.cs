using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace GameDataCollection
{
    /// <summary>
    /// On/off switches read from appsettings.json ("Features" section). A missing key means off.
    /// </summary>
    public static class FeatureFlags
    {
        /// <summary>Points, mini games and the points shop (user Games tab and admin "Points &amp; Mini Games").</summary>
        public const string MiniGamesKey = "Features:MiniGames";

        public static bool MiniGamesEnabled(this IConfiguration config) => config.GetValue<bool>(MiniGamesKey);

        /// <summary>
        /// Demo site only: the shared demo admin's password can't be changed or reset, so the
        /// login shown on the demo login page keeps working. Never set this on the live site.
        /// </summary>
        public const string LockAdminPasswordKey = "Demo:LockAdminPassword";
        public const string AdminPasswordLockedMessage = "The admin password can't be changed on the demo site.";

        public static bool AdminPasswordLocked(this IConfiguration config) => config.GetValue<bool>(LockAdminPasswordKey);
    }

    /// <summary>
    /// Change-password actions: while Demo:LockAdminPassword is on, an admin is sent back to the
    /// dashboard instead (users are not affected).
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    public sealed class BlockWhenAdminPasswordLockedAttribute : Attribute, IActionFilter
    {
        public void OnActionExecuting(ActionExecutingContext context)
        {
            var services = context.HttpContext.RequestServices;
            if (!services.GetRequiredService<IConfiguration>().AdminPasswordLocked()
                || !context.HttpContext.User.IsInRole("Admin"))
                return;

            services.GetService<AspNetCoreHero.ToastNotification.Abstractions.INotyfService>()?.Warning(FeatureFlags.AdminPasswordLockedMessage);
            context.Result = new RedirectResult("/Admin/Index");
        }

        public void OnActionExecuted(ActionExecutedContext context) { }
    }

    /// <summary>Answers 404 for every action while the mini games feature is switched off.</summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    public sealed class RequiresMiniGamesAttribute : Attribute, IActionFilter
    {
        public void OnActionExecuting(ActionExecutingContext context)
        {
            var config = context.HttpContext.RequestServices.GetRequiredService<IConfiguration>();
            if (!config.MiniGamesEnabled())
                context.Result = new NotFoundResult();
        }

        public void OnActionExecuted(ActionExecutedContext context) { }
    }
}
