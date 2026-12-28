using GameDataCollection.DbContext;
using GameDataCollection.Models;
using GameDataCollection.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace GameDataCollection.Controllers
{
    /// <summary>
    /// The "Edit" popup in the admin chat header: change the user's username, full name and email
    /// without leaving the chat (same rules as Admin → User List → Edit; admins have no edit limit).
    /// </summary>
    [Authorize(Roles = "Admin")]
    [AutoValidateAntiforgeryToken]
    public class AdminUserDetailsController : Controller
    {
        private readonly UserManager<User> _users;
        private readonly UserDbContext _db;

        public AdminUserDetailsController(UserManager<User> users, UserDbContext db)
        {
            _users = users;
            _db = db;
        }

        // GET /AdminUserDetails/Get?userId=…
        [HttpGet]
        public async Task<IActionResult> Get(string userId)
        {
            var user = await _users.FindByIdAsync(userId ?? "");
            if (user == null) return NotFound(new { error = "User not found." });
            return Json(new
            {
                username = user.UserName,
                fullName = user.FullName,
                email = user.Email,
                emailVerified = user.EmailConfirmed,
                isAdmin = await _users.IsInRoleAsync(user, Roles.Admin),
                isGuest = await AccountDetails.IsGuestAsync(_db, user.Id),
                selfEdited = !await AccountDetails.CanSelfEditAsync(_db, user.Id)
            });
        }

        // POST /AdminUserDetails/Save  (userId, username, fullName, email)
        [HttpPost]
        public async Task<IActionResult> Save(string userId, string? username, string? fullName, string? email)
        {
            var user = await _users.FindByIdAsync(userId ?? "");
            if (user == null) return NotFound(new { error = "User not found." });

            username = username?.Trim();
            fullName = fullName?.Trim();
            email = email?.Trim();

            // Email can stay empty for a guest who hasn't added one yet
            var errors = await AccountDetails.ValidateAsync(_users, user.Id, username, fullName, email, emailRequired: !string.IsNullOrEmpty(user.Email));
            if (errors.Count > 0)
                return BadRequest(new { errors });

            var result = await AccountDetails.ApplyAsync(_users, user, username!, fullName!, email);
            if (!result.Succeeded)
                return BadRequest(new { error = string.Join(" ", result.Errors.Select(e => e.Description)) });

            return Json(new
            {
                ok = true,
                username = user.UserName,
                fullName = user.FullName,
                email = user.Email,
                emailVerified = user.EmailConfirmed,
                display = user.Email ?? "@" + user.UserName   // what the chat shows under the name
            });
        }
    }
}
