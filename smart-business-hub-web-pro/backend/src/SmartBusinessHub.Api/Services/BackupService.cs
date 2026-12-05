using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartBusinessHub.Api.Data;
using SmartBusinessHub.Api.Domain;

namespace SmartBusinessHub.Api.Services;

/// <summary>The active database. Restore switches to a freshly restored database without dropping the old one.</summary>
public class DatabaseTarget
{
    private readonly AppPaths _paths;
    private string _connectionString;

    public DatabaseTarget(string baseConnectionString, AppPaths paths)
    {
        _paths = paths;
        _connectionString = baseConnectionString;
        if (File.Exists(paths.DatabaseOverrideFile))
        {
            var db = JsonDocument.Parse(File.ReadAllText(paths.DatabaseOverrideFile)).RootElement.GetProperty("database").GetString();
            if (!string.IsNullOrWhiteSpace(db)) _connectionString = new NpgsqlConnectionStringBuilder(baseConnectionString) { Database = db }.ConnectionString;
        }
    }

    public string ConnectionString => _connectionString;
    public string DatabaseName => new NpgsqlConnectionStringBuilder(_connectionString).Database ?? "";

    public void SwitchTo(string database)
    {
        _connectionString = new NpgsqlConnectionStringBuilder(_connectionString) { Database = database }.ConnectionString;
        File.WriteAllText(_paths.DatabaseOverrideFile, JsonSerializer.Serialize(new { database, switchedAt = DateTime.UtcNow }));
        NpgsqlConnection.ClearAllPools();
    }
}

