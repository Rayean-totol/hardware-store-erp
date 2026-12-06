using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using SmartBusinessHub.Api.Data;
using SmartBusinessHub.Api.Domain;
using SmartBusinessHub.Licensing;

namespace SmartBusinessHub.Api.Services;

public record LicenseStatusDto(
    string SoftwareName, string ProductId, string InstallationId, string DeviceName, string Status, string Message,
    bool AllowsTransactions, bool PublicKeyInstalled, string? LicenseId, string? LicenseType, string? CustomerName,
    string? CustomerCompany, string? CustomerEmail, string? CustomerPhone, DateTimeOffset? IssuedAt, DateTimeOffset? StartsAt,
    DateTimeOffset? ExpiresAt, DateTime? ActivatedAt, int? RemainingDays, int GraceDays, IReadOnlyList<string> Modules,
    int? MaxUsers, int? MaxBranches, int? MaxDevices, string? SupportContact, string FormatNote);

/// <summary>Authoritative license state for this server installation (the licensed host).</summary>
public class LicenseService(IServiceScopeFactory scopes, AppPaths paths, IMemoryCache cache, IConfiguration config, IHostEnvironment env, ILogger<LicenseService> log)
{
    private const string CacheKey = "license-state";
    private LicenseVerifier? _verifier;
    private string? _installationId;
    private byte[]? _clockKey;
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>Shown on the License page: the file format read and the SLM key ID of the installed public key.</summary>
    public string FormatNote => Verifier.KeyId is { } k
        ? $"Reads Smart License Manager Pro license files (format version 1, ES256). Trusted signing key ID: {k}."
        : "Reads Smart License Manager Pro license files (format version 1, ES256). No public key is installed.";

    /// <summary>Time source; replaceable in tests.</summary>
    public Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.UtcNow;

    public LicenseVerifier Verifier => _verifier ??= new LicenseVerifier(LoadPublicKey());

    public string InstallationIdValue => _installationId ??= ComputeInstallationId();

    public string DeviceName => Environment.MachineName;

