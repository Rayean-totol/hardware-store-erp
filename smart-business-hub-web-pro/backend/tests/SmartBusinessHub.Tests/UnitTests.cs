using System.Text.RegularExpressions;
using SmartBusinessHub.Api.Services;
using SmartBusinessHub.Licensing;
using Xunit;

namespace SmartBusinessHub.Tests;

public class LicenseVerifierTests
{
    private readonly TestIssuer _issuer = new();
    private readonly DateTimeOffset _now = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
    private const string Inst = "AAAA-BBBB-CCCC-DDDD-EEEE-FFFF";
    private LicenseVerifier V => new(_issuer.PublicPem);

    [Fact]
    public void Valid_envelope_license_is_accepted()
    {
        var r = V.Verify(_issuer.Envelope(TestIssuer.Claims(Inst, _now.AddDays(-1), _now.AddDays(30))), Inst, _now, null);
        Assert.Equal(LicenseStatus.Valid, r.Status);
        Assert.Equal(30, r.RemainingDays);
        Assert.True(r.AllowsTransactions);
    }

    [Fact]
    public void Lifetime_and_unbound_licenses_follow_slm_rules()
    {
        var life = V.Verify(_issuer.Envelope(TestIssuer.Claims(Inst, _now.AddDays(-1), null)), Inst, _now.AddYears(40), null);
        Assert.Equal(LicenseStatus.Valid, life.Status);
        Assert.Null(life.Claims!.ExpiresAt);
        Assert.Null(life.RemainingDays);
        // SLM: no deviceId means the license is not bound to a device.
        Assert.Equal(LicenseStatus.Valid, V.Verify(_issuer.Envelope(TestIssuer.Claims(null, _now.AddDays(-1), null)), Inst, _now, null).Status);
    }

    [Fact]
    public void Tampered_payload_is_rejected()
    {
        var lic = _issuer.Envelope(TestIssuer.Claims(Inst, _now.AddDays(-1), _now.AddDays(30)));
        var doc = System.Text.Json.JsonDocument.Parse(lic).RootElement;
        var payload = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(doc.GetProperty("payloadBase64").GetString()!)).Replace("\"Year1\"", "\"Lifetime\"");
        var forged = System.Text.Json.JsonSerializer.Serialize(new { formatVersion = 1, algorithm = "ES256", keyId = _issuer.KeyId, payloadBase64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(payload)), signatureBase64 = doc.GetProperty("signatureBase64").GetString() });
        Assert.Equal(LicenseStatus.InvalidSignature, V.Verify(forged, Inst, _now, null).Status);
    }

    [Fact]
    public void License_signed_with_another_key_is_rejected()
    {
        var other = new TestIssuer();
        Assert.Equal(LicenseStatus.InvalidSignature, V.Verify(other.Envelope(TestIssuer.Claims(Inst, _now, _now.AddDays(3))), Inst, _now, null).Status);
    }

    [Fact]
    public void Sample_product_license_is_rejected()
    {
        var r = V.Verify(_issuer.Envelope(TestIssuer.Claims(Inst, _now, _now.AddDays(3), product: "SLM-SAMPLE")), Inst, _now, null);
        Assert.Equal(LicenseStatus.WrongProduct, r.Status);
        Assert.False(r.AllowsTransactions);
    }

    [Fact]
    public void Wrong_installation_is_rejected() =>
        Assert.Equal(LicenseStatus.WrongInstallation, V.Verify(_issuer.Envelope(TestIssuer.Claims("ZZZZ-ZZZZ-ZZZZ-ZZZZ-ZZZZ-ZZZZ", _now, _now.AddDays(3))), Inst, _now, null).Status);

    [Fact]
    public void Expiry_grace_and_not_yet_valid()
    {
        var lic = _issuer.Envelope(TestIssuer.Claims(Inst, _now.AddDays(-40), _now.AddDays(-2), graceDays: 5));
        var g = V.Verify(lic, Inst, _now, null);
        Assert.Equal(LicenseStatus.GracePeriod, g.Status);
        Assert.True(g.AllowsTransactions);
        Assert.Equal(LicenseStatus.Expired, V.Verify(lic, Inst, _now.AddDays(4), null).Status);
        Assert.Equal(LicenseStatus.NotYetValid, V.Verify(_issuer.Envelope(TestIssuer.Claims(Inst, _now.AddDays(3), _now.AddDays(30))), Inst, _now, null).Status);
    }

    [Fact]
    public void Clock_rollback_is_detected()
    {
        var lic = _issuer.Envelope(TestIssuer.Claims(Inst, _now.AddDays(-10), _now.AddDays(30)));
        Assert.Equal(LicenseStatus.ClockRollback, V.Verify(lic, Inst, _now, lastSeenUtc: _now.AddDays(2)).Status);
        Assert.Equal(LicenseStatus.Valid, V.Verify(lic, Inst, _now, lastSeenUtc: _now.AddMinutes(5)).Status); // within tolerance
    }

    [Fact]
    public void Malformed_and_missing_key()
    {
        Assert.Equal(LicenseStatus.Malformed, V.Verify("not a license", Inst, _now, null).Status);
        Assert.Equal(LicenseStatus.PublicKeyMissing, new LicenseVerifier(null).Verify("{}", Inst, _now, null).Status);
    }

    [Fact]
    public void Installation_id_is_stable_and_machine_bound()
    {
        var a = InstallationId.Compute("machine-a", "seed");
        Assert.Equal(a, InstallationId.Compute("machine-a", "seed"));
        Assert.NotEqual(a, InstallationId.Compute("machine-b", "seed"));
        Assert.Matches(new Regex("^[A-Z2-9]{4}(-[A-Z2-9]{4}){5}$"), a);
    }

    [Fact]
    public void Modules_are_enforced_from_claims()
    {
        var r = V.Verify(_issuer.Envelope(TestIssuer.Claims(Inst, _now, _now.AddDays(3), modules: new[] { "pos", "inventory" })), Inst, _now, null);
        Assert.True(r.Claims!.AllowsModule("pos"));
        Assert.False(r.Claims.AllowsModule("accounting"));
    }
}

