using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using SmartBusinessHub.Api.Services;

// Service-control code paths run only when ProvisionOptions.UseServices is true, which requires Windows.
#pragma warning disable CA1416

namespace SmartBusinessHub.Api;

/// <summary>
/// Installs, repairs or upgrades the server side of an installation (called by the Windows installer):
///   SmartBusinessHub.Api.exe provision --pg-bin DIR --pg-data DIR --data-root DIR [--pg-port 5544] [--app-port 5080] [--lan]
///                                      [--no-services] [--health-timeout 180]
///
/// What it does (every step is written to logs\install-*.log and logs\install-latest.log):
///  1. Existing installation (config\server.json present): keeps every setting and all data, re-registers missing services,
///     starts them and checks the web server's health. Nothing is re-initialised.
///  2. New installation: initialises a PRIVATE PostgreSQL data folder (own folder, own port, 127.0.0.1 only), registers it as the
///     Windows service "SBHWebProDB", creates the application role and database, writes server.json, registers and starts the
///     web server service "SBHWebPro" and waits until it answers /api/health.
///  3. Incomplete earlier attempt (data folder but no server.json): resumes when the saved provisioning state is present;
///     otherwise the unfinished data folder is MOVED ASIDE (never deleted) and provisioning starts again. This automatic recovery
///     is refused when there are signs that the web server has ever run (keys, server logs or backups), because then a missing
///     server.json is not an unfinished installation.
///
/// It never touches any other PostgreSQL, SQL Server or application installation, service, port or data folder.
///
/// Root cause fixed in 1.0.1: on Windows, "pg_ctl start" launches postgres.exe with handle inheritance; when pg_ctl's output was
/// redirected into pipes, the long-running postgres.exe inherited the pipe handles, so reading the output never finished and setup
/// hung at "Preparing the database". The server is now started through the Windows Service Control Manager (no inheritance),
/// and every child process has a timeout and a bounded wait for its output.
///
/// Exit codes: 0 = installed and the web server answered; 2 = installed, but the web server did not answer in time;
/// 1 = failed (see the log; nothing was deleted).
/// </summary>
public static class Provisioner
{
    public const string DbServiceName = "SBHWebProDB";
    public const string AppServiceName = "SBHWebPro";
    public const string AppRole = "sbh_app";
    public const string AppDatabase = "sbh_webpro";
    public const string ConfBegin = "# --- Smart Business Hub Web Pro (managed) ---";
    public const string ConfEnd = "# --- end Smart Business Hub Web Pro ---";

    public static async Task<int> RunAsync(string[] args)
    {
        string Arg(string name, string? def = null)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : def ?? throw new ArgumentException($"Missing {name}");
        }
        ProvisionOptions o;
        try
        {
            o = new ProvisionOptions(
                PgBin: Path.GetFullPath(Arg("--pg-bin")),
                PgData: Path.GetFullPath(Arg("--pg-data")),
                DataRoot: Path.GetFullPath(Arg("--data-root")),
                PgPort: int.Parse(Arg("--pg-port", "5544")),
                AppPort: int.Parse(Arg("--app-port", "5080")),
                Lan: args.Contains("--lan"),
                UseServices: OperatingSystem.IsWindows() && !args.Contains("--no-services"),
                HealthTimeout: TimeSpan.FromSeconds(int.Parse(Arg("--health-timeout", "180"))),
                AppExe: Environment.ProcessPath ?? "");
        }
        catch (Exception ex) { Console.Error.WriteLine("Provisioning failed: " + ex.Message); return 1; }

