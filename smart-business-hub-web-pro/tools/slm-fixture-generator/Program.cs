// Issues licenses with Smart License Manager Pro's own code (SLM.Data.LicenseService -> SLM.Licensing.LicenseSigner),
// exactly as the SLM app's "Generate License" page does. Test key only; never a real vendor key.
using System.Security.Cryptography;
using SLM.Data;
using SLM.Licensing;

var outDir = args[0];
var installationId = args[1];          // Web Pro installation ID to bind to
Directory.CreateDirectory(outDir);
var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
var keyId = Convert.ToHexString(SHA256.HashData(key.ExportSubjectPublicKeyInfo()))[..16]; // same as SLM Host.ComputeKeyId
File.WriteAllText(Path.Combine(outDir, "publickey.pem"), key.ExportSubjectPublicKeyInfoPem()); // same as SLM Integration SDK export
File.WriteAllText(Path.Combine(outDir, "keyid.txt"), keyId);

var db = new Db(Path.Combine(outDir, "slm.db")); db.Migrate();
var store = new Store(db);
var svc = new LicenseService(store, key, keyId);
var now = args.Length > 2 ? DateTime.Parse(args[2], null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal) : DateTime.UtcNow;
var cust = store.SaveCustomer(new Customer { Name = "Harness Customer", Company = "Harness Co", RegisteredUtc = now });
int Product(string code, string modules) => store.SaveProduct(new Product { ProductCode = code, Name = code, Modules = modules, Price = 1 });
var sbh = Product("SBH-001", "pos, sales, quotations, purchases, inventory, accounting");
var other = Product("SBH-002", "");

void Issue(string name, int product, LicenseType type, DateTime start, DateTime? custom, string? device, string modules,
    int devices = 5, int branches = 2, int users = 3, int grace = 0)
{
    var rec = svc.Issue(new IssueRequest(cust, product, type, start, custom, device, devices, branches, users, modules, grace, 0m), now);
    File.WriteAllText(Path.Combine(outDir, name + ".slmlic"), rec.LicenseFileJson);
}
var all = "pos, sales, quotations, purchases, inventory, accounting";
Issue("lifetime-bound", sbh, LicenseType.Lifetime, now.AddDays(-1), null, installationId, all);
Issue("lifetime-unbound", sbh, LicenseType.Lifetime, now.AddDays(-1), null, null, all);
Issue("year1-bound", sbh, LicenseType.Year1, now.AddDays(-1), null, installationId, all);
Issue("lifetime-pos-sales-only", sbh, LicenseType.Lifetime, now.AddDays(-1), null, installationId, "POS, Sales");
Issue("lifetime-no-modules", sbh, LicenseType.Lifetime, now.AddDays(-1), null, installationId, "");
Issue("other-device", sbh, LicenseType.Lifetime, now.AddDays(-1), null, "AAAA-BBBB-CCCC-DDDD-EEEE-FFFF", all);
Issue("wrong-product", other, LicenseType.Lifetime, now.AddDays(-1), null, installationId, all);
Issue("expired", sbh, LicenseType.Custom, now.AddDays(-30), now.AddDays(-10), installationId, all);
Issue("grace", sbh, LicenseType.Custom, now.AddDays(-30), now.AddDays(-2), installationId, all, grace: 7);
Issue("not-yet-valid", sbh, LicenseType.Month1, now.AddDays(5), null, installationId, all);
Issue("trial7-bound", sbh, LicenseType.Trial7Days, now.AddDays(-1), null, installationId, all, devices: 1, branches: 1, users: 1);
// Renewal through SLM's renewal path (extend), produces a superseding signed file.
var first = store.ListLicenses("", now).First(l => l.DeviceId == installationId && l.LicenseType == LicenseType.Year1);
var renewed = svc.ApplyRenewal(new RenewalRequest(first.Id, RenewalAction.Extend, 365, null, null, null, null, null, "harness"), now, out _);
File.WriteAllText(Path.Combine(outDir, "year1-renewed.slmlic"), renewed.LicenseFileJson);
// Verify each with SLM's own verifier for cross-check.
foreach (var f in Directory.GetFiles(outDir, "*.slmlic").Order())
{
    var lf = System.Text.Json.JsonSerializer.Deserialize<LicenseFile>(File.ReadAllText(f), new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    var pub = ECDsa.Create(); pub.ImportFromPem(File.ReadAllText(Path.Combine(outDir, "publickey.pem")));
    var r = SLM.Licensing.LicenseVerifier.Verify(lf, pub, "SBH-001", now, installationId, null);
    Console.WriteLine($"{Path.GetFileName(f),-30} SLM verifier: {r.Status}");
}
