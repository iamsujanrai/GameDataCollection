using GameDataCollection.Auth;
using GameDataCollection.DbContext;
using GameDataCollection.Models;
using GameDataCollection.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace GameDataCollection.Controllers
{
    /// <summary>
    /// "Chat with us" on the login page: a visitor without an account types a message, we make a guest account
    /// (guest_1234, no password or email yet), sign them in on this browser and open the chat, which sends it.
    /// They can set their username, full name, email and a password once from Profile.
    /// </summary>
    [AllowAnonymous]
    public class GuestChatController : Controller
    {
        private const int MaxPerHourPerIp = 3;
        private static readonly ConcurrentDictionary<string, List<DateTime>> Recent = new();

        private readonly UserManager<User> _users;
        private readonly UserDbContext _db;
        private readonly TokenService _tokens;
        private readonly ILogger<GuestChatController> _log;

        public GuestChatController(UserManager<User> users, UserDbContext db, TokenService tokens, ILogger<GuestChatController> log)
        {
            _users = users;
            _db = db;
            _tokens = tokens;
            _log = log;
        }

        // POST /Chat/StartGuest
        [HttpPost("/Chat/StartGuest")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Start(string? fullName)
        {
            // Already signed in (e.g. two tabs): just open the chat
            if (User.Identity?.IsAuthenticated == true)
                return Json(new { ok = true });

            // Their name, so the admin knows who's writing (username stays guest_1234 until they set up the account)
            fullName = string.Join(' ', (fullName ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
            if (fullName.Length < 2)
                return BadRequest(new { error = "Please enter your full name.", field = "fullName" });
            if (fullName.Length > 100)
                return BadRequest(new { error = "Keep your name to 100 characters or fewer.", field = "fullName" });

            // A few guest accounts per hour from one network, so the button can't be used to make thousands
            var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            var now = DateTime.UtcNow;
            var times = Recent.GetOrAdd(ip, _ => new List<DateTime>());
            lock (times)
            {
                times.RemoveAll(t => now - t > TimeSpan.FromHours(1));
                if (times.Count >= MaxPerHourPerIp)
                    return StatusCode(429, new { error = "Too many new chats from this network. Please log in or try again later." });
                times.Add(now);
            }

            try
            {
                var number = RandomNumberGenerator.GetInt32(1000, 10000).ToString();
                var user = new User
                {
                    UserName = await Usernames.MakeUniqueAsync(_users, "guest_" + number),
                    FullName = fullName,
                    Email = null,
                    EmailConfirmed = false
                };
                var created = await _users.CreateAsync(user);   // no password until they set one in Profile
                if (!created.Succeeded)
                {
                    _log.LogWarning("Guest account not created: {Errors}", string.Join("; ", created.Errors.Select(e => e.Description)));
                    return StatusCode(500, new { error = "Could not start the chat. Please try again." });
                }

                await _users.AddToRoleAsync(user, Roles.User);
                await AccountCreatedDate.StampAsync(_users, user, now);
                await _users.AddClaimAsync(user, new System.Security.Claims.Claim(AccountDetails.GuestClaim, "1"));
                await Referrals.GetOrCreateCodeAsync(_users, _db, user);

                await _tokens.SignInAsync(HttpContext, user);
                return Json(new { ok = true, username = user.UserName });
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Guest chat start failed");
                return StatusCode(500, new { error = "Could not start the chat. Please try again." });
            }
        }
    }
}