        using var log = new ProvisionLog(o.DataRoot);
        try
        {
            log.Info($"Smart Business Hub Web Pro {AppInfo.Version}: server setup started");
            log.Info($"pg-bin={o.PgBin} pg-data={o.PgData} data-root={o.DataRoot} pg-port={o.PgPort} app-port={o.AppPort} lan={o.Lan} services={o.UseServices}");
            var code = await new ProvisionRun(o, log).ExecuteAsync();
            log.Info(code == 0 ? "SETUP COMPLETED SUCCESSFULLY." : "SETUP COMPLETED WITH WARNINGS (see above).");
            return code;
        }
        catch (Exception ex)
        {
            log.Error(ex is ProvisionException ? ex.Message : ex.ToString());
            log.Error("SETUP FAILED. No business data was deleted. Fix the problem above and run setup again; it resumes safely.");
            return 1;
        }
    }

    // ------------------------------------------------------------------ small, testable helpers

    /// <summary>First free TCP port at or after <paramref name="start"/> (checked on all interfaces and on loopback).</summary>
    public static int FreePort(int start, int exclude = -1)
    {
        for (var p = start; p < start + 100 && p <= 65535; p++)
        {
            if (p == exclude) continue;
            if (IsPortFree(p)) return p;
        }
        throw new ProvisionException($"No free TCP port found between {start} and {start + 99}.");
    }

    public static bool IsPortFree(int port)
    {
        try
        {
            var l = new TcpListener(System.Net.IPAddress.Any, port); l.Start(); l.Stop();
            var l2 = new TcpListener(System.Net.IPAddress.Loopback, port); l2.Start(); l2.Stop();
            return true;
        }
        catch (SocketException) { return false; }
    }

    /// <summary>Replaces (or appends) the managed settings block in postgresql.conf. Later settings win in PostgreSQL.</summary>
    public static string WithManagedConf(string conf, int port, string logDirectory)
    {
        var start = conf.IndexOf(ConfBegin, StringComparison.Ordinal);
        if (start >= 0)
        {
            var end = conf.IndexOf(ConfEnd, start, StringComparison.Ordinal);
            conf = end < 0 ? conf[..start] : conf[..start] + conf[(end + ConfEnd.Length)..];
        }
        var block = new StringBuilder()
            .AppendLine(ConfBegin)
            .AppendLine("listen_addresses = '127.0.0.1'")
            .AppendLine($"port = {port}")
            .AppendLine("max_connections = 100")
            .AppendLine("logging_collector = on")
            .AppendLine($"log_directory = '{logDirectory.Replace('\\', '/').Replace("'", "''")}'")
            .AppendLine("log_filename = 'postgresql-%Y-%m-%d.log'")
            .AppendLine("log_rotation_age = 1d")
            .AppendLine("log_rotation_size = 20MB")
            .AppendLine(ConfEnd);
        return conf.TrimEnd() + Environment.NewLine + Environment.NewLine + block;
    }

    /// <summary>
    /// True when the web server has run against this data folder before (it creates data-protection keys and server logs on
    /// first start; backups only exist after use). Then a missing server.json is NOT an unfinished installation.
    /// </summary>
    public static bool AppHasRunBefore(string dataRoot)
    {
        static bool Any(string dir, string pattern) => Directory.Exists(dir) && Directory.EnumerateFiles(dir, pattern).Any();
        return Any(Path.Combine(dataRoot, "keys"), "*.xml")
            || Any(Path.Combine(dataRoot, "logs"), "server-*.log")
            || Any(Path.Combine(dataRoot, "backups"), "*.zip");
    }

    public static string Secret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
}

public sealed record ProvisionOptions(string PgBin, string PgData, string DataRoot, int PgPort, int AppPort, bool Lan,
    bool UseServices, TimeSpan HealthTimeout, string AppExe);

/// <summary>Secrets and choices of an unfinished provisioning run, so that a re-run can resume it.</summary>
public sealed class ProvisionState
{
    public string SuperPassword { get; set; } = "";
    public string AppPassword { get; set; } = "";
    public int PgPort { get; set; }
    public int AppPort { get; set; }
    public bool Lan { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class ProvisionException(string message) : Exception(message);

/// <summary>Install log: console (shown by the installer) + logs\install-yyyyMMdd-HHmmss.log + logs\install-latest.log.</summary>
public sealed class ProvisionLog : IDisposable
{
    private readonly StreamWriter? file;
    private readonly StreamWriter? latest;
    public string? FilePath { get; }

    public ProvisionLog(string dataRoot)
    {
        try
        {
            var dir = Directory.CreateDirectory(Path.Combine(dataRoot, "logs")).FullName;
            FilePath = Path.Combine(dir, $"install-{DateTime.Now:yyyyMMdd-HHmmss}.log");
            file = new StreamWriter(new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.Read), new UTF8Encoding(false)) { AutoFlush = true };
            latest = new StreamWriter(new FileStream(Path.Combine(dir, "install-latest.log"), FileMode.Create, FileAccess.Write, FileShare.Read), new UTF8Encoding(false)) { AutoFlush = true };
        }
        catch (Exception ex) { Console.Error.WriteLine("Warning: cannot write the install log: " + ex.Message); }
    }

    public void Info(string m) => Write("INFO ", m);
    public void Warn(string m) => Write("WARN ", m);
    public void Error(string m) => Write("ERROR", m);

    private void Write(string level, string m)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {level} {m}";
        Console.WriteLine(line);
        try { file?.WriteLine(line); latest?.WriteLine(line); } catch { /* logging must never break setup */ }
    }

    public void Dispose() { file?.Dispose(); latest?.Dispose(); }
}

internal sealed class ProvisionRun(ProvisionOptions o, ProvisionLog log)
{
    private string ConfigDir => Path.Combine(o.DataRoot, "config");
    private string ConfigFile => Path.Combine(ConfigDir, "server.json");
    private string StateFile => Path.Combine(ConfigDir, "provision-state.json");
    private string PgLogDir => Path.Combine(o.DataRoot, "logs", "postgresql");
    private string Exe(string name) => Path.Combine(o.PgBin, name + (OperatingSystem.IsWindows() ? ".exe" : ""));

