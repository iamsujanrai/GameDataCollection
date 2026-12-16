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
            var pinned = await _db.Posts.Where(p => p.IsPinned)
                .OrderByDescending(p => p.CreatedAt).ToListAsync();
            var latest = await _db.Posts.Where(p => !p.IsPinned)
                .OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id)
                .Take(PageSize + 1).ToListAsync();

            ViewBag.HasMore = latest.Count > PageSize;
            return View(pinned.Concat(latest.Take(PageSize)).ToList());
        }

        // "Show older posts": the next page of unpinned posts older than the given one
        [HttpGet("/Feed/Older")]
        public async Task<IActionResult> Older(int beforeId)
        {
            var before = await _db.Posts.Where(p => p.Id == beforeId)
                .Select(p => new { p.CreatedAt, p.Id }).FirstOrDefaultAsync();
            if (before == null)
                return Json(new { posts = Array.Empty<object>(), hasMore = false });

            var page = await _db.Posts
                .Where(p => !p.IsPinned && (p.CreatedAt < before.CreatedAt || (p.CreatedAt == before.CreatedAt && p.Id < before.Id)))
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
