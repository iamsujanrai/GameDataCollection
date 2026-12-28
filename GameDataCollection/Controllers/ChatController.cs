using GameDataCollection.DbContext;
using GameDataCollection.Extension;
using GameDataCollection.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using GameDataCollection.Hubs;
using GameDataCollection.Services;
using GameDataCollection.ViewModels;
using System.Text.RegularExpressions;

namespace GameDataCollection.Controllers
{
    [Authorize]
    public class ChatController : Controller
    {
        private readonly UserDbContext _db;
        private readonly UserManager<User> _userManager;
        private readonly IWebHostEnvironment _env;
        private readonly IHubContext<ChatHub> _hub;
        private readonly PushNotifier _push;

        // Paths UploadImage hands out; anything else is refused as a message image
        private static readonly Regex ChatImagePath =
            new(@"^/uploads/chat/[0-9a-fA-F-]{36}\.(jpg|jpeg|png|gif|webp)$", RegexOptions.Compiled);

        public ChatController(UserDbContext db, UserManager<User> userManager, IWebHostEnvironment env, IHubContext<ChatHub> hub, PushNotifier push)
        {
            _db = db;
            _userManager = userManager;
            _env = env;
            _hub = hub;
            _push = push;
        }

        // ── User chat with admin (Messenger-style; messages come from UserMessages) ──
        public async Task<IActionResult> Index()
        {
            // The installed app opens here; the admin belongs on the admin chat
            if (User.IsInRole("Admin"))
                return RedirectToAction(nameof(AdminChat));

            var userId = User.FindFirst(ClaimTypes.NameIdentifier)!.Value;
            var admins = await _userManager.GetUsersInRoleAsync("Admin");
            var adminId = admins.FirstOrDefault()?.Id;
            if (adminId == null) return NotFound("No admin account found.");

            // Opening the chat reads the admin's messages; the admin's chat shows "Seen"
            var read = await _db.ChatMessages
                .Where(m => m.SenderId == adminId && m.ReceiverId == userId && !m.IsRead)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.IsRead, true));
            if (read > 0)
                await _hub.Clients.User(adminId).SendAsync("MessagesRead", new { readerId = userId });