    public async Task<int> ExecuteAsync()
    {
        if (!File.Exists(Exe("pg_ctl")) || !File.Exists(Exe("initdb")) || !File.Exists(Exe("postgres")))
            throw new ProvisionException($"PostgreSQL program files are missing in {o.PgBin}. Run setup again.");
        Directory.CreateDirectory(o.DataRoot);
        Directory.CreateDirectory(ConfigDir);
        Directory.CreateDirectory(PgLogDir);

        if (File.Exists(ConfigFile)) return await ExistingInstallationAsync();

        for (var attempt = 1; ; attempt++)
        {
            try { return await NewInstallationAsync(); }
            catch (ResumeFailedException ex) when (attempt == 1)
            {
                log.Warn($"Could not resume the unfinished installation ({ex.Message}). Starting it again from the beginning.");
                await StopOurPostgresAsync();
                MoveAside(o.PgData);
                File.Delete(StateFile);
            }
        }
    }

    // ================================================================== existing installation (upgrade / repair)
    private async Task<int> ExistingInstallationAsync()
    {
        log.Info("Existing configuration found (config\\server.json): upgrade/repair mode. Settings and data are kept.");
        var root = JsonNode.Parse(await File.ReadAllTextAsync(ConfigFile)) as JsonObject
                   ?? throw new ProvisionException("config\\server.json is not valid JSON. Restore it from config\\server.json.previous or a backup.");
        var cs = root["ConnectionStrings"]?["Main"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(cs)) throw new ProvisionException("config\\server.json has no database connection string. Restore it from a backup.");
        var db = root["Database"] as JsonObject ?? new JsonObject();
        var pgData = db["PgData"]?.GetValue<string>() ?? o.PgData;
        var pgPort = db["PgPort"]?.GetValue<int>() ?? new NpgsqlConnectionStringBuilder(cs).Port;
        var appPort = root["Server"]?["Port"]?.GetValue<int>() ?? o.AppPort;

        // Repair: after an upgrade the PostgreSQL programs live in the folder given by the installer.
        var cfgBin = db["PgBin"]?.GetValue<string>();
        if (cfgBin is null || !File.Exists(Path.Combine(cfgBin, Path.GetFileName(Exe("pg_ctl")))))
        {
            db["PgBin"] = o.PgBin; root["Database"] = db;
            await WriteJsonAtomic(ConfigFile, root);
            log.Info($"Updated the PostgreSQL program folder in server.json to {o.PgBin}.");
        }
        if (!File.Exists(Path.Combine(pgData, "PG_VERSION")))
            throw new ProvisionException($"The database folder {pgData} is missing or damaged. Restore it from a backup (Server Manager > Backups); setup did not change anything.");

        await WriteInstallerInfo(appPort, root["Server"]?["LanEnabled"]?.GetValue<bool>() ?? false, pgPort, pgData);
        if (!o.UseServices) { log.Info("Services are not managed on this platform; nothing else to do."); return 0; }

        await EnsureServicePermissionsAsync(pgData);
        await EnsureDbServiceAsync(pgData, reRegister: false);
        await StartDbServiceAndWaitAsync(pgData, pgPort, cs);
        return await EnsureAppServiceAsync(appPort);
    }

