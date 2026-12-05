using System.Windows.Forms;

namespace SmartBusinessHub.Manager;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        // Only one panel at a time, so two windows never issue conflicting service commands.
        using var mutex = new Mutex(true, @"Global\SBHWebProManager", out var first);
        if (!first)
        {
            MessageBox.Show("The Server Manager is already open.", "Smart Business Hub Web Pro", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var cfg = new ServerConfig(ServerConfig.ResolveDataRoot(args));
        Application.Run(new MainForm(cfg));
    }
}
