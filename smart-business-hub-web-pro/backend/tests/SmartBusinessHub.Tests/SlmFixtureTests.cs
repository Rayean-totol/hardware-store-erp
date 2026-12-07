using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SmartBusinessHub.Licensing;
using Xunit;

namespace SmartBusinessHub.Tests;

/// <summary>
/// License files in Fixtures/slm were produced by Smart License Manager Pro's own code
/// (SLM.Data.LicenseService.Issue / ApplyRenewal -> SLM.Licensing.LicenseSigner, commit 52b8107) with a
/// TEST key pair, by tools/slm-fixture-generator. Only the public key is stored here.
/// Issue time 2026-12-06T12:00Z; bound to the Installation ID of machine "test-machine-1" with <see cref="Seed"/>.
/// </summary>
public static class SlmFixtures
{
    public const string Seed = "5A4D5F534C4D46495854555245303031";
    public const string InstallationId = "CADJ-9UKL-G9PR-SFYE-R857-3X3F";
    public static readonly DateTimeOffset IssuedAt = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
    private static string Dir => Path.Combine(AppContext.BaseDirectory, "Fixtures", "slm");
    public static string PublicKey => File.ReadAllText(Path.Combine(Dir, "publickey.pem"));
    public static string KeyId => File.ReadAllText(Path.Combine(Dir, "keyid.txt")).Trim();
    public static string License(string name) => File.ReadAllText(Path.Combine(Dir, name + ".slmlic"));
}

public class SlmFixtureTests
{
    private static readonly DateTimeOffset Now = SlmFixtures.IssuedAt.AddHours(1);
    private static readonly LicenseVerifier V = new(SlmFixtures.PublicKey);
    private static LicenseVerificationResult Check(string name, DateTimeOffset? now = null, string? inst = null) =>
        V.Verify(SlmFixtures.License(name), inst ?? SlmFixtures.InstallationId, now ?? Now, null);

    /// <summary>The software owner's production PUBLIC key embedded by the installer build (installer/vendor-publickey.pem).</summary>
    [Fact]
    public void Vendor_public_key_for_the_installer_is_a_valid_p256_key_and_rejects_licenses_from_other_keys()
    {
        var pem = File.ReadAllText(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../../installer/vendor-publickey.pem")));
        Assert.DoesNotContain("PRIVATE", pem);
        var vendor = new LicenseVerifier(pem);
        Assert.True(vendor.HasPublicKey);
        Assert.Equal("D9DE3101BB99BC6A", vendor.KeyId);
        // A license signed with another key (the test key) is refused: signature verification is never bypassed.
        var r = vendor.Verify(SlmFixtures.License("lifetime-unbound"), SlmFixtures.InstallationId, Now, null);
        Assert.NotEqual(LicenseStatus.Valid, r.Status);
    }

    [Fact]
    public void Installation_id_algorithm_is_unchanged() =>
        Assert.Equal(SlmFixtures.InstallationId, InstallationId.Compute("test-machine-1", SlmFixtures.Seed));

    [Fact]
    public void Key_id_matches_slm()
    {
        Assert.Equal(SlmFixtures.KeyId, V.KeyId);
        Assert.Equal(SlmFixtures.KeyId, JsonDocument.Parse(SlmFixtures.License("lifetime-bound")).RootElement.GetProperty("keyId").GetString());
    }

    [Theory]
    [InlineData("lifetime-bound", LicenseStatus.Valid)]
    [InlineData("lifetime-unbound", LicenseStatus.Valid)]
    [InlineData("lifetime-no-modules", LicenseStatus.Valid)]
    [InlineData("lifetime-pos-sales-only", LicenseStatus.Valid)]
    [InlineData("year1-bound", LicenseStatus.Valid)]
    [InlineData("year1-renewed", LicenseStatus.Valid)]
    [InlineData("trial7-bound", LicenseStatus.Valid)]
    [InlineData("grace", LicenseStatus.GracePeriod)]
    [InlineData("expired", LicenseStatus.Expired)]
    [InlineData("not-yet-valid", LicenseStatus.NotYetValid)]
    [InlineData("other-device", LicenseStatus.WrongInstallation)]
    [InlineData("wrong-product", LicenseStatus.WrongProduct)]
    public void Real_slm_licenses_get_the_same_verdict_as_slm(string name, LicenseStatus expected) =>
        Assert.Equal(expected, Check(name).Status);

    [Fact]
    public void Claims_are_mapped_from_slm_payload()
    {
        var c = Check("year1-bound").Claims!;
        Assert.Equal("SBH-001", c.ProductId);
        Assert.Equal(SlmFixtures.InstallationId, c.InstallationId);
        Assert.Equal("Year1", c.LicenseType);
        Assert.Equal("C000001", c.CustomerName);
        Assert.Equal(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero), c.StartsAt);
        Assert.Equal(new DateTimeOffset(2027, 12, 5, 12, 0, 0, TimeSpan.Zero), c.ExpiresAt);
        Assert.Equal((3, 2, 5), (c.MaxUsers, c.MaxBranches, c.MaxDevices));
        Assert.Equal(32, c.LicenseId.Length);

        var trial = Check("trial7-bound");
        Assert.Equal((1, 1, 1), (trial.Claims!.MaxUsers, trial.Claims.MaxBranches, trial.Claims.MaxDevices));
        Assert.Equal(6, trial.RemainingDays);
        Assert.Equal(new DateTimeOffset(2028, 12, 4, 12, 0, 0, TimeSpan.Zero), Check("year1-renewed").Claims!.ExpiresAt);
    }

