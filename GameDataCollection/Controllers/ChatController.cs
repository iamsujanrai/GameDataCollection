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
        [HttpGet]
        public async Task<IActionResult> UserMessages(long? beforeId = null)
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

            var page = await query
                .OrderByDescending(m => m.Id)
                .Take(MessagesPageSize + 1)
                .Select(m => new { m.Id, m.SenderId, m.Message, m.ImagePath, m.SentAt, m.IsRead })
                .ToListAsync();
            var hasMore = page.Count > MessagesPageSize;
            if (hasMore) page.RemoveAt(page.Count - 1);
            page.Reverse();   // oldest first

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
                    isRead = m.IsRead
                })
            });
        }

        // ── Admin chat (Messenger-style) ──────────────────────────────────
        // The page gets the conversation list; each conversation's messages come from AdminMessages.
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> AdminChat(string? userId = null)
        {
            var adminId = User.FindFirst(ClaimTypes.NameIdentifier)!.Value;

            // Latest message of every conversation the admin is in
            var lastIds = await _db.ChatMessages
                .Where(m => m.SenderId == adminId || m.ReceiverId == adminId)
                .Select(m => new { OtherId = m.SenderId == adminId ? m.ReceiverId : m.SenderId, m.Id })
                .GroupBy(x => x.OtherId)
                .Select(g => g.Max(x => x.Id))
                .ToListAsync();
            var lastMessages = await _db.ChatMessages
                .Where(m => lastIds.Contains(m.Id))
                .Select(m => new { m.SenderId, m.ReceiverId, m.Message, m.ImagePath, m.SentAt })
                .ToListAsync();

            var unreadByUser = await _db.ChatMessages
                .Where(m => m.ReceiverId == adminId && !m.IsRead)
                .GroupBy(m => m.SenderId)
                .Select(g => new { UserId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.UserId, x => x.Count);

            var users = await _userManager.Users
                .Where(u => u.Id != adminId)
                .OrderBy(u => u.FullName)
                .Select(u => new ChatUserSummary { UserId = u.Id, Name = u.FullName ?? u.Email ?? "User", Email = u.Email })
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

            return View("~/Views/Admin/Chat.cshtml", new AdminChatViewModel
            {
                AdminId = adminId,
                SelectedUserId = userId,
                Conversations = conversations,
                Users = users
            });
        }

        // ── One conversation's messages (JSON, for the admin chat) ────────
        // Pages of 10, newest first: no beforeId gives the latest 10; beforeId gives the 10 before that message.
        private const int MessagesPageSize = 10;

        [HttpGet]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> AdminMessages(string userId, long? beforeId = null)
        {
            var adminId = User.FindFirst(ClaimTypes.NameIdentifier)!.Value;

            var query = _db.ChatMessages
                .Where(m => (m.SenderId == adminId && m.ReceiverId == userId) ||
                            (m.SenderId == userId && m.ReceiverId == adminId));
            if (beforeId != null)
                query = query.Where(m => m.Id < beforeId);

            // One extra row tells us whether there are older messages still to load
            var page = await query
                .OrderByDescending(m => m.Id)
                .Take(MessagesPageSize + 1)
                .Select(m => new { m.Id, m.SenderId, m.Message, m.ImagePath, m.SentAt, m.IsRead })
                .ToListAsync();
            var hasMore = page.Count > MessagesPageSize;
            if (hasMore) page.RemoveAt(page.Count - 1);
            page.Reverse();   // oldest first

            // Opening the conversation reads all of the user's messages, loaded or not
            if (beforeId == null)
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
                    isRead = m.IsRead
                })
            });
        }

        // ── Send to admin (used by the message popup) ─────────────────────
        // A plain POST, so it still works when the live connection can't be made.
        // Text, an image from UploadImage, or both.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SendToAdmin(string? message, string? imagePath)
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
                IsRead = false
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
                sentAtUtc = DateTime.SpecifyKind(chatMessage.SentAt, DateTimeKind.Utc)
            };

            await _hub.Clients.User(adminId).SendAsync("ReceiveMessage", payload);
            await _hub.Clients.User(adminId).SendAsync("NewMessageNotification");

            var sender = await _userManager.FindByIdAsync(userId);
            ChatMailer.QueueUserMessageCopy(chatMessage, sender, $"{Request.Scheme}://{Request.Host}");
            _push.QueueUserMessageToAdmin(adminId, userId, sender?.FullName ?? sender?.Email, chatMessage.Message);

            return Json(payload);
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

            // Also email each recipient at their registered address
            var recipients = await _userManager.Users
                .Where(u => userIds.Contains(u.Id) && u.Email != null)
                .Select(u => new { u.Email, u.FullName })
                .ToListAsync();

            var chatUrl = Url.Action("Index", "Chat", null, Request.Scheme);
            var imageUrl = imagePath == null ? null : $"{Request.Scheme}://{Request.Host}{imagePath}";
            var mails = recipients
                .Select(r => (To: r.Email!, Body: EmailSender.AdminMessageTemplate(r.FullName ?? "there", message, imageUrl, chatUrl)))
                .ToList();

            // One background task sending in turn, so the mail server isn't hit all at once
            _ = Task.Run(() =>
            {
                foreach (var mail in mails)
                    EmailSender.EmailSend(mail.To, "New message from Aliyah Gaming", mail.Body);
            });

            _push.QueueToUsers(userIds, "New message from Aliyah Gaming", message ?? "📷 Photo", "/Chat/Index");

            TempData["Success"] = $"Message sent to {userIds.Count} user(s), and emailed to {mails.Count}.";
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
