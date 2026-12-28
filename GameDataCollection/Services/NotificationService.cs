using GameDataCollection.DbContext;
using GameDataCollection.Hubs;
using GameDataCollection.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using System.Globalization;

namespace GameDataCollection.Services
{
    /// <summary>
    /// The users' Notifications tab: saves a notification, sends a phone push for it, and tells open pages
    /// (SignalR "NotificationAdded") so the bell's badge goes up straight away.
    ///
    /// What a user has already seen is one timestamp, kept as an Identity user claim (AspNetUserClaims):
    /// opening the Notifications tab moves it to now, and anything newer counts as unread.
    /// </summary>
    public class NotificationService
    {
        public const string SeenClaim = "notifications_seen_utc";

        /// <summary>Older notifications aren't shown or counted.</summary>
        public static readonly TimeSpan KeepFor = TimeSpan.FromDays(60);
        public const int MaxShown = 60;

        private readonly UserDbContext _db;
        private readonly UserManager<User> _users;
        private readonly IHubContext<ChatHub> _hub;
        private readonly PushNotifier _push;

        public NotificationService(UserDbContext db, UserManager<User> users, IHubContext<ChatHub> hub, PushNotifier push)
        {
            _db = db;
            _users = users;
            _hub = hub;
            _push = push;
        }

        /// <summary>A notification for one user only.</summary>
        public async Task AddForUserAsync(string userId, string kind, string title, string? body, string? url)
        {
            _db.Notifications.Add(new Notification
            {
                UserId = userId,
                Kind = kind,
                Title = Cut(title, 150)!,
                Body = Cut(body, 300),
                Url = url,
                CreatedAt = DateTime.UtcNow
            });
            await _db.SaveChangesAsync();

            await _hub.Clients.User(userId).SendAsync("NotificationAdded");
            _push.QueueToUsers(new[] { userId }, title, body ?? "", url ?? "/Notifications");
        }

        /// <summary>
        /// A new user finished signing up (email verified): tell whoever referred them.
        /// Never throws, so it can't break the sign-up.
        /// </summary>
        public async Task NotifyReferrerAsync(User newUser)
        {
            try
            {
                var referrer = await Referrals.GetReferrerAsync(_db, newUser.Id);
                if (referrer == null)
                    return;
                var name = string.IsNullOrWhiteSpace(newUser.FullName) ? "A friend" : newUser.FullName.Trim();
                await AddForUserAsync(referrer.UserId, Notification.KindReferral,
                    $"{name} joined with your referral code 🎉",
                    "Thanks for inviting your friends to Aliyah Lounge!",
                    "/Profile/Index#referred");
            }
            catch
            {
                // A missed notification is better than a failed sign-up
            }
        }

        /// <summary>
        /// The admin gave this user bonus spins. The admin's note isn't shown (it may be internal).
        /// Never throws, so it can't undo a grant that was already saved.
        /// </summary>
        public async Task NotifySpinsGrantedAsync(string userId, int spins)
        {
            try
            {
                await AddForUserAsync(userId, Notification.KindSpin,
                    $"You got {spins} bonus spin{(spins == 1 ? "" : "s")}! 🎡",
                    "Tap to spin the wheel now.",
                    "/Spin/Index");
            }
            catch
            {
                // The spins are saved either way; a missed notification is harmless
            }
        }

        /// <summary>A notification every user sees (a new offer or post).</summary>
        public async Task AddForEveryoneAsync(string kind, string title, string? body, string? url, int? postId)
        {
            _db.Notifications.Add(new Notification
            {
                UserId = null,
                Kind = kind,
                Title = Cut(title, 150)!,
                Body = Cut(body, 300),
                Url = url,
                PostId = postId,
                CreatedAt = DateTime.UtcNow
            });
            await _db.SaveChangesAsync();

            await _hub.Clients.All.SendAsync("NotificationAdded");
            _push.QueueToAllUsers(title, body ?? "", url ?? "/Notifications");
        }

        public record Item(Notification Notification, bool IsNew);

        /// <summary>The user's newest notifications (theirs + everyone's), each marked new or not.</summary>
        public async Task<List<Item>> GetForUserAsync(User user)
        {
            var seen = await SeenAtAsync(user);
            var since = DateTime.UtcNow - KeepFor;
            var list = await ForUser(user.Id)
                .Where(n => n.CreatedAt >= since)
                .OrderByDescending(n => n.CreatedAt)
                .Take(MaxShown)
                .ToListAsync();
            return list.Select(n => new Item(n, n.CreatedAt > seen)).ToList();
        }

        public async Task<int> UnreadCountAsync(User user)
        {
            var seen = await SeenAtAsync(user);
            var since = DateTime.UtcNow - KeepFor;
            if (seen < since) seen = since;
            return await ForUser(user.Id).CountAsync(n => n.CreatedAt > seen);
        }

        /// <summary>Everything up to now counts as seen.</summary>
        public async Task MarkAllSeenAsync(User user)
        {
            var now = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            var claim = await _db.UserClaims.FirstOrDefaultAsync(c => c.UserId == user.Id && c.ClaimType == SeenClaim);
            if (claim == null)
                _db.UserClaims.Add(new IdentityUserClaim<string> { UserId = user.Id, ClaimType = SeenClaim, ClaimValue = now });
            else
                claim.ClaimValue = now;
            await _db.SaveChangesAsync();
        }

        /// <summary>Removes the notifications that announced this post.</summary>
        public Task<int> RemoveForPostAsync(int postId) =>
            _db.Notifications.Where(n => n.PostId == postId).ExecuteDeleteAsync();

        // A notification about a hidden post is hidden too (it comes back when the post is shown again)
        private IQueryable<Notification> ForUser(string userId) =>
            _db.Notifications.Where(n => (n.UserId == userId || n.UserId == null)
                && (n.PostId == null || _db.Posts.Any(p => p.Id == n.PostId && p.IsActive)));

        // Never opened the tab: count from when the account was made, so a new user isn't greeted
        // with a badge for every offer from before they joined (those are still listed).
        private async Task<DateTime> SeenAtAsync(User user)
        {
            var value = await _db.UserClaims
                .Where(c => c.UserId == user.Id && c.ClaimType == SeenClaim)
                .Select(c => c.ClaimValue)
                .FirstOrDefaultAsync();
            if (TryParseUtc(value, out var seen))
                return seen;
            return await AccountCreatedDate.GetAsync(_users, _db, user);
        }

        private static bool TryParseUtc(string? value, out DateTime utc)
        {
            if (value != null && DateTime.TryParse(value, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d))
            {
                utc = DateTime.SpecifyKind(d, DateTimeKind.Utc);
                return true;
            }
            utc = default;
            return false;
        }

        private static string? Cut(string? text, int max)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            text = text.Trim();
            return text.Length <= max ? text : text[..(max - 1)] + "…";
        }
    }
}
