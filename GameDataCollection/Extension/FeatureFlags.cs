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
