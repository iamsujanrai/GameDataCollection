using GameDataCollection.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace GameDataCollection.DbContext
{
    public class UserDbContext : IdentityDbContext<User>
    {
        public UserDbContext(DbContextOptions<UserDbContext> options) : base(options)
        {
            //this.Database.EnsureCreated();
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            //modelBuilder.Entity<IdentityRole>()
            //    .Property(u => u.NormalizedName)
            //    .HasMaxLength(36);
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<RefreshToken>().HasIndex(t => t.TokenHash).IsUnique();

            modelBuilder.Entity<PointTransaction>().HasIndex(t => new { t.UserId, t.CreatedAt });
            modelBuilder.Entity<MiniGameRound>().HasIndex(r => new { r.UserId, r.Game, r.Status });
            modelBuilder.Entity<ShopOrder>().HasIndex(o => o.Status);

            modelBuilder.Entity<Post>().HasIndex(p => new { p.IsPinned, p.CreatedAt });
            modelBuilder.Entity<Notification>().HasIndex(n => new { n.UserId, n.CreatedAt });
            modelBuilder.Entity<Notification>().HasIndex(n => n.PostId);
            modelBuilder.Entity<ChatMessageEdit>().HasIndex(e => e.MessageId);
            modelBuilder.Entity<UserGameAccount>().HasIndex(a => new { a.UserId, a.GameId }).IsUnique();
            modelBuilder.Entity<UserGameAccount>().HasIndex(a => a.GameId);

            foreach (var foreignKey in modelBuilder.Model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()))
            {
                foreignKey.DeleteBehavior = DeleteBehavior.Restrict;
            }
        }

        //public DbSet<User> Users { get; set; }
        public DbSet<Game> Games { get; set; }
        public DbSet<State> States { get; set; }
        public DbSet<GameRecord> GamesRecord { get; set; }
        public DbSet<Email> Emailss { get; set; }
        public DbSet<Facebook> Facebooks { get; set; }
        public DbSet<SpinHistory> SpinHistories { get; set; }
        public DbSet<SpinSetting> SpinSettings { get; set; }
        public DbSet<SpinPrize> SpinPrizes { get; set; }
        public DbSet<UserSpinGrant> UserSpinGrants { get; set; }
        public DbSet<ChatMessage> ChatMessages { get; set; }
        public DbSet<UserPushSubscription> PushSubscriptions { get; set; }
        public DbSet<RefreshToken> RefreshTokens { get; set; }
        public DbSet<PointBalance> PointBalances { get; set; }
        public DbSet<PointTransaction> PointTransactions { get; set; }
        public DbSet<MiniGameRound> MiniGameRounds { get; set; }
        public DbSet<MiniGameSettings> MiniGameSettings { get; set; }
        public DbSet<ShopItem> ShopItems { get; set; }
        public DbSet<ShopOrder> ShopOrders { get; set; }
        public DbSet<Post> Posts { get; set; }
        public DbSet<Notification> Notifications { get; set; }
        public DbSet<ChatMessageEdit> ChatMessageEdits { get; set; }
        public DbSet<PaymentMethod> PaymentMethods { get; set; }
        public DbSet<UserGameAccount> UserGameAccounts { get; set; }
    }
}
