using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using CustomerPortal.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CustomerPortal.Auth;

public static class Policies
{
    public const string Customer = "customer";
    public const string Support = "support";
}

public sealed record SignInForm(string? Email, string? Password);

public sealed record SessionView(string Name, UserRole Role, string? Company);

public sealed record DemoAccount(string Email, string Name, string Belongs, string Password);

/// <summary>At most so many tries per account and minute, whether they succeed or not.</summary>
public sealed class SignInLimit(IConfiguration configuration) : IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.Create<string, string>(email =>
        RateLimitPartition.GetFixedWindowLimiter(email, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = configuration.GetValue("SignIn:TriesPerMinute", 10),
            Window = TimeSpan.FromMinutes(1),
        }));

    public bool Allows(string email) => _limiter.AttemptAcquire(email).IsAcquired;

    public void Dispose() => _limiter.Dispose();
}

public static class SignIn
{
    private static readonly PasswordHasher<User> Hasher = new();

    // Checked when the account does not exist, so that the answer takes as long as for one that does.
    private static readonly string NobodysHash = Hasher.HashPassword(null!, Guid.NewGuid().ToString());

    public static string Hash(string password) => Hasher.HashPassword(null!, password);

    public static void AddPortalSignIn(this IServiceCollection services)
    {
        services.AddSingleton<SignInLimit>();
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(cookie =>
        {
            cookie.Cookie.Name = "portal";
            cookie.Cookie.HttpOnly = true;
            cookie.Cookie.SameSite = SameSiteMode.Strict;
            cookie.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            cookie.ExpireTimeSpan = TimeSpan.FromHours(8);
            cookie.Events.OnRedirectToLogin = context => Refuse(context.HttpContext, 401, "signed_out", "Please sign in");
            cookie.Events.OnRedirectToAccessDenied = context => Refuse(context.HttpContext, 403, "forbidden", "Your account cannot do this");
            cookie.Events.OnValidatePrincipal = LoadAccountAsync;
        });
        services.AddAuthorization(authorization =>
        {
            // An address nobody thought about is closed, not open.
            authorization.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
            authorization.AddPolicy(Policies.Customer, p => p.RequireRole(nameof(UserRole.Customer)));
            authorization.AddPolicy(Policies.Support, p => p.RequireRole(nameof(UserRole.Support)));
        });
    }

    /// <summary>
    /// The cookie only says which account it is. Role and company are read from the database with every request, so that a
    /// locked account is out at once and a moved one does not keep its old company.
    /// </summary>
    private static async Task LoadAccountAsync(CookieValidatePrincipalContext context)
    {
        var services = context.HttpContext.RequestServices;
        int id = int.Parse(context.Principal!.FindFirstValue(ClaimTypes.NameIdentifier) ?? "0", CultureInfo.InvariantCulture);
        var user = await services.GetRequiredService<PortalDb>().Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == id && u.Active, context.HttpContext.RequestAborted);
        if (user is null)
        {
            context.RejectPrincipal();
            return;
        }

        services.GetRequiredService<Caller>().Become(user);
        context.ReplacePrincipal(PrincipalOf(user));
    }

    private static ClaimsPrincipal PrincipalOf(User user) => new(new ClaimsIdentity(
    [
        new Claim(ClaimTypes.NameIdentifier, user.Id.ToString(CultureInfo.InvariantCulture)),
        new Claim(ClaimTypes.Role, user.Role.ToString()),
    ], CookieAuthenticationDefaults.AuthenticationScheme));

    private static Task Refuse(HttpContext context, int status, string code, string message) =>
        Problem.Is(status, code, message).ExecuteAsync(context);

    public static void MapSession(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/api/session", async (Caller caller, PortalDb db, CancellationToken cancel) =>
        {
            var user = caller.Access == Access.None ? null
                : await db.Users.Include(u => u.Company).AsNoTracking().FirstAsync(u => u.Id == caller.UserId, cancel);
            return Results.Json(user is null ? null : View(user));
        }).AllowAnonymous();

        routes.MapPost("/api/session", async (SignInForm form, HttpContext context, PortalDb db, SignInLimit limit, CancellationToken cancel) =>
        {
            string email = (form.Email ?? "").Trim().ToLowerInvariant();
            if (email.Length > 200 || email.Contains('\0') || !limit.Allows(email))
            {
                return Problem.Is(429, "too_many_tries", "Too many tries. Wait a minute, then sign in again");
            }

            var user = await db.Users.Include(u => u.Company).AsNoTracking().FirstOrDefaultAsync(u => u.Email == email && u.Active, cancel);
            var result = Hasher.VerifyHashedPassword(null!, user?.PasswordHash ?? NobodysHash, form.Password ?? "");
            if (user is null || result == PasswordVerificationResult.Failed)
            {
                return Problem.Is(401, "wrong_sign_in", "Email or password is not right");
            }

            await context.SignInAsync(PrincipalOf(user));
            return Results.Json(View(user));
        }).AllowAnonymous();

        routes.MapDelete("/api/session", async (HttpContext context) =>
        {
            await context.SignOutAsync();
            return Results.NoContent();
        }).AllowAnonymous();

        routes.MapGet("/api/demo-accounts", (IConfiguration configuration) =>
            configuration.GetValue("Demo", false) ? Demo.Accounts : []).AllowAnonymous();
    }

    private static SessionView View(User user) => new(user.Name, user.Role, user.Company?.Name);
}
