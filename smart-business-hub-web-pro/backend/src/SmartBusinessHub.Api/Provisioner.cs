using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using Npgsql;

namespace SmartBusinessHub.Api;

/// <summary>
/// First-time setup of the PRIVATE PostgreSQL instance used only by this application (called by the installer):
///   SmartBusinessHub.Api.exe provision --pg-bin DIR --pg-data DIR --data-root DIR [--pg-port 5544] [--app-port 5080] [--lan]
/// It never touches any other PostgreSQL installation: it uses its own data directory, its own port and binds to 127.0.0.1.
/// If the instance or configuration already exists (upgrade), it changes nothing.
/// </summary>
public static class Provisioner
{
    public static async Task<int> RunAsync(string[] args)
    {
        string Arg(string name, string? def = null)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : def ?? throw new ArgumentException($"Missing {name}");
        }
        try
        {
            var pgBin = Arg("--pg-bin"); var pgData = Arg("--pg-data"); var dataRoot = Arg("--data-root");
            var pgPort = int.Parse(Arg("--pg-port", "5544")); var appPort = int.Parse(Arg("--app-port", "5080")); var lan = args.Contains("--lan");
            var configDir = Directory.CreateDirectory(Path.Combine(dataRoot, "config")).FullName;
            var configFile = Path.Combine(configDir, "server.json");
            if (File.Exists(configFile))
            {
                Console.WriteLine("Existing configuration found; keeping it (upgrade). No database changes made.");
                await WriteInstallerInfo(configDir, configFile);
                return 0;
            }
            // Fresh install: never collide with another program (for example an existing PostgreSQL on 5432/5544 or a web server).
            var requestedPg = pgPort; var requestedApp = appPort;
            pgPort = FreePort(pgPort); appPort = FreePort(appPort, exclude: pgPort);
            if (pgPort != requestedPg) Console.WriteLine($"Port {requestedPg} is in use; the database will use port {pgPort}.");
            if (appPort != requestedApp) Console.WriteLine($"Port {requestedApp} is in use; the web server will use port {appPort}.");
            var exe = OperatingSystem.IsWindows() ? ".exe" : "";
            // Business data, uploads, the owner's locker, secrets and the database files: SYSTEM, Administrators and the installing
            // user only. The installing user is kept because initdb/pg_ctl drop administrator rights (restricted token) on Windows.
            if (OperatingSystem.IsWindows()) SecureDirectory(Directory.CreateDirectory(dataRoot).FullName);
            var superPw = Secret(); var appPw = Secret();

            if (!File.Exists(Path.Combine(pgData, "PG_VERSION")))
            {
                if (Directory.Exists(pgData) && Directory.EnumerateFileSystemEntries(pgData).Any())
                    throw new InvalidOperationException($"{pgData} is not empty and is not a PostgreSQL data folder. Refusing to touch it.");
                Directory.CreateDirectory(pgData);
                var pwFile = Path.Combine(configDir, ".initpw");
                await File.WriteAllTextAsync(pwFile, superPw);
                try
                {
                    await Run(Path.Combine(pgBin, "initdb" + exe), $"-D \"{pgData}\" -U postgres -A scram-sha-256 --pwfile=\"{pwFile}\" -E UTF8 --locale=C");
                }
                finally { File.Delete(pwFile); }
                await File.AppendAllTextAsync(Path.Combine(pgData, "postgresql.conf"),
                    $"\n# Smart Business Hub Web Pro\nlisten_addresses = '127.0.0.1'\nport = {pgPort}\nmax_connections = 100\n");
            }
            else throw new InvalidOperationException("A PostgreSQL data folder exists but no application configuration was found. Restore config/server.json from a backup or contact support; nothing was changed.");

            var log = Path.Combine(dataRoot, "logs", "postgres-provision.log");
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            await Run(Path.Combine(pgBin, "pg_ctl" + exe), $"start -D \"{pgData}\" -w -t 60 -l \"{log}\"");
            try
            {
                var adminCs = $"Host=127.0.0.1;Port={pgPort};Database=postgres;Username=postgres;Password={superPw};Pooling=false";
                await using var c = new NpgsqlConnection(adminCs);
                await c.OpenAsync();
                foreach (var sql in new[]
                {
                    $"CREATE ROLE sbh_app LOGIN CREATEDB PASSWORD '{appPw}'",
                    "CREATE DATABASE sbh_webpro OWNER sbh_app ENCODING 'UTF8' TEMPLATE template0",
                })
                { await using var cmd = new NpgsqlCommand(sql, c); await cmd.ExecuteNonQueryAsync(); }
            }
            finally { await Run(Path.Combine(pgBin, "pg_ctl" + exe), $"stop -D \"{pgData}\" -w -m fast"); }

            var config = new
            {
                ConnectionStrings = new { Main = $"Host=127.0.0.1;Port={pgPort};Database=sbh_webpro;Username=sbh_app;Password={appPw}" },
                Server = new { Port = appPort, LanEnabled = lan },
                Database = new { PgBin = pgBin, PgData = pgData, PgPort = pgPort, ServiceName = "SBHWebProDB" },
            };
            await File.WriteAllTextAsync(configFile, JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true }));
            // Superuser password kept for maintenance only (folder is restricted to Administrators/SYSTEM by the installer).
            await File.WriteAllTextAsync(Path.Combine(configDir, "postgres-superuser.txt"), superPw);
            await WriteInstallerInfo(configDir, configFile);
            Console.WriteLine("Provisioning complete.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Provisioning failed: " + ex.Message);
            return 1;
        }
    }

    /// <summary>Plain INI summary read by the Windows installer (ports, LAN flag, service name). Contains no secrets.</summary>
    private static async Task WriteInstallerInfo(string configDir, string configFile)
    {
        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(configFile));
        var r = doc.RootElement;
        int Int(string a, string b, int d) => r.TryGetProperty(a, out var o) && o.TryGetProperty(b, out var v) && v.TryGetInt32(out var i) ? i : d;
        var lan = r.TryGetProperty("Server", out var s) && s.TryGetProperty("LanEnabled", out var l) && l.ValueKind == JsonValueKind.True;
        var svc = r.TryGetProperty("Database", out var dbo) && dbo.TryGetProperty("ServiceName", out var sn) ? sn.GetString() : "SBHWebProDB";
        var pgData = r.TryGetProperty("Database", out var d2) && d2.TryGetProperty("PgData", out var pd) ? pd.GetString() : "";
        var pgBin = r.TryGetProperty("Database", out var d3) && d3.TryGetProperty("PgBin", out var pb) ? pb.GetString() : "";
        await File.WriteAllTextAsync(Path.Combine(configDir, "installer.ini"),
            $"[server]\r\nport={Int("Server", "Port", 5080)}\r\nlan={(lan ? 1 : 0)}\r\n[database]\r\nport={Int("Database", "PgPort", 5544)}\r\nservice={svc}\r\npgdata={pgData}\r\npgbin={pgBin}\r\n");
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

    /// <summary>First free TCP port at or after <paramref name="start"/> (checked on all interfaces).</summary>
    public static int FreePort(int start, int exclude = -1)
    {
        for (var p = start; p < start + 100 && p <= 65535; p++)
        {
            if (p == exclude) continue;
            try
            {
                var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Any, p);
                l.Start(); l.Stop();
                var l2 = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, p);
                l2.Start(); l2.Stop();
                return p;
            }
            catch (System.Net.Sockets.SocketException) { /* in use */ }
        }
        throw new InvalidOperationException($"No free TCP port found between {start} and {start + 99}.");
    }

    private static string Secret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

    private static async Task Run(string file, string args)
    {
        var psi = new ProcessStartInfo(file, args) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Cannot start " + file);
        var outTask = p.StandardOutput.ReadToEndAsync(); var errTask = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        var output = await outTask + await errTask;
        Console.WriteLine(output);
        if (p.ExitCode != 0) throw new InvalidOperationException($"{Path.GetFileName(file)} failed ({p.ExitCode}): {output}");
    }
}
