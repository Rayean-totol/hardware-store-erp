using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SmartBusinessHub.Api.Data;
using SmartBusinessHub.Api.Domain;

namespace SmartBusinessHub.Api.Services;

public static class AuthConstants
{
    public const string Scheme = "SbhSession";
    public const string SessionCookie = "sbh_session";
    public const string DeviceCookie = "sbh_device";
    public const string CsrfHeader = "X-SBH-Request";
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(12);
    public const int MaxFailedLogins = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);
}

public static class PasswordPolicy
{
    public static void Validate(string password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < 8)
            throw new BusinessException("Password must be at least 8 characters.");
        if (!password.Any(char.IsLetter) || !password.Any(char.IsDigit))
            throw new BusinessException("Password must contain letters and numbers.");
    }
}

public class AuthService(AppDbContext db, IPasswordHasher<AppUser> hasher, LicenseService license)
{
    public static string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public string Hash(AppUser u, string password) { PasswordPolicy.Validate(password); return hasher.HashPassword(u, password); }

    public record LoginResult(AppUser User, string Token, DateTime ExpiresAt);

    public async Task<LoginResult> LoginAsync(string username, string password, string deviceId, string? ip, string? userAgent)
    {
        username = (username ?? "").Trim().ToLowerInvariant();
        var user = await db.Users.Include(u => u.Role).FirstOrDefaultAsync(u => u.Username == username);
        async Task Fail(string reason, string message)
        {
            db.LoginHistory.Add(new LoginHistory { UserId = user?.Id, Username = username, Success = false, Reason = reason, IpAddress = ip, UserAgent = Trunc(userAgent) });
            await db.SaveChangesAsync();
            throw new BusinessException(message, "login_failed");
        }

        if (user is null) { hasher.HashPassword(new AppUser(), password ?? ""); await Fail("unknown_user", "Invalid username or password."); }
        if (!user!.Active) await Fail("inactive", "This account is disabled.");
        if (user.LockedUntil > DateTime.UtcNow) await Fail("locked", $"Account locked after repeated failed attempts. Try again after {user.LockedUntil:HH:mm} UTC.");

        var verify = hasher.VerifyHashedPassword(user, user.PasswordHash, password ?? "");
        if (verify == PasswordVerificationResult.Failed)
        {
            user.FailedLogins++;
            if (user.FailedLogins >= AuthConstants.MaxFailedLogins) { user.LockedUntil = DateTime.UtcNow + AuthConstants.LockoutDuration; user.FailedLogins = 0; }
            await Fail("bad_password", "Invalid username or password.");
        }
        if (verify == PasswordVerificationResult.SuccessRehashNeeded) user.PasswordHash = hasher.HashPassword(user, password!);

        await RegisterDeviceAsync(deviceId, ip, userAgent);

        user.FailedLogins = 0; user.LockedUntil = null; user.LastLoginAt = DateTime.UtcNow;
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var expires = DateTime.UtcNow + AuthConstants.SessionLifetime;
        db.UserSessions.Add(new UserSession { UserId = user.Id, TokenHash = HashToken(token), DeviceId = deviceId, IpAddress = ip, UserAgent = Trunc(userAgent), ExpiresAt = expires });
        db.LoginHistory.Add(new LoginHistory { UserId = user.Id, Username = username, Success = true, IpAddress = ip, UserAgent = Trunc(userAgent) });
        await db.SaveChangesAsync();
        return new LoginResult(user, token, expires);
    }

