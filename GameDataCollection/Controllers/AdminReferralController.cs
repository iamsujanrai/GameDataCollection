using GameDataCollection.DbContext;
using GameDataCollection.Models;
using GameDataCollection.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GameDataCollection.Controllers
{
    /// <summary>
    /// The "Referrals" popup in the admin chat (next to Spins): the user's referral code,
    /// who referred them, and everyone who signed up with their code.
    /// </summary>
    [Authorize(Roles = "Admin")]
    public class AdminReferralController : Controller
    {
        private readonly UserDbContext _db;
        private readonly UserManager<User> _userManager;

        public AdminReferralController(UserDbContext db, UserManager<User> userManager)
        {
            _db = db;
            _userManager = userManager;
        }

        // GET /AdminReferral/Summary?userId=…
        [HttpGet]
        public async Task<IActionResult> Summary(string userId)
        {
            var user = string.IsNullOrEmpty(userId) ? null : await _userManager.FindByIdAsync(userId);
            if (user == null)
                return NotFound(new { error = "User not found." });

            var isAdmin = await _userManager.IsInRoleAsync(user, Roles.Admin);
            var referrer = await Referrals.GetReferrerAsync(_db, user.Id);
            var referred = await Referrals.GetReferredAsync(_db, user.Id);

            var ids = referred.Select(p => p.UserId).ToList();
            var verified = await _db.Users
                .Where(u => ids.Contains(u.Id) && u.EmailConfirmed)
                .Select(u => u.Id)
                .ToListAsync();

            // Whole site: how many users there are, and how many joined with someone's code
            var userRoleId = await _db.Roles.Where(r => r.Name == Roles.User).Select(r => r.Id).FirstOrDefaultAsync();
            var siteUsers = await _db.UserRoles.CountAsync(ur => ur.RoleId == userRoleId);
            var siteReferred = await _db.UserClaims
                .Where(c => c.ClaimType == Referrals.ReferredByClaim)
                .Select(c => c.UserId)
                .Distinct()
                .CountAsync();

            return Json(new
            {
                siteUsers,
                siteReferred,
                name = user.FullName ?? user.Email,
                isAdmin,
                // Admins don't refer anyone, so don't make them a code just by looking
                code = isAdmin ? null : await Referrals.GetOrCreateCodeAsync(_userManager, _db, user),
                referredBy = referrer == null ? null : new { userId = referrer.UserId, name = referrer.Name },
                total = referred.Count,
                verifiedCount = verified.Count,
                bonusPending = referred.Count(p => !p.BonusGiven),
                referred = referred.Select(p => new
                {
                    userId = p.UserId,
                    name = p.Name,
                    joinedUtc = p.JoinedUtc,
                    verified = verified.Contains(p.UserId),
                    bonusGiven = p.BonusGiven,
                    bonusGivenUtc = p.BonusGivenUtc
                })
            });
        }

        // POST /AdminReferral/MarkBonusGiven  (userId = the referred person, given)
        // The referrer's bonus for bringing in this person has been handed over (or undo).
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MarkBonusGiven(string userId, bool given)
        {
            if (string.IsNullOrEmpty(userId))
                return BadRequest(new { error = "User not found." });
            var wasReferred = await _db.UserClaims.AnyAsync(c => c.UserId == userId && c.ClaimType == Referrals.ReferredByClaim);
            if (!wasReferred)
                return BadRequest(new { error = "This person didn't sign up with a referral code." });

            var at = await Referrals.SetBonusGivenAsync(_db, userId, given);
            return Json(new { ok = true, userId, given = at.HasValue, bonusGivenUtc = at });
        }
    }
}
