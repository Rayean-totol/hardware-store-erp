using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SmartBusinessHub.Api.Services;
using SmartBusinessHub.Licensing;

namespace SmartBusinessHub.Tests;

/// <summary>
/// TEST-ONLY license issuer that writes the Smart License Manager Pro file format exactly as SLM's
/// LicenseSigner does (camelCase LicensePayload JSON signed once, ES256 IEEE P1363, LicenseFile wrapper).
/// Uses a throw-away key pair per run; the real SLM private key is never used or needed.
/// Real files produced by SLM's own code are in Fixtures/slm (see SlmFixtureTests).
/// </summary>
public sealed class TestIssuer
{
    public ECDsa Key { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    public string PublicPem => Key.ExportSubjectPublicKeyInfoPem();
    public string KeyId => SlmKeyId.Compute(Key);

    /// <summary>An SLM LicensePayload. A null <paramref name="installationId"/> means not device-bound.</summary>
    public static JsonObject Claims(string? installationId, DateTimeOffset issued, DateTimeOffset? expires, string product = ProductInfo.ProductId,
        string type = "Year1", int graceDays = 0, int? maxUsers = null, int? maxDevices = null, int? maxBranches = null, string[]? modules = null)
    {
        static string D(DateTimeOffset d) => d.UtcDateTime.ToString("O");
        return new JsonObject
        {
            ["formatVersion"] = 1,
            ["licenseId"] = Guid.NewGuid().ToString("N"),
            ["productId"] = product,
            ["customerId"] = "C000001",
            ["licenseType"] = expires is null ? "Lifetime" : type,
            ["issuedAtUtc"] = D(issued),
            ["notBeforeUtc"] = D(issued),
            ["expiresAtUtc"] = expires is { } e ? D(e) : null,
            ["deviceId"] = installationId,
            ["deviceLimit"] = maxDevices ?? 50,
            ["branchLimit"] = maxBranches ?? 50,
            ["userLimit"] = maxUsers ?? 50,
            ["modules"] = new JsonArray((modules ?? new[] { "pos", "sales", "quotations", "purchases", "inventory", "accounting" }).Select(m => (JsonNode)m!).ToArray()),
            ["graceDays"] = graceDays,
        };
    }

    public string Envelope(JsonObject claims)
    {
        var payload = Encoding.UTF8.GetBytes(claims.ToJsonString());
        var sig = Key.SignData(payload, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return JsonSerializer.Serialize(new
        {
            formatVersion = 1, algorithm = "ES256", keyId = KeyId,
            payloadBase64 = Convert.ToBase64String(payload), signatureBase64 = Convert.ToBase64String(sig),
        }, new JsonSerializerOptions { WriteIndented = true });
    }
}

/// <summary>A real application instance on a real, freshly created PostgreSQL database.</summary>
public sealed class TestApp : IAsyncDisposable
{
    /// <summary>Test server (a role with CREATEDB). Override with SBH_TEST_PG, e.g. "Host=127.0.0.1;Port=5432;Username=u;Password=p".</summary>
    public static readonly string BaseCs = Environment.GetEnvironmentVariable("SBH_TEST_PG") ?? "Host=127.0.0.1;Port=5432;Username=sbh_test;Password=sbh_test_pw";
    public static readonly string AdminCs = BaseCs + ";Database=postgres;Pooling=false";
    public string DbName { get; }
    public string DataRoot { get; }
    public TestIssuer Issuer { get; }
    public static int LoginLimit { get; set; } = 1000;
    public WebApplicationFactory<Program> Factory { get; private set; } = null!;

    private TestApp(string db, string dataRoot, TestIssuer issuer) { DbName = db; DataRoot = dataRoot; Issuer = issuer; }

    public static async Task<TestApp> CreateAsync(TestIssuer? issuer = null, string? reuseDb = null, string? reuseDataRoot = null,
        string? publicKeyPem = null, string? installationSeed = null)
    {
        var db = reuseDb ?? "sbh_t_" + Guid.NewGuid().ToString("N")[..12];
        var root = reuseDataRoot ?? Directory.CreateTempSubdirectory("sbh-test-").FullName;
        issuer ??= new TestIssuer();
        await File.WriteAllTextAsync(Path.Combine(root, "test-publickey.pem"), publicKeyPem ?? issuer.PublicPem);
        if (installationSeed is not null)
        {
            Directory.CreateDirectory(Path.Combine(root, "license"));
            await File.WriteAllTextAsync(Path.Combine(root, "license", "installation.json"), JsonSerializer.Serialize(new { seed = installationSeed, createdAt = DateTime.UtcNow }));
        }
        var app = new TestApp(db, root, issuer);
        app.Start();
        await app.Client().GetAsync("/api/health");
        return app;
    }

    public string ConnectionString => $"{BaseCs};Database={DbName}";

    private void Start()
    {
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.UseSetting("ConnectionStrings:Main", ConnectionString);
            b.UseSetting("Storage:DataRoot", DataRoot);
            b.UseSetting("Licensing:PublicKeyPath", Path.Combine(DataRoot, "test-publickey.pem"));
            b.UseSetting("Licensing:MachineIdentityOverride", "test-machine-1");
            b.UseSetting("Security:LoginAttemptsPerMinute", LoginLimit.ToString());
        });
    }

