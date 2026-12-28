using AspNetCoreHero.ToastNotification.Abstractions;
using GameDataCollection.DbContext;
using GameDataCollection.Hubs;
using GameDataCollection.Models;
using GameDataCollection.Services;
using GameDataCollection.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using Notification = GameDataCollection.Models.Notification;

namespace GameDataCollection.Controllers
{
    /// <summary>Admin → Home Feed: write, edit, pin and delete the posts and offers users see on their Home tab.</summary>
    [Authorize(Roles = "Admin")]
    [AutoValidateAntiforgeryToken]
    public class AdminPostsController : Controller
    {
        private static readonly string[] ImageTypes = { ".jpg", ".jpeg", ".png", ".gif", ".webp" };
        private const long MaxImageBytes = 5 * 1024 * 1024;

        private readonly UserDbContext _db;
        private readonly IWebHostEnvironment _env;
        private readonly NotificationService _notifications;
        private readonly INotyfService _notyf;

        public AdminPostsController(UserDbContext db, IWebHostEnvironment env, NotificationService notifications, INotyfService notyf)
        {
            _db = db;
            _env = env;
            _notifications = notifications;
            _notyf = notyf;
        }

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            var posts = await _db.Posts
                .OrderByDescending(p => p.IsPinned).ThenByDescending(p => p.CreatedAt)
                .ToListAsync();
            return View(posts);
        }