    [Fact]
    public void Lifetime_license_never_expires()
    {
        var r = Check("lifetime-bound", Now.AddYears(60));
        Assert.Equal(LicenseStatus.Valid, r.Status);
        Assert.Equal("Lifetime", r.Claims!.LicenseType);
        Assert.Null(r.Claims.ExpiresAt);
    }

    [Fact]
    public void Device_binding()
    {
        // Bound license on another installation is refused; unbound license works anywhere (SLM semantics).
        Assert.Equal(LicenseStatus.WrongInstallation, Check("lifetime-bound", inst: "AAAA-BBBB-CCCC-DDDD-EEEE-FFFF").Status);
        Assert.Equal(LicenseStatus.Valid, Check("lifetime-unbound", inst: "AAAA-BBBB-CCCC-DDDD-EEEE-FFFF").Status);
        Assert.Null(Check("lifetime-unbound").Claims!.InstallationId);
    }

    [Fact]
    public void Module_permissions()
    {
        var limited = Check("lifetime-pos-sales-only").Claims!;   // SLM product modules "POS, Sales"
        Assert.True(limited.AllowsModule("pos"));
        Assert.True(limited.AllowsModule("sales"));
        Assert.False(limited.AllowsModule("inventory"));
        Assert.False(limited.AllowsModule("accounting"));
        Assert.True(Check("lifetime-no-modules").Claims!.AllowsModule("accounting")); // no modules listed = whole product
        Assert.True(Check("lifetime-bound").Claims!.AllowsModule("purchases"));
    }

    [Fact]
    public void Grace_then_expired()
    {
        Assert.Equal(LicenseStatus.GracePeriod, Check("grace", SlmFixtures.IssuedAt.AddDays(4)).Status);
        Assert.Equal(LicenseStatus.Expired, Check("grace", SlmFixtures.IssuedAt.AddDays(6)).Status); // expired 12-04 + 7 days
        Assert.True(Check("grace").AllowsTransactions);
    }

    [Fact]
    public void Signature_is_never_bypassed()
    {
        var text = SlmFixtures.License("year1-bound");
        var root = JsonDocument.Parse(text).RootElement;
        var payload = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(root.GetProperty("payloadBase64").GetString()!));

        string Rewrite(string newPayload, string? sig = null) => JsonSerializer.Serialize(new
        {
            formatVersion = 1, algorithm = "ES256", keyId = root.GetProperty("keyId").GetString(),
            payloadBase64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(newPayload)),
            signatureBase64 = sig ?? root.GetProperty("signatureBase64").GetString(),
        });

        // Upgrade to lifetime by editing the payload.
        var forged = payload.Replace("\"licenseType\":\"Year1\"", "\"licenseType\":\"Lifetime\"").Replace("\"expiresAtUtc\":\"2027-12-05T12:00:00Z\"", "\"expiresAtUtc\":null");
        Assert.NotEqual(payload, forged);
        Assert.Equal(LicenseStatus.InvalidSignature, V.Verify(Rewrite(forged), SlmFixtures.InstallationId, Now, null).Status);
        // Re-bind to another device.
        Assert.Equal(LicenseStatus.InvalidSignature, V.Verify(Rewrite(payload.Replace(SlmFixtures.InstallationId, "AAAA-BBBB-CCCC-DDDD-EEEE-FFFF")), "AAAA-BBBB-CCCC-DDDD-EEEE-FFFF", Now, null).Status);
        // Empty / zero signature.
        Assert.NotEqual(LicenseStatus.Valid, V.Verify(Rewrite(payload, ""), SlmFixtures.InstallationId, Now, null).Status);
        Assert.Equal(LicenseStatus.InvalidSignature, V.Verify(Rewrite(payload, Convert.ToBase64String(new byte[64])), SlmFixtures.InstallationId, Now, null).Status);
        // Algorithm downgrade.
        Assert.Equal(LicenseStatus.Malformed, V.Verify(text.Replace("\"ES256\"", "\"none\""), SlmFixtures.InstallationId, Now, null).Status);
        // A different SLM signing key: rejected, and the message names both key IDs.
        var other = new LicenseVerifier(new TestIssuer().PublicPem).Verify(text, SlmFixtures.InstallationId, Now, null);
        Assert.Equal(LicenseStatus.InvalidSignature, other.Status);
        Assert.Contains(SlmFixtures.KeyId, other.Message);
    }

    [Fact]
    public void File_variants_are_read()
    {
        var text = SlmFixtures.License("lifetime-bound");
        Assert.Equal(LicenseStatus.Valid, V.Verify("﻿" + text + "\r\n", SlmFixtures.InstallationId, Now, null).Status);         // BOM + trailing newline
        Assert.Equal(LicenseStatus.Valid, V.Verify(JsonSerializer.Serialize(JsonDocument.Parse(text).RootElement), SlmFixtures.InstallationId, Now, null).Status); // not indented, + unescaped
        Assert.Equal(LicenseStatus.Valid, V.Verify(text.Replace("\"payloadBase64\"", "\"PayloadBase64\""), SlmFixtures.InstallationId, Now, null).Status); // PascalCase names
        Assert.Equal(LicenseStatus.Valid, V.Verify(text, SlmFixtures.InstallationId.ToLowerInvariant(), Now, null).Status);
        var v2 = V.Verify(text.Replace("\"formatVersion\": 1", "\"formatVersion\": 2"), SlmFixtures.InstallationId, Now, null);
        Assert.Equal(LicenseStatus.Malformed, v2.Status);
        Assert.Contains("format version 2", v2.Message);
        Assert.Equal(LicenseStatus.Malformed, V.Verify("{\"payload\":\"x\",\"signature\":\"y\",\"alg\":\"ES256\"}", SlmFixtures.InstallationId, Now, null).Status);
    }
}

