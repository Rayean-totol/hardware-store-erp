using System.Diagnostics;
using System.Security.Cryptography;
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
                return 0;
            }
            var exe = OperatingSystem.IsWindows() ? ".exe" : "";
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
            Console.WriteLine("Provisioning complete.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Provisioning failed: " + ex.Message);
            return 1;
        }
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
