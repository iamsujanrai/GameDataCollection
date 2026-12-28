using GameDataCollection.DbContext;
using GameDataCollection.Hubs;
using GameDataCollection.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace GameDataCollection.Services
{
    /// <summary>
    /// Automatic payment replies: when a user's chat message mentions an active payment method
    /// (Chime, Venmo, Cash App, …), the chat replies as the admin with that method's link/note
    /// and QR image, even when nobody is online. The same method isn't repeated to the same
    /// user within <see cref="RepeatAfter"/>.
    /// </summary>
    public class PaymentAutoReply
    {
        public static readonly TimeSpan RepeatAfter = TimeSpan.FromMinutes(10);

        // userId|methodId → when it was last sent (in memory; a restart just allows one more reply)
        private static readonly ConcurrentDictionary<string, DateTime> LastSent = new();

        private readonly UserDbContext _db;
        private readonly IHubContext<ChatHub> _hub;
        private readonly PushNotifier _push;
        private readonly ILogger<PaymentAutoReply> _log;

        public PaymentAutoReply(UserDbContext db, IHubContext<ChatHub> hub, PushNotifier push, ILogger<PaymentAutoReply> log)
        {
            _db = db;
            _hub = hub;
            _push = push;
            _log = log;
        }

        /// <summary>
        /// Forget who this method was already sent to, so the next mention replies straight away.
        /// Called when the admin saves, switches or deletes it (e.g. after changing its words).
        /// </summary>
        public static void ForgetSent(int methodId)
        {
            var suffix = "|" + methodId;
            foreach (var key in LastSent.Keys.Where(k => k.EndsWith(suffix, StringComparison.Ordinal)))
                LastSent.TryRemove(key, out _);
        }

        /// <summary>Default methods created the first time the admin opens Payment Methods.</summary>
        public static IEnumerable<PaymentMethod> Defaults() => new[]
        {
            new PaymentMethod { Name = "Chime", Keywords = "chime", SortOrder = 1 },
            new PaymentMethod { Name = "Venmo", Keywords = "venmo", SortOrder = 2 },
            new PaymentMethod { Name = "Cash App", Keywords = "cash app, cashapp, cash-app", SortOrder = 3 },
        };

        public static List<string> SplitKeywords(string? keywords) =>
            (keywords ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(k => k.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>
        /// Is the whole message just this keyword? "chime", "Chime?", "chime 🙏" → yes; "can I have chime" → no.
        /// Spaces, punctuation and emoji around it are ignored, and "cash app" also matches "cashapp" / "cash-app".
        /// </summary>
        public static bool IsOnly(string text, string keyword)
        {
            var parts = keyword.Split(new[] { ' ', '-', '_' }, StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape);
            if (!parts.Any()) return false;
            // around it: spaces, punctuation, symbols and emoji (surrogate pairs, variation selectors, joiners)
            const string Around = @"[\s\p{P}\p{S}\p{Cs}\p{Mn}\p{Cf}]*";
            var pattern = "^" + Around + string.Join(@"[\s\-_]*", parts) + Around + "$";
            return Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));
        }

        /// <summary>
        /// Call after a chat message between a user and the admin is saved. Never throws.
        /// fromAdmin: the admin wrote it (e.g. "send me on chime") — the method is sent to the user
        /// every time, without the no-repeat wait.
        /// </summary>
        public async Task HandleAsync(string userId, string adminId, string? text, bool fromAdmin = false)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            try
            {
                var methods = await _db.PaymentMethods
                    .Where(p => p.IsActive && (p.TagName != null || p.Link != null || p.QrImagePath != null || p.Note != null))
                    .OrderBy(p => p.SortOrder).ThenBy(p => p.Name)
                    .ToListAsync();

                foreach (var m in methods)
                {
                    var words = SplitKeywords(m.Keywords);
                    if (words.Count == 0) words.Add(m.Name);
                    if (!string.IsNullOrWhiteSpace(m.TagName)) words.Add(m.TagName.Trim());
                    if (!words.Any(w => IsOnly(text, w))) continue;

                    var key = userId + "|" + m.Id;
                    var now = DateTime.UtcNow;
                    if (!fromAdmin && LastSent.TryGetValue(key, out var last) && now - last < RepeatAfter) continue;
                    LastSent[key] = now;

                    // One message per line: "Here's our Chime 👇", the tag on its own (easy to copy),
                    // the link, the note, then the QR photo
                    var lines = new List<string> { $"Here's our {m.Name} 👇" };
                    if (!string.IsNullOrWhiteSpace(m.TagName)) lines.Add(m.TagName.Trim());
                    if (!string.IsNullOrWhiteSpace(m.Link)) lines.Add(m.Link.Trim());
                    if (!string.IsNullOrWhiteSpace(m.Note)) lines.Add(m.Note.Trim());
                    foreach (var line in lines)
                        await SendAsync(adminId, userId, line, null);
                    if (!string.IsNullOrEmpty(m.QrImagePath))
                        await SendAsync(adminId, userId, null, m.QrImagePath);

                    _push.QueueToUsers(new[] { userId }, "New message from Aliyah Lounge", $"Here's our {m.Name} 👇", "/Chat/Index");
                }
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Payment auto-reply failed for user {UserId}", userId);
            }
        }

        private async Task SendAsync(string adminId, string userId, string? text, string? imagePath)
        {
            var msg = new ChatMessage
            {
                SenderId = adminId,
                ReceiverId = userId,
                Message = text,
                ImagePath = imagePath,
                SentAt = DateTime.UtcNow,
                IsRead = false,
                IsAutoReply = true
            };
            _db.ChatMessages.Add(msg);
            await _db.SaveChangesAsync();

            var payload = new
            {
                id = msg.Id,
                senderId = adminId,
                receiverId = userId,
                message = text,
                imagePath,
                sentAt = msg.SentAt.ToString("hh:mm tt"),
                sentAtUtc = DateTime.SpecifyKind(msg.SentAt, DateTimeKind.Utc),
                replyTo = (object?)null,
                editedAtUtc = (DateTime?)null,
                isAutoReply = true
            };
            await _hub.Clients.User(userId).SendAsync("ReceiveMessage", payload);
            await _hub.Clients.User(adminId).SendAsync("ReceiveMessage", payload);
            await _hub.Clients.User(userId).SendAsync("NewMessageNotification");
        }
    }
}