    // ================================================================== new installation / resume / recovery
    private async Task<int> NewInstallationAsync()
    {
        if (Provisioner.AppHasRunBefore(o.DataRoot))
            throw new ProvisionException(
                "config\\server.json is missing, but this computer's Smart Business Hub Web Pro data shows that the server has run before " +
                "(keys, server logs or backups exist). To protect your data, setup does not re-create the database automatically. " +
                "Restore config\\server.json (config\\server.json.previous, or the 'config' folder of a backup copy), then run setup again.");

        log.Info("No configuration yet: new installation (or completing an unfinished one).");
        if (OperatingSystem.IsWindows()) SecureDataRoot();

        // Anything left running by an earlier, unfinished attempt (only OUR data folder / OUR service names).
        await StopOurPostgresAsync();
        if (o.UseServices) await RemoveOurServicesAsync();

        var state = await LoadStateAsync();
        var hasCluster = File.Exists(Path.Combine(o.PgData, "PG_VERSION"));
        if (hasCluster && state is null)
        {
            log.Warn("An unfinished database folder from an earlier attempt was found, without its saved setup state (passwords). It cannot be completed.");
            MoveAside(o.PgData);
            hasCluster = false;
        }
        else if (!hasCluster && Directory.Exists(o.PgData) && Directory.EnumerateFileSystemEntries(o.PgData).Any())
        {
            log.Warn($"{o.PgData} is not empty but is not a PostgreSQL data folder (an interrupted initialisation).");
            MoveAside(o.PgData);
        }
        if (hasCluster) log.Info("Resuming the unfinished installation with its saved setup state.");

        if (state is null)
        {
            var pgPort = Provisioner.FreePort(o.PgPort);
            var appPort = Provisioner.FreePort(o.AppPort, exclude: pgPort);
            if (pgPort != o.PgPort) log.Info($"Port {o.PgPort} is in use by another program; the database will use port {pgPort}.");
            if (appPort != o.AppPort) log.Info($"Port {o.AppPort} is in use by another program; the web server will use port {appPort}.");
            state = new ProvisionState { SuperPassword = Provisioner.Secret(), AppPassword = Provisioner.Secret(), PgPort = pgPort, AppPort = appPort, Lan = o.Lan, CreatedAtUtc = DateTime.UtcNow };
            await WriteJsonAtomic(StateFile, JsonSerializer.SerializeToNode(state)!, keepPrevious: false);
        }
        else
        {
            if (!Provisioner.IsPortFree(state.PgPort)) { var p = Provisioner.FreePort(state.PgPort + 1, exclude: state.AppPort); log.Info($"Database port {state.PgPort} is now in use; using {p}."); state.PgPort = p; }
            if (!Provisioner.IsPortFree(state.AppPort)) { var p = Provisioner.FreePort(state.AppPort + 1, exclude: state.PgPort); log.Info($"Web port {state.AppPort} is now in use; using {p}."); state.AppPort = p; }
            state.Lan = o.Lan;
            await WriteJsonAtomic(StateFile, JsonSerializer.SerializeToNode(state)!, keepPrevious: false);
        }

        if (!hasCluster) await InitDbAsync(state.SuperPassword);
        var confPath = Path.Combine(o.PgData, "postgresql.conf");
        await File.WriteAllTextAsync(confPath, Provisioner.WithManagedConf(await File.ReadAllTextAsync(confPath), state.PgPort, PgLogDir));
        log.Info($"Database settings written (127.0.0.1:{state.PgPort}, server log folder {PgLogDir}).");

        var superCs = $"Host=127.0.0.1;Port={state.PgPort};Database=postgres;Username=postgres;Password={state.SuperPassword};Pooling=false;Timeout=10";
        if (o.UseServices)
        {
            await EnsureServicePermissionsAsync(o.PgData);
            await EnsureDbServiceAsync(o.PgData, reRegister: true);
            await StartDbServiceAndWaitAsync(o.PgData, state.PgPort, superCs, resumeMode: hasCluster);
        }
        else
        {
            // Development / Linux only: pg_ctl start, with its output going to a file (never to our pipes).
            await RunAsync(Exe("pg_ctl"), new[] { "start", "-D", o.PgData, "-w", "-t", "90", "-l", Path.Combine(PgLogDir, "pg_ctl-start.log") }, TimeSpan.FromSeconds(120), outputToFile: Path.Combine(PgLogDir, "pg_ctl-start.out"));
            await WaitForPostgresAsync(superCs, TimeSpan.FromSeconds(90), resumeMode: hasCluster);
        }

        try { await CreateRoleAndDatabaseAsync(superCs, state.AppPassword); }
        finally { if (!o.UseServices) await RunAsync(Exe("pg_ctl"), new[] { "stop", "-D", o.PgData, "-w", "-t", "60", "-m", "fast" }, TimeSpan.FromSeconds(90), throwOnError: false); }

        var cs = $"Host=127.0.0.1;Port={state.PgPort};Database={Provisioner.AppDatabase};Username={Provisioner.AppRole};Password={state.AppPassword}";
        var config = new JsonObject
        {
            ["ConnectionStrings"] = new JsonObject { ["Main"] = cs },
            ["Server"] = new JsonObject { ["Port"] = state.AppPort, ["LanEnabled"] = state.Lan },
            ["Database"] = new JsonObject { ["PgBin"] = o.PgBin, ["PgData"] = o.PgData, ["PgPort"] = state.PgPort, ["ServiceName"] = Provisioner.DbServiceName },
        };
        await WriteJsonAtomic(ConfigFile, config);
        // Superuser password kept for maintenance only (folder restricted to SYSTEM/Administrators).
        await File.WriteAllTextAsync(Path.Combine(ConfigDir, "postgres-superuser.txt"), state.SuperPassword);
        await WriteInstallerInfo(state.AppPort, state.Lan, state.PgPort, o.PgData);
        File.Delete(StateFile);
        File.Delete(StateFile + ".previous"); // written by 1.0.1 builds before this fix; contains passwords
        log.Info("Configuration written: config\\server.json.");

        if (!o.UseServices) return 0;
        return await EnsureAppServiceAsync(state.AppPort);
    }

    // ================================================================== PostgreSQL
    private async Task InitDbAsync(string superPassword)
    {
        Directory.CreateDirectory(o.PgData);
        if (OperatingSystem.IsWindows()) await GrantAsync(o.PgData, "(OI)(CI)F"); // before initdb, so every file inherits it
        var pwFile = Path.Combine(ConfigDir, ".initpw");
        await File.WriteAllTextAsync(pwFile, superPassword);
        try
        {
            log.Info("Initialising the database folder (initdb)...");
            await RunAsync(Exe("initdb"), new[] { "-D", o.PgData, "-U", "postgres", "-A", "scram-sha-256", $"--pwfile={pwFile}", "-E", "UTF8", "--locale=C" }, TimeSpan.FromMinutes(5));
        }
        finally { File.Delete(pwFile); }
        if (!File.Exists(Path.Combine(o.PgData, "PG_VERSION"))) throw new ProvisionException("initdb finished but the database folder was not created.");
    }

