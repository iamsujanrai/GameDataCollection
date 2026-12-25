using GameDataCollection.DbContext;
using GameDataCollection.Models;
using GameDataCollection.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GameDataCollection.Controllers
{
    /// <summary>The users' Home tab (posts and offers from the admin) and Notifications tab.</summary>
    [Authorize]
    public class FeedController : Controller
    {
        public const int PageSize = 20;

        private readonly UserDbContext _db;
        private readonly UserManager<User> _users;
        private readonly NotificationService _notifications;

        public FeedController(UserDbContext db, UserManager<User> users, NotificationService notifications)
        {
            _db = db;
            _users = users;
            _notifications = notifications;
        }

        // ── Home: pinned posts first, then newest ───────────────────────────
        [HttpGet("/Feed")]
        [HttpGet("/Feed/Index")]
        public async Task<IActionResult> Index()
        {
            var pinned = await _db.Posts.Where(p => p.IsActive && p.IsPinned)
                .OrderByDescending(p => p.CreatedAt).ToListAsync();
            var latest = await _db.Posts.Where(p => p.IsActive && !p.IsPinned)
                .OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id)
                .Take(PageSize + 1).ToListAsync();

            ViewBag.HasMore = latest.Count > PageSize;

            // Opening Home counts every post up to now as seen (clears the Home tab's badge)
            var user = await _users.GetUserAsync(User);
            if (user != null)
                await SetHomeSeenAsync(user.Id);

            return View(pinned.Concat(latest.Take(PageSize)).ToList());
        }

        // Number on the Home tab: posts the user hasn't seen yet
        [HttpGet("/Feed/UnseenCount")]
        public async Task<IActionResult> UnseenCount()
        {
            var user = await _users.GetUserAsync(User);
            if (user == null)
                return Json(0);

            var value = await _db.UserClaims
                .Where(c => c.UserId == user.Id && c.ClaimType == HomeSeenClaim)
                .Select(c => c.ClaimValue)
                .FirstOrDefaultAsync();
            // Never opened Home: count from when they joined, and never more than the last 60 days
            var seen = TryParseUtc(value) ?? await AccountCreatedDate.GetAsync(_users, _db, user);
            var since = DateTime.UtcNow - NotificationService.KeepFor;
            if (seen < since) seen = since;

            return Json(await _db.Posts.CountAsync(p => p.IsActive && p.CreatedAt > seen));
        }

        /// <summary>When the user last opened Home (UTC, ISO), kept as a user claim like the Notifications one.</summary>
        public const string HomeSeenClaim = "home_seen_utc";

        private async Task SetHomeSeenAsync(string userId)
        {
            var now = DateTime.UtcNow.ToString("o", System.Globalization.CultureInfo.InvariantCulture);
            var claim = await _db.UserClaims.FirstOrDefaultAsync(c => c.UserId == userId && c.ClaimType == HomeSeenClaim);
            if (claim == null)
                _db.UserClaims.Add(new IdentityUserClaim<string> { UserId = userId, ClaimType = HomeSeenClaim, ClaimValue = now });
            else
                claim.ClaimValue = now;
            await _db.SaveChangesAsync();
        }

        private static DateTime? TryParseUtc(string? value) =>
            value != null && DateTime.TryParse(value, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var d)
                ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : null;

        // "Show older posts": the next page of unpinned posts older than the given one
        [HttpGet("/Feed/Older")]
        public async Task<IActionResult> Older(int beforeId)
        {
            var before = await _db.Posts.Where(p => p.Id == beforeId)
                .Select(p => new { p.CreatedAt, p.Id }).FirstOrDefaultAsync();
            if (before == null)
                return Json(new { posts = Array.Empty<object>(), hasMore = false });

            var page = await _db.Posts
                .Where(p => p.IsActive && !p.IsPinned && (p.CreatedAt < before.CreatedAt || (p.CreatedAt == before.CreatedAt && p.Id < before.Id)))
                .OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id)
                .Take(PageSize + 1).ToListAsync();

            return Json(new
            {
                posts = page.Take(PageSize).Select(p => new
                {
                    id = p.Id,
                    kind = p.Kind,
                    title = p.Title,
                    body = p.Body,
                    imagePath = p.ImagePath,
                    isPinned = p.IsPinned,
                    createdAtUtc = DateTime.SpecifyKind(p.CreatedAt, DateTimeKind.Utc)
                }),
                hasMore = page.Count > PageSize
            });
        }

        // ── Notifications: opening the tab marks everything as seen ─────────
        [HttpGet("/Notifications")]
        [HttpGet("/Notifications/Index")]
        public async Task<IActionResult> Notifications()
        {
            var user = await _users.GetUserAsync(User);
            if (user == null)
                return Redirect("/Account/Login");

            var items = await _notifications.GetForUserAsync(user);
            await _notifications.MarkAllSeenAsync(user);
            return View(items);
        }

        [HttpGet("/Notifications/UnreadCount")]
        public async Task<IActionResult> UnreadCount()
        {
            var user = await _users.GetUserAsync(User);
            return Json(user == null ? 0 : await _notifications.UnreadCountAsync(user));
        }
    }
}