    private string? LoadPublicKey()
    {
        // 1) Key compiled into the application at build time (preferred, cannot be swapped on disk).
        var asm = Assembly.GetExecutingAssembly();
        var res = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("publickey.pem", StringComparison.OrdinalIgnoreCase));
        if (res is not null)
        {
            using var s = asm.GetManifestResourceStream(res)!;
            return new StreamReader(s).ReadToEnd();
        }
        // 2) Development/testing only: explicit path from configuration.
        if (!env.IsProduction() && config["Licensing:PublicKeyPath"] is { Length: > 0 } p && File.Exists(p))
            return File.ReadAllText(p);
        // 3) Installed next to the application binaries (Program Files, admin-only).
        var installed = Path.Combine(AppContext.BaseDirectory, "license", "publickey.pem");
        if (File.Exists(installed)) return File.ReadAllText(installed);
        log.LogWarning("No license public key installed. Business transactions are blocked until a key and license are installed.");
        return null;
    }

    private string ComputeInstallationId()
    {
        var seedFile = Path.Combine(paths.License, "installation.json");
        string seed;
        if (File.Exists(seedFile))
            seed = JsonDocument.Parse(File.ReadAllText(seedFile)).RootElement.GetProperty("seed").GetString()!;
        else
        {
            seed = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            File.WriteAllText(seedFile, JsonSerializer.Serialize(new { seed, createdAt = DateTime.UtcNow }));
        }
        var identity = config["Licensing:MachineIdentityOverride"] is { Length: > 0 } o && !env.IsProduction() ? o : InstallationId.ReadMachineIdentity();
        return InstallationId.Compute(identity, seed);
    }

    private byte[] ClockKey()
    {
        if (_clockKey is not null) return _clockKey;
        var f = Path.Combine(paths.Keys, "clock.key");
        if (!File.Exists(f)) File.WriteAllBytes(f, RandomNumberGenerator.GetBytes(32));
        return _clockKey = File.ReadAllBytes(f);
    }

    private string Mac(DateTime t) => Convert.ToHexString(HMACSHA256.HashData(ClockKey(), Encoding.UTF8.GetBytes(t.ToString("O"))));

    public void Invalidate() => cache.Remove(CacheKey);

    public async Task<(LicenseVerificationResult result, LicenseActivation? activation)> EvaluateAsync()
    {
        if (cache.TryGetValue(CacheKey, out (LicenseVerificationResult, LicenseActivation?) cached)) return cached;
        await _lock.WaitAsync();
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var now = Clock();
            var (lastSeen, tampered) = await ReadClockAsync(db);
            var act = await db.LicenseActivations.AsNoTracking().Where(a => a.IsCurrent).OrderByDescending(a => a.Id).FirstOrDefaultAsync();

            LicenseVerificationResult r;
            if (act is null)
                r = new(Verifier.HasPublicKey ? LicenseStatus.NotActivated : LicenseStatus.PublicKeyMissing, null,
                    Verifier.HasPublicKey ? "No license is activated on this server." : "The license verification public key (publickey.pem) is not installed.", null);
            else
            {
                r = Verifier.Verify(act.RawLicense, InstallationIdValue, now, lastSeen);
                if (tampered && r.Status is LicenseStatus.Valid or LicenseStatus.GracePeriod)
                    r = r with { Status = LicenseStatus.ClockRollback, Message = "Time records of this installation were modified. Contact support." };
            }

            if (r.Status != LicenseStatus.ClockRollback && !tampered) await AdvanceClockAsync(db, now, lastSeen);
            var value = (r, act);
            cache.Set(CacheKey, value, TimeSpan.FromSeconds(60));
            return value;
        }
        finally { _lock.Release(); }
    }

    private async Task<(DateTimeOffset? lastSeen, bool tampered)> ReadClockAsync(AppDbContext db)
    {
        var row = await db.ClockGuard.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1);
        if (row is null) return (null, false);
        var t = DateTime.SpecifyKind(row.LastSeenUtc, DateTimeKind.Utc);
        return (new DateTimeOffset(t), !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(row.Mac), Encoding.ASCII.GetBytes(Mac(t))));
    }

    private async Task AdvanceClockAsync(AppDbContext db, DateTimeOffset now, DateTimeOffset? lastSeen)
    {
        if (lastSeen is { } l && now.UtcDateTime <= l.UtcDateTime) return;
        var t = DateTime.SpecifyKind(new DateTime(now.UtcDateTime.Ticks - now.UtcDateTime.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc);
        var row = await db.ClockGuard.FirstOrDefaultAsync(x => x.Id == 1);
        if (row is null) db.ClockGuard.Add(new ClockGuardState { Id = 1, LastSeenUtc = t, Mac = Mac(t) });
        else { row.LastSeenUtc = t; row.Mac = Mac(t); }
        await db.SaveChangesAsync();
    }

    public async Task<LicenseStatusDto> StatusAsync()
    {
        var (r, act) = await EvaluateAsync();
        var c = r.IsAuthentic ? r.Claims : null;
        using var scope = scopes.CreateScope();
        var support = (await scope.ServiceProvider.GetRequiredService<SettingsService>().GetAsync()).SupportContact;
        return new LicenseStatusDto(ProductInfo.SoftwareName, ProductInfo.ProductId, InstallationIdValue, DeviceName, Camel(r.Status), r.Message,
            r.AllowsTransactions, Verifier.HasPublicKey, c?.LicenseId, c?.LicenseType, c?.CustomerName, c?.CustomerCompany, c?.CustomerEmail,
            c?.CustomerPhone, c?.IssuedAt, c?.StartsAt, c?.ExpiresAt, act?.CreatedAt, r.RemainingDays, c?.GraceDays ?? 0,
            c?.Modules ?? Array.Empty<string>(), c?.MaxUsers, c?.MaxBranches, c?.MaxDevices, support, FormatNote);
    }

    private static string Camel(LicenseStatus s) { var n = s.ToString(); return char.ToLowerInvariant(n[0]) + n[1..]; }

    /// <summary>Activate or renew. The new license must verify fully; nothing is changed otherwise.</summary>
    public async Task<LicenseStatusDto> ActivateAsync(string text, long? userId)
    {
        text = text.Trim();
        if (text.Length > 20000) throw new BusinessException("License file is too large.");
        DateTimeOffset? lastSeen;
        using (var scope0 = scopes.CreateScope())
            lastSeen = (await ReadClockAsync(scope0.ServiceProvider.GetRequiredService<AppDbContext>())).lastSeen;

        var r = Verifier.Verify(text, InstallationIdValue, Clock(), lastSeen);
        if (r.Status is not (LicenseStatus.Valid or LicenseStatus.GracePeriod or LicenseStatus.NotYetValid))
            throw new BusinessException(r.Message, "license_" + Camel(r.Status));
        if (r.Status == LicenseStatus.GracePeriod)
            throw new BusinessException("This license file has already expired. Import a renewed license.", "license_expired");

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.LicenseActivations.Where(a => a.IsCurrent).ExecuteUpdateAsync(s => s.SetProperty(a => a.IsCurrent, false));
        db.LicenseActivations.Add(new LicenseActivation
        {
            LicenseId = r.Claims!.LicenseId, RawLicense = text, InstallationId = InstallationIdValue, IsCurrent = true, UserId = userId,
            Sha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))),
        });
        db.AuditLogs.Add(new AuditLog { UserId = userId, Action = "license.activate", EntityType = "license", EntityId = r.Claims.LicenseId,
            Details = JsonSerializer.Serialize(new { r.Claims.LicenseType, r.Claims.ExpiresAt, r.Claims.Modules }) });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        // Plain copy for support/diagnostics; the database copy is authoritative.
        await File.WriteAllTextAsync(Path.Combine(paths.License, "active" + ProductInfo.LicenseFileExtension), text);
        Invalidate();
        return await StatusAsync();
    }

    public async Task EnsureTransactionsAllowedAsync(string? module = null)
    {
        var (r, _) = await EvaluateAsync();
        if (!r.AllowsTransactions)
            throw new LicenseBlockedException(r.Status switch
            {
                LicenseStatus.Expired => "Your license has expired. Existing data is preserved and can be viewed and exported. Import a renewed license to continue.",
                _ => "This operation requires an active license. " + r.Message,
            });
        if (module is not null && r.Claims is { } c && !c.AllowsModule(module))
            throw new LicenseBlockedException($"The '{module}' module is not included in your license.");
    }

    public async Task<LicenseClaims?> ActiveClaimsAsync()
    {
        var (r, _) = await EvaluateAsync();
        return r.AllowsTransactions ? r.Claims : null;
    }
}
