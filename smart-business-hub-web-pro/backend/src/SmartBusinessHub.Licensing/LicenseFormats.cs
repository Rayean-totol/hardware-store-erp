using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SmartBusinessHub.Licensing;

/// <summary>Reads one on-disk layout of a .slmlic file.</summary>
public interface ILicenseFormat
{
    string Name { get; }
    bool CanRead(string text);
    LicenseEnvelope Parse(string text);
}

/// <summary>
/// The license file written by Smart License Manager Pro (SLM) v1.0.x, format version 1.
///
/// Matches the SLM source (Rayean-totol/smart-license-manager-pro, src/SLM.Licensing):
/// <code>
/// LicenseFile    { formatVersion: 1, algorithm: "ES256", keyId, payloadBase64, signatureBase64 }   (camelCase JSON)
/// payloadBase64  = standard Base64 of the UTF-8 JSON of LicensePayload, serialized ONCE by LicenseSigner.
/// signatureBase64 = Base64 of the ECDSA P-256 / SHA-256 signature over exactly those payload bytes,
///                  IEEE P1363 (r||s, 64 bytes).
/// LicensePayload { formatVersion, licenseId, productId, customerId, licenseType, issuedAtUtc, notBeforeUtc,
///                  expiresAtUtc (null = lifetime), deviceId (null = not device-bound),
///                  deviceLimit, branchLimit, userLimit, modules[], graceDays }
/// keyId          = first 16 hex characters of SHA-256 over the public key's SubjectPublicKeyInfo (SLM Host.ComputeKeyId).
/// </code>
/// The signature is always checked over the decoded payload bytes; nothing in the payload is trusted before that.
/// </summary>
public sealed class SlmLicenseFileFormat : ILicenseFormat
{
    public const int SupportedFormatVersion = 1;
    public string Name => "slm-v1";

    public bool CanRead(string text)
    {
        var t = text.TrimStart();
        return t.StartsWith('{') && t.Contains("payloadBase64", StringComparison.OrdinalIgnoreCase);
    }

    public LicenseEnvelope Parse(string text)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(text); }
        catch (JsonException ex) { throw new LicenseFormatException("License file is not valid JSON.", ex); }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new LicenseFormatException("License file is not a Smart License Manager Pro license.");

            var version = Json.Int(root, "formatVersion") ?? SupportedFormatVersion;
            if (version != SupportedFormatVersion)
                throw new LicenseFormatException($"License file format version {version} is not supported by this version (supported: {SupportedFormatVersion}).");

            var algorithm = Json.Str(root, "algorithm") ?? throw new LicenseFormatException("License file has no algorithm.");
            var keyId = Json.Str(root, "keyId") ?? "";
            var payloadB64 = Json.Str(root, "payloadBase64") ?? throw new LicenseFormatException("License file has no payloadBase64.");
            var signatureB64 = Json.Str(root, "signatureBase64") ?? throw new LicenseFormatException("License file has no signatureBase64.");

            byte[] payload, signature;
            try
            {
                payload = Convert.FromBase64String(payloadB64.Trim());
                signature = Convert.FromBase64String(signatureB64.Trim());
            }
            catch (FormatException ex) { throw new LicenseFormatException("License encoding is invalid.", ex); }

            // Claims are mapped here for convenience, but LicenseVerifier only uses them after the signature verified.
            LicenseClaims claims;
            try
            {
                using var p = JsonDocument.Parse(payload);
                claims = SlmPayloadMapper.Map(p.RootElement);
            }
            catch (LicenseFormatException) { throw; }
            catch (Exception ex) { throw new LicenseFormatException("License content could not be read.", ex); }

            return new LicenseEnvelope(payload, signature, algorithm, claims, Name, keyId);
        }
    }
}

/// <summary>Maps an SLM LicensePayload (camelCase JSON) to <see cref="LicenseClaims"/>.</summary>
public static class SlmPayloadMapper
{
    public static LicenseClaims Map(JsonElement p)
    {
        if (p.ValueKind != JsonValueKind.Object) throw new LicenseFormatException("License content is empty.");

        var modules = new List<string>();
        if (Json.Get(p, "modules") is { ValueKind: JsonValueKind.Array } m)
            modules.AddRange(m.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String)
                .Select(x => x.GetString()!.Trim()).Where(x => x.Length > 0));

        var issued = Json.Date(p, "issuedAtUtc") ?? throw new LicenseFormatException("License has no issue date.");
        var deviceId = Json.Str(p, "deviceId");
        return new LicenseClaims
        {
            LicenseId = Json.Str(p, "licenseId") ?? throw new LicenseFormatException("License has no license ID."),
            ProductId = Json.Str(p, "productId") ?? throw new LicenseFormatException("License has no product ID."),
            InstallationId = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId.Trim(),
            // SLM puts only the customer code (e.g. C000012) in the signed license, not the name.
            CustomerName = Json.Str(p, "customerId") ?? "",
            LicenseType = Json.Str(p, "licenseType") ?? "Custom",
            IssuedAt = issued,
            StartsAt = Json.Date(p, "notBeforeUtc") ?? throw new LicenseFormatException("License has no start date."),
            ExpiresAt = Json.Date(p, "expiresAtUtc"),
            Modules = modules,
            MaxUsers = Json.Int(p, "userLimit"),
            MaxBranches = Json.Int(p, "branchLimit"),
            MaxDevices = Json.Int(p, "deviceLimit"),
            GraceDays = Math.Max(0, Json.Int(p, "graceDays") ?? 0),
        };
    }
}

/// <summary>SLM key identifier: first 16 upper-case hex characters of SHA-256(SubjectPublicKeyInfo).</summary>
public static class SlmKeyId
{
    public static string Compute(ECDsa key) => Convert.ToHexString(SHA256.HashData(key.ExportSubjectPublicKeyInfo()))[..16];
}

/// <summary>Case-insensitive JSON property access (SLM writes camelCase; its sample reader is case-insensitive).</summary>
internal static class Json
{
    public static JsonElement? Get(JsonElement o, string name)
    {
        if (o.TryGetProperty(name, out var v)) return v;
        foreach (var prop in o.EnumerateObject())
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase)) return prop.Value;
        return null;
    }

    public static string? Str(JsonElement o, string name) =>
        Get(o, name) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;

    public static int? Int(JsonElement o, string name) =>
        Get(o, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt32(out var i) ? i : null;

    /// <summary>System.Text.Json DateTime text. A value without an offset is UTC, as in SLM (all values are *Utc).</summary>
    public static DateTimeOffset? Date(JsonElement o, string name)
    {
        if (Get(o, name) is not { ValueKind: JsonValueKind.String } v) return null;
        if (DateTimeOffset.TryParse(v.GetString(), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d)) return d;
        throw new LicenseFormatException($"License date '{name}' is invalid.");
    }
}
