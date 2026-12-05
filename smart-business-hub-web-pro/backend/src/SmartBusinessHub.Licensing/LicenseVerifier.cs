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
        _formats = (formats ?? new ILicenseFormat[] { new JsonEnvelopeLicenseFormat(), new JwsCompactLicenseFormat() }).ToList();
        if (string.IsNullOrWhiteSpace(publicKeyPem)) return;
        var key = ECDsa.Create();
        key.ImportFromPem(publicKeyPem);
        if (key.KeySize != 256) throw new ArgumentException("The verification key must be an ECDSA P-256 public key.");
        _publicKey = key;
    }

    public bool HasPublicKey => _publicKey is not null;

    public LicenseEnvelope Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new LicenseFormatException("License file is empty.");
        var format = _formats.FirstOrDefault(f => f.CanRead(text)) ?? throw new LicenseFormatException("Unknown license file layout.");
        return format.Parse(text);
    }

    public bool VerifySignature(LicenseEnvelope env)
    {
        if (_publicKey is null) return false;
        if (!string.Equals(env.Algorithm, ProductInfo.Algorithm, StringComparison.Ordinal)) return false;
        // ES256 signatures are 64-byte r||s (IEEE P1363); also accept DER-encoded signatures.
        if (env.Signature.Length == 64)
            return _publicKey.VerifyData(env.SignedBytes, env.Signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        try
        {
            return _publicKey.VerifyData(env.SignedBytes, env.Signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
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

        if (!VerifySignature(env))
            return new(LicenseStatus.InvalidSignature, null, "The license signature is not valid. The file was modified or not issued for this software.", null);

        var c = env.Claims;
        if (!string.Equals(c.ProductId, ProductInfo.ProductId, StringComparison.Ordinal))
            return new(LicenseStatus.WrongProduct, c, $"This license is for product '{c.ProductId}', not {ProductInfo.ProductId}.", null);

        if (string.IsNullOrWhiteSpace(c.InstallationId)
            || !string.Equals(Normalize(c.InstallationId), Normalize(installationId), StringComparison.Ordinal))
            return new(LicenseStatus.WrongInstallation, c, "This license was issued for a different installation/device.", null);

        if (lastSeenUtc is { } last && now < last - ClockTolerance)
            return new(LicenseStatus.ClockRollback, c, "The system clock is earlier than a time already recorded by this installation. Correct the date and time.", null);

        if (now < c.StartsAt - ClockTolerance)
            return new(LicenseStatus.NotYetValid, c, $"This license starts on {c.StartsAt:yyyy-MM-dd}.", null);

        if (c.ExpiresAt is null)
            return new(LicenseStatus.Valid, c, "License is active (no expiry).", null);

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
