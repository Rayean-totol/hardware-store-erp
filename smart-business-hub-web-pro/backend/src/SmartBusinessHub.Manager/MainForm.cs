using System.Drawing;
using System.ServiceProcess;
using System.Text.Json;
using System.Windows.Forms;
using QRCoder;

namespace SmartBusinessHub.Manager;

/// <summary>Smart Business Hub Web Pro: server management panel.</summary>
public sealed class MainForm : Form
{
    private readonly ServerConfig cfg;
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(3) };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 5000 };
    private bool busy;

    private readonly Label appStatus = new() { AutoSize = true, Font = new Font(SystemFonts.DefaultFont.FontFamily, 11, FontStyle.Bold) };
    private readonly Label dbStatus = new() { AutoSize = true };
    private readonly Label health = new() { AutoSize = true };
    private readonly Label license = new() { AutoSize = true };
    private readonly Label backup = new() { AutoSize = true, MaximumSize = new Size(560, 0) };
    private readonly Label message = new() { AutoSize = true, ForeColor = Color.DarkRed, MaximumSize = new Size(900, 0) };
    private readonly Button btnStart = new() { Text = "Start", AutoSize = true };
    private readonly Button btnStop = new() { Text = "Stop", AutoSize = true };
    private readonly Button btnRestart = new() { Text = "Restart", AutoSize = true };
    private readonly Button btnOpen = new() { Text = "Open in browser", AutoSize = true };
    private readonly ListBox urls = new() { Width = 330, Height = 110, IntegralHeight = false };
    private readonly Button btnCopy = new() { Text = "Copy address", AutoSize = true };
    private readonly PictureBox qr = new() { Width = 180, Height = 180, SizeMode = PictureBoxSizeMode.Zoom, BorderStyle = BorderStyle.FixedSingle };
    private readonly NumericUpDown port = new() { Minimum = 1024, Maximum = 65535, Width = 90 };
    private readonly CheckBox lan = new() { Text = "Allow access from other devices on this network (LAN)", AutoSize = true };
    private readonly Button btnSave = new() { Text = "Save and restart server", AutoSize = true };
    private readonly TextBox logs = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill, Font = new Font(FontFamily.GenericMonospace, 8.5f) };

    public MainForm(ServerConfig cfg)
    {
        this.cfg = cfg;
        Text = "Smart Business Hub Web Pro: Server Manager";
        Width = 980; Height = 760; StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 9.5f);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { /* default icon */ }

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, Padding = new Padding(10) };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(root);

        // --- status
        var status = Group("Server status", out var sp);
        sp.Controls.Add(appStatus); sp.Controls.Add(dbStatus); sp.Controls.Add(health); sp.Controls.Add(license);
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        buttons.Controls.AddRange(new Control[] { btnStart, btnStop, btnRestart, btnOpen });
        sp.Controls.Add(buttons); sp.Controls.Add(message);
        root.Controls.Add(status, 0, 0);

        // --- addresses + QR
        var addr = Group("Addresses (open one in a browser on a phone, tablet or PC)", out var ap);
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        var left = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        left.Controls.Add(urls); left.Controls.Add(btnCopy);
        left.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(330, 0), ForeColor = Color.DimGray, Text = "Scan the QR code with a phone on the same Wi-Fi network to open the selected address." });
        row.Controls.Add(left); row.Controls.Add(qr);
        ap.Controls.Add(row);
        root.Controls.Add(addr, 1, 0);

        // --- settings
        var settings = Group("Network settings", out var setp);
        var portRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        portRow.Controls.Add(new Label { Text = "Web server port:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
        portRow.Controls.Add(port);
        setp.Controls.Add(portRow); setp.Controls.Add(lan);
        setp.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(440, 0), ForeColor = Color.DimGray,
            Text = "LAN access opens the web port in Windows Firewall for Private and Domain networks only. The database is never exposed; it listens on this computer only." });
        setp.Controls.Add(btnSave);
        root.Controls.Add(settings, 0, 1);

        // --- backup
        var bk = Group("Backups and data", out var bp);
        bp.Controls.Add(backup);
        var bkButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        var openBackups = new Button { Text = "Open backups folder", AutoSize = true };
        var openData = new Button { Text = "Open data folder", AutoSize = true };
        openBackups.Click += (_, _) => SafeRun(() => SystemOps.OpenFolder(cfg.BackupsDir));
        openData.Click += (_, _) => SafeRun(() => SystemOps.OpenFolder(cfg.DataRoot));
        bkButtons.Controls.AddRange(new Control[] { openBackups, openData });
        bp.Controls.Add(bkButtons);
        bp.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(440, 0), ForeColor = Color.DimGray,
            Text = "Create and restore backups from the web app: Administration > Backup and restore (owner/administrator)." });
        root.Controls.Add(bk, 1, 1);

        // --- logs
        var lg = new GroupBox { Text = "Server log (latest)", Dock = DockStyle.Fill, Padding = new Padding(8) };
        var lgBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        var refreshLogs = new Button { Text = "Refresh log", AutoSize = true };
        var openLogs = new Button { Text = "Open logs folder", AutoSize = true };
        refreshLogs.Click += (_, _) => LoadLogs();
        openLogs.Click += (_, _) => SafeRun(() => SystemOps.OpenFolder(cfg.LogsDir));
        lgBar.Controls.AddRange(new Control[] { refreshLogs, openLogs });
        lg.Controls.Add(logs); lg.Controls.Add(lgBar);
        root.Controls.Add(lg, 0, 2); root.SetColumnSpan(lg, 2);

        btnStart.Click += async (_, _) => await ServiceAction("Starting", () =>
        {
            if (SystemOps.Status(cfg.DbServiceName) is not null) SystemOps.Start(cfg.DbServiceName, TimeSpan.FromSeconds(90));
            SystemOps.Start(ServerConfig.AppServiceName, TimeSpan.FromSeconds(90));
        });
        btnStop.Click += async (_, _) =>
        {
            if (MessageBox.Show(this, "Stop the server? Users on this computer and on the network will be disconnected until it is started again.",
                    Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            await ServiceAction("Stopping", () => SystemOps.Stop(ServerConfig.AppServiceName, TimeSpan.FromSeconds(90)));
        };
        btnRestart.Click += async (_, _) => await ServiceAction("Restarting", Restart);
        btnOpen.Click += (_, _) => SafeRun(() => SystemOps.OpenUrl($"http://localhost:{cfg.Port}"));
        btnCopy.Click += (_, _) => { if (urls.SelectedItem is string u) Clipboard.SetText(u); };
        urls.SelectedIndexChanged += (_, _) => RenderQr();
        btnSave.Click += async (_, _) => await SaveSettings();
        timer.Tick += async (_, _) => await RefreshStatus();
        Shown += async (_, _) => { LoadConfigIntoUi(); LoadLogs(); await RefreshStatus(); timer.Start(); };
        FormClosed += (_, _) => { timer.Dispose(); http.Dispose(); };
    }

    private static GroupBox Group(string title, out FlowLayoutPanel panel)
    {
        var g = new GroupBox { Text = title, Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(8) };
        panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true };
        g.Controls.Add(panel);
        return g;
    }

    private void Restart()
    {
        SystemOps.Stop(ServerConfig.AppServiceName, TimeSpan.FromSeconds(90));
        if (SystemOps.Status(cfg.DbServiceName) is not null) SystemOps.Start(cfg.DbServiceName, TimeSpan.FromSeconds(90));
        SystemOps.Start(ServerConfig.AppServiceName, TimeSpan.FromSeconds(90));
    }

    private void LoadConfigIntoUi()
    {
        if (!cfg.Exists)
        {
            message.Text = $"Configuration not found at {cfg.ConfigFile}. Run the installer to set up the server.";
            btnSave.Enabled = false;
            return;
        }
        port.Value = cfg.Port;
        lan.Checked = cfg.LanEnabled;
        urls.Items.Clear();
        foreach (var u in cfg.Urls()) urls.Items.Add(u);
        if (urls.Items.Count > 0) urls.SelectedIndex = urls.Items.Count > 1 ? 1 : 0; // prefer a LAN address for the QR code
        if (cfg.LanEnabled && ServerConfig.LanAddresses().Count == 0)
            message.Text = "LAN access is on, but no active network adapter with an IPv4 address was found.";
    }

    private void RenderQr()
    {
        if (urls.SelectedItem is not string u) { qr.Image = null; return; }
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(u, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(8);
        qr.Image?.Dispose();
        qr.Image = Image.FromStream(new MemoryStream(png));
    }

    private async Task ServiceAction(string verb, Action action)
    {
        if (busy) return;
        busy = true; SetButtons(false);
        appStatus.Text = verb + "...";
        try { await Task.Run(action); message.Text = ""; }
        catch (Exception ex) { message.Text = $"{verb} failed: {ex.Message}"; }
        finally { busy = false; await RefreshStatus(); }
    }

    private async Task SaveSettings()
    {
        var newPort = (int)port.Value;
        if (newPort != cfg.Port && ServerConfig.IsPortInUse(newPort))
        {
            MessageBox.Show(this, $"Port {newPort} is already used by another program. Choose a different port.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        // Also used after editing server.json by hand (for example to add an HTTPS certificate): reapplies the firewall rule and restarts.
        if (MessageBox.Show(this, "Save the network settings, update the firewall rule and restart the server now? Connected users will be disconnected briefly.",
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        var enableLan = lan.Checked;
        await ServiceAction("Applying settings", () =>
        {
            cfg.Save(newPort, enableLan);
            SystemOps.UpdateFirewall(enableLan, newPort, cfg.HttpsPort);
            SystemOps.UpdateShortcuts(newPort);
            Restart();
        });
        LoadConfigIntoUi();
    }

    private async Task RefreshStatus()
    {
        if (busy) return;
        var app = SystemOps.Status(ServerConfig.AppServiceName);
        var db = SystemOps.Status(cfg.DbServiceName);
        appStatus.Text = "Web server: " + Describe(app);
        appStatus.ForeColor = app == ServiceControllerStatus.Running ? Color.DarkGreen : Color.DarkRed;
        dbStatus.Text = "Database service: " + Describe(db);
        SetButtons(true, app);

        health.Text = "Health check: checking...";
        try
        {
            using var res = await http.GetAsync($"http://127.0.0.1:{cfg.Port}/api/health");
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            var r = doc.RootElement;
            health.Text = $"Health check: {r.GetProperty("status").GetString()} · database {r.GetProperty("database").GetString()} · version {r.GetProperty("version").GetString()}";
        }
        catch { health.Text = "Health check: the web server is not responding."; }

        try
        {
            using var doc = JsonDocument.Parse(await http.GetStringAsync($"http://127.0.0.1:{cfg.Port}/api/license/public"));
            var r = doc.RootElement;
            var days = r.TryGetProperty("remainingDays", out var d) && d.ValueKind == JsonValueKind.Number ? $" · {d.GetInt32()} days left" : "";
            license.Text = $"License: {r.GetProperty("status").GetString()}{days} · Installation ID {r.GetProperty("installationId").GetString()}";
        }
        catch { license.Text = "License: unavailable while the server is not responding."; }

        backup.Text = DescribeLatestBackup();
    }

    private string DescribeLatestBackup()
    {
        try
        {
            var latest = new DirectoryInfo(cfg.BackupsDir).Exists
                ? new DirectoryInfo(cfg.BackupsDir).GetFiles("*.zip").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()
                : null;
            if (latest is null) return "Latest backup: none found in " + cfg.BackupsDir;
            var age = DateTime.UtcNow - latest.LastWriteTimeUtc;
            var warn = age.TotalDays > 7 ? "  (older than 7 days; create a new backup)" : "";
            return $"Latest backup: {latest.Name}\n{latest.LastWriteTime:yyyy-MM-dd HH:mm} · {latest.Length / 1024.0 / 1024.0:0.0} MB{warn}";
        }
        catch (Exception ex) { return "Latest backup: cannot read the backups folder (" + ex.Message + ")"; }
    }

    private void LoadLogs()
    {
        try
        {
            var dir = new DirectoryInfo(cfg.LogsDir);
            var latest = dir.Exists ? dir.GetFiles("server-*.log").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault() : null;
            logs.Text = latest is null ? "No server log found yet." : SystemOps.Tail(latest.FullName, 300);
            logs.SelectionStart = logs.TextLength; logs.ScrollToCaret();
        }
        catch (Exception ex) { logs.Text = "Cannot read the log: " + ex.Message; }
    }

    private void SetButtons(bool enabled, ServiceControllerStatus? app = null)
    {
        var installed = app is not null;
        btnStart.Enabled = enabled && installed && app != ServiceControllerStatus.Running;
        btnStop.Enabled = enabled && installed && app == ServiceControllerStatus.Running;
        btnRestart.Enabled = enabled && installed;
        btnSave.Enabled = enabled && cfg.Exists;
    }

    private static string Describe(ServiceControllerStatus? s) => s switch
    {
        null => "not installed",
        ServiceControllerStatus.Running => "running",
        ServiceControllerStatus.Stopped => "stopped",
        ServiceControllerStatus.StartPending => "starting",
        ServiceControllerStatus.StopPending => "stopping",
        _ => s.ToString()!.ToLowerInvariant(),
    };

    private void SafeRun(Action a)
    {
        try { a(); } catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }
}
