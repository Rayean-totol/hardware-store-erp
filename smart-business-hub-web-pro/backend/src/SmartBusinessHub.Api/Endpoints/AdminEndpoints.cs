using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SmartBusinessHub.Api.Data;
using SmartBusinessHub.Api.Domain;
using SmartBusinessHub.Api.Services;

namespace SmartBusinessHub.Api.Endpoints;

public record UserRequest(string Username, string FullName, string? Phone, long RoleId, long? BranchId, bool Active, string? Password, bool MustChangePassword = false);
public record RoleRequest(string Name, string? Description, List<string> Permissions);
public record BranchRequest(string Code, string Name, string? NameAr, string? Address, string? Phone, bool Active);
public record WarehouseRequest(long BranchId, string Code, string Name, bool Active);
public record SettingsRequest(string Name, string? NameAr, string? VatNumber, string? CrNumber, string? Address, string? AddressAr, string? Phone, string? Email,
    decimal DefaultVatRate, bool PricesIncludeVat, string BusinessType, List<string> EnabledModules, bool AllowNegativeStock, string? InvoiceFooter,
    string? InvoiceFooterAr, string? SupportContact, string BackupTime, bool ScheduledBackupEnabled, int BackupKeepCount,
    string? PosMode = null, bool? KitchenTicketAuto = null);
public record SequenceRequest(string Prefix, long NextNumber, int Padding);
public record LicenseTextRequest(string License);

