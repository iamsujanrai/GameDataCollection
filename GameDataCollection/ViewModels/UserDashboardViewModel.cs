using GameDataCollection.Models;

namespace GameDataCollection.ViewModels
{
    public class UserDashboardViewModel
    {
        public string FullName { get; set; }
        public string Email { get; set; }
        public string? Username { get; set; }

        /// <summary>Made from the login page's "Chat with us" and not set up yet (no email/password).</summary>
        public bool IsGuest { get; set; }

        /// <summary>The user hasn't used their one-time edit of username / full name / email yet.</summary>
        public bool CanEditDetails { get; set; }
        /// <summary>The user entered the code we emailed them (optional).</summary>
        public bool EmailVerified { get; set; }
        public int SpinsRemainingToday { get; set; }
        public int FreeSpinsRemaining { get; set; }
        public int GrantedSpinsRemaining { get; set; }
        public DateTime? NextSpinAvailableAt { get; set; }

        /// <summary>Points to spend on mini games and in the shop.</summary>
        public int Points { get; set; }
        public GameRecord? GameRecord { get; set; }

        /// <summary>When the login account was created (UTC); see AccountCreatedDate.</summary>
        public DateTime? AccountCreatedAt { get; set; }
        public List<SpinHistory> SpinHistory { get; set; } = new();

        /// <summary>Referrals (see Services/Referrals): own code to share, who referred them, who they referred.</summary>
        public string? ReferralCode { get; set; }
        public string? ReferralLink { get; set; }
        public GameDataCollection.Services.Referrals.Person? ReferredBy { get; set; }
        public List<GameDataCollection.Services.Referrals.Person> Referred { get; set; } = new();

        /// <summary>Who the dashboard message card talks to; null when no admin account exists.</summary>
        public string? AdminId { get; set; }
        public string? UserId { get; set; }
        public List<ChatMessage> RecentMessages { get; set; } = new();
    }
}
