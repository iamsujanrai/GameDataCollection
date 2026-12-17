namespace GameDataCollection.ViewModels
{
    /// <summary>Data for the Messenger-style admin chat page.</summary>
    public class AdminChatViewModel
    {
        public string AdminId { get; set; } = string.Empty;

        /// <summary>Conversation to open on load (from ?userId=), if any.</summary>
        public string? SelectedUserId { get; set; }

        /// <summary>Existing conversations, most recent first.</summary>
        public List<ChatConversationSummary> Conversations { get; set; } = new();

        /// <summary>Every user, for starting a new conversation from the search box.</summary>
        public List<ChatUserSummary> Users { get; set; } = new();

        /// <summary>Users whose monthly bonus is today (listed at the top of the admin chat list).</summary>
        public List<GameDataCollection.Services.MonthlyBonus.Due> BonusToday { get; set; } = new();
    }

    public class ChatConversationSummary
    {
        public string UserId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Email { get; set; }
        /// <summary>The user entered the code we emailed them (verifying is optional).</summary>
        public bool Verified { get; set; }
        public long LastId { get; set; }
        public string? LastMessage { get; set; }
        public bool LastIsImage { get; set; }
        public bool LastFromAdmin { get; set; }
        public DateTime LastAtUtc { get; set; }
        public int Unread { get; set; }
    }

    public class ChatUserSummary
    {
        public string UserId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Email { get; set; }
        /// <summary>The user entered the code we emailed them (verifying is optional).</summary>
        public bool Verified { get; set; }
    }
}
