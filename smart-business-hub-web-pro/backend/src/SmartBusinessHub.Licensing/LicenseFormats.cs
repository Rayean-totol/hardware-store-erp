using System.Text;
using System.Text.Json;

namespace SmartBusinessHub.Licensing;

/// <summary>
/// Reads one on-disk layout of a .slmlic file.
///
/// IMPORTANT: The real Smart License Manager Pro (SLM) source, SDK and SLM.Licensing.dll were NOT
/// available when this was written. The two layouts below are PROVISIONAL adapters based only on the
/// facts that were given (ECDSA P-256 / ES256 signatures, a PEM public key, a .slmlic extension).
/// Before production use, compare them with the SLM source and adjust <see cref="SlmClaimMapper"/>
/// and/or add an adapter for the real layout. Nothing else in the application depends on the layout.
/// </summary>
public interface ILicenseFormat
{
    string Name { get; }
    bool CanRead(string text);
    LicenseEnvelope Parse(string text);
}

/// <summary>JWS compact serialization: base64url(header).base64url(payload).base64url(signature).</summary>
public sealed class JwsCompactLicenseFormat : ILicenseFormat
{
    public string Name => "jws-compact";

    public bool CanRead(string text)
    {
        var t = text.Trim();
        return !t.StartsWith('{') && t.Count(c => c == '.') == 2;
    }

    public LicenseEnvelope Parse(string text)
    {
        var parts = text.Trim().Split('.');
        if (parts.Length != 3) throw new LicenseFormatException("License is not a three-part signed token.");
        try
        {
            var header = JsonDocument.Parse(Base64Url.Decode(parts[0]));
            var alg = header.RootElement.TryGetProperty("alg", out var a) ? a.GetString() ?? "" : "";
            var payload = Base64Url.Decode(parts[1]);
            var signature = Base64Url.Decode(parts[2]);
            var claims = SlmClaimMapper.Map(JsonDocument.Parse(payload).RootElement);
            return new LicenseEnvelope(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), signature, alg, claims, Name);
        }
        catch (LicenseFormatException) { throw; }
        catch (Exception ex) { throw new LicenseFormatException("License token could not be read.", ex); }
    }
}

/// <summary>JSON envelope: { "payload": base64(JSON claims), "signature": base64(signature), "alg": "ES256" }.</summary>
public sealed class JsonEnvelopeLicenseFormat : ILicenseFormat
{
    public string Name => "json-envelope";

    public bool CanRead(string text) => text.TrimStart().StartsWith('{');

    public LicenseEnvelope Parse(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var payloadB64 = root.GetProperty("payload").GetString() ?? throw new LicenseFormatException("Missing payload.");
            var sigB64 = root.GetProperty("signature").GetString() ?? throw new LicenseFormatException("Missing signature.");
            var alg = root.TryGetProperty("alg", out var a) ? a.GetString() ?? ProductInfo.Algorithm : ProductInfo.Algorithm;
            var payload = Base64Url.DecodeAny(payloadB64);
            var claims = SlmClaimMapper.Map(JsonDocument.Parse(payload).RootElement);
            return new LicenseEnvelope(payload, Base64Url.DecodeAny(sigB64), alg, claims, Name);
        }
        catch (LicenseFormatException) { throw; }
        catch (Exception ex) { throw new LicenseFormatException("License file could not be read.", ex); }
    }
}

/// <summary>Maps the claim names inside a license payload to <see cref="LicenseClaims"/>. Single place to adapt to SLM.</summary>
public static class SlmClaimMapper
{
    public static LicenseClaims Map(JsonElement p)
    {
        string? S(params string[] names)
        {
            foreach (var n in names)
                if (p.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String) return v.GetString();
            return null;
        }
        int? I(params string[] names)
        {
            foreach (var n in names)
                if (p.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number) return v.GetInt32();
            return null;
        }
        DateTimeOffset? D(params string[] names)
        {
            foreach (var n in names)
            {
                if (!p.TryGetProperty(n, out var v)) continue;
                if (v.ValueKind == JsonValueKind.Number) return DateTimeOffset.FromUnixTimeSeconds(v.GetInt64());
                if (v.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(v.GetString(), System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AssumeUniversal, out var d)) return d;
            }
            return null;
        }

        var modules = new List<string>();
        if (p.TryGetProperty("modules", out var m) && m.ValueKind == JsonValueKind.Array)
            modules.AddRange(m.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!));

        var productId = S("productId") ?? throw new LicenseFormatException("License has no product ID.");
        var issued = D("issuedAt") ?? throw new LicenseFormatException("License has no issue date.");
        return new LicenseClaims
        {
            LicenseId = S("licenseId") ?? throw new LicenseFormatException("License has no license ID."),
            ProductId = productId,
            InstallationId = S("installationId"),
            DeviceName = S("deviceName"),
            CustomerName = S("customerName") ?? "",
            CustomerCompany = S("customerCompany"),
            CustomerEmail = S("customerEmail"),
            CustomerPhone = S("customerPhone"),
            LicenseType = (S("licenseType") ?? "custom").ToLowerInvariant(),
            IssuedAt = issued,
            StartsAt = D("startsAt") ?? issued,
            ExpiresAt = D("expiresAt"),
            Modules = modules,
            MaxUsers = I("maxUsers"),
            MaxBranches = I("maxBranches"),
            MaxDevices = I("maxDevices"),
            GraceDays = I("graceDays") ?? 0,
        };
    }
}

public static class Base64Url
{
    public static byte[] Decode(string s)
    {
        var t = s.Replace('-', '+').Replace('_', '/');
        t = t.PadRight(t.Length + (4 - t.Length % 4) % 4, '=');
        return Convert.FromBase64String(t);
    }

    public static byte[] DecodeAny(string s) => Decode(s.Trim().TrimEnd('='));

    public static string Encode(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