    /// <summary>LAN devices count against the license device limit (the server itself is the licensed host).</summary>
    private async Task RegisterDeviceAsync(string deviceId, string? ip, string? ua)
    {
        var d = await db.Devices.FirstOrDefaultAsync(x => x.DeviceId == deviceId);
        if (d is null)
        {
            var claims = await license.ActiveClaimsAsync();
            if (claims?.MaxDevices is int max)
            {
                var active = await db.Devices.CountAsync(x => !x.Blocked);
                if (active >= max)
                    throw new BusinessException($"Device limit reached ({max} devices allowed by your license). An administrator can remove an old device under Users > Devices.", "device_limit");
            }
            d = new RegisteredDevice { DeviceId = deviceId, Name = DescribeAgent(ua), UserAgent = Trunc(ua), LastIp = ip };
            db.Devices.Add(d);
        }
        else
        {
            if (d.Blocked) throw new BusinessException("This device has been removed by an administrator.", "device_blocked");
            d.LastSeenAt = DateTime.UtcNow; d.LastIp = ip;
        }
    }

    public static string DescribeAgent(string? ua)
    {
        if (string.IsNullOrEmpty(ua)) return "Unknown device";
        string os = ua.Contains("Android") ? "Android" : ua.Contains("iPhone") ? "iPhone" : ua.Contains("iPad") ? "iPad"
            : ua.Contains("Windows") ? "Windows" : ua.Contains("Mac OS") ? "Mac" : ua.Contains("Linux") ? "Linux" : "Device";
        string br = ua.Contains("Edg/") ? "Edge" : ua.Contains("Chrome/") ? "Chrome" : ua.Contains("Firefox/") ? "Firefox" : ua.Contains("Safari/") ? "Safari" : "Browser";
        return $"{os} · {br}";
    }

    private static string? Trunc(string? s) => s is null ? null : s.Length > 450 ? s[..450] : s;
}

/// <summary>Authenticates requests from the opaque session cookie; sessions are revocable server-side.</summary>
public class SessionAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> o, ILoggerFactory l, UrlEncoder e, AppDbContext db)
    : AuthenticationHandler<AuthenticationSchemeOptions>(o, l, e)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Cookies.TryGetValue(AuthConstants.SessionCookie, out var token) || string.IsNullOrEmpty(token))
            return AuthenticateResult.NoResult();
        var hash = AuthService.HashToken(token);
        var s = await db.UserSessions.Include(x => x.User).ThenInclude(u => u!.Role)
            .FirstOrDefaultAsync(x => x.TokenHash == hash);
        if (s is null || s.RevokedAt != null || s.ExpiresAt < DateTime.UtcNow || s.User is null || !s.User.Active)
            return AuthenticateResult.Fail("Session expired");
        if (s.DeviceId is not null && await db.Devices.AnyAsync(d => d.DeviceId == s.DeviceId && d.Blocked))
            return AuthenticateResult.Fail("Device removed");

        if (DateTime.UtcNow - s.LastSeenAt > TimeSpan.FromMinutes(2))
        {
            s.LastSeenAt = DateTime.UtcNow;
            // Sliding expiry.
            s.ExpiresAt = DateTime.UtcNow + AuthConstants.SessionLifetime;
            await db.SaveChangesAsync();
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, s.UserId.ToString()), new(ClaimTypes.Name, s.User.Username),
            new("session", s.Id.ToString()), new("role", s.User.Role?.Name ?? ""),
        };
        if (s.User.BranchId is { } b) claims.Add(new Claim("branch", b.ToString()));
        claims.AddRange((s.User.Role?.Permissions ?? new()).Select(p => new Claim("perm", p)));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, AuthConstants.Scheme));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, AuthConstants.Scheme));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = 401;
        return Response.WriteAsJsonAsync(new { error = "unauthorized", message = "Please sign in." });
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = 403;
        return Response.WriteAsJsonAsync(new { error = "forbidden", message = "You do not have permission for this action." });
    }
}

/// <summary>"perm:xyz" policies are created on demand.</summary>
public class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (policyName.StartsWith("perm:"))
            return new AuthorizationPolicyBuilder(AuthConstants.Scheme).RequireAuthenticatedUser()
                .RequireClaim("perm", policyName[5..]).Build();
        return await base.GetPolicyAsync(policyName);
    }
}
