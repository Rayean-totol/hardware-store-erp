using System.Security.Cryptography;

namespace SmartBusinessHub.Licensing;

/// <summary>
/// Verifies a license file with the PUBLIC key only. The private signing key never belongs in this
/// application or its installer.
/// </summary>
public sealed class LicenseVerifier
{
    private readonly ECDsa? _publicKey;
    private readonly IReadOnlyList<ILicenseFormat> _formats;
    public static readonly TimeSpan ClockTolerance = TimeSpan.FromMinutes(10);

    public LicenseVerifier(string? publicKeyPem, IEnumerable<ILicenseFormat>? formats = null)
    {
        _formats = (formats ?? new ILicenseFormat[] { new SlmLicenseFileFormat() }).ToList();
        if (string.IsNullOrWhiteSpace(publicKeyPem)) return;
        var key = ECDsa.Create();
        key.ImportFromPem(publicKeyPem);
        if (key.KeySize != 256) throw new ArgumentException("The verification key must be an ECDSA P-256 public key.");
        _publicKey = key;
        KeyId = SlmKeyId.Compute(key);
    }

    public bool HasPublicKey => _publicKey is not null;

    /// <summary>SLM key ID of the installed public key, or null when none is installed.</summary>
    public string? KeyId { get; }

    public LicenseEnvelope Parse(string text)
    {
        text = text.Trim().TrimStart('\uFEFF');
        if (string.IsNullOrWhiteSpace(text)) throw new LicenseFormatException("License file is empty.");
        var format = _formats.FirstOrDefault(f => f.CanRead(text)) ?? throw new LicenseFormatException("This is not a Smart License Manager Pro license file.");
        return format.Parse(text);
    }

    public bool VerifySignature(LicenseEnvelope env)
    {
        if (_publicKey is null) return false;
        if (!string.Equals(env.Algorithm, ProductInfo.Algorithm, StringComparison.Ordinal)) return false;
        // SLM signs with IEEE P1363 (r||s, 64 bytes), exactly as SLM's own LicenseVerifier checks it.
        try
        {
            return _publicKey.VerifyData(env.SignedBytes, env.Signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException) { return false; }
    }

    /// <param name="now">Current trusted UTC time.</param>
    /// <param name="lastSeenUtc">Latest time the application has previously observed (clock rollback guard).</param>
    public LicenseVerificationResult Verify(string text, string installationId, DateTimeOffset now, DateTimeOffset? lastSeenUtc)
    {
        if (_publicKey is null)
            return new(LicenseStatus.PublicKeyMissing, null, "The license verification public key (publickey.pem) is not installed.", null);

        LicenseEnvelope env;
        try { env = Parse(text); }
        catch (LicenseFormatException ex) { return new(LicenseStatus.Malformed, null, ex.Message, null); }

        if (!string.Equals(env.Algorithm, ProductInfo.Algorithm, StringComparison.Ordinal))
            return new(LicenseStatus.Malformed, null, $"Unsupported signature algorithm '{env.Algorithm}'. Expected {ProductInfo.Algorithm}.", null);

        if (!VerifySignature(env))
        {
            var keyNote = env.KeyId.Length > 0 && !string.Equals(env.KeyId, KeyId, StringComparison.OrdinalIgnoreCase)
                ? $" It was signed with key ID {env.KeyId}, but this installation trusts key ID {KeyId}."
                : "";
            return new(LicenseStatus.InvalidSignature, null, "The license signature is not valid. The file was modified or not issued with this software's signing key." + keyNote, null);
        }

        var c = env.Claims;
        if (!string.Equals(c.ProductId, ProductInfo.ProductId, StringComparison.Ordinal))
            return new(LicenseStatus.WrongProduct, c, $"This license is for product '{c.ProductId}', not {ProductInfo.ProductId}.", null);

        // SLM: a license with a device ID is bound to that device; without one it is not device-bound.
        if (!string.IsNullOrWhiteSpace(c.InstallationId)
            && !string.Equals(Normalize(c.InstallationId), Normalize(installationId), StringComparison.Ordinal))
            return new(LicenseStatus.WrongInstallation, c, $"This license is bound to device '{c.InstallationId}', not to this installation ({installationId}).", null);

        if (lastSeenUtc is { } last && now < last - ClockTolerance)
            return new(LicenseStatus.ClockRollback, c, "The system clock is earlier than a time already recorded by this installation. Correct the date and time.", null);

        if (now < c.StartsAt - ClockTolerance)
            return new(LicenseStatus.NotYetValid, c, $"This license starts on {c.StartsAt:yyyy-MM-dd}.", null);

        if (c.ExpiresAt is null)
            return new(LicenseStatus.Valid, c, "Lifetime license (no expiry).", null);

        var remaining = (int)Math.Ceiling((c.ExpiresAt.Value - now).TotalDays);
        if (now <= c.ExpiresAt.Value)
            return new(LicenseStatus.Valid, c, "License is active.", Math.Max(remaining, 0));

        if (now <= c.ExpiresAt.Value.AddDays(c.GraceDays))
        {
            var graceLeft = (int)Math.Ceiling((c.ExpiresAt.Value.AddDays(c.GraceDays) - now).TotalDays);
            return new(LicenseStatus.GracePeriod, c, $"License expired on {c.ExpiresAt:yyyy-MM-dd}. Grace period: {graceLeft} day(s) left. Renew now.", 0);
        }

        return new(LicenseStatus.Expired, c, $"License expired on {c.ExpiresAt:yyyy-MM-dd}. Data is preserved; renew to continue transactions.", 0);
    }

    public static string Normalize(string id) => new string(id.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
}