/// <summary>Activation of real SLM license files through the API, on a real database.</summary>
[Collection("db")]
public class SlmActivationTests
{
    [Fact]
    public async Task Real_slm_licenses_activate_enforce_modules_and_survive_restart()
    {
        await using var app = await TestApp.CreateAsync(publicKeyPem: SlmFixtures.PublicKey, installationSeed: SlmFixtures.Seed);
        Assert.Equal(SlmFixtures.InstallationId, app.License.InstallationIdValue);
        var c = await app.SetupAndLoginAsync();

        async Task<(HttpStatusCode, string)> Activate(string name)
        {
            var r = await c.Try("/api/license/activate", new { license = SlmFixtures.License(name) });
            return (r.status, r.body.ValueKind == JsonValueKind.Object && r.body.TryGetProperty("error", out var e) ? e.GetString()! : "");
        }

        Assert.Equal((HttpStatusCode.BadRequest, "license_wrongInstallation"), await Activate("other-device"));
        Assert.Equal((HttpStatusCode.BadRequest, "license_wrongProduct"), await Activate("wrong-product"));
        Assert.Equal((HttpStatusCode.BadRequest, "license_expired"), await Activate("expired"));

        // Module-limited lifetime license: POS/sales allowed, inventory blocked by the server (402).
        Assert.Equal((HttpStatusCode.OK, ""), await Activate("lifetime-pos-sales-only"));
        var st = await c.GetJson("/api/license");
        Assert.Equal("valid", st.GetProperty("status").GetString());
        Assert.Equal("Lifetime", st.GetProperty("licenseType").GetString());
        Assert.Equal(JsonValueKind.Null, st.GetProperty("expiresAt").ValueKind);
        Assert.Contains(SlmFixtures.KeyId, st.GetProperty("formatNote").GetString());
        var product = await SecurityAndLicenseTests.CreateProductAsync(c, "Cable 2.5mm", 5.00m);
        var adjust = new { warehouseId = 1, type = "opening", lines = new[] { new { productId = product, quantity = 10, unitCost = 3m } } };
        var blocked = await c.Try("/api/stock/adjust", adjust);
        Assert.Equal(HttpStatusCode.PaymentRequired, blocked.status);
        Assert.Contains("inventory", blocked.body.GetRawText());

        // Full lifetime license, bound to this installation: everything allowed.
        Assert.Equal((HttpStatusCode.OK, ""), await Activate("lifetime-bound"));
        (await c.PostAsJsonAsync("/api/stock/adjust", adjust)).EnsureOk();
        (await c.PostAsJsonAsync("/api/sales", SecurityAndLicenseTests.Sale(product, 1, 10.00m))).EnsureOk();
        st = await c.GetJson("/api/license");
        Assert.Equal(3, st.GetProperty("maxUsers").GetInt32());
        Assert.Equal(5, st.GetProperty("maxDevices").GetInt32());

        // Restart: the activation and the data are kept; the stored license verifies again from the database.
        await app.RestartAsync();
        var c2 = app.Client(); await TestApp.LoginAsync(c2, "owner", "Owner1234");
        st = await c2.GetJson("/api/license");
        Assert.Equal("valid", st.GetProperty("status").GetString());
        Assert.Equal(SlmFixtures.InstallationId, st.GetProperty("installationId").GetString());
        Assert.Equal(1, (await c2.GetJson("/api/sales")).GetProperty("total").GetInt32());
    }
}