        [HttpGet]
        public IActionResult Create(string? kind = null) =>
            View("Edit", new PostViewModel
            {
                Kind = kind == Post.KindOffer ? Post.KindOffer : Post.KindPost,
                Notify = true
            });

        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var post = await _db.Posts.FindAsync(id);
            if (post == null)
                return NotFound();
            return View(new PostViewModel
            {
                Id = post.Id,
                Kind = post.Kind,
                Title = post.Title,
                Body = post.Body,
                ImagePath = post.ImagePath,
                IsPinned = post.IsPinned,
                IsActive = post.IsActive,
                ShowInBanner = post.ShowInBanner
            });
        }

        [HttpPost]
        public async Task<IActionResult> Save(PostViewModel vm)
        {
            vm.Kind = vm.Kind == Post.KindOffer ? Post.KindOffer : Post.KindPost;
            vm.Title = string.IsNullOrWhiteSpace(vm.Title) ? null : vm.Title.Trim();
            vm.Body = string.IsNullOrWhiteSpace(vm.Body) ? null : vm.Body.Trim();

            Post? post = null;
            if (vm.Id > 0)
            {
                post = await _db.Posts.FindAsync(vm.Id);
                if (post == null)
                    return NotFound();
                vm.ImagePath = vm.RemoveImage ? null : post.ImagePath;
            }
            else
            {
                vm.ImagePath = null;   // only an uploaded file can give a new post a picture
            }

            var hasNewImage = vm.Image != null && vm.Image.Length > 0;
            if (vm.Title == null && vm.Body == null && !hasNewImage && vm.ImagePath == null)
                ModelState.AddModelError(string.Empty, "Write something or add a picture.");
            if (hasNewImage)
            {
                var ext = Path.GetExtension(vm.Image!.FileName).ToLowerInvariant();
                if (!ImageTypes.Contains(ext))
                    ModelState.AddModelError(nameof(vm.Image), "Only JPG, PNG, GIF or WEBP pictures.");
                else if (vm.Image.Length > MaxImageBytes)
                    ModelState.AddModelError(nameof(vm.Image), "The picture must be 5 MB or smaller.");
            }
            if (!ModelState.IsValid)
                return View("Edit", vm);

            var oldImage = post?.ImagePath;
            if (hasNewImage)
                vm.ImagePath = await SaveImageAsync(vm.Image!);

            var isNew = post == null;
            if (isNew)
            {
                post = new Post
                {
                    AuthorId = User.FindFirstValue(ClaimTypes.NameIdentifier),
                    CreatedAt = DateTime.UtcNow
                };
                _db.Posts.Add(post);
            }
            else
            {
                post!.UpdatedAt = DateTime.UtcNow;
            }
            post.Kind = vm.Kind;
            post.Title = vm.Title;
            post.Body = vm.Body;
            post.ImagePath = vm.ImagePath;
            post.IsPinned = vm.IsPinned;
            var wasActive = !isNew && post.IsActive;
            post.IsActive = vm.IsActive;
            post.ShowInBanner = vm.ShowInBanner;
            await _db.SaveChangesAsync();

            if (oldImage != null && oldImage != post.ImagePath)
                DeleteImage(oldImage);

            if (isNew && vm.Notify && post.IsActive)
            {
                var offer = post.IsOffer;
                var headline = post.Title ?? (offer ? "New offer" : "New post");
                await _notifications.AddForEveryoneAsync(
                    offer ? Notification.KindOffer : Notification.KindPost,
                    offer ? (post.Title == null ? "🎁 New offer" : "🎁 New offer: " + post.Title) : headline,
                    post.Body ?? (post.ImagePath != null ? "📷 Photo" : null),
                    "/Feed#post-" + post.Id,
                    post.Id);
            }
            else if (post.IsActive && (isNew || !wasActive))
            {
                // No notification, but open pages still bump the Home tab's "new posts" number
                try { await HttpContext.RequestServices.GetRequiredService<IHubContext<ChatHub>>().Clients.All.SendAsync("PostAdded"); }
                catch { /* the post is saved; the number also updates when pages reload */ }
            }

            _notyf.Success(!post.IsActive
                ? (isNew ? "Saved as hidden. Users won't see it until you show it." : "Saved. It's hidden from users.")
                : isNew
                    ? (vm.Notify ? "Posted. Users have been notified." : "Posted.")
                    : "Post updated.");
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        public async Task<IActionResult> TogglePin(int id)
        {
            var post = await _db.Posts.FindAsync(id);
            if (post != null)
            {
                post.IsPinned = !post.IsPinned;
                await _db.SaveChangesAsync();
                _notyf.Success(post.IsPinned ? "Pinned to the top." : "Unpinned.");
            }
            return RedirectToAction(nameof(Index));
        }

        // Hide from users / show again (the post stays saved)
        [HttpPost]
        public async Task<IActionResult> ToggleActive(int id)
        {
            var post = await _db.Posts.FindAsync(id);
            if (post != null)
            {
                post.IsActive = !post.IsActive;
                await _db.SaveChangesAsync();
                if (post.IsActive)
                {
                    // Open pages refresh the Home tab's number
                    try { await HttpContext.RequestServices.GetRequiredService<IHubContext<ChatHub>>().Clients.All.SendAsync("PostAdded"); }
                    catch { }
                }
                _notyf.Success(post.IsActive
                    ? (post.IsOffer ? "Offer is showing again." : "Post is showing again.")
                    : (post.IsOffer ? "Offer hidden from users." : "Post hidden from users."));
            }
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        public async Task<IActionResult> Delete(int id)
        {
            var post = await _db.Posts.FindAsync(id);
            if (post != null)
            {
                await _notifications.RemoveForPostAsync(post.Id);
                _db.Posts.Remove(post);
                await _db.SaveChangesAsync();
                if (post.ImagePath != null)
                    DeleteImage(post.ImagePath);
                _notyf.Success("Post deleted.");
            }
            return RedirectToAction(nameof(Index));
        }

        private string PostsDir => Path.Combine(_env.WebRootPath ?? Path.Combine(_env.ContentRootPath, "wwwroot"), "uploads", "posts");

        private async Task<string> SaveImageAsync(IFormFile file)
        {
            var dir = PostsDir;
            Directory.CreateDirectory(dir);
            var name = $"{Guid.NewGuid()}{Path.GetExtension(file.FileName).ToLowerInvariant()}";
            await using (var stream = new FileStream(Path.Combine(dir, name), FileMode.Create))
                await file.CopyToAsync(stream);
            return "/uploads/posts/" + name;
        }

        private void DeleteImage(string path)
        {
            try
            {
                var name = Path.GetFileName(path);   // only ever a file directly in uploads/posts
                var full = Path.Combine(PostsDir, name);
                if (System.IO.File.Exists(full))
                    System.IO.File.Delete(full);
            }
            catch { /* an orphaned picture is harmless */ }
        }
    }
}