    private async Task WaitForPostgresAsync(string cs, TimeSpan timeout, bool resumeMode, Func<string?>? serviceProblem = null)
    {
        log.Info($"Waiting for the database to accept connections (up to {timeout.TotalSeconds:0} s)...");
        var sw = Stopwatch.StartNew();
        Exception? last = null;
        while (sw.Elapsed < timeout)
        {
            try
            {
                await using var c = new NpgsqlConnection(cs);
                await c.OpenAsync();
                log.Info($"Database is accepting connections ({sw.Elapsed.TotalSeconds:0.0} s).");
                return;
            }
            catch (PostgresException pe) when (pe.SqlState == "28P01")
            {
                if (resumeMode) throw new ResumeFailedException("the saved password does not match the database");
                throw new ProvisionException("The database rejected the generated password.");
            }
            catch (Exception ex) { last = ex; }
            if (serviceProblem?.Invoke() is string problem)
                throw new ProvisionException($"The database service stopped: {problem}\n{PostgresLogTail()}");
            await Task.Delay(1000);
        }
        throw new ProvisionException($"The database did not accept connections within {timeout.TotalSeconds:0} s ({last?.Message}).\n{PostgresLogTail()}");
    }

    private async Task CreateRoleAndDatabaseAsync(string superCs, string appPassword)
    {
        await using var c = new NpgsqlConnection(superCs);
        await c.OpenAsync();
        async Task<bool> Exists(string sql) { await using var q = new NpgsqlCommand(sql, c); return await q.ExecuteScalarAsync() is not null; }
        async Task Exec(string sql) { await using var q = new NpgsqlCommand(sql, c); await q.ExecuteNonQueryAsync(); }

        // Passwords are generated hex strings (no quotes), so literal SQL is safe here; CREATE ROLE does not accept parameters.
        if (await Exists($"SELECT 1 FROM pg_roles WHERE rolname = '{Provisioner.AppRole}'"))
            await Exec($"ALTER ROLE {Provisioner.AppRole} LOGIN CREATEDB PASSWORD '{appPassword}'");
        else
            await Exec($"CREATE ROLE {Provisioner.AppRole} LOGIN CREATEDB PASSWORD '{appPassword}'");
        if (!await Exists($"SELECT 1 FROM pg_database WHERE datname = '{Provisioner.AppDatabase}'"))
            await Exec($"CREATE DATABASE {Provisioner.AppDatabase} OWNER {Provisioner.AppRole} ENCODING 'UTF8' TEMPLATE template0");
        log.Info($"Application database '{Provisioner.AppDatabase}' and role '{Provisioner.AppRole}' are ready (empty; the schema is created by the web server on its first start).");
    }

    /// <summary>Stops a postgres.exe that an earlier attempt left running on OUR data folder (never any other PostgreSQL).</summary>
    private async Task StopOurPostgresAsync()
    {
        if (o.UseServices && ServiceStatus(Provisioner.DbServiceName) is { } st && st != ServiceControllerStatus.Stopped)
        {
            log.Info($"Stopping the service {Provisioner.DbServiceName} left by an earlier attempt...");
            StopService(Provisioner.DbServiceName, TimeSpan.FromSeconds(90));
        }
        var pidFile = Path.Combine(o.PgData, "postmaster.pid");
        if (!File.Exists(pidFile)) return;
        log.Info("A database server from an earlier attempt may still be running on this data folder; stopping it.");
        await RunAsync(Exe("pg_ctl"), new[] { "stop", "-D", o.PgData, "-w", "-t", "60", "-m", "fast" }, TimeSpan.FromSeconds(90), throwOnError: false);
        try
        {
            var first = File.Exists(pidFile) ? (await File.ReadAllLinesAsync(pidFile)).FirstOrDefault() : null;
            if (int.TryParse(first, out var pid))
            {
                using var p = Process.GetProcessById(pid);
                var path = p.MainModule?.FileName ?? "";
                if (path.StartsWith(o.PgBin, StringComparison.OrdinalIgnoreCase))
                {
                    log.Warn($"Ending the leftover database process {pid} ({path}).");
                    p.Kill(entireProcessTree: true);
                    p.WaitForExit(15000);
                }
            }
        }
        catch (ArgumentException) { /* process no longer exists */ }
        catch (Exception ex) { log.Warn("Could not check the leftover database process: " + ex.Message); }
    }

    private void MoveAside(string dir)
    {
        if (!Directory.Exists(dir)) return;
        var target = $"{dir}.incomplete-{DateTime.Now:yyyyMMdd-HHmmss}";
        for (var i = 0; ; i++)
        {
            try { Directory.Move(dir, target); break; }
            catch (IOException) when (i < 10) { Thread.Sleep(2000); } // files may still be closing
        }
        log.Warn($"Moved the unfinished database folder to {target} (kept, not deleted; it contains no business data and can be removed later).");
    }

    private async Task<ProvisionState?> LoadStateAsync()
    {
        if (!File.Exists(StateFile)) return null;
        try { return JsonSerializer.Deserialize<ProvisionState>(await File.ReadAllTextAsync(StateFile)); }
        catch (Exception ex) { log.Warn("The saved setup state could not be read: " + ex.Message); return null; }
    }

