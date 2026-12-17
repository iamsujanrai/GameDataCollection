using GameDataCollection.DbContext;
using Microsoft.EntityFrameworkCore;

namespace GameDataCollection.Services
{
    /// <summary>Replies in the chat: the little quote of the message being replied to.</summary>
    public static class ChatReplies
    {
        public const int MaxMessageLength = 2000;
        private const int PreviewLength = 140;

        /// <summary>What the quote above a reply shows.</summary>
        public record Preview(long Id, string SenderId, string? Message, bool IsPhoto);

        /// <summary>Quotes for the given message ids (unknown ids are left out).</summary>
        public static async Task<Dictionary<long, Preview>> PreviewsAsync(UserDbContext db, IEnumerable<long?> ids)
        {
            var wanted = ids.Where(i => i.HasValue).Select(i => i!.Value).Distinct().ToList();
            if (wanted.Count == 0)
                return new Dictionary<long, Preview>();

            var rows = await db.ChatMessages
                .Where(m => wanted.Contains(m.Id))
                .Select(m => new { m.Id, m.SenderId, m.Message, m.ImagePath })
                .ToListAsync();
            return rows.ToDictionary(r => r.Id, r => new Preview(r.Id, r.SenderId, Shorten(r.Message), !string.IsNullOrEmpty(r.ImagePath)));
        }

        public static async Task<Preview?> PreviewAsync(UserDbContext db, long? id) =>
            id.HasValue && (await PreviewsAsync(db, new[] { id })).TryGetValue(id.Value, out var p) ? p : null;

        /// <summary>The id, if that message is in the conversation between these two people; otherwise null.</summary>
        public static async Task<long?> InConversationAsync(UserDbContext db, long? replyToId, string a, string b)
        {
            if (replyToId is not > 0)
                return null;
            var ok = await db.ChatMessages.AnyAsync(m => m.Id == replyToId &&
                ((m.SenderId == a && m.ReceiverId == b) || (m.SenderId == b && m.ReceiverId == a)));
            return ok ? replyToId : null;
        }

        public static string? Shorten(string? text) =>
            text == null || text.Length <= PreviewLength ? text : text[..PreviewLength].TrimEnd() + "…";

        public static DateTime? Utc(DateTime? d) => d.HasValue ? DateTime.SpecifyKind(d.Value, DateTimeKind.Utc) : null;
    }
}