/// <summary>
/// Backup = zip of: manifest.json, one COPY text file per table, and the uploads/locker files.
/// Works without pg_dump (the bundled Windows PostgreSQL does not ship it).
/// Restore never overwrites the current database: data is loaded into a NEW database, verified, then the
/// application switches to it. The previous database is kept untouched for safety.
/// </summary>
public class BackupService(IServiceScopeFactory scopes, AppPaths paths, DatabaseTarget target, ILogger<BackupService> log)
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private const string FormatId = "sbh-webpro-backup-v1";

    public record Manifest(string Format, string AppVersion, DateTime CreatedAt, string Database, string LastMigration,
        List<TableInfo> Tables, List<FileEntry> Files);
    public record TableInfo(string Name, List<string> Columns, long Rows, string Sha256);
    public record FileEntry(string Path, string Sha256, long Size);

    private static readonly string[] FileRoots = { "uploads", "locker", "keys" };

    public async Task<BackupRecord> CreateAsync(string kind, long? userId)
    {
        if (!await Gate.WaitAsync(TimeSpan.FromMinutes(5))) throw new BusinessException("Another backup or restore is running.");
        var fileName = $"sbh-backup-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{kind}.zip";
        var full = Path.Combine(paths.Backups, fileName);
        try
        {
            await using var conn = new NpgsqlConnection(target.ConnectionString);
            await conn.OpenAsync();
            // Consistent snapshot of all tables.
            await using var tx = await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
            var lastMigration = await Scalar<string>(conn, "SELECT migration_id FROM \"__EFMigrationsHistory\" ORDER BY migration_id DESC LIMIT 1") ?? "";
            var tables = await TablesInDependencyOrderAsync(conn);
            var infos = new List<TableInfo>(); var files = new List<FileEntry>();
            await using (var fs = File.Create(full))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                foreach (var t in tables)
                {
                    var cols = await ColumnsAsync(conn, t);
                    var colList = string.Join(", ", cols.Select(Q));
                    var entry = zip.CreateEntry($"data/{t}.copy", CompressionLevel.Optimal);
                    long rows = 0;
                    using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    await using (var es = entry.Open())
                    await using (var w = new StreamWriter(es, new UTF8Encoding(false)))
                    using (var reader = await conn.BeginTextExportAsync($"COPY {Q(t)} ({colList}) TO STDOUT"))
                    {
                        string? line;
                        while ((line = await reader.ReadLineAsync()) != null)
                        {
                            await w.WriteAsync(line); await w.WriteAsync('\n');
                            sha.AppendData(Encoding.UTF8.GetBytes(line + "\n")); rows++;
                        }
                    }
                    infos.Add(new TableInfo(t, cols, rows, Convert.ToHexString(sha.GetHashAndReset())));
                }
                foreach (var root in FileRoots)
                {
                    var dir = Path.Combine(paths.DataRoot, root);
                    if (!Directory.Exists(dir)) continue;
                    foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                    {
                        var rel = Path.GetRelativePath(paths.DataRoot, f).Replace('\\', '/');
                        var bytes = await File.ReadAllBytesAsync(f);
                        var e = zip.CreateEntry("files/" + rel, CompressionLevel.Optimal);
                        await using (var es = e.Open()) await es.WriteAsync(bytes);
                        files.Add(new FileEntry(rel, Convert.ToHexString(SHA256.HashData(bytes)), bytes.Length));
                    }
                }
                var manifest = new Manifest(FormatId, AppInfo.Version, DateTime.UtcNow, target.DatabaseName, lastMigration, infos, files);
                var me = zip.CreateEntry("manifest.json");
                await using (var ms = me.Open()) await JsonSerializer.SerializeAsync(ms, manifest, new JsonSerializerOptions { WriteIndented = true });
            }
            await tx.CommitAsync();

            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var rec = new BackupRecord
            {
                FileName = fileName, Kind = kind, SizeBytes = new FileInfo(full).Length, UserId = userId, SchemaVersion = lastMigration,
                Sha256 = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(full))), Status = "ok",
                Message = $"{infos.Count} tables, {infos.Sum(i => i.Rows)} rows, {files.Count} files",
            };
            db.Backups.Add(rec);
            await db.SaveChangesAsync();
            log.LogInformation("Backup created: {File}", fileName);
            return rec;
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Backup failed");
            try { if (File.Exists(full)) File.Delete(full); } catch { /* ignore */ }
            throw new BusinessException("Backup failed: " + ex.Message);
        }
        finally { Gate.Release(); }
    }

    /// <summary>Checks a backup archive without changing anything.</summary>
    public async Task<(Manifest manifest, List<string> problems)> ValidateAsync(string zipPath)
    {
        var problems = new List<string>();
        using var zip = ZipFile.OpenRead(zipPath);
        var me = zip.GetEntry("manifest.json") ?? throw new BusinessException("Not a Smart Business Hub Web Pro backup (manifest missing).");
        Manifest manifest;
        await using (var s = me.Open()) manifest = await JsonSerializer.DeserializeAsync<Manifest>(s) ?? throw new BusinessException("Manifest is unreadable.");
        if (manifest.Format != FormatId) throw new BusinessException("Unsupported backup format.");
        foreach (var t in manifest.Tables)
        {
            var e = zip.GetEntry($"data/{t.Name}.copy");
            if (e is null) { problems.Add($"Missing data for table {t.Name}."); continue; }
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using var s = e.Open();
            using var r = new StreamReader(s, Encoding.UTF8);
            long rows = 0; string? line;
            while ((line = await r.ReadLineAsync()) != null) { sha.AppendData(Encoding.UTF8.GetBytes(line + "\n")); rows++; }
            if (rows != t.Rows || Convert.ToHexString(sha.GetHashAndReset()) != t.Sha256) problems.Add($"Table {t.Name} is corrupted.");
        }
        foreach (var f in manifest.Files)
        {
            var e = zip.GetEntry("files/" + f.Path);
            if (e is null) { problems.Add($"Missing file {f.Path}."); continue; }
            await using var s = e.Open(); using var ms = new MemoryStream(); await s.CopyToAsync(ms);
            if (Convert.ToHexString(SHA256.HashData(ms.ToArray())) != f.Sha256) problems.Add($"File {f.Path} is corrupted.");
        }
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var known = db.Database.GetMigrations().ToList();
        if (manifest.LastMigration.Length > 0 && !known.Contains(manifest.LastMigration))
            problems.Add("This backup was made by a newer version of the application. Update the application first.");
        return (manifest, problems);
    }

    public async Task<object> RestoreAsync(string zipPath, long? userId)
    {
        var (manifest, problems) = await ValidateAsync(zipPath);
        if (problems.Count > 0) throw new BusinessException("Backup validation failed: " + string.Join(" ", problems));
        // Safety net: back up the current state first.
        var safety = await CreateAsync("pre_restore", userId);
        if (!await Gate.WaitAsync(TimeSpan.FromMinutes(5))) throw new BusinessException("Another backup or restore is running.");
        var newDb = $"{BaseName(target.DatabaseName)}_r{DateTime.UtcNow:yyyyMMddHHmmss}";
        try
        {
            await using (var admin = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(target.ConnectionString) { Database = "postgres", Pooling = false }.ConnectionString))
            {
                await admin.OpenAsync();
                await using var cmd = new NpgsqlCommand($"CREATE DATABASE {Q(newDb)} TEMPLATE template0 ENCODING 'UTF8'", admin);
                await cmd.ExecuteNonQueryAsync();
            }
            var newCs = new NpgsqlConnectionStringBuilder(target.ConnectionString) { Database = newDb }.ConnectionString;
            // Create the current schema (additive migrations only), then load data with explicit column lists.
            var opts = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(newCs).UseSnakeCaseNamingConvention().Options;
            await using (var ctx = new AppDbContext(opts)) await ctx.Database.MigrateAsync();

            using var zip = ZipFile.OpenRead(zipPath);
            await using var conn = new NpgsqlConnection(newCs);
            await conn.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            // The migration history of the new DB is authoritative; remove seed rows written by migrations (none expected).
            foreach (var t in manifest.Tables.Where(t => t.Name != "__EFMigrationsHistory"))
                await Exec(conn, $"DELETE FROM {Q(t.Name)}");
            foreach (var t in manifest.Tables.Where(t => t.Name != "__EFMigrationsHistory"))
            {
                var e = zip.GetEntry($"data/{t.Name}.copy")!;
                await using (var w = await conn.BeginTextImportAsync($"COPY {Q(t.Name)} ({string.Join(", ", t.Columns.Select(Q))}) FROM STDIN"))
                await using (var s = e.Open())
                using (var r = new StreamReader(s, Encoding.UTF8))
                {
                    string? line;
                    while ((line = await r.ReadLineAsync()) != null) { await w.WriteAsync(line); await w.WriteAsync('\n'); }
                }
                var count = await Scalar<long>(conn, $"SELECT count(*) FROM {Q(t.Name)}");
                if (count != t.Rows) throw new BusinessException($"Row count mismatch in {t.Name}.");
                if (t.Columns.Contains("id"))
                    await Exec(conn, $"SELECT setval(pg_get_serial_sequence('{t.Name}', 'id'), GREATEST((SELECT COALESCE(MAX(id), 0) FROM {Q(t.Name)}), 1), (SELECT COUNT(*) > 0 FROM {Q(t.Name)}))",
                        ignoreErrors: true);
            }
            await tx.CommitAsync();
        }
        catch (Exception ex)
        {
            Gate.Release();
            log.LogError(ex, "Restore failed; the current database was not changed");
            throw new BusinessException("Restore failed. Your current data was NOT changed. " + ex.Message);
        }

        // Restore files (existing files are kept; restored files are added/replaced by name).
        using (var zip = ZipFile.OpenRead(zipPath))
            foreach (var f in manifest.Files)
            {
                var dest = Path.GetFullPath(Path.Combine(paths.DataRoot, f.Path));
                if (!dest.StartsWith(paths.DataRoot)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                zip.GetEntry("files/" + f.Path)!.ExtractToFile(dest, true);
            }

        var previous = target.DatabaseName;
        target.SwitchTo(newDb);
        Gate.Release();
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            // Keep the backup history visible in the restored database (the files stay in the backup folder).
            db.Backups.Add(new BackupRecord { FileName = safety.FileName, SizeBytes = safety.SizeBytes, Sha256 = safety.Sha256, Kind = safety.Kind, Status = safety.Status,
                Message = safety.Message + " (state before restore)", SchemaVersion = safety.SchemaVersion, UserId = userId, CreatedAt = safety.CreatedAt });
            db.AuditLogs.Add(new AuditLog { UserId = userId, Action = "backup.restore", EntityType = "database", EntityId = newDb,
                Details = JsonSerializer.Serialize(new { from = Path.GetFileName(zipPath), previousDatabase = previous }) });
            await db.SaveChangesAsync();
        }
        scopes.CreateScope().ServiceProvider.GetRequiredService<LicenseService>().Invalidate();
        return new { restoredDatabase = newDb, previousDatabase = previous, tables = manifest.Tables.Count, rows = manifest.Tables.Sum(t => t.Rows) };
    }

    private static string BaseName(string db) { var i = db.IndexOf("_r20", StringComparison.Ordinal); return i > 0 ? db[..i] : db; }

    private static string Q(string ident) => "\"" + ident.Replace("\"", "\"\"") + "\"";

    private static async Task<T?> Scalar<T>(NpgsqlConnection c, string sql)
    {
        await using var cmd = new NpgsqlCommand(sql, c);
        var r = await cmd.ExecuteScalarAsync();
        return r is null or DBNull ? default : (T)Convert.ChangeType(r, typeof(T));
    }

    private static async Task Exec(NpgsqlConnection c, string sql, bool ignoreErrors = false)
    {
        try { await using var cmd = new NpgsqlCommand(sql, c); await cmd.ExecuteNonQueryAsync(); }
        catch when (ignoreErrors) { }
    }

    private static async Task<List<string>> ColumnsAsync(NpgsqlConnection c, string table)
    {
        var cols = new List<string>();
        await using var cmd = new NpgsqlCommand("SELECT column_name FROM information_schema.columns WHERE table_schema='public' AND table_name=@t AND is_generated='NEVER' ORDER BY ordinal_position", c);
        cmd.Parameters.AddWithValue("t", table);
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) cols.Add(r.GetString(0));
        return cols;
    }

    /// <summary>Tables ordered so that referenced tables come first (foreign keys stay satisfied during load).</summary>
    private static async Task<List<string>> TablesInDependencyOrderAsync(NpgsqlConnection c)
    {
        var tables = new List<string>();
        await using (var cmd = new NpgsqlCommand("SELECT table_name FROM information_schema.tables WHERE table_schema='public' AND table_type='BASE TABLE' ORDER BY table_name", c))
        await using (var r = await cmd.ExecuteReaderAsync()) while (await r.ReadAsync()) tables.Add(r.GetString(0));
        var deps = tables.ToDictionary(t => t, _ => new HashSet<string>());
        await using (var cmd = new NpgsqlCommand("""
            SELECT cl.relname, rf.relname FROM pg_constraint co
            JOIN pg_class cl ON cl.oid = co.conrelid JOIN pg_class rf ON rf.oid = co.confrelid
            JOIN pg_namespace n ON n.oid = cl.relnamespace WHERE co.contype = 'f' AND n.nspname = 'public'
            """, c))
        await using (var r = await cmd.ExecuteReaderAsync())
            while (await r.ReadAsync()) { var a = r.GetString(0); var b = r.GetString(1); if (a != b && deps.ContainsKey(a)) deps[a].Add(b); }
        var ordered = new List<string>(); var done = new HashSet<string>();
        while (ordered.Count < tables.Count)
        {
            var next = tables.Where(t => !done.Contains(t) && deps[t].All(done.Contains)).ToList();
            if (next.Count == 0) next = tables.Where(t => !done.Contains(t)).Take(1).ToList(); // cycle guard
            foreach (var t in next) { ordered.Add(t); done.Add(t); }
        }
        return ordered;
    }

    public async Task ApplyRetentionAsync(int keep)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var old = await db.Backups.Where(b => b.Kind == "scheduled").OrderByDescending(b => b.CreatedAt).Skip(Math.Max(keep, 3)).ToListAsync();
        foreach (var b in old)
        {
            var f = Path.Combine(paths.Backups, b.FileName);
            if (File.Exists(f)) File.Delete(f);
            b.Status = "deleted"; b.Message = "Removed by retention policy";
        }
        await db.SaveChangesAsync();
    }
}

/// <summary>Daily scheduled backup at the configured local time.</summary>
public class ScheduledBackupWorker(IServiceScopeFactory scopes, BackupService backups, ILogger<ScheduledBackupWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromSeconds(30), ct);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var settings = scope.ServiceProvider.GetRequiredService<SettingsService>();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var s = await settings.GetAsync();
                if (s.Id != 0 && s.ScheduledBackupEnabled && TimeOnly.TryParse(s.BackupTime, out var at))
                {
                    var tz = settings.TimeZone(s);
                    var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz);
                    var (from, _) = await settings.UtcRangeAsync(DateOnly.FromDateTime(local), DateOnly.FromDateTime(local));
                    if (TimeOnly.FromDateTime(local) >= at && !await db.Backups.AnyAsync(b => b.Kind == "scheduled" && b.CreatedAt >= from, ct))
                    {
                        await backups.CreateAsync("scheduled", null);
                        await backups.ApplyRetentionAsync(s.BackupKeepCount);
                    }
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested) { log.LogError(ex, "Scheduled backup failed"); }
            await Task.Delay(TimeSpan.FromMinutes(1), ct);
        }
    }
}

public static class AppInfo
{
    public static string Version => typeof(AppInfo).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
}