    private string PostgresLogTail()
    {
        try
        {
            var f = new DirectoryInfo(PgLogDir).GetFiles("*.log").OrderByDescending(x => x.LastWriteTimeUtc).FirstOrDefault();
            if (f is null) return "(No database server log was written. On Windows, see Event Viewer > Windows Logs > Application, source 'PostgreSQL'.)";
            using var fs = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var text = new StreamReader(fs).ReadToEnd().Split('\n');
            return $"Last lines of {f.FullName}:\n" + string.Join('\n', text.TakeLast(25));
        }
        catch (Exception ex) { return "(Cannot read the database server log: " + ex.Message + ")"; }
    }

    // ================================================================== Windows services
    private async Task EnsureDbServiceAsync(string pgData, bool reRegister)
    {
        var exists = ServiceStatus(Provisioner.DbServiceName) is not null;
        if (exists && !reRegister) { log.Info($"Service {Provisioner.DbServiceName} is registered."); return; }
        if (exists)
        {
            StopService(Provisioner.DbServiceName, TimeSpan.FromSeconds(90));
            await RunAsync(Exe("pg_ctl"), new[] { "unregister", "-N", Provisioner.DbServiceName }, TimeSpan.FromSeconds(60), throwOnError: false);
            await WaitServiceGoneAsync(Provisioner.DbServiceName);
        }
        log.Info($"Registering the database service {Provisioner.DbServiceName} (NT AUTHORITY\\NetworkService, automatic start)...");
        await RunAsync(Exe("pg_ctl"), new[] { "register", "-N", Provisioner.DbServiceName, "-D", pgData, "-S", "auto", "-U", @"NT AUTHORITY\NetworkService", "-t", "120" }, TimeSpan.FromSeconds(60));
        await RunAsync("sc.exe", new[] { "description", Provisioner.DbServiceName, "Private PostgreSQL database for Smart Business Hub Web Pro (127.0.0.1 only)." }, TimeSpan.FromSeconds(30), throwOnError: false);
        await RunAsync("sc.exe", new[] { "failure", Provisioner.DbServiceName, "reset=", "86400", "actions=", "restart/5000/restart/15000/restart/60000" }, TimeSpan.FromSeconds(30), throwOnError: false);
    }

    private async Task StartDbServiceAndWaitAsync(string pgData, int pgPort, string cs, bool resumeMode = false)
    {
        if (ServiceStatus(Provisioner.DbServiceName) != ServiceControllerStatus.Running && !Provisioner.IsPortFree(pgPort))
            throw new ProvisionException($"Database port {pgPort} is used by another program. Close that program, or free the port, then run setup again.");
        log.Info($"Starting the database service {Provisioner.DbServiceName}...");
        try { StartService(Provisioner.DbServiceName, TimeSpan.FromSeconds(150)); }
        catch (Exception ex) { throw new ProvisionException($"The database service did not start: {ex.Message}\n{PostgresLogTail()}"); }
        await WaitForPostgresAsync(cs, TimeSpan.FromSeconds(90), resumeMode,
            () => ServiceStatus(Provisioner.DbServiceName) == ServiceControllerStatus.Stopped ? "service status is Stopped" : null);
    }

    private async Task<int> EnsureAppServiceAsync(int appPort)
    {
        if (string.IsNullOrEmpty(o.AppExe) || !File.Exists(o.AppExe)) throw new ProvisionException("Cannot locate SmartBusinessHub.Api.exe to register the web server service.");
        var binPath = $"\"{o.AppExe}\"";
        if (ServiceStatus(Provisioner.AppServiceName) is null)
        {
            log.Info($"Registering the web server service {Provisioner.AppServiceName}...");
            await RunAsync("sc.exe", new[] { "create", Provisioner.AppServiceName, "binPath=", binPath, "start=", "delayed-auto",
                "depend=", Provisioner.DbServiceName, "DisplayName=", "Smart Business Hub Web Pro" }, TimeSpan.FromSeconds(30));
        }
        else
        {
            log.Info($"Updating the web server service {Provisioner.AppServiceName}...");
            await RunAsync("sc.exe", new[] { "config", Provisioner.AppServiceName, "binPath=", binPath, "start=", "delayed-auto", "depend=", Provisioner.DbServiceName }, TimeSpan.FromSeconds(30));
        }
        await RunAsync("sc.exe", new[] { "description", Provisioner.AppServiceName, "Smart Business Hub Web Pro web server (POS, inventory, accounting)." }, TimeSpan.FromSeconds(30), throwOnError: false);
        await RunAsync("sc.exe", new[] { "failure", Provisioner.AppServiceName, "reset=", "86400", "actions=", "restart/5000/restart/15000/restart/60000" }, TimeSpan.FromSeconds(30), throwOnError: false);
        await RunAsync("sc.exe", new[] { "failureflag", Provisioner.AppServiceName, "1" }, TimeSpan.FromSeconds(30), throwOnError: false);

        if (ServiceStatus(Provisioner.AppServiceName) == ServiceControllerStatus.Running) StopService(Provisioner.AppServiceName, TimeSpan.FromSeconds(90));
        log.Info($"Starting the web server service {Provisioner.AppServiceName}...");
        try { StartService(Provisioner.AppServiceName, TimeSpan.FromSeconds(120)); }
        catch (Exception ex)
        {
            log.Warn($"The web server service did not start: {ex.Message}\n{ServerLogTail()}");
            return 2;
        }

        // First start creates the database schema (migrations), so allow some time.
        log.Info($"Waiting for http://127.0.0.1:{appPort}/api/health (up to {o.HealthTimeout.TotalSeconds:0} s)...");
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        var sw = Stopwatch.StartNew();
        string? last = null;
        while (sw.Elapsed < o.HealthTimeout)
        {
            try
            {
                using var res = await http.GetAsync($"http://127.0.0.1:{appPort}/api/health");
                last = $"HTTP {(int)res.StatusCode}: {await res.Content.ReadAsStringAsync()}";
                if (res.IsSuccessStatusCode) { log.Info($"Web server is running: {last} ({sw.Elapsed.TotalSeconds:0} s)."); return 0; }
            }
            catch (Exception ex) { last = ex.Message; }
            if (ServiceStatus(Provisioner.AppServiceName) == ServiceControllerStatus.Stopped)
            {
                log.Warn($"The web server service stopped during startup.\n{ServerLogTail()}");
                return 2;
            }
            await Task.Delay(2000);
        }
        log.Warn($"The web server did not answer within {o.HealthTimeout.TotalSeconds:0} s (last result: {last}). It keeps starting in the background; check the Server Manager.\n{ServerLogTail()}");
        return 2;
    }

