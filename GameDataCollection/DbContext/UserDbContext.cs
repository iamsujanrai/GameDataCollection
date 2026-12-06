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
    }
}
