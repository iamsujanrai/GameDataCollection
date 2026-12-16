using GameDataCollection.Auth;
using GameDataCollection.Models;
using GameDataCollection.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace GameDataCollection.Controllers.Api
{
    /// <summary>
    /// Token endpoints for clients that send "Authorization: Bearer &lt;accessToken&gt;" (e.g. a mobile app).
    /// Browsers don't need these: the login page sets cookies and they refresh themselves.
    /// Call /refresh about once a day; each call returns a new refresh token and the old one stops working.
    /// </summary>
    [Route("api/auth")]
    [ApiController]
    [AllowAnonymous]
    public class AuthController : ControllerBase
    {
        private readonly UserManager<User> _userManager;
        private readonly SignInManager<User> _signInManager;
        private readonly TokenService _tokens;

        public AuthController(UserManager<User> userManager, SignInManager<User> signInManager, TokenService tokens)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _tokens = tokens;
        }

        public record LoginRequest(string Username, string Password);
        public record RefreshRequest(string RefreshToken);
        public record TokenResponse(string AccessToken, DateTime AccessTokenExpiresAt, string RefreshToken, DateTime RefreshTokenExpiresAt);

        [HttpPost("login")]
        public async Task<IActionResult> Login(LoginRequest request)
        {
            var user = await _userManager.FindByNameAsync(request.Username ?? string.Empty);
            if (user == null)
                return Unauthorized(new { error = "Invalid username or password." });

            var result = await _signInManager.CheckPasswordSignInAsync(user, request.Password ?? string.Empty, lockoutOnFailure: true);
            if (result.IsLockedOut)
                return Unauthorized(new { error = "Account locked out." });
            if (result.IsNotAllowed)
                return Unauthorized(new { error = "Login not allowed (email not confirmed or disabled)." });
            if (!result.Succeeded)
                return Unauthorized(new { error = "Invalid username or password." });
            if (await AccountStatus.IsInactiveAsync(_userManager, user))
                return Unauthorized(new { error = AccountStatus.InactiveMessage });

            return Ok(ToResponse(await _tokens.IssueAsync(user)));
        }

        [HttpPost("refresh")]
        public async Task<IActionResult> Refresh(RefreshRequest request)
        {
            var (status, pair) = await _tokens.RefreshAsync(request.RefreshToken);
            return status == RefreshStatus.Refreshed
                ? Ok(ToResponse(pair!))
                : Unauthorized(new { error = "Refresh token is invalid, expired or already used." });
        }

        [HttpPost("logout")]
        public async Task<IActionResult> Logout(RefreshRequest request)
        {
            await _tokens.RevokeAsync(request.RefreshToken);
            return NoContent();
        }

        private static TokenResponse ToResponse(TokenPair p) =>
            new(p.AccessToken, p.AccessTokenExpiresAt, p.RefreshToken, p.RefreshTokenExpiresAt);
    }
}
