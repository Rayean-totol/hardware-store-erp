using System.Diagnostics;
using System.ServiceProcess;
using System.Text;

namespace SmartBusinessHub.Manager;

/// <summary>Windows service control and firewall rule management (requires administrator rights; the panel's manifest requests them).</summary>
public static class SystemOps
{
    public static ServiceControllerStatus? Status(string name)
    {
        try { using var sc = new ServiceController(name); return sc.Status; }
        catch (InvalidOperationException) { return null; } // service not installed
    }

    public static void Start(string name, TimeSpan timeout)
    {
        using var sc = new ServiceController(name);
        sc.Refresh();
        if (sc.Status == ServiceControllerStatus.Running) return;
        if (sc.Status is ServiceControllerStatus.StopPending) sc.WaitForStatus(ServiceControllerStatus.Stopped, timeout);
        sc.Start();
        sc.WaitForStatus(ServiceControllerStatus.Running, timeout);
    }

    public static void Stop(string name, TimeSpan timeout)
    {
        using var sc = new ServiceController(name);
        sc.Refresh();
        if (sc.Status == ServiceControllerStatus.Stopped) return;
        if (sc.Status is ServiceControllerStatus.StartPending) sc.WaitForStatus(ServiceControllerStatus.Running, timeout);
        sc.Stop();
        sc.WaitForStatus(ServiceControllerStatus.Stopped, timeout);
    }

    /// <summary>
    /// Replaces the inbound firewall rule for the web server. The rule only applies to Private and Domain networks,
    /// never Public ones. With LAN access off the rule is removed. The PostgreSQL port is never opened.
    /// </summary>
    public static string UpdateFirewall(bool lan, int port, int? httpsPort)
    {
        var log = new StringBuilder();
        log.AppendLine(Netsh($"advfirewall firewall delete rule name=\"{ServerConfig.FirewallRuleName}\"", ignoreFailure: true));
        if (lan)
        {
            var ports = httpsPort is int hp ? $"{port},{hp}" : port.ToString();
            log.AppendLine(Netsh($"advfirewall firewall add rule name=\"{ServerConfig.FirewallRuleName}\" dir=in action=allow protocol=TCP localport={ports} profile=private,domain"));
        }
        return log.ToString().Trim();
    }

    private static string Netsh(string args, bool ignoreFailure = false)
    {
        var psi = new ProcessStartInfo("netsh.exe", args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Cannot start netsh.");
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0 && !ignoreFailure) throw new InvalidOperationException("Firewall update failed: " + output.Trim());
        return output.Trim();
    }

    /// <summary>Points the installer's browser shortcuts (Start menu and desktop) at the new port.</summary>
    public static void UpdateShortcuts(int port)
    {
        const string name = "Smart Business Hub Web Pro.url";
        var files = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Smart Business Hub Web Pro", name),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), name),
        };
        foreach (var f in files.Where(File.Exists))
            File.WriteAllText(f, $"[InternetShortcut]\r\nURL=http://localhost:{port}/\r\n");
    }

    public static void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    public static void OpenFolder(string path) { Directory.CreateDirectory(path); Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true }); }

    /// <summary>Last lines of a log file that the server may still be writing to.</summary>
    public static string Tail(string file, int lines)
    {
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        const int max = 256 * 1024;
        if (fs.Length > max) fs.Seek(-max, SeekOrigin.End);
        using var sr = new StreamReader(fs, Encoding.UTF8);
        var all = sr.ReadToEnd().Split('\n');
        return string.Join(Environment.NewLine, all.Skip(Math.Max(0, all.Length - lines)).Select(l => l.TrimEnd('\r')));
    }
}