    private string ServerLogTail()
    {
        try
        {
            var f = new DirectoryInfo(Path.Combine(o.DataRoot, "logs")).GetFiles("server-*.log").OrderByDescending(x => x.LastWriteTimeUtc).FirstOrDefault();
            if (f is null) return "(No web server log was written. See Event Viewer > Windows Logs > Application, source '.NET Runtime' or 'SBHWebPro'.)";
            using var fs = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return $"Last lines of {f.FullName}:\n" + string.Join('\n', new StreamReader(fs).ReadToEnd().Split('\n').TakeLast(25));
        }
        catch (Exception ex) { return "(Cannot read the web server log: " + ex.Message + ")"; }
    }

    private async Task RemoveOurServicesAsync()
    {
        // Only during a NEW installation (no server.json): services from an unfinished attempt are re-created cleanly.
        if (ServiceStatus(Provisioner.AppServiceName) is not null)
        {
            log.Info($"Removing the service {Provisioner.AppServiceName} left by an earlier attempt (it is created again).");
            StopService(Provisioner.AppServiceName, TimeSpan.FromSeconds(90));
            await RunAsync("sc.exe", new[] { "delete", Provisioner.AppServiceName }, TimeSpan.FromSeconds(30), throwOnError: false);
            await WaitServiceGoneAsync(Provisioner.AppServiceName);
        }
        if (ServiceStatus(Provisioner.DbServiceName) is not null)
        {
            log.Info($"Removing the service {Provisioner.DbServiceName} left by an earlier attempt (it is created again).");
            StopService(Provisioner.DbServiceName, TimeSpan.FromSeconds(90));
            await RunAsync("sc.exe", new[] { "delete", Provisioner.DbServiceName }, TimeSpan.FromSeconds(30), throwOnError: false);
            await WaitServiceGoneAsync(Provisioner.DbServiceName);
        }
    }

    private async Task WaitServiceGoneAsync(string name)
    {
        for (var i = 0; i < 30 && ServiceStatus(name) is not null; i++) await Task.Delay(1000);
        if (ServiceStatus(name) is not null)
            throw new ProvisionException($"The old service {name} is marked for deletion but still exists. Close the Services window (services.msc) and the Server Manager, then run setup again (or restart Windows).");
    }