    /// <summary>Simulates a server restart on the same database and data folder.</summary>
    public async Task RestartAsync()
    {
        await Factory.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        Start();
        await Client().GetAsync("/api/health");
    }

    public LicenseService License => Factory.Services.GetRequiredService<LicenseService>();

    public HttpClient Client()
    {
        var c = Factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        c.DefaultRequestHeaders.Add("X-SBH-Request", "1");
        return c;
    }

    public async Task<HttpClient> SetupAndLoginAsync(string businessType = "hardware")
    {
        var c = Client();
        (await c.PostAsJsonAsync("/api/setup", new
        {
            companyName = "Al Noor Hardware", companyNameAr = "مؤسسة النور", vatNumber = "300000000000003", businessType, branchName = "Main",
            ownerUsername = "owner", ownerFullName = "Owner", ownerPassword = "Owner1234",
        })).EnsureOk();
        await LoginAsync(c, "owner", "Owner1234");
        return c;
    }

    public static async Task LoginAsync(HttpClient c, string user, string pw) =>
        (await c.PostAsJsonAsync("/api/auth/login", new { username = user, password = pw })).EnsureOk();

    public async Task ActivateAsync(HttpClient c, DateTimeOffset? expires = null, int graceDays = 0, int? maxUsers = null, int? maxDevices = null)
    {
        var now = License.Clock();
        var lic = Issuer.Envelope(TestIssuer.Claims(License.InstallationIdValue, now.AddDays(-1), expires ?? now.AddDays(365), graceDays: graceDays, maxUsers: maxUsers, maxDevices: maxDevices));
        (await c.PostAsJsonAsync("/api/license/activate", new { license = lic })).EnsureOk();
    }

    public async ValueTask DisposeAsync()
    {
        await Factory.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var c = new NpgsqlConnection(AdminCs);
        await c.OpenAsync();
        var dbs = new List<string>();
        await using (var cmd = new NpgsqlCommand($"SELECT datname FROM pg_database WHERE datname LIKE '{DbName}%'", c))
        await using (var r = await cmd.ExecuteReaderAsync()) while (await r.ReadAsync()) dbs.Add(r.GetString(0));
        foreach (var d in dbs) { await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{d}\" WITH (FORCE)", c); await cmd.ExecuteNonQueryAsync(); }
        try { Directory.Delete(DataRoot, true); } catch { }
    }
}

public static class HttpExt
{
    public static HttpResponseMessage EnsureOk(this HttpResponseMessage r)
    {
        if (!r.IsSuccessStatusCode) throw new Xunit.Sdk.XunitException($"{(int)r.StatusCode} {r.RequestMessage?.Method} {r.RequestMessage?.RequestUri}: {r.Content.ReadAsStringAsync().Result}");
        return r;
    }

    public static async Task<JsonElement> Json(this HttpResponseMessage r) => (await r.EnsureOk().Content.ReadFromJsonAsync<JsonElement>());
    public static async Task<JsonElement> GetJson(this HttpClient c, string url) => await (await c.GetAsync(url)).Json();
    public static async Task<JsonElement> PostJson(this HttpClient c, string url, object body) => await (await c.PostAsJsonAsync(url, body)).Json();
    public static async Task<(HttpStatusCode status, JsonElement body)> Try(this HttpClient c, string url, object body)
    {
        var r = await c.PostAsJsonAsync(url, body);
        var text = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, text.Length > 0 ? JsonDocument.Parse(text).RootElement.Clone() : default);
    }
    public static decimal Dec(this JsonElement e, string prop) => e.GetProperty(prop).GetDecimal();
}