public class MoneyAndVatTests
{
    [Fact]
    public void Vat_exclusive_line()
    {
        var a = Money.Line(3, 10.00m, 0, 15, false);
        Assert.Equal((30.00m, 4.50m, 34.50m), (a.Net, a.Vat, a.Total));
    }

    [Fact]
    public void Vat_inclusive_line_splits_exactly()
    {
        var a = Money.Line(1, 115.00m, 0, 15, true);
        Assert.Equal((100.00m, 15.00m, 115.00m), (a.Net, a.Vat, a.Total));
        var b = Money.Line(3, 9.99m, 0, 15, true); // 29.97 gross
        Assert.Equal(29.97m, b.Total);
        Assert.Equal(b.Total, b.Net + b.Vat);
        Assert.Equal(26.06m, b.Net);
    }

    [Fact]
    public void Fractional_quantity_and_discount()
    {
        var a = Money.Line(2.5m, 4.20m, 0.50m, 15, false); // 10.50 - 0.50 = 10.00
        Assert.Equal((10.00m, 1.50m, 11.50m), (a.Net, a.Vat, a.Total));
        Assert.Throws<BusinessException>(() => Money.Line(1, 5, 6, 15, false));
        Assert.Throws<BusinessException>(() => Money.Line(0, 5, 0, 15, false));
    }

    [Fact]
    public void Rounding_is_half_away_from_zero() => Assert.Equal(0.13m, Money.R2(0.125m));

    [Fact]
    public void Zatca_qr_tlv_round_trip()
    {
        var b64 = ZatcaQr.Build("مؤسسة النور", "300000000000003", new DateTime(2026, 12, 5, 9, 30, 0, DateTimeKind.Utc), 115.00m, 15.00m);
        var d = ZatcaQr.Decode(b64);
        Assert.Equal("مؤسسة النور", d[1]);
        Assert.Equal("300000000000003", d[2]);
        Assert.Equal("2026-12-05T09:30:00Z", d[3]);
        Assert.Equal("115.00", d[4]);
        Assert.Equal("15.00", d[5]);
    }

    [Fact]
    public void Csv_parser_handles_quotes_and_formula_injection()
    {
        var rows = Csv.Parse("a,b\n\"x, y\",\"say \"\"hi\"\"\"\n");
        Assert.Equal("x, y", rows[1][0]);
        Assert.Equal("say \"hi\"", rows[1][1]);
        Assert.Equal("'=cmd()", Csv.Escape("=cmd()"));
        Assert.Equal("-5", Csv.Escape("-5"));
    }

    [Fact]
    public void Arabic_search_normalization()
    {
        Assert.Equal(TextSearch.Normalize("مسامير"), TextSearch.Normalize("مَسامير"));
        Assert.Equal(TextSearch.Normalize("أنبوب"), TextSearch.Normalize("انبوب"));
    }
}

public class MigrationSafetyTests
{
    /// <summary>Updates must preserve data: no migration may drop or rename tables/columns in Up().</summary>
    [Fact]
    public void Migrations_are_additive_only()
    {
        var dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/SmartBusinessHub.Api/Data/Migrations"));
        Assert.True(Directory.Exists(dir), dir);
        foreach (var f in Directory.GetFiles(dir, "*.cs").Where(f => !f.EndsWith(".Designer.cs") && !f.EndsWith("Snapshot.cs")))
        {
            var text = File.ReadAllText(f);
            var up = text[..text.IndexOf("protected override void Down", StringComparison.Ordinal)];
            foreach (var op in new[] { "DropTable", "DropColumn", "RenameColumn", "RenameTable", "DropIndex(", "AlterColumn", "Sql(\"DELETE", "Sql(\"TRUNCATE" })
                Assert.False(up.Contains(op), $"{Path.GetFileName(f)} contains destructive operation {op} in Up()");
        }
    }
}