    private static ServiceControllerStatus? ServiceStatus(string name)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try { using var sc = new ServiceController(name); return sc.Status; }
        catch (InvalidOperationException) { return null; }
    }

    private static void StartService(string name, TimeSpan timeout)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var sc = new ServiceController(name);
        if (sc.Status == ServiceControllerStatus.Running) return;
        if (sc.Status == ServiceControllerStatus.StopPending) sc.WaitForStatus(ServiceControllerStatus.Stopped, timeout);
        if (sc.Status != ServiceControllerStatus.StartPending) sc.Start();
        sc.WaitForStatus(ServiceControllerStatus.Running, timeout);
    }

    private static void StopService(string name, TimeSpan timeout)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            using var sc = new ServiceController(name);
            if (sc.Status == ServiceControllerStatus.Stopped) return;
            if (sc.Status == ServiceControllerStatus.StartPending) sc.WaitForStatus(ServiceControllerStatus.Running, timeout);
            if (sc.Status != ServiceControllerStatus.StopPending) sc.Stop();
            sc.WaitForStatus(ServiceControllerStatus.Stopped, timeout);
        }
        catch (InvalidOperationException) { /* not installed */ }
    }

    // ================================================================== permissions (Windows)
    private void SecureDataRoot()
    {
        if (!OperatingSystem.IsWindows()) return;
        SecureDirectory(o.DataRoot);
        log.Info("Data folder access restricted to SYSTEM, Administrators and the installing user.");
    }

    [SupportedOSPlatform("windows")]
    private static void SecureDirectory(string dir)
    {
        var sec = new DirectorySecurity();
        sec.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        void Allow(IdentityReference id) => sec.AddAccessRule(new FileSystemAccessRule(id, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        Allow(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null));
        Allow(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
        if (WindowsIdentity.GetCurrent().User is { } me) Allow(me);
        new DirectoryInfo(dir).SetAccessControl(sec);
    }

    /// <summary>The database service runs as NT AUTHORITY\NetworkService (S-1-5-20), like the standard PostgreSQL Windows installer.</summary>
    private async Task EnsureServicePermissionsAsync(string pgData)
    {
        if (!OperatingSystem.IsWindows()) return;
        await GrantAsync(o.DataRoot, "(RX)", recursive: false);                    // this folder only (to reach pgdata and logs)
        await GrantAsync(Path.Combine(o.DataRoot, "logs"), "(RX)", recursive: false);
        await GrantAsync(PgLogDir, "(OI)(CI)M");
        await GrantAsync(pgData, "(OI)(CI)F");
    }

    private Task GrantAsync(string path, string rights, bool recursive = true)
    {
        var args = new List<string> { path, "/grant", $"*S-1-5-20:{rights}", "/C", "/Q" };
        if (recursive) args.Add("/T");
        return RunAsync("icacls.exe", args, TimeSpan.FromMinutes(5));
    }

    // ================================================================== files
    private async Task WriteInstallerInfo(int appPort, bool lan, int pgPort, string pgData)
    {
        await File.WriteAllTextAsync(Path.Combine(ConfigDir, "installer.ini"),
            $"[server]\r\nport={appPort}\r\nlan={(lan ? 1 : 0)}\r\n[database]\r\nport={pgPort}\r\nservice={Provisioner.DbServiceName}\r\npgdata={pgData}\r\npgbin={o.PgBin}\r\n");
    }

    private static async Task WriteJsonAtomic(string path, JsonNode node, bool keepPrevious = true)
    {
        var tmp = path + ".tmp";
        await File.WriteAllTextAsync(tmp, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        if (keepPrevious && File.Exists(path)) File.Copy(path, path + ".previous", overwrite: true);
        File.Move(tmp, path, overwrite: true);
    }

    // ================================================================== processes
    /// <summary>
    /// Runs a short-lived tool with a hard timeout. Output is read asynchronously and, after the process exits, waited for at most
    /// a few seconds, so a grandchild that inherited the output handles can never block setup again.
    /// </summary>
    internal async Task RunAsync(string file, IEnumerable<string> args, TimeSpan timeout, bool throwOnError = true, string? outputToFile = null)
    {
        var argList = args.ToList();
        log.Info($"> {Path.GetFileName(file)} {string.Join(' ', argList.Select(a => a.StartsWith("--pwfile=") ? "--pwfile=<file>" : a.Contains(' ') ? $"\"{a}\"" : a))}");
        var psi = new ProcessStartInfo(file) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        foreach (var a in argList) psi.ArgumentList.Add(a);
        using var p = new Process { StartInfo = psi };
        var output = new StringBuilder();
        p.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.AppendLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.AppendLine(e.Data); };
        try { p.Start(); }
        catch (Exception ex) { throw new ProvisionException($"Cannot start {file}: {ex.Message}"); }
        p.StandardInput.Close();
        p.BeginOutputReadLine(); p.BeginErrorReadLine();

        // Wait on the process handle only. (Process.WaitForExitAsync/WaitForExit() also wait for the redirected streams to reach
        // end-of-file, which never happens while a detached grandchild such as postgres.exe still holds the inherited pipe.)
        var sw = Stopwatch.StartNew();
        while (!p.HasExited && sw.Elapsed < timeout) await Task.Delay(200);
        if (!p.HasExited)
        {
            try { p.Kill(entireProcessTree: true); } catch { /* already gone */ }
            log.Error($"{Path.GetFileName(file)} did not finish within {timeout.TotalSeconds:0} s and was stopped.");
            lock (output) LogOutput(output.ToString());
            throw new ProvisionException($"{Path.GetFileName(file)} timed out after {timeout.TotalSeconds:0} s.");
        }
        // Give the output readers a short, bounded time to collect the last lines.
        await Task.Run(() => p.WaitForExit(5000));
        string text; lock (output) text = output.ToString();
        LogOutput(text);
        if (outputToFile is not null) { try { await File.WriteAllTextAsync(outputToFile, text); } catch { /* optional */ } }
        if (p.ExitCode != 0)
        {
            var msg = $"{Path.GetFileName(file)} failed with exit code {p.ExitCode}.";
            if (throwOnError) throw new ProvisionException(msg + (text.Length > 0 ? "\n" + text.Trim() : ""));
            log.Warn(msg);
        }
    }

    private void LogOutput(string text)
    {
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries)) log.Info("  " + line.TrimEnd('\r'));
    }

    private sealed class ResumeFailedException(string message) : Exception(message);
}
