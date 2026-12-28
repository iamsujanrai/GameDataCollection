using AspNetCoreHero.ToastNotification;
using GameDataCollection.Auth;
using GameDataCollection.Hubs;
using GameDataCollection.DbContext;
using GameDataCollection.DbContext.Sedding;
using GameDataCollection.Extension;
using GameDataCollection.Models;
using GameDataCollection.Repositories;
using GameDataCollection.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = WebApplication.CreateBuilder(args);

// Keep ASP.NET Core's keys (login cookie, anti-forgery tokens on forms) in App_Data. Without this the host
// creates new keys every time the app restarts (idle shutdowns, deploys), which logs people out and makes
// forms that were already open fail. Deploys skip App_Data, so the keys survive publishes too.
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, "App_Data", "DataProtection-Keys")))
    .SetApplicationName("GameDataCollection");
// Add services to the container.
builder.Services.AddControllersWithViews();
builder.Services.AddDbContext<UserDbContext>(options =>
              options.UseLazyLoadingProxies().UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection"), b => b.MigrationsAssembly("GameDataCollection").CommandTimeout(4000)), ServiceLifetime.Transient);
builder.Services.AddIdentity<User, IdentityRole>(options =>
{
    // Verifying the email is optional: users can log in right after signing up
    // and verify later from their profile. Admins see who is verified in the chat.
    options.SignIn.RequireConfirmedEmail = false;

    // No password rules: any password the user likes (just not empty)
    options.Password.RequiredLength = 1;
    options.Password.RequiredUniqueChars = 1;
    options.Password.RequireDigit = false;
    options.Password.RequireLowercase = false;
    options.Password.RequireUppercase = false;
    options.Password.RequireNonAlphanumeric = false;
}).AddEntityFrameworkStores<UserDbContext>()
  .AddDefaultTokenProviders();

builder.Services.Scan(scan =>
    scan.FromAssembliesOf(typeof(IGameRecordService), typeof(IGameRecordRepository))
        .AddClasses()
        .AsMatchingInterface());

builder.Services.AddScoped<IEmailSetupService, EmailSetupService>();
builder.Services.AddScoped<IGameRecordService, GameRecordService>();

builder.Services.AddSignalR();
builder.Services.AddSingleton<PushNotifier>();
builder.Services.AddScoped<NotificationService>();
builder.Services.AddScoped<PaymentAutoReply>();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/AccessDenied";
});

// ---------- JWT authentication ----------
// Browsers keep the access token (valid 30 days) and a refresh token in HttpOnly cookies; JwtRefreshMiddleware
// swaps them for new ones once a day, so an active user stays logged in. API clients can instead send
// "Authorization: Bearer <token>" and use /api/auth/login, /api/auth/refresh and /api/auth/logout.
builder.Services.Configure<JwtSettings>(builder.Configuration.GetSection("Jwt"));
builder.Services.AddSingleton<JwtKeyProvider>();
builder.Services.AddScoped<TokenService>();

// Registered after AddIdentity so JWT, not the Identity cookie, is the default for [Authorize]
builder.Services.AddAuthentication(options =>
{
    options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultForbidScheme = JwtBearerDefaults.AuthenticationScheme;
}).AddJwtBearer();

builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<JwtKeyProvider>((options, keys) =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = keys.ValidationParameters;
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = ctx =>
            {
                // No Authorization header: use the browser's cookie (covers pages, fetch calls and SignalR)
                if (string.IsNullOrEmpty(ctx.Request.Headers.Authorization))
                    ctx.Token = ctx.Request.Cookies[TokenService.AccessCookie];
                return Task.CompletedTask;
            },
            OnTokenValidated = async ctx =>
            {
                // An account the admin made inactive is logged out on its very next request (its refresh
                // tokens are revoked too, so the cookies are then cleared), instead of when the token expires
                var userId = ctx.Principal?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
                var db = ctx.HttpContext.RequestServices.GetRequiredService<UserDbContext>();
                if (userId == null || await AccountStatus.IsInactiveAsync(db, userId))
                    ctx.Fail("This account is inactive.");
            },
            OnChallenge = ctx =>
            {
                // Page loads go to the login page; fetch/API calls get a plain 401
                if (WantsHtml(ctx.Request))
                {
                    ctx.HandleResponse();
                    ctx.Response.Redirect("/Account/Login");
                }
                return Task.CompletedTask;
            },
            OnForbidden = ctx =>
            {
                if (WantsHtml(ctx.Request))
                    ctx.Response.Redirect("/Account/AccessDenied");
                return Task.CompletedTask;
            },
        };
    });
builder.Services.AddNotyf(config => { config.DurationInSeconds = 5; config.IsDismissable = true; config.Position = NotyfPosition.TopRight; });

//builder.Services.AddScoped<IEmailSetupService, EmailSetupService>();
//builder.Services.AddScoped<IGameRecordService, GameRecordService>();
builder.Services.AddHttpClient();
var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    await SeedData.SeedRolesAndAdmin(scope.ServiceProvider);
    try { await SeedData.SeedSpinDefaults(scope.ServiceProvider); } catch { /* spin tables not yet migrated */ }

    // Accounts from before usernames (username = email) get one from their full name, spaces → "_"
    var startupLog = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Usernames");
    try
    {
        await GameDataCollection.Services.Usernames.FixLegacyAsync(
            scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<GameDataCollection.Models.User>>(),
            scope.ServiceProvider.GetRequiredService<GameDataCollection.DbContext.UserDbContext>(),
            startupLog);
    }
    catch (Exception ex) { startupLog.LogWarning(ex, "Could not give older accounts a username"); }
}
// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();

app.UseAuthentication();
app.UseMiddleware<JwtRefreshMiddleware>();
app.UseAuthorization();
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=GameRecord}/{action=Create}/{id?}");
app.MapControllers();
app.MapHub<ChatHub>("/chatHub");

app.Run();

static bool WantsHtml(HttpRequest request) =>
    !request.Path.StartsWithSegments("/api")
    && request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase);
