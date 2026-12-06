namespace SmartBusinessHub.Licensing;

/// <summary>Production product identifier registered in Smart License Manager Pro.</summary>
public static class ProductInfo
{
    public const string SoftwareName = "SMART BUSINESS HUB";
    public const string ProductId = "SBH-001";
    public const string LicenseFileExtension = ".slmlic";
    public const string Algorithm = "ES256";
}

/// <summary>The license claims the application needs, independent of the file layout.</summary>
public sealed record LicenseClaims
{
    public required string LicenseId { get; init; }
    public required string ProductId { get; init; }
    /// <summary>The installation/device the license is bound to (SLM deviceId). Null: not bound to a device.</summary>
    public string? InstallationId { get; init; }
    public string? DeviceName { get; init; }
    public required string CustomerName { get; init; }
    public string? CustomerCompany { get; init; }
    public string? CustomerEmail { get; init; }
    public string? CustomerPhone { get; init; }
    /// <summary>SLM license type as issued: Trial1Day, Trial7Days, Trial15Days, Month1, Month3, Month6, Year1, Lifetime or Custom.</summary>
    public required string LicenseType { get; init; }
    public DateTimeOffset IssuedAt { get; init; }
    public DateTimeOffset StartsAt { get; init; }
    /// <summary>Null means no expiry (lifetime).</summary>
    public DateTimeOffset? ExpiresAt { get; init; }
    public IReadOnlyList<string> Modules { get; init; } = Array.Empty<string>();
    public int? MaxUsers { get; init; }
    public int? MaxBranches { get; init; }
    public int? MaxDevices { get; init; }
    public int GraceDays { get; init; }

    /// <summary>
    /// Module permission. An empty module list (the SLM product has no modules configured) means the whole product.
    /// Otherwise the module key must be listed (case-insensitive), or "*" / "all" must be listed.
    /// </summary>
    public bool AllowsModule(string module) =>
        Modules.Count == 0
        || Modules.Any(m => m == "*" || m.Equals("all", StringComparison.OrdinalIgnoreCase)
                            || m.Equals(module, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A parsed license file: the exact bytes that were signed, the signature and the claims.</summary>
public sealed record LicenseEnvelope(byte[] SignedBytes, byte[] Signature, string Algorithm, LicenseClaims Claims, string FormatName, string KeyId = "");

public enum LicenseStatus
{
    NotActivated,
    Valid,
    GracePeriod,
    Expired,
    NotYetValid,
    InvalidSignature,
    Malformed,
    WrongProduct,
    WrongInstallation,
    ClockRollback,
    PublicKeyMissing,
}

public sealed record LicenseVerificationResult(LicenseStatus Status, LicenseClaims? Claims, string Message, int? RemainingDays)
{
    /// <summary>True when business transactions may be performed.</summary>
    public bool AllowsTransactions => Status is LicenseStatus.Valid or LicenseStatus.GracePeriod;
    /// <summary>True when the signature was genuine (data in it can be trusted for display).</summary>
    public bool IsAuthentic => Claims is not null && Status is not (LicenseStatus.InvalidSignature or LicenseStatus.Malformed or LicenseStatus.PublicKeyMissing);
}

public sealed class LicenseFormatException(string message, Exception? inner = null) : Exception(message, inner);
