using System.Net;
using System.Text.Json;
using GameDataCollection.DbContext;
using GameDataCollection.Models;
using Microsoft.EntityFrameworkCore;
using WebPush;

namespace GameDataCollection.Services
{
    /// <summary>
    /// Sends web push notifications (lock screen / notification shade) for new chat messages.
    ///
    /// VAPID keys come from the "WebPush" config section when set; otherwise they are generated
    /// once and kept in App_Data/vapid-keys.json next to the app, so a deploy that doesn't touch
    /// App_Data keeps existing subscriptions working.
    /// </summary>
    public class PushNotifier
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<PushNotifier> _log;
        private readonly Lazy<VapidDetails> _vapid;

        public PushNotifier(IServiceScopeFactory scopes, IConfiguration config, IWebHostEnvironment env, ILogger<PushNotifier> log)
        {
            _scopes = scopes;
            _log = log;
            _vapid = new Lazy<VapidDetails>(() => LoadVapid(config, env));
        }

        public string PublicKey => _vapid.Value.PublicKey;

        /// <summary>Notify every device of these users, in the background.</summary>
        public void QueueToUsers(IEnumerable<string> userIds, string title, string body, string url)
        {
            var ids = userIds.Distinct().ToList();
            if (ids.Count == 0) return;

            Queue(db => db.PushSubscriptions.Where(s => ids.Contains(s.UserId)), title, body, url);
        }

        /// <summary>Notify every device of every user (not admins), in the background. Used for new offers and posts.</summary>
        public void QueueToAllUsers(string title, string body, string url) =>
            Queue(db => db.PushSubscriptions.Where(s =>
                db.UserRoles.Any(ur => ur.UserId == s.UserId
                    && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == Roles.User))), title, body, url);

        private void Queue(Func<UserDbContext, IQueryable<UserPushSubscription>> who, string title, string body, string url)
        {
            _ = Task.Run(async () =>
            {
                try { await SendAsync(who, title, body, url); }
                catch (Exception ex) { _log.LogWarning(ex, "Push notification batch failed"); }
            });
        }

        /// <summary>Tell the admin's devices that a user wrote; tapping it opens that conversation.</summary>
        public void QueueUserMessageToAdmin(string adminId, string senderId, string? senderName, string? message)
        {
            var title = string.IsNullOrWhiteSpace(senderName) ? "New message" : senderName.Trim();
            var body = string.IsNullOrWhiteSpace(message) ? "📷 Photo" : message.Trim();
            if (body.Length > 200) body = body[..200] + "…";
            QueueToUsers(new[] { adminId }, title, body, "/Chat/AdminChat?userId=" + Uri.EscapeDataString(senderId));
        }

        private async Task SendAsync(Func<UserDbContext, IQueryable<UserPushSubscription>> who, string title, string body, string url)
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<UserDbContext>();

            var subs = await who(db).ToListAsync();
            if (subs.Count == 0) return;

            var payload = JsonSerializer.Serialize(new { title, body, url });
            var client = new WebPushClient();
            var dead = new List<UserPushSubscription>();

            foreach (var s in subs)
            {
                try
                {
                    await client.SendNotificationAsync(new PushSubscription(s.Endpoint, s.P256dh, s.Auth), payload, _vapid.Value);
                }
                catch (WebPushException ex) when (ex.StatusCode is HttpStatusCode.Gone or HttpStatusCode.NotFound or HttpStatusCode.Forbidden)
                {
                    // Unsubscribed, expired, or made with other keys: it will never work again
                    dead.Add(s);
                }
                catch (Exception ex)
                {
                    _log.LogWarning(ex, "Push notification to subscription {Id} failed", s.Id);
                }
            }

            if (dead.Count > 0)
            {
                db.PushSubscriptions.RemoveRange(dead);
                await db.SaveChangesAsync();
            }
        }

        private VapidDetails LoadVapid(IConfiguration config, IWebHostEnvironment env)
        {
            var subject = config["WebPush:Subject"] ?? "mailto:info@aliyagaming.com";
            var publicKey = config["WebPush:PublicKey"];
            var privateKey = config["WebPush:PrivateKey"];
            if (!string.IsNullOrWhiteSpace(publicKey) && !string.IsNullOrWhiteSpace(privateKey))
                return new VapidDetails(subject, publicKey, privateKey);

            var path = Path.Combine(env.ContentRootPath, "App_Data", "vapid-keys.json");
            if (File.Exists(path))
            {
                var saved = JsonSerializer.Deserialize<SavedKeys>(File.ReadAllText(path));
                if (saved != null && !string.IsNullOrEmpty(saved.PublicKey) && !string.IsNullOrEmpty(saved.PrivateKey))
                    return new VapidDetails(subject, saved.PublicKey, saved.PrivateKey);
            }

            var keys = VapidHelper.GenerateVapidKeys();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(new SavedKeys { PublicKey = keys.PublicKey, PrivateKey = keys.PrivateKey }));
            _log.LogInformation("Generated new VAPID keys at {Path}", path);
            return new VapidDetails(subject, keys.PublicKey, keys.PrivateKey);
        }

        private class SavedKeys
        {
            public string PublicKey { get; set; } = string.Empty;
            public string PrivateKey { get; set; } = string.Empty;
        }
    }
}
