using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartBusinessHub.Api.Data;
using SmartBusinessHub.Api.Domain;

namespace SmartBusinessHub.Api.Services;

public class AppPaths
{
    public string DataRoot { get; }
    public string Uploads => Ensure(Path.Combine(DataRoot, "uploads"));
    public string ProductImages => Ensure(Path.Combine(Uploads, "products"));
    public string Attachments => Ensure(Path.Combine(Uploads, "attachments"));
    public string Company => Ensure(Path.Combine(Uploads, "company"));
    public string Locker => Ensure(Path.Combine(DataRoot, "locker"));
    public string Backups => Ensure(Path.Combine(DataRoot, "backups"));
    public string License => Ensure(Path.Combine(DataRoot, "license"));
    public string Logs => Ensure(Path.Combine(DataRoot, "logs"));
    public string Keys => Ensure(Path.Combine(DataRoot, "keys"));
    public string DatabaseOverrideFile => Path.Combine(DataRoot, "database.json");

    public AppPaths(string dataRoot) { DataRoot = Ensure(Path.GetFullPath(dataRoot)); }

    private static string Ensure(string p) { Directory.CreateDirectory(p); return p; }

    public static string DefaultDataRoot()
    {
        if (OperatingSystem.IsWindows())
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SmartBusinessHubWebPro");
        return Path.Combine(AppContext.BaseDirectory, "data");
    }
}

public interface ICurrentUser
{
    long? UserId { get; }
    string? Username { get; }
    long? BranchId { get; }
    string? Ip { get; }
    bool Has(string permission);
}

public class HttpCurrentUser(IHttpContextAccessor http) : ICurrentUser
{
    private ClaimsPrincipal? P => http.HttpContext?.User;
    public long? UserId => long.TryParse(P?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
    public string? Username => P?.FindFirstValue(ClaimTypes.Name);
    public long? BranchId => long.TryParse(P?.FindFirstValue("branch"), out var id) ? id : null;
    public string? Ip => http.HttpContext?.Connection.RemoteIpAddress?.ToString();
    public bool Has(string permission) => P?.HasClaim("perm", permission) == true;
}

public class AuditService(AppDbContext db, ICurrentUser user)
{
    public void Log(string action, string entityType, object? entityId, object? details = null)
    {
        db.AuditLogs.Add(new AuditLog
        {
            UserId = user.UserId,
            Username = user.Username,
            Action = action,
            EntityType = entityType,
            EntityId = entityId?.ToString(),
            Details = details is null ? null : Truncate(details as string ?? JsonSerializer.Serialize(details), 8000),
            IpAddress = user.Ip,
        });
    }

    private static string Truncate(string s, int n) => s.Length <= n ? s : s[..n];
}

/// <summary>Gap-free, concurrency-safe document numbers (row lock via UPDATE ... RETURNING).</summary>
public class NumberingService(AppDbContext db)
{
    public static readonly Dictionary<string, string> DefaultPrefixes = new()
    {
        ["sale"] = "INV-", ["sale_return"] = "CN-", ["quotation"] = "QT-", ["proforma"] = "PF-", ["delivery_note"] = "DN-",
        ["purchase"] = "PUR-", ["purchase_return"] = "PR-", ["payment_in"] = "RCV-", ["payment_out"] = "PAY-",
        ["journal"] = "JV-", ["expense"] = "EXP-", ["transfer"] = "TRF-", ["stock_count"] = "CNT-",
        ["customer"] = "C", ["supplier"] = "S", ["product"] = "P",
    };

    public async Task<string> NextAsync(string docType)
    {
        if (!DefaultPrefixes.ContainsKey(docType)) throw new ArgumentException($"Unknown document type {docType}");
        // Make sure the row exists (idempotent), then atomically take a number.
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO document_sequences (doc_type, prefix, next_number, padding, created_at) VALUES ({0}, {1}, 1, {2}, now()) ON CONFLICT (doc_type) DO NOTHING",
            docType, DefaultPrefixes[docType], docType is "customer" or "supplier" or "product" ? 5 : 6);
        var row = await db.Database.SqlQueryRaw<SeqRow>(
            "UPDATE document_sequences SET next_number = next_number + 1 WHERE doc_type = {0} RETURNING prefix AS \"Prefix\", next_number - 1 AS \"Number\", padding AS \"Padding\"",
            docType).ToListAsync();
        var r = row.Single();
        return r.Prefix + r.Number.ToString().PadLeft(r.Padding, '0');
    }

    public record SeqRow(string Prefix, long Number, int Padding);
}

public class SettingsService(AppDbContext db)
{
    public async Task<CompanySettings> GetAsync() =>
        await db.CompanySettings.OrderBy(x => x.Id).FirstOrDefaultAsync() ?? new CompanySettings();

    public TimeZoneInfo TimeZone(CompanySettings s)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(s.TimeZone); }
        catch
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById("Arab Standard Time"); }
            catch { return TimeZoneInfo.CreateCustomTimeZone("AST", TimeSpan.FromHours(3), "Riyadh", "Riyadh"); }
        }
    }

    public async Task<DateOnly> TodayAsync()
    {
        var s = await GetAsync();
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZone(s)));
    }

    /// <summary>UTC range covering a local business date range (inclusive).</summary>
    public async Task<(DateTime fromUtc, DateTime toUtc)> UtcRangeAsync(DateOnly from, DateOnly to)
    {
        var tz = TimeZone(await GetAsync());
        var f = TimeZoneInfo.ConvertTimeToUtc(from.ToDateTime(TimeOnly.MinValue), tz);
        var t = TimeZoneInfo.ConvertTimeToUtc(to.AddDays(1).ToDateTime(TimeOnly.MinValue), tz);
        return (DateTime.SpecifyKind(f, DateTimeKind.Utc), DateTime.SpecifyKind(t, DateTimeKind.Utc));
    }

    public async Task<DateOnly> LocalDateAsync(DateTime utc)
    {
        var tz = TimeZone(await GetAsync());
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz));
    }
}

public static class TextSearch
{
    /// <summary>Lower-cased, diacritic-insensitive search key across all names and codes.</summary>
    public static string Build(params string?[] parts)
    {
        var joined = string.Join(' ', parts.Where(p => !string.IsNullOrWhiteSpace(p)));
        return Normalize(joined);
    }

    public static string Normalize(string s)
    {
        s = s.ToLowerInvariant();
        // Arabic normalization: alef variants, ta marbuta, alef maqsura, remove tashkeel/tatweel.
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (var ch in s)
        {
            if (ch is >= 'ً' and <= 'ْ' or 'ـ') continue;
            sb.Append(ch switch { 'أ' or 'إ' or 'آ' => 'ا', 'ة' => 'ه', 'ى' => 'ي', _ => ch });
        }
        return sb.ToString().Trim();
    }
}