public class ProvisionerTests
{
    [Fact]
    public void FreePort_skips_a_port_that_is_in_use()
    {
        var busy = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Any, 0);
        busy.Start();
        try
        {
            var port = ((System.Net.IPEndPoint)busy.LocalEndpoint).Port;
            var chosen = SmartBusinessHub.Api.Provisioner.FreePort(port);
            Assert.NotEqual(port, chosen);
            Assert.InRange(chosen, port + 1, port + 99);
        }
        finally { busy.Stop(); }
    }

    [Fact]
    public void FreePort_honours_the_excluded_port()
    {
        var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start(); var free = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
        Assert.NotEqual(free, SmartBusinessHub.Api.Provisioner.FreePort(free, exclude: free));
    }

    [Fact]
    public async Task Tool_run_returns_even_when_a_background_grandchild_keeps_the_output_pipe_open()
    {
        // Regression test for 1.0.0 "stuck at Preparing the database": pg_ctl start left postgres.exe holding setup's pipes.
        if (OperatingSystem.IsWindows()) return;
        var root = Directory.CreateTempSubdirectory("sbh-prov-").FullName;
        try
        {
            using var log = new SmartBusinessHub.Api.ProvisionLog(root);
            var opts = new SmartBusinessHub.Api.ProvisionOptions("/nonexistent", Path.Combine(root, "pg"), root, 5544, 5080, false, false, TimeSpan.FromSeconds(5), "");
            var run = new SmartBusinessHub.Api.ProvisionRun(opts, log);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            await run.RunAsync("/bin/sh", new[] { "-c", "sleep 60 & echo started" }, TimeSpan.FromSeconds(40));
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(15), $"took {sw.Elapsed}");
            Assert.Contains("started", File.ReadAllText(Path.Combine(root, "logs", "install-latest.log")));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Tool_run_times_out_instead_of_hanging()
    {
        if (OperatingSystem.IsWindows()) return;
        var root = Directory.CreateTempSubdirectory("sbh-prov-").FullName;
        try
        {
            using var log = new SmartBusinessHub.Api.ProvisionLog(root);
            var run = new SmartBusinessHub.Api.ProvisionRun(new SmartBusinessHub.Api.ProvisionOptions("/x", root, root, 1, 1, false, false, TimeSpan.Zero, ""), log);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var ex = await Assert.ThrowsAsync<SmartBusinessHub.Api.ProvisionException>(() => run.RunAsync("/bin/sleep", new[] { "60" }, TimeSpan.FromSeconds(2)));
            Assert.Contains("timed out", ex.Message);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Managed_postgresql_conf_block_is_replaced_not_duplicated()
    {
        var conf = "shared_buffers = 128MB\n";
        var once = SmartBusinessHub.Api.Provisioner.WithManagedConf(conf, 5544, @"C:\ProgramData\SBH\logs\postgresql");
        var twice = SmartBusinessHub.Api.Provisioner.WithManagedConf(once, 5545, @"C:\ProgramData\SBH\logs\postgresql");
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(twice, "Smart Business Hub Web Pro \\(managed\\)").Count);
        Assert.Contains("port = 5545", twice);
        Assert.DoesNotContain("port = 5544", twice);
        Assert.Contains("listen_addresses = '127.0.0.1'", twice);
        Assert.Contains("log_directory = 'C:/ProgramData/SBH/logs/postgresql'", twice);
        Assert.StartsWith("shared_buffers = 128MB", twice);
    }

    [Fact]
    public void Automatic_recovery_is_refused_when_the_server_has_run_before()
    {
        var root = Directory.CreateTempSubdirectory("sbh-prov-").FullName;
        try
        {
            Assert.False(SmartBusinessHub.Api.Provisioner.AppHasRunBefore(root));
            Directory.CreateDirectory(Path.Combine(root, "logs"));
            File.WriteAllText(Path.Combine(root, "logs", "install-latest.log"), "x");
            File.WriteAllText(Path.Combine(root, "logs", "postgres-provision.log"), "");
            Assert.False(SmartBusinessHub.Api.Provisioner.AppHasRunBefore(root)); // a failed 1.0.0 install leaves only these
            File.WriteAllText(Path.Combine(root, "logs", "server-20261205.log"), "x");
            Assert.True(SmartBusinessHub.Api.Provisioner.AppHasRunBefore(root));
        }
        finally { Directory.Delete(root, true); }
    }
}

