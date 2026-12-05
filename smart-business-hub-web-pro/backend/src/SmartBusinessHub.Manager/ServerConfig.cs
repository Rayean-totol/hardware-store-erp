using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SmartBusinessHub.Manager;

/// <summary>
/// Reads and edits the installation's config/server.json (written by the installer's provisioning step).
/// Only the Server:Port and Server:LanEnabled values are changed by the panel; every other value is preserved.
/// </summary>
public sealed class ServerConfig
{
    public const string AppServiceName = "SBHWebPro";
    public const string DefaultDbServiceName = "SBHWebProDB";
    public const string FirewallRuleName = "Smart Business Hub Web Pro";

    public string DataRoot { get; }
    public string ConfigFile => Path.Combine(DataRoot, "config", "server.json");
    public string LogsDir => Path.Combine(DataRoot, "logs");
    public string BackupsDir => Path.Combine(DataRoot, "backups");

    public int Port { get; private set; } = 5080;
    public bool LanEnabled { get; private set; }
    public int? HttpsPort { get; private set; }
    public string DbServiceName { get; private set; } = DefaultDbServiceName;
    public bool Exists { get; private set; }

    public ServerConfig(string dataRoot) { DataRoot = dataRoot; Reload(); }

    public static string ResolveDataRoot(string[] args)
    {
        var i = Array.IndexOf(args, "--data-root");
        if (i >= 0 && i + 1 < args.Length) return args[i + 1];
        return Environment.GetEnvironmentVariable("SBH_DATA_ROOT")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SmartBusinessHubWebPro");
    }

    public void Reload()
    {
        Exists = File.Exists(ConfigFile);
        if (!Exists) return;
        var root = JsonNode.Parse(File.ReadAllText(ConfigFile)) as JsonObject ?? new JsonObject();
        var server = root["Server"] as JsonObject;
        Port = server?["Port"]?.GetValue<int>() ?? 5080;
        LanEnabled = server?["LanEnabled"]?.GetValue<bool>() ?? false;
        HttpsPort = server?["HttpsPort"]?.GetValue<int?>();
        DbServiceName = root["Database"]?["ServiceName"]?.GetValue<string>() ?? DefaultDbServiceName;
    }

    /// <summary>Writes the new port/LAN values, keeping all other settings. The file is replaced atomically and a copy of the previous one is kept.</summary>
    public void Save(int port, bool lan)
    {
        var root = JsonNode.Parse(File.ReadAllText(ConfigFile)) as JsonObject ?? throw new InvalidOperationException("server.json is not valid JSON.");
        if (root["Server"] is not JsonObject server) { server = new JsonObject(); root["Server"] = server; }
        server["Port"] = port;
        server["LanEnabled"] = lan;
        var tmp = ConfigFile + ".tmp";
        File.WriteAllText(tmp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Copy(ConfigFile, ConfigFile + ".previous", overwrite: true);
        File.Move(tmp, ConfigFile, overwrite: true);
        Reload();
    }

    public static bool IsPortInUse(int port) =>
        IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port);

    /// <summary>Private IPv4 addresses of active network adapters (the addresses phones/PCs on the same network use).</summary>
    public static IReadOnlyList<string> LanAddresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !a.Address.ToString().StartsWith("169.254."))
            .Select(a => a.Address.ToString())
            .Distinct()
            .ToList();

    public IReadOnlyList<string> Urls()
    {
        var list = new List<string> { $"http://localhost:{Port}" };
        if (HttpsPort is int hp) list.Add($"https://localhost:{hp}");
        if (LanEnabled)
            foreach (var ip in LanAddresses())
            {
                list.Add($"http://{ip}:{Port}");
                if (HttpsPort is int h) list.Add($"https://{ip}:{h}");
            }
        return list;
    }
}
