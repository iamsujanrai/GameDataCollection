using GameDataCollection.DbContext;
using GameDataCollection.Extension;
using GameDataCollection.Models;
using GameDataCollection.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace GameDataCollection.Hubs
{
    [Authorize]
    public class ChatHub : Hub
    {
        private readonly UserDbContext _db;
        private readonly PushNotifier _push;

        public ChatHub(UserDbContext db, PushNotifier push)
        {
            _db = db;
            _push = push;
        }

        // SignalR can't overload by name, so replies have their own methods
        // (pages loaded before an update still call the old two-argument ones).
        public Task SendMessage(string receiverId, string message) => SendAsync(receiverId, message, null, null);
        public Task SendReply(string receiverId, string message, long replyToId) => SendAsync(receiverId, message, null, replyToId);
        public Task SendImageMessage(string receiverId, string imagePath) => SendAsync(receiverId, null, imagePath, null);
        public Task SendImageReply(string receiverId, string imagePath, long replyToId) => SendAsync(receiverId, null, imagePath, replyToId);

        private async Task SendAsync(string receiverId, string? message, string? imagePath, long? replyToId)
        {
            var senderId = Context.User!.FindFirst(ClaimTypes.NameIdentifier)!.Value;
            if (await AccountStatus.IsInactiveAsync(_db, senderId))
                throw new HubException(AccountStatus.InactiveMessage);

            var chatMessage = new ChatMessage
            {
                SenderId = senderId,
                ReceiverId = receiverId,
                Message = message,
                ImagePath = imagePath,
                SentAt = DateTime.UtcNow,
                IsRead = false,
                // Only a message from this same conversation can be replied to
                ReplyToId = await ChatReplies.InConversationAsync(_db, replyToId, senderId, receiverId)
            };
            _db.ChatMessages.Add(chatMessage);
            await _db.SaveChangesAsync();

            var payload = new
            {
                id = chatMessage.Id,
                senderId,
                receiverId,
                message,
                imagePath,
                sentAt = chatMessage.SentAt.ToString("hh:mm tt"),
                sentAtUtc = DateTime.SpecifyKind(chatMessage.SentAt, DateTimeKind.Utc),
                replyTo = await ChatReplies.PreviewAsync(_db, chatMessage.ReplyToId),
                editedAtUtc = (DateTime?)null
            };

            await Clients.User(receiverId).SendAsync("ReceiveMessage", payload);
            await Clients.User(senderId).SendAsync("ReceiveMessage", payload);
            await Clients.User(receiverId).SendAsync("NewMessageNotification");

            await NotifyAsync(chatMessage);

            // A message mentioning Chime / Venmo / Cash App … (or its tag) sends the user that QR + link
            // automatically — whether the user or the admin wrote it
            var autoReply = Context.GetHttpContext()!.RequestServices.GetRequiredService<PaymentAutoReply>();
            if (Context.User!.IsInRole(Roles.Admin))
                await autoReply.HandleAsync(receiverId, senderId, message, fromAdmin: true);
            else
                await autoReply.HandleAsync(senderId, receiverId, message);
        }

        /// <summary>
        /// The admin changes the text of one of their own messages. The old text is logged in
        /// ChatMessageEdits, and both chats show "Edited" with the time straight away.
        /// </summary>
        public async Task EditMessage(long messageId, string message)
        {
            if (!Context.User!.IsInRole(Roles.Admin))
                throw new HubException("Only the admin can edit messages.");

            var adminId = Context.User!.FindFirst(ClaimTypes.NameIdentifier)!.Value;
            var text = (message ?? "").Trim();
            if (text.Length == 0)
                throw new HubException("The message can't be empty.");
            if (text.Length > ChatReplies.MaxMessageLength)
                throw new HubException($"Keep it under {ChatReplies.MaxMessageLength} characters.");

            var chatMessage = await _db.ChatMessages.FirstOrDefaultAsync(m => m.Id == messageId);
            if (chatMessage == null || chatMessage.SenderId != adminId)
                throw new HubException("You can only edit your own messages.");
            if (string.IsNullOrEmpty(chatMessage.Message))
                throw new HubException("Photos can't be edited.");
            if (chatMessage.Message == text)
                return;   // nothing changed

            var now = DateTime.UtcNow;
            _db.ChatMessageEdits.Add(new ChatMessageEdit
            {
                MessageId = chatMessage.Id,
                OldMessage = chatMessage.Message,
                EditedAt = now,
                EditedById = adminId
            });
            chatMessage.Message = text;
            chatMessage.EditedAt = now;
            await _db.SaveChangesAsync();

            var payload = new
            {
                id = chatMessage.Id,
                message = text,
                preview = ChatReplies.Shorten(text),   // for quotes of this message in replies
                editedAtUtc = DateTime.SpecifyKind(now, DateTimeKind.Utc)
            };
            await Clients.User(chatMessage.ReceiverId).SendAsync("MessageEdited", payload);
            await Clients.User(adminId).SendAsync("MessageEdited", payload);
        }

        public async Task MarkRead(string senderId)
        {
            var receiverId = Context.User!.FindFirst(ClaimTypes.NameIdentifier)!.Value;
            var messages = await _db.ChatMessages
                .Where(m => m.SenderId == senderId && m.ReceiverId == receiverId && !m.IsRead)
                .ToListAsync();
            foreach (var m in messages) m.IsRead = true;
            if (messages.Count > 0)
            {
                await _db.SaveChangesAsync();
                // The sender's chat shows "Seen" under their messages
                await Clients.User(senderId).SendAsync("MessagesRead", new { readerId = receiverId });
            }
        }

        // Push notification for the other side. No emails: one per chat message used up the mail
        // account's sending limit, which then blocked sign-up codes and password resets.
        private async Task NotifyAsync(ChatMessage chatMessage)
        {
            if (Context.User!.IsInRole("Admin"))
            {
                _push.QueueToUsers(new[] { chatMessage.ReceiverId }, "New message from Aliyah Lounge",
                    string.IsNullOrWhiteSpace(chatMessage.Message) ? "📷 Photo" : chatMessage.Message, "/Chat/Index");
                return;
            }

            var sender = await _db.Users.FindAsync(chatMessage.SenderId);
            _push.QueueUserMessageToAdmin(chatMessage.ReceiverId, chatMessage.SenderId,
                sender?.FullName ?? sender?.Email, chatMessage.Message);
        }

    }
}
