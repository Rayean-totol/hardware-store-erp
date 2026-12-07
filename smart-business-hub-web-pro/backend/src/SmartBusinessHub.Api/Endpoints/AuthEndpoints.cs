using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using SmartBusinessHub.Api.Data;
using SmartBusinessHub.Api.Domain;
using SmartBusinessHub.Api.Services;
using SmartBusinessHub.Licensing;

namespace SmartBusinessHub.Api.Endpoints;

public record SetupRequest(string CompanyName, string? CompanyNameAr, string? VatNumber, string? CrNumber, string? Phone, string? Address,
    string BusinessType, string BranchName, string OwnerUsername, string OwnerFullName, string OwnerPassword, decimal? DefaultVatRate, bool? PricesIncludeVat);
public record LoginRequest(string Username, string Password);
public record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public static class AuthEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/health", async (AppDbContext db, DatabaseTarget target) =>
        {
            var ok = false;
            try { ok = await db.Database.CanConnectAsync(); } catch { /* reported below */ }
            return Results.Json(new { status = ok ? "ok" : "degraded", database = ok ? "connected" : "unreachable", databaseName = target.DatabaseName, version = AppInfo.Version, product = ProductInfo.ProductId },
                statusCode: ok ? 200 : 503);
        }).AllowAnonymous();

        api.MapGet("/setup/status", async (AppDbContext db, LicenseService lic) => new
        {
            needsSetup = !await db.Users.AnyAsync(),
            version = AppInfo.Version,
            installationId = lic.InstallationIdValue,
            deviceName = lic.DeviceName,
        }).AllowAnonymous();

        api.MapPost("/setup", async (SetupRequest r, AppDbContext db, AuthService auth, SystemSeeder seeder, HttpContext http) =>
        {
            if (string.IsNullOrWhiteSpace(r.CompanyName)) throw new BusinessException("Enter the company name.");
            if (string.IsNullOrWhiteSpace(r.BranchName)) throw new BusinessException("Enter the main branch name.");
            if (!Modules.ByBusinessType.ContainsKey(r.BusinessType)) throw new BusinessException("Choose a business type.");
            var username = (r.OwnerUsername ?? "").Trim().ToLowerInvariant();
            if (username.Length < 3 || !username.All(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-')) throw new BusinessException("Username must be at least 3 letters/digits.");
            if (r.VatNumber is { Length: > 0 } v && (v.Length != 15 || !v.All(char.IsDigit) || v[0] != '3' || v[^1] != '3'))
                throw new BusinessException("Saudi VAT number must be 15 digits starting and ending with 3.");
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(424242)");
            if (await db.Users.AnyAsync()) throw new BusinessException("Setup has already been completed.");
            await seeder.SeedAsync();
            db.CompanySettings.Add(new CompanySettings
            {
                Name = r.CompanyName.Trim(), NameAr = r.CompanyNameAr?.Trim(), VatNumber = r.VatNumber?.Trim(), CrNumber = r.CrNumber?.Trim(),
                Phone = r.Phone, Address = r.Address, BusinessType = r.BusinessType, EnabledModules = Modules.ByBusinessType[r.BusinessType].ToList(),
                PosMode = r.BusinessType == "cafeteria" ? "cafeteria" : "retail",
                DefaultVatRate = r.DefaultVatRate ?? 15m, PricesIncludeVat = r.PricesIncludeVat ?? true,
            });
            var branch = new Branch { Code = "MAIN", Name = r.BranchName.Trim() };
            db.Branches.Add(branch);
            await db.SaveChangesAsync();
            db.Warehouses.Add(new Warehouse { BranchId = branch.Id, Code = "WH-MAIN", Name = r.BranchName.Trim() + " Store" });
            var ownerRole = await db.Roles.FirstAsync(x => x.Name == "Owner");
            var u = new AppUser { Username = username, FullName = r.OwnerFullName.Trim(), RoleId = ownerRole.Id, BranchId = branch.Id };
            u.PasswordHash = auth.Hash(u, r.OwnerPassword);
            db.Users.Add(u);
            db.AuditLogs.Add(new AuditLog { Action = "setup.complete", EntityType = "company", Username = username, IpAddress = http.Connection.RemoteIpAddress?.ToString() });
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return Results.Ok(new { ok = true });
        }).RequireRateLimiting("login").AllowAnonymous();

        api.MapPost("/auth/login", async (LoginRequest r, AuthService auth, HttpContext http) =>
        {
            var deviceId = http.Request.Cookies[AuthConstants.DeviceCookie];
            if (string.IsNullOrEmpty(deviceId) || deviceId.Length > 64) deviceId = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            var res = await auth.LoginAsync(r.Username, r.Password, deviceId, http.Connection.RemoteIpAddress?.ToString(), http.Request.Headers.UserAgent);
            var secure = http.Request.IsHttps;
            http.Response.Cookies.Append(AuthConstants.SessionCookie, res.Token, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, Secure = secure, Path = "/", IsEssential = true });
            http.Response.Cookies.Append(AuthConstants.DeviceCookie, deviceId, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, Secure = secure, Path = "/", Expires = DateTimeOffset.UtcNow.AddYears(5), IsEssential = true });
            return Results.Ok(new { ok = true, mustChangePassword = res.User.MustChangePassword });
        }).RequireRateLimiting("login").AllowAnonymous();

        api.MapPost("/auth/logout", async (HttpContext http, AppDbContext db) =>
        {
            if (http.Request.Cookies.TryGetValue(AuthConstants.SessionCookie, out var t))
                await db.UserSessions.Where(s => s.TokenHash == AuthService.HashToken(t)).ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, DateTime.UtcNow));
            http.Response.Cookies.Delete(AuthConstants.SessionCookie);
            return Results.Ok(new { ok = true });
        }).AllowAnonymous();

        api.MapGet("/auth/me", async (HttpContext http, AppDbContext db, SettingsService settings, LicenseService lic) =>
        {
            var id = http.User.UserId();
            var u = await db.Users.Include(x => x.Role).FirstAsync(x => x.Id == id);
            var s = await settings.GetAsync();
            var status = await lic.StatusAsync();
            return new
            {
                user = new { u.Id, u.Username, u.FullName, role = u.Role!.Name, u.BranchId, u.Language, u.MustChangePassword },
                permissions = u.Role.Permissions,
                company = new { s.Name, s.NameAr, s.VatNumber, s.Currency, s.DefaultVatRate, s.PricesIncludeVat, s.TimeZone, s.BusinessType, s.EnabledModules, hasLogo = s.LogoPath != null, s.PosMode, s.KitchenTicketAuto },
                license = new { status.Status, status.Message, status.AllowsTransactions, status.RemainingDays, status.ExpiresAt, status.LicenseType, status.Modules },
                version = AppInfo.Version,
            };
        }).RequireAuthorization();

        api.MapPost("/auth/change-password", async (ChangePasswordRequest r, HttpContext http, AppDbContext db, AuthService auth, Microsoft.AspNetCore.Identity.IPasswordHasher<AppUser> hasher) =>
        {
            var u = await db.Users.FindAsync(http.User.UserId()) ?? throw new NotFoundException();
            if (hasher.VerifyHashedPassword(u, u.PasswordHash, r.CurrentPassword) == Microsoft.AspNetCore.Identity.PasswordVerificationResult.Failed)
                throw new BusinessException("Current password is incorrect.");
            u.PasswordHash = auth.Hash(u, r.NewPassword);
            u.MustChangePassword = false;
            var current = http.User.FindFirst("session")?.Value;
            // Sign out other sessions after a password change.
            await db.UserSessions.Where(s => s.UserId == u.Id && s.RevokedAt == null && s.Id.ToString() != current)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, DateTime.UtcNow));
            db.AuditLogs.Add(new AuditLog { UserId = u.Id, Username = u.Username, Action = "user.change_password", EntityType = "user", EntityId = u.Id.ToString() });
            await db.SaveChangesAsync();
            return Results.Ok(new { ok = true });
        }).RequireAuthorization();

        api.MapPut("/auth/language", async (LanguageRequest r, HttpContext http, AppDbContext db) =>
        {
            if (r.Language is not ("en" or "ar" or "bn")) throw new BusinessException("Unsupported language.");
            await db.Users.Where(u => u.Id == http.User.UserId()).ExecuteUpdateAsync(s => s.SetProperty(u => u.Language, r.Language));
            return Results.Ok(new { ok = true });
        }).RequireAuthorization();

        api.MapGet("/auth/sessions", async (HttpContext http, AppDbContext db) =>
            await db.UserSessions.Where(s => s.UserId == http.User.UserId() && s.RevokedAt == null && s.ExpiresAt > DateTime.UtcNow)
                .OrderByDescending(s => s.LastSeenAt).Select(s => new { s.Id, s.IpAddress, s.UserAgent, s.CreatedAt, s.LastSeenAt, current = s.Id.ToString() == http.User.FindFirst("session")!.Value }).ToListAsync())
            .RequireAuthorization();
    }

    public record LanguageRequest(string Language);
}