public static class AdminEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        // ------------------------------------------------------------ users, roles, devices, sessions
        api.MapGet("/permissions", () => Permissions.All.Select(p => new { code = p.Code, group = p.Group })).Perm("roles.manage");

        api.MapGet("/users", async (AppDbContext db) => await db.Users.Include(u => u.Role).OrderBy(u => u.Username)
            .Select(u => new { u.Id, u.Username, u.FullName, u.Phone, u.RoleId, role = u.Role!.Name, u.BranchId, u.Active, u.LastLoginAt, locked = u.LockedUntil != null && u.LockedUntil > DateTime.UtcNow, u.MustChangePassword })
            .ToListAsync()).Perm("users.manage");

        api.MapPost("/users", async (UserRequest r, AppDbContext db, AuthService auth, AuditService audit, LicenseService lic) =>
        {
            var u = new AppUser();
            await ApplyUser(u, r, db, auth, lic, true);
            db.Users.Add(u);
            await db.SaveChangesAsync();
            audit.Log("user.create", "user", u.Id, new { u.Username, r.RoleId });
            await db.SaveChangesAsync();
            return Results.Ok(new { u.Id });
        }).Perm("users.manage");

        api.MapPut("/users/{id:long}", async (long id, UserRequest r, AppDbContext db, AuthService auth, AuditService audit, LicenseService lic, HttpContext http) =>
        {
            var u = await db.Users.FindAsync(id) ?? throw new NotFoundException();
            if (id == http.User.UserId() && !r.Active) throw new BusinessException("You cannot disable your own account.");
            var ownerRole = await db.Roles.FirstAsync(x => x.Name == "Owner");
            if (u.RoleId == ownerRole.Id && (r.RoleId != ownerRole.Id || !r.Active) && await db.Users.CountAsync(x => x.RoleId == ownerRole.Id && x.Active) <= 1)
                throw new BusinessException("At least one active Owner account is required.");
            await ApplyUser(u, r, db, auth, lic, false);
            if (!r.Active) await db.UserSessions.Where(s => s.UserId == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, DateTime.UtcNow));
            audit.Log("user.update", "user", u.Id, new { u.Username, r.RoleId, r.Active, passwordChanged = !string.IsNullOrEmpty(r.Password) });
            await db.SaveChangesAsync();
            return Results.Ok(new { u.Id });
        }).Perm("users.manage");

        api.MapPost("/users/{id:long}/unlock", async (long id, AppDbContext db, AuditService audit) =>
        {
            var u = await db.Users.FindAsync(id) ?? throw new NotFoundException();
            u.LockedUntil = null; u.FailedLogins = 0;
            audit.Log("user.unlock", "user", id);
            await db.SaveChangesAsync();
            return Results.Ok();
        }).Perm("users.manage");

        api.MapGet("/roles", async (AppDbContext db) => await db.Roles.OrderBy(r => r.Id)
            .Select(r => new { r.Id, r.Name, r.Description, r.IsSystem, r.Permissions, users = db.Users.Count(u => u.RoleId == r.Id) }).ToListAsync()).RequireAuthorization();

        api.MapPost("/roles", async (RoleRequest r, AppDbContext db, AuditService audit) =>
        {
            var role = new Role();
            ApplyRole(role, r);
            db.Roles.Add(role);
            await db.SaveChangesAsync();
            audit.Log("role.create", "role", role.Id, r);
            await db.SaveChangesAsync();
            return Results.Ok(new { role.Id });
        }).Perm("roles.manage");

        api.MapPut("/roles/{id:long}", async (long id, RoleRequest r, AppDbContext db, AuditService audit) =>
        {
            var role = await db.Roles.FindAsync(id) ?? throw new NotFoundException();
            if (role.Name == "Owner") throw new BusinessException("The Owner role always has every permission.");
            ApplyRole(role, r);
            audit.Log("role.update", "role", role.Id, r);
            await db.SaveChangesAsync();
            return Results.Ok();
        }).Perm("roles.manage");

        api.MapGet("/devices", async (AppDbContext db) => await db.Devices.OrderByDescending(d => d.LastSeenAt).ToListAsync()).Perm("users.manage");
        api.MapPost("/devices/{id:long}/block", async (long id, [FromQuery] bool blocked, AppDbContext db, AuditService audit) =>
        {
            var d = await db.Devices.FindAsync(id) ?? throw new NotFoundException();
            d.Blocked = blocked;
            if (blocked) await db.UserSessions.Where(s => s.DeviceId == d.DeviceId).ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, DateTime.UtcNow));
            audit.Log(blocked ? "device.block" : "device.unblock", "device", id, new { d.Name });
            await db.SaveChangesAsync();
            return Results.Ok();
        }).Perm("users.manage");

        api.MapGet("/sessions", async (AppDbContext db) => await db.UserSessions.Where(s => s.RevokedAt == null && s.ExpiresAt > DateTime.UtcNow)
            .OrderByDescending(s => s.LastSeenAt).Select(s => new { s.Id, s.User!.Username, s.IpAddress, s.UserAgent, s.CreatedAt, s.LastSeenAt }).ToListAsync()).Perm("users.manage");
        api.MapDelete("/sessions/{id:long}", async (long id, AppDbContext db, AuditService audit) =>
        {
            await db.UserSessions.Where(s => s.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, DateTime.UtcNow));
            audit.Log("session.revoke", "session", id);
            await db.SaveChangesAsync();
            return Results.Ok();
        }).Perm("users.manage");

        api.MapGet("/audit", async (AppDbContext db, string? q, string? action, DateOnly? from, DateOnly? to, int? page, int? size) =>
        {
            var query = db.AuditLogs.AsQueryable();
            if (!string.IsNullOrWhiteSpace(q)) query = query.Where(a => (a.Username ?? "").Contains(q) || a.EntityType.Contains(q) || (a.Details ?? "").Contains(q));
            if (!string.IsNullOrWhiteSpace(action)) query = query.Where(a => a.Action.StartsWith(action));
            if (from is { } f) query = query.Where(a => a.CreatedAt >= f.ToDateTime(TimeOnly.MinValue).ToUniversalTime());
            if (to is { } t) query = query.Where(a => a.CreatedAt < t.AddDays(1).ToDateTime(TimeOnly.MinValue).ToUniversalTime());
            return await query.OrderByDescending(a => a.Id).ToPageAsync(page, size);
        }).Perm("audit.view");

        api.MapGet("/login-history", async (AppDbContext db, int? page, int? size) =>
            await db.LoginHistory.OrderByDescending(a => a.Id).ToPageAsync(page, size)).Perm("audit.view");

        // ------------------------------------------------------------ settings, branches, warehouses, numbering
        api.MapGet("/settings", async (SettingsService s) => await s.GetAsync()).RequireAuthorization();
        api.MapPut("/settings", async (SettingsRequest r, AppDbContext db, AuditService audit) =>
        {
            var s = await db.CompanySettings.OrderBy(x => x.Id).FirstAsync();
            if (string.IsNullOrWhiteSpace(r.Name)) throw new BusinessException("Company name is required.");
            if (r.DefaultVatRate < 0 || r.DefaultVatRate > 100) throw new BusinessException("VAT rate is invalid.");
            if (!TimeOnly.TryParse(r.BackupTime, out _)) throw new BusinessException("Backup time must be HH:mm.");
            if (r.VatNumber is { Length: > 0 } v && (v.Length != 15 || !v.All(char.IsDigit))) throw new BusinessException("VAT number must be 15 digits.");
            if (r.PosMode is not (null or "retail" or "cafeteria")) throw new BusinessException("POS mode must be retail or cafeteria.");
            var unknown = r.EnabledModules.Except(Modules.All).ToList();
            if (unknown.Count > 0) throw new BusinessException("Unknown modules: " + string.Join(", ", unknown));
            s.Name = r.Name.Trim(); s.NameAr = r.NameAr; s.VatNumber = r.VatNumber; s.CrNumber = r.CrNumber; s.Address = r.Address; s.AddressAr = r.AddressAr;
            s.Phone = r.Phone; s.Email = r.Email; s.DefaultVatRate = r.DefaultVatRate; s.PricesIncludeVat = r.PricesIncludeVat; s.BusinessType = r.BusinessType;
            s.EnabledModules = r.EnabledModules; s.AllowNegativeStock = r.AllowNegativeStock; s.InvoiceFooter = r.InvoiceFooter; s.InvoiceFooterAr = r.InvoiceFooterAr;
            s.SupportContact = r.SupportContact; s.BackupTime = r.BackupTime; s.ScheduledBackupEnabled = r.ScheduledBackupEnabled; s.BackupKeepCount = Math.Clamp(r.BackupKeepCount, 3, 365);
            if (r.PosMode is { } pm) s.PosMode = pm;
            if (r.KitchenTicketAuto is { } kt) s.KitchenTicketAuto = kt;
            audit.Log("settings.update", "settings", s.Id, r);
            await db.SaveChangesAsync();
            return Results.Ok();
        }).Perm("settings.manage");

        api.MapPost("/settings/logo", async (IFormFile file, AppDbContext db, FileStorage fs, AppPaths paths) =>
        {
            var stored = await fs.SaveAsync(file, paths.Company, FileStorage.ImageExt, FileStorage.MaxImageBytes);
            var s = await db.CompanySettings.OrderBy(x => x.Id).FirstAsync();
            s.LogoPath = stored.StoredName;
            await db.SaveChangesAsync();
            return Results.Ok();
        }).Perm("settings.manage").DisableAntiforgery();
        api.MapGet("/settings/logo", async (SettingsService ss, AppPaths paths) =>
        {
            var s = await ss.GetAsync();
            if (s.LogoPath is null) return Results.NotFound();
            var f = FileStorage.Resolve(paths.Company, s.LogoPath);
            return File.Exists(f) ? Results.File(f, "image/" + Path.GetExtension(f).TrimStart('.').Replace("jpg", "jpeg")) : Results.NotFound();
        }).AllowAnonymous();

        api.MapGet("/branches", async (AppDbContext db) => await db.Branches.OrderBy(b => b.Id).ToListAsync()).RequireAuthorization();
        api.MapPost("/branches", async (BranchRequest r, AppDbContext db, AuditService audit, LicenseService lic, SettingsService ss) =>
        {
            var claims = await lic.ActiveClaimsAsync();
            var count = await db.Branches.CountAsync(b => b.Active);
            if (claims?.MaxBranches is int max && count >= max) throw new BusinessException($"Branch limit reached ({max} allowed by your license).", "branch_limit");
            if (count >= 1 && !(await ss.GetAsync()).EnabledModules.Contains("multi_branch")) throw new BusinessException("Enable the multi-branch module in Settings first.");
            var b = new Branch { Code = r.Code.Trim().ToUpperInvariant(), Name = r.Name.Trim(), NameAr = r.NameAr, Address = r.Address, Phone = r.Phone, Active = true };
            db.Branches.Add(b);
            await db.SaveChangesAsync();
            db.Warehouses.Add(new Warehouse { BranchId = b.Id, Code = "WH-" + b.Code, Name = b.Name + " Store" });
            audit.Log("branch.create", "branch", b.Id, r);
            await db.SaveChangesAsync();
            return Results.Ok(new { b.Id });
        }).Perm("settings.manage").Licensed();
        api.MapPut("/branches/{id:long}", async (long id, BranchRequest r, AppDbContext db, AuditService audit, LicenseService lic) =>
        {
            var b = await db.Branches.FindAsync(id) ?? throw new NotFoundException();
            if (r.Active && !b.Active && (await lic.ActiveClaimsAsync())?.MaxBranches is int max && await db.Branches.CountAsync(x => x.Active) >= max)
                throw new BusinessException($"Branch limit reached ({max}).", "branch_limit");
            b.Code = r.Code.Trim().ToUpperInvariant(); b.Name = r.Name.Trim(); b.NameAr = r.NameAr; b.Address = r.Address; b.Phone = r.Phone; b.Active = r.Active;
            audit.Log("branch.update", "branch", id, r);
            await db.SaveChangesAsync();
            return Results.Ok();
        }).Perm("settings.manage");

        api.MapGet("/warehouses", async (AppDbContext db) => await db.Warehouses.OrderBy(w => w.Id).Select(w => new { w.Id, w.BranchId, w.Code, w.Name, w.Active, branch = w.Branch!.Name }).ToListAsync()).RequireAuthorization();
        api.MapPost("/warehouses", async (WarehouseRequest r, AppDbContext db, AuditService audit) =>
        {
            if (!await db.Branches.AnyAsync(b => b.Id == r.BranchId)) throw new BusinessException("Branch not found.");
            var w = new Warehouse { BranchId = r.BranchId, Code = r.Code.Trim().ToUpperInvariant(), Name = r.Name.Trim(), Active = r.Active };
            db.Warehouses.Add(w);
            await db.SaveChangesAsync();
            audit.Log("warehouse.create", "warehouse", w.Id, r);
            await db.SaveChangesAsync();
            return Results.Ok(new { w.Id });
        }).Perm("settings.manage");
        api.MapPut("/warehouses/{id:long}", async (long id, WarehouseRequest r, AppDbContext db, AuditService audit) =>
        {
            var w = await db.Warehouses.FindAsync(id) ?? throw new NotFoundException();
            w.Code = r.Code.Trim().ToUpperInvariant(); w.Name = r.Name.Trim(); w.Active = r.Active;
            audit.Log("warehouse.update", "warehouse", id, r);
            await db.SaveChangesAsync();
            return Results.Ok();
        }).Perm("settings.manage");

        api.MapGet("/sequences", async (AppDbContext db) =>
        {
            var existing = await db.DocumentSequences.ToListAsync();
            return NumberingService.DefaultPrefixes.Select(kv => existing.FirstOrDefault(e => e.DocType == kv.Key) is { } e
                ? new { docType = e.DocType, e.Prefix, e.NextNumber, e.Padding }
                : new { docType = kv.Key, Prefix = kv.Value, NextNumber = 1L, Padding = 6 });
        }).Perm("settings.manage");
        api.MapPut("/sequences/{docType}", async (string docType, SequenceRequest r, AppDbContext db, AuditService audit) =>
        {
            if (!NumberingService.DefaultPrefixes.ContainsKey(docType)) throw new NotFoundException();
            if (r.Padding is < 1 or > 12 || r.NextNumber < 1 || r.Prefix.Length > 20) throw new BusinessException("Invalid numbering settings.");
            var e = await db.DocumentSequences.FirstOrDefaultAsync(x => x.DocType == docType);
            if (e is null) { e = new DocumentSequence { DocType = docType }; db.DocumentSequences.Add(e); }
            e.Prefix = r.Prefix; e.NextNumber = r.NextNumber; e.Padding = r.Padding;
            audit.Log("sequence.update", "sequence", docType, r);
            await db.SaveChangesAsync();
            return Results.Ok();
        }).Perm("settings.manage");

        // ------------------------------------------------------------ license
        api.MapGet("/license/public", async (LicenseService lic) =>
        {
            var s = await lic.StatusAsync();
            return new { s.SoftwareName, s.ProductId, s.InstallationId, s.DeviceName, s.Status, s.AllowsTransactions, s.RemainingDays };
        }).AllowAnonymous();
        api.MapGet("/license", async (LicenseService lic) => await lic.StatusAsync()).RequireAuthorization();
        api.MapPost("/license/activate", async (HttpRequest req, LicenseService lic, HttpContext http) =>
        {
            string text;
            if (req.HasFormContentType)
            {
                var f = req.Form.Files.FirstOrDefault() ?? throw new BusinessException("Choose a .slmlic file.");
                if (!f.FileName.EndsWith(".slmlic", StringComparison.OrdinalIgnoreCase)) throw new BusinessException("License files have the .slmlic extension.");
                if (f.Length > 20000) throw new BusinessException("License file is too large.");
                using var r = new StreamReader(f.OpenReadStream()); text = await r.ReadToEndAsync();
            }
            else text = (await req.ReadFromJsonAsync<LicenseTextRequest>())?.License ?? "";
            return Results.Ok(await lic.ActivateAsync(text, http.User.UserId()));
        }).Perm("license.manage").DisableAntiforgery();

        // ------------------------------------------------------------ backups
        api.MapGet("/backups", async (AppDbContext db, AppPaths paths) =>
            (await db.Backups.OrderByDescending(b => b.Id).Take(200).ToListAsync())
                .Select(b => new { b.Id, b.FileName, b.SizeBytes, b.Kind, b.Status, b.Message, b.CreatedAt, b.SchemaVersion, exists = File.Exists(Path.Combine(paths.Backups, b.FileName)), folder = paths.Backups })).Perm("backup.manage");
        api.MapPost("/backups", async (BackupService b, HttpContext http) => await b.CreateAsync("manual", http.User.UserId())).Perm("backup.manage");
        api.MapGet("/backups/{id:long}/download", async (long id, AppDbContext db, AppPaths paths, AuditService audit) =>
        {
            var b = await db.Backups.FindAsync(id) ?? throw new NotFoundException();
            var f = FileStorage.Resolve(paths.Backups, b.FileName);
            if (!File.Exists(f)) throw new NotFoundException("Backup file is missing.");
            audit.Log("backup.download", "backup", id); await db.SaveChangesAsync();
            return Results.File(f, "application/zip", b.FileName);
        }).Perm("backup.manage");
        api.MapPost("/backups/validate", async (IFormFile file, BackupService b, AppPaths paths) =>
        {
            var tmp = await SaveUploadedBackup(file, paths);
            var (m, problems) = await b.ValidateAsync(tmp);
            return new { valid = problems.Count == 0, problems, created = m.CreatedAt, appVersion = m.AppVersion, tables = m.Tables.Count, rows = m.Tables.Sum(t => t.Rows), files = m.Files.Count, upload = Path.GetFileName(tmp) };
        }).Perm("backup.manage").DisableAntiforgery();
        api.MapPost("/backups/restore", async (RestoreRequest r, BackupService b, AppPaths paths, AppDbContext db, HttpContext http) =>
        {
            string path;
            if (r.BackupId is { } id) path = FileStorage.Resolve(paths.Backups, (await db.Backups.FindAsync(id) ?? throw new NotFoundException()).FileName);
            else if (r.Upload is { } up) path = FileStorage.Resolve(Path.Combine(paths.Backups, "uploaded"), up);
            else throw new BusinessException("Choose a backup.");
            if (r.Confirm != "RESTORE") throw new BusinessException("Type RESTORE to confirm.");
            return Results.Ok(await b.RestoreAsync(path, http.User.UserId()));
        }).Perm("backup.manage");

        // ------------------------------------------------------------ private document locker (owner only)
        api.MapGet("/locker", async (AppDbContext db, string? q, string? category) =>
        {
            var query = db.LockerDocuments.AsQueryable();
            if (!string.IsNullOrWhiteSpace(q)) query = query.Where(d => d.Title.ToLower().Contains(q.ToLower()) || (d.Tags ?? "").ToLower().Contains(q.ToLower()) || d.FileName.ToLower().Contains(q.ToLower()));
            if (!string.IsNullOrWhiteSpace(category)) query = query.Where(d => d.Category == category);
            return await query.OrderByDescending(d => d.Id).Select(d => new { d.Id, d.Title, d.Category, d.Tags, d.Notes, d.FileName, d.ContentType, d.SizeBytes, d.CreatedAt }).ToListAsync();
        }).Perm("locker.access");
        api.MapPost("/locker", async (HttpRequest req, AppDbContext db, FileStorage fs, AppPaths paths, AuditService audit, HttpContext http) =>
        {
            var form = await req.ReadFormAsync();
            var file = form.Files.FirstOrDefault() ?? throw new BusinessException("Choose a file.");
            var (bytes, ext, mime) = await fs.ReadValidatedAsync(file, FileStorage.DocumentExt, FileStorage.MaxDocumentBytes);
            var stored = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant() + ".bin";
            await File.WriteAllBytesAsync(Path.Combine(paths.Locker, stored), fs.Encrypt(bytes));
            var d = new LockerDocument
            {
                Title = string.IsNullOrWhiteSpace(form["title"]) ? FileStorage.SafeName(file.FileName) : form["title"].ToString().Trim(),
                Category = form["category"].ToString() is { Length: > 0 } c ? c : "other", Tags = form["tags"], Notes = form["notes"],
                FileName = FileStorage.SafeName(file.FileName), StoredName = stored, ContentType = mime, SizeBytes = bytes.Length,
                Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)), UserId = http.User.UserId(),
            };
            db.LockerDocuments.Add(d);
            await db.SaveChangesAsync();
            audit.Log("locker.upload", "locker", d.Id, new { d.Title, d.FileName });
            await db.SaveChangesAsync();
            return Results.Ok(new { d.Id });
        }).Perm("locker.access").DisableAntiforgery();
        api.MapGet("/locker/{id:long}/download", async (long id, AppDbContext db, FileStorage fs, AppPaths paths, AuditService audit) =>
        {
            var d = await db.LockerDocuments.FindAsync(id) ?? throw new NotFoundException();
            var bytes = fs.Decrypt(await File.ReadAllBytesAsync(FileStorage.Resolve(paths.Locker, d.StoredName)));
            audit.Log("locker.download", "locker", id, new { d.Title });
            await db.SaveChangesAsync();
            return Results.File(bytes, d.ContentType, d.FileName);
        }).Perm("locker.access");
        api.MapDelete("/locker/{id:long}", async (long id, AppDbContext db, AppPaths paths, AuditService audit) =>
        {
            var d = await db.LockerDocuments.FindAsync(id) ?? throw new NotFoundException();
            db.LockerDocuments.Remove(d);
            audit.Log("locker.delete", "locker", id, new { d.Title, d.FileName });
            await db.SaveChangesAsync();
            var f = FileStorage.Resolve(paths.Locker, d.StoredName);
            if (File.Exists(f)) File.Delete(f);
            return Results.Ok();
        }).Perm("locker.access");

        // ------------------------------------------------------------ server status (management panel in the browser)
        api.MapGet("/server/info", async (AppDbContext db, AppPaths paths, IConfiguration cfg, DatabaseTarget target, HttpContext http) =>
        {
            var port = cfg.GetValue("Server:Port", 5080);
            var lan = cfg.GetValue("Server:LanEnabled", false);
            var ips = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses).Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address))
                .Select(a => a.Address.ToString()).Distinct().ToList();
            var lastBackup = await db.Backups.Where(b => b.Status == "ok").OrderByDescending(b => b.Id).Select(b => new { b.FileName, b.CreatedAt, b.Kind }).FirstOrDefaultAsync();
            var logFile = Directory.EnumerateFiles(paths.Logs, "server-*.log").OrderByDescending(f => f).FirstOrDefault();
            List<string> logTail = new();
            if (logFile is not null)
            {
                using var fsr = new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var sr = new StreamReader(fsr);
                var all = (await sr.ReadToEndAsync()).Split('\n');
                logTail = all.TakeLast(80).ToList();
            }
            return new
            {
                version = AppInfo.Version, machine = Environment.MachineName, os = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
                port, lanEnabled = lan, localUrl = $"http://localhost:{port}", lanUrls = lan ? ips.Select(ip => $"http://{ip}:{port}").ToList() : new List<string>(),
                database = new { name = target.DatabaseName, connected = await db.Database.CanConnectAsync() },
                dataFolder = paths.DataRoot, backupFolder = paths.Backups, lastBackup, logTail, startedAt = System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime(),
            };
        }).Perm("server.manage");
    }

    public record RestoreRequest(long? BackupId, string? Upload, string Confirm);

    private static async Task<string> SaveUploadedBackup(IFormFile file, AppPaths paths)
    {
        if (!file.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) throw new BusinessException("Choose a .zip backup file.");
        var dir = Directory.CreateDirectory(Path.Combine(paths.Backups, "uploaded")).FullName;
        var name = $"upload-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}.zip";
        var full = Path.Combine(dir, name);
        await using var fs = File.Create(full);
        await file.CopyToAsync(fs);
        return full;
    }

    private static async Task ApplyUser(AppUser u, UserRequest r, AppDbContext db, AuthService auth, LicenseService lic, bool isNew)
    {
        var username = (r.Username ?? "").Trim().ToLowerInvariant();
        if (username.Length < 3 || !username.All(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-')) throw new BusinessException("Username must be at least 3 letters/digits.");
        if (await db.Users.AnyAsync(x => x.Username == username && x.Id != u.Id)) throw new BusinessException("Username is already taken.");
        if (string.IsNullOrWhiteSpace(r.FullName)) throw new BusinessException("Enter the full name.");
        if (!await db.Roles.AnyAsync(x => x.Id == r.RoleId)) throw new BusinessException("Choose a role.");
        if (r.BranchId is { } b && !await db.Branches.AnyAsync(x => x.Id == b)) throw new BusinessException("Branch not found.");
        if (r.Active && (isNew || !u.Active))
        {
            var claims = await lic.ActiveClaimsAsync();
            if (claims?.MaxUsers is int max && await db.Users.CountAsync(x => x.Active) >= max)
                throw new BusinessException($"User limit reached ({max} active users allowed by your license).", "user_limit");
        }
        u.Username = username; u.FullName = r.FullName.Trim(); u.Phone = r.Phone; u.RoleId = r.RoleId; u.BranchId = r.BranchId; u.Active = r.Active;
        u.MustChangePassword = r.MustChangePassword;
        if (isNew && string.IsNullOrEmpty(r.Password)) throw new BusinessException("Enter a password.");
        if (!string.IsNullOrEmpty(r.Password)) u.PasswordHash = auth.Hash(u, r.Password);
    }

    private static void ApplyRole(Role role, RoleRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) throw new BusinessException("Enter a role name.");
        var unknown = r.Permissions.Except(Permissions.Codes).ToList();
        if (unknown.Count > 0) throw new BusinessException("Unknown permissions: " + string.Join(", ", unknown));
        if (role.IsSystem && role.Name != r.Name.Trim()) throw new BusinessException("System roles cannot be renamed.");
        role.Name = r.Name.Trim(); role.Description = r.Description; role.Permissions = r.Permissions.Distinct().ToList();
    }
}