            ViewBag.AdminId = adminId;
            ViewBag.UserId = userId;
            return View();
        }

        // ── The user's messages with the admin, 10 at a time (JSON) ───────
        // No beforeId gives the latest 10; beforeId gives the 10 before that message.
        // afterId (catching up after the live connection dropped) gives the messages after that one,
        // oldest first, up to CatchUpMax; hasMore then means there are even more — reload instead.
        [HttpGet]
        public async Task<IActionResult> UserMessages(long? beforeId = null, long? afterId = null)
        {
            var userId = User.FindFirst(ClaimTypes.NameIdentifier)!.Value;
            var admins = await _userManager.GetUsersInRoleAsync("Admin");
            var adminId = admins.FirstOrDefault()?.Id;
            if (adminId == null) return Json(new { hasMore = false, messages = Array.Empty<object>() });

            var query = _db.ChatMessages
                .Where(m => (m.SenderId == userId && m.ReceiverId == adminId) ||
                            (m.SenderId == adminId && m.ReceiverId == userId));
            if (beforeId != null)
                query = query.Where(m => m.Id < beforeId);
            var newer = afterId != null;
            if (newer)
                query = query.Where(m => m.Id > afterId);

            var take = newer ? CatchUpMax : MessagesPageSize;
            var page = await (newer ? query.OrderBy(m => m.Id) : query.OrderByDescending(m => m.Id))
                .Take(take + 1)
                .Select(m => new { m.Id, m.SenderId, m.Message, m.ImagePath, m.SentAt, m.IsRead, m.ReplyToId, m.EditedAt, m.IsAutoReply })
                .ToListAsync();
            var hasMore = page.Count > take;
            if (hasMore) page.RemoveAt(page.Count - 1);
            if (!newer) page.Reverse();   // oldest first
            var replies = await ChatReplies.PreviewsAsync(_db, page.Select(m => m.ReplyToId));

            return Json(new
            {
                hasMore,
                messages = page.Select(m => new
                {
                    id = m.Id,
                    senderId = m.SenderId,
                    message = m.Message,
                    imagePath = m.ImagePath,
                    sentAtUtc = DateTime.SpecifyKind(m.SentAt, DateTimeKind.Utc),
                    isRead = m.IsRead,
                    isAutoReply = m.IsAutoReply,
                    editedAtUtc = ChatReplies.Utc(m.EditedAt),
                    replyTo = m.ReplyToId.HasValue && replies.TryGetValue(m.ReplyToId.Value, out var r) ? r : null
                })
            });
        }

        // ── Admin chat (Messenger-style) ──────────────────────────────────
        // The page gets the conversation list; each conversation's messages come from AdminMessages.
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> AdminChat(string? userId = null)
        {
            var adminId = User.FindFirst(ClaimTypes.NameIdentifier)!.Value;
            var (conversations, users) = await AdminConversationsAsync(adminId);

            return View("~/Views/Admin/Chat.cshtml", new AdminChatViewModel
            {
                AdminId = adminId,
                SelectedUserId = userId,
                Conversations = conversations,
                Users = users,
                BonusToday = await MonthlyBonus.DueTodayAsync(_userManager, _db)
            });
        }

        // ── The admin's conversation list (JSON) ──────────────────────────
        // The admin chat re-reads it after its live connection comes back, so chats that got
        // messages while it was disconnected (phone asleep, network change) move up with their unread count.
        [HttpGet]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> AdminConversations()
        {
            var adminId = User.FindFirst(ClaimTypes.NameIdentifier)!.Value;
            var (conversations, _) = await AdminConversationsAsync(adminId);
            return Json(new { conversations });
        }

        private async Task<(List<ChatConversationSummary> Conversations, List<ChatUserSummary> Users)> AdminConversationsAsync(string adminId)
        {
            // Latest message of every conversation the admin is in
            var lastIds = await _db.ChatMessages
                .Where(m => m.SenderId == adminId || m.ReceiverId == adminId)
                .Select(m => new { OtherId = m.SenderId == adminId ? m.ReceiverId : m.SenderId, m.Id })
                .GroupBy(x => x.OtherId)
                .Select(g => g.Max(x => x.Id))
                .ToListAsync();
            var lastMessages = await _db.ChatMessages
                .Where(m => lastIds.Contains(m.Id))
                .Select(m => new { m.Id, m.SenderId, m.ReceiverId, m.Message, m.ImagePath, m.SentAt })
                .ToListAsync();

            var unreadByUser = await _db.ChatMessages
                .Where(m => m.ReceiverId == adminId && !m.IsRead)
                .GroupBy(m => m.SenderId)
                .Select(g => new { UserId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.UserId, x => x.Count);

            var users = await _userManager.Users
                .Where(u => u.Id != adminId)
                .OrderBy(u => u.FullName)
                // (a guest from "Chat with us" has no email yet: show their @username there instead)
                .Select(u => new ChatUserSummary { UserId = u.Id, Name = u.FullName ?? u.Email ?? "User", Email = u.Email ?? "@" + u.UserName, Verified = u.EmailConfirmed })
                .ToListAsync();
            var usersById = users.ToDictionary(u => u.UserId);

            var conversations = lastMessages
                .Select(m =>
                {
                    var otherId = m.SenderId == adminId ? m.ReceiverId : m.SenderId;
                    usersById.TryGetValue(otherId, out var u);
                    return new ChatConversationSummary
                    {
                        UserId = otherId,
                        Name = u?.Name ?? "Unknown user",
                        Email = u?.Email,
                        Verified = u?.Verified ?? false,
                        LastId = m.Id,
                        LastMessage = m.Message,
                        LastIsImage = string.IsNullOrEmpty(m.Message) && !string.IsNullOrEmpty(m.ImagePath),
                        LastFromAdmin = m.SenderId == adminId,
                        LastAtUtc = DateTime.SpecifyKind(m.SentAt, DateTimeKind.Utc),
                        Unread = unreadByUser.TryGetValue(otherId, out var c) ? c : 0
                    };
                })
                .Where(c => c.UserId != adminId)
                .OrderByDescending(c => c.LastAtUtc)
                .ToList();

            return (conversations, users);
        }

        // ── One conversation's messages (JSON, for the admin chat) ────────
        // Pages of 10, newest first: no beforeId gives the latest 10; beforeId gives the 10 before that message.
        private const int MessagesPageSize = 10;
        private const int CatchUpMax = 100;

        [HttpGet]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> AdminMessages(string userId, long? beforeId = null, long? afterId = null)
        {
            var adminId = User.FindFirst(ClaimTypes.NameIdentifier)!.Value;

            var query = _db.ChatMessages
                .Where(m => (m.SenderId == adminId && m.ReceiverId == userId) ||
                            (m.SenderId == userId && m.ReceiverId == adminId));
            if (beforeId != null)
                query = query.Where(m => m.Id < beforeId);
            var newer = afterId != null;   // catching up after the live connection dropped (see UserMessages)
            if (newer)
                query = query.Where(m => m.Id > afterId);

            // One extra row tells us whether there are more messages still to load
            var take = newer ? CatchUpMax : MessagesPageSize;
            var page = await (newer ? query.OrderBy(m => m.Id) : query.OrderByDescending(m => m.Id))
                .Take(take + 1)
                .Select(m => new { m.Id, m.SenderId, m.Message, m.ImagePath, m.SentAt, m.IsRead, m.ReplyToId, m.EditedAt, m.IsAutoReply })
                .ToListAsync();
            var hasMore = page.Count > take;
            if (hasMore) page.RemoveAt(page.Count - 1);
            if (!newer) page.Reverse();   // oldest first
            var replies = await ChatReplies.PreviewsAsync(_db, page.Select(m => m.ReplyToId));

            // Opening the conversation reads all of the user's messages, loaded or not
            // (a catch-up doesn't: the page marks them read itself when the chat is on screen)
            if (beforeId == null && !newer)
            {
                var read = await _db.ChatMessages
                    .Where(m => m.SenderId == userId && m.ReceiverId == adminId && !m.IsRead)
                    .ExecuteUpdateAsync(s => s.SetProperty(m => m.IsRead, true));
                if (read > 0)
                    await _hub.Clients.User(userId).SendAsync("MessagesRead", new { readerId = adminId });
            }

            return Json(new
            {
                hasMore,
                messages = page.Select(m => new
                {
                    id = m.Id,
                    senderId = m.SenderId,
                    message = m.Message,
                    imagePath = m.ImagePath,
                    sentAtUtc = DateTime.SpecifyKind(m.SentAt, DateTimeKind.Utc),
                    isRead = m.IsRead,
                    isAutoReply = m.IsAutoReply,
                    editedAtUtc = ChatReplies.Utc(m.EditedAt),
                    replyTo = m.ReplyToId.HasValue && replies.TryGetValue(m.ReplyToId.Value, out var r) ? r : null
                })
            });
        }

        // ── Send to admin (used by the message popup) ─────────────────────
        // A plain POST, so it still works when the live connection can't be made.
        // Text, an image from UploadImage, or both.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SendToAdmin(string? message, string? imagePath, long? replyToId = null)
        {
            if (!string.IsNullOrEmpty(imagePath) && !ChatImagePath.IsMatch(imagePath))
                return BadRequest(new { error = "Invalid image." });
            if (string.IsNullOrWhiteSpace(message) && string.IsNullOrEmpty(imagePath))
                return BadRequest(new { error = "Message cannot be empty." });

            var userId = User.FindFirst(ClaimTypes.NameIdentifier)!.Value;
            if (await AccountStatus.IsInactiveAsync(_db, userId))
                return StatusCode(StatusCodes.Status403Forbidden, new { error = AccountStatus.InactiveMessage });
            var admins = await _userManager.GetUsersInRoleAsync("Admin");
            var adminId = admins.FirstOrDefault()?.Id;
            if (adminId == null)
                return BadRequest(new { error = "No admin account found." });

            var chatMessage = new ChatMessage
            {
                SenderId = userId,
                ReceiverId = adminId,
                Message = string.IsNullOrWhiteSpace(message) ? null : message.Trim(),
                ImagePath = string.IsNullOrEmpty(imagePath) ? null : imagePath,
                SentAt = DateTime.UtcNow,
                IsRead = false,
                ReplyToId = await ChatReplies.InConversationAsync(_db, replyToId, userId, adminId)
            };
            _db.ChatMessages.Add(chatMessage);
            await _db.SaveChangesAsync();

            var payload = new
            {
                id = chatMessage.Id,
                senderId = userId,
                receiverId = adminId,
                message = chatMessage.Message,
                imagePath = chatMessage.ImagePath,
                sentAt = chatMessage.SentAt.ToString("hh:mm tt"),
                sentAtUtc = DateTime.SpecifyKind(chatMessage.SentAt, DateTimeKind.Utc),
                replyTo = await ChatReplies.PreviewAsync(_db, chatMessage.ReplyToId),
                editedAtUtc = (DateTime?)null
            };

            await _hub.Clients.User(adminId).SendAsync("ReceiveMessage", payload);
            await _hub.Clients.User(adminId).SendAsync("NewMessageNotification");

            var sender = await _userManager.FindByIdAsync(userId);
            _push.QueueUserMessageToAdmin(adminId, userId, sender?.FullName ?? sender?.Email, chatMessage.Message);

            // Mentions Chime / Venmo / Cash App …? Reply with that QR + link automatically
            await HttpContext.RequestServices.GetRequiredService<PaymentAutoReply>().HandleAsync(userId, adminId, chatMessage.Message);

            return Json(payload);
        }

        // ── Edit history of a message (admin chat: tap "Edited") ─────────
        // The current text plus every earlier version, newest first.
        [HttpGet]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> MessageEdits(long id)
        {
            var adminId = User.FindFirst(ClaimTypes.NameIdentifier)!.Value;
            var message = await _db.ChatMessages
                .Where(m => m.Id == id && (m.SenderId == adminId || m.ReceiverId == adminId))
                .Select(m => new { m.Id, m.Message, m.SentAt, m.EditedAt })
                .FirstOrDefaultAsync();
            if (message == null)
                return NotFound(new { error = "Message not found." });

            var edits = await _db.ChatMessageEdits
                .Where(e => e.MessageId == id)
                .OrderByDescending(e => e.EditedAt)
                .Select(e => new { e.OldMessage, e.EditedAt })
                .ToListAsync();

            // Each old text was shown from the previous edit (or sending) until this edit
            var versions = new List<object>
            {
                new { message = message.Message, fromUtc = ChatReplies.Utc(message.EditedAt ?? message.SentAt), current = true }
            };
            for (var i = 0; i < edits.Count; i++)
            {
                var from = i + 1 < edits.Count ? edits[i + 1].EditedAt : message.SentAt;
                versions.Add(new { message = edits[i].OldMessage, fromUtc = ChatReplies.Utc(from), current = false, replacedUtc = ChatReplies.Utc(edits[i].EditedAt) });
            }

            return Json(new { id = message.Id, sentAtUtc = ChatReplies.Utc(message.SentAt), editCount = edits.Count, versions });
        }

        // ── The signed-in user's own game usernames (🎮 button in their chat) ──
        // Only their own, set by the admin; games with no username are left out.
        [HttpGet]
        public async Task<IActionResult> MyGameUsernames()
        {
            var userId = User.FindFirst(ClaimTypes.NameIdentifier)!.Value;
            var games = await _db.UserGameAccounts
                .Where(a => a.UserId == userId)
                .Join(_db.Games, a => a.GameId, g => g.Id, (a, g) => new { game = g.Name, username = a.Username })
                .OrderBy(x => x.game)
                .ToListAsync();
            return Json(new { games });
        }

        // ── Recent messages with the admin (JSON, for the mobile popup) ───
        [HttpGet]
        public async Task<IActionResult> Recent()
        {
            var userId = User.FindFirst(ClaimTypes.NameIdentifier)!.Value;
            var admins = await _userManager.GetUsersInRoleAsync("Admin");
            var adminId = admins.FirstOrDefault()?.Id;
            if (adminId == null)
                return Json(new { userId, adminId = (string?)null, messages = Array.Empty<object>() });

            var recent = await _db.ChatMessages
                .Where(m => (m.SenderId == userId && m.ReceiverId == adminId) ||
                            (m.SenderId == adminId && m.ReceiverId == userId))
                .OrderByDescending(m => m.SentAt)
                .Take(30)
                .ToListAsync();
            recent.Reverse();   // oldest first, newest at the bottom

            // Opening the popup reads the admin's messages
            var unread = recent.Where(m => m.SenderId == adminId && !m.IsRead).ToList();
            foreach (var msg in unread) msg.IsRead = true;
            if (unread.Count > 0) await _db.SaveChangesAsync();

            return Json(new
            {
                userId,
                adminId,
                messages = recent.Select(m => new
                {
                    senderId = m.SenderId,
                    message = m.Message,
                    imagePath = m.ImagePath,
                    sentAt = DateTime.SpecifyKind(m.SentAt, DateTimeKind.Utc)
                })
            });
        }

        // ── Push notifications ────────────────────────────────────────────
        [HttpGet]
        public IActionResult PushKey() => Json(new { publicKey = _push.PublicKey });

        public class PushSubscriptionDto
        {
            public string? Endpoint { get; set; }
            public PushKeysDto? Keys { get; set; }
        }
        public class PushKeysDto
        {
            public string? P256dh { get; set; }
            public string? Auth { get; set; }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PushSubscribe([FromBody] PushSubscriptionDto dto)
        {
            if (dto?.Endpoint == null || dto.Keys?.P256dh == null || dto.Keys.Auth == null
                || !dto.Endpoint.StartsWith("https://") || dto.Endpoint.Length > 2048
                || dto.Keys.P256dh.Length > 256 || dto.Keys.Auth.Length > 256)
                return BadRequest(new { error = "Invalid subscription." });

            var userId = User.FindFirst(ClaimTypes.NameIdentifier)!.Value;

            // One row per browser; a browser that changes account follows the new user
            var existing = await _db.PushSubscriptions.FirstOrDefaultAsync(s => s.Endpoint == dto.Endpoint);
            if (existing == null)
            {
                _db.PushSubscriptions.Add(new UserPushSubscription
                {
                    UserId = userId,
                    Endpoint = dto.Endpoint,
                    P256dh = dto.Keys.P256dh,
                    Auth = dto.Keys.Auth
                });
            }
            else
            {
                existing.UserId = userId;
                existing.P256dh = dto.Keys.P256dh;
                existing.Auth = dto.Keys.Auth;
            }
            await _db.SaveChangesAsync();
            return Ok();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PushUnsubscribe([FromBody] PushSubscriptionDto dto)
        {
            if (dto?.Endpoint == null) return BadRequest();
            var userId = User.FindFirst(ClaimTypes.NameIdentifier)!.Value;
            var rows = await _db.PushSubscriptions.Where(s => s.Endpoint == dto.Endpoint && s.UserId == userId).ToListAsync();
            if (rows.Count > 0)
            {
                _db.PushSubscriptions.RemoveRange(rows);
                await _db.SaveChangesAsync();
            }
            return Ok();
        }

        // ── Unread count (JSON) ───────────────────────────────────────────
        [HttpGet]
        public async Task<IActionResult> UnreadCount()
        {
            var userId = User.FindFirst(ClaimTypes.NameIdentifier)!.Value;
            var count = await _db.ChatMessages
                .CountAsync(m => m.ReceiverId == userId && !m.IsRead);
            return Json(count);
        }

        // ── Bulk message ──────────────────────────────────────────────────
        [HttpGet]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> BulkMessage()
        {
            var adminId = User.FindFirst(ClaimTypes.NameIdentifier)!.Value;
            var users = await _userManager.Users
                .Where(u => u.Id != adminId)
                .OrderBy(u => u.FullName)
                .ToListAsync();
            return View("~/Views/Admin/BulkMessage.cshtml", users);
        }

        [HttpPost]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> BulkMessage(List<string> userIds, string? message, IFormFile? image)
        {
            message = string.IsNullOrWhiteSpace(message) ? null : message.Trim();
            var hasImage = image != null && image.Length > 0;

            if (message == null && !hasImage)
            {
                TempData["Error"] = "Type a message or choose an image.";
                return RedirectToAction(nameof(BulkMessage));
            }
            if (userIds == null || userIds.Count == 0)
            {
                TempData["Error"] = "Please select at least one user.";
                return RedirectToAction(nameof(BulkMessage));
            }

            // One copy of the image, shared by every recipient's message
            string? imagePath = null;
            if (hasImage)
            {
                var (path, error) = await SaveChatImageAsync(image!);
                if (error != null)
                {
                    TempData["Error"] = error;
                    return RedirectToAction(nameof(BulkMessage));
                }
                imagePath = path;
            }

            var adminId = User.FindFirst(ClaimTypes.NameIdentifier)!.Value;
            var sentAt = DateTime.UtcNow;

            var chatMessages = userIds.Select(uid => new ChatMessage
            {
                SenderId = adminId,
                ReceiverId = uid,
                Message = message,
                ImagePath = imagePath,
                SentAt = sentAt,
                IsRead = false
            }).ToList();

            _db.ChatMessages.AddRange(chatMessages);
            await _db.SaveChangesAsync();

            // Push real-time notifications to online users
            foreach (var uid in userIds)
            {
                var payload = new
                {
                    senderId = adminId,
                    receiverId = uid,
                    message,
                    imagePath,
                    sentAt = sentAt.ToLocalTime().ToString("hh:mm tt"),
                    sentAtUtc = sentAt
                };
                await _hub.Clients.User(uid).SendAsync("ReceiveMessage", payload);
                await _hub.Clients.User(uid).SendAsync("NewMessageNotification");
            }

            _push.QueueToUsers(userIds, "New message from Aliyah Lounge", message ?? "📷 Photo", "/Chat/Index");

            TempData["Success"] = $"Message sent to {userIds.Count} user(s).";
            return RedirectToAction(nameof(BulkMessage));
        }

        // ── Image upload ──────────────────────────────────────────────────
        [HttpPost]
        public async Task<IActionResult> UploadImage(IFormFile file)
        {
            if (file == null || file.Length == 0)
                return BadRequest("No file.");
            if (await AccountStatus.IsInactiveAsync(_db, User.FindFirst(ClaimTypes.NameIdentifier)!.Value))
                return StatusCode(StatusCodes.Status403Forbidden, AccountStatus.InactiveMessage);

            var (path, error) = await SaveChatImageAsync(file);
            return error != null ? BadRequest(error) : Json(new { path });
        }

        // Saves a chat image under wwwroot/uploads/chat; returns its public path, or why it was refused
        private async Task<(string? Path, string? Error)> SaveChatImageAsync(IFormFile file)
        {
            var allowed = new[] { ".jpg", ".jpeg", ".png", ".gif", ".webp" };
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!allowed.Contains(ext))
                return (null, "Only image files are allowed.");

            if (file.Length > 5 * 1024 * 1024)
                return (null, "Max file size is 5 MB.");

            var uploadsDir = Path.Combine(_env.WebRootPath, "uploads", "chat");
            Directory.CreateDirectory(uploadsDir);

            var fileName = $"{Guid.NewGuid()}{ext}";
            var fullPath = Path.Combine(uploadsDir, fileName);

            await using var stream = new FileStream(fullPath, FileMode.Create);
            await file.CopyToAsync(stream);

            return ($"/uploads/chat/{fileName}", null);
        }
    }
}
