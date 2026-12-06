using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace SmartBusinessHub.Licensing;

/// <summary>
/// Derives a stable Installation ID from the host machine identity and a per-installation random seed.
///
/// Smart License Manager Pro binds a license to the free-text "Device ID" entered by the vendor (signed as
/// deviceId) and compares it with the value the customer application supplies. For Web Pro that value is
/// this Installation ID: the customer copies it from Administration -> License into SLM's Device ID field.
/// The algorithm is unchanged since 1.0.0, so existing Installation IDs stay the same.
/// </summary>
public static class InstallationId
{
    public static string Compute(string machineIdentity, string installationSeed)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{ProductInfo.ProductId}|{machineIdentity}|{installationSeed}"));
        var b32 = Base32(bytes.AsSpan(0, 15)); // 24 chars
        return string.Join('-', Enumerable.Range(0, 6).Select(i => b32.Substring(i * 4, 4)));
    }

    /// <summary>Machine identity: Windows MachineGuid, Linux /etc/machine-id, otherwise the machine name.</summary>
    public static string ReadMachineIdentity()
    {
        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
#pragma warning disable CA1416
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
                if (key?.GetValue("MachineGuid") is string g && g.Length > 0) return g;
#pragma warning restore CA1416
            }
            foreach (var path in new[] { "/etc/machine-id", "/var/lib/dbus/machine-id" })
                if (File.Exists(path)) { var v = File.ReadAllText(path).Trim(); if (v.Length > 0) return v; }
        }
        catch { /* fall through */ }
        return Environment.MachineName;
    }

    private static string Base32(ReadOnlySpan<byte> data)
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // no I, O, 0, 1
        var sb = new StringBuilder();
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b; bits += 8;
            while (bits >= 5) { sb.Append(alphabet[(buffer >> (bits - 5)) & 31]); bits -= 5; }
        }
        if (bits > 0) sb.Append(alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }
}
