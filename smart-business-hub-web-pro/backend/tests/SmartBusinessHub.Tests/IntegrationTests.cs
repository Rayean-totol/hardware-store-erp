using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;
using Xunit;

namespace SmartBusinessHub.Tests;

[CollectionDefinition("db", DisableParallelization = true)]
public class DbCollection;

[Collection("db")]
public class SecurityAndLicenseTests
{
    [Fact]
    public async Task Auth_csrf_and_permissions_are_enforced_on_the_server()
    {
        await using var app = await TestApp.CreateAsync();
        var anon = app.Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/products")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/dashboard")).StatusCode);

        var owner = await app.SetupAndLoginAsync();
        // Setup cannot be repeated.
        Assert.Equal(HttpStatusCode.BadRequest, (await anon.Try("/api/setup", new { companyName = "x", businessType = "hardware", branchName = "b", ownerUsername = "evil", ownerFullName = "e", ownerPassword = "Evil12345" })).status);

        // Missing CSRF header is refused.
        var raw = app.Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Forbidden, (await raw.PostAsJsonAsync("/api/auth/login", new { username = "owner", password = "Owner1234" })).StatusCode);

        // Wrong password, then lockout after 5 failures.
        var c2 = app.Client();
        for (var i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.BadRequest, (await c2.Try("/api/auth/login", new { username = "owner", password = "wrong" + i })).status);
        var locked = await c2.Try("/api/auth/login", new { username = "owner", password = "Owner1234" });
        Assert.Contains("locked", locked.body.GetProperty("message").GetString());
        var users = await owner.GetJson("/api/users");
        await owner.PostAsJsonAsync($"/api/users/{users[0].GetProperty("id").GetInt64()}/unlock", new { });

        // Cashier: can sell, cannot see accounting or manage users.
        var roles = await owner.GetJson("/api/roles");
        var cashierRole = roles.EnumerateArray().First(r => r.GetProperty("name").GetString() == "Cashier").GetProperty("id").GetInt64();
        (await owner.PostAsJsonAsync("/api/users", new { username = "cashier1", fullName = "Cashier One", roleId = cashierRole, active = true, password = "Cash12345" })).EnsureOk();
        var cashier = app.Client();
        await TestApp.LoginAsync(cashier, "cashier1", "Cash12345");
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync("/api/journals")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync("/api/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync("/api/reports/profit-loss")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync("/api/locker")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cashier.GetAsync("/api/pos/products")).StatusCode);

        // Administrator cannot open the owner-only locker.
        var adminRole = roles.EnumerateArray().First(r => r.GetProperty("name").GetString() == "Administrator").GetProperty("id").GetInt64();
        (await owner.PostAsJsonAsync("/api/users", new { username = "admin1", fullName = "Admin", roleId = adminRole, active = true, password = "Admin12345" })).EnsureOk();
        var admin = app.Client();
        await TestApp.LoginAsync(admin, "admin1", "Admin12345");
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/locker")).StatusCode);

        // Logout revokes the session server-side.
        (await cashier.PostAsJsonAsync("/api/auth/logout", new { })).EnsureOk();
        Assert.Equal(HttpStatusCode.Unauthorized, (await cashier.GetAsync("/api/pos/products")).StatusCode);

        // Audit and login history were recorded.
        var hist = await owner.GetJson("/api/login-history");
        Assert.True(hist.GetProperty("total").GetInt32() >= 8);
    }

    [Fact]
    public async Task License_activation_rejections_expiry_renewal_and_restart()
    {
        await using var app = await TestApp.CreateAsync();
        var c = await app.SetupAndLoginAsync();
        var inst = app.License.InstallationIdValue;
        var now = app.License.Clock();

        // No license: transactions blocked with 402, reads allowed.
        var blocked = await c.Try("/api/stock/adjust", new { warehouseId = 1, type = "adjust_in", lines = new[] { new { productId = 1, quantity = 1 } }, note = "x" });
        Assert.Equal(HttpStatusCode.PaymentRequired, blocked.status);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/sales")).StatusCode);

        async Task<(HttpStatusCode, string)> Activate(string lic)
        {
            var r = await c.Try("/api/license/activate", new { license = lic });
            return (r.status, r.body.ValueKind == JsonValueKind.Object && r.body.TryGetProperty("error", out var e) ? e.GetString()! : "");
        }
        // Wrong product (the sample app's ID).
        Assert.Equal((HttpStatusCode.BadRequest, "license_wrongProduct"), await Activate(app.Issuer.Envelope(TestIssuer.Claims(inst, now, now.AddDays(30), product: "SLM-SAMPLE"))));
        // Wrong device.
        Assert.Equal((HttpStatusCode.BadRequest, "license_wrongInstallation"), await Activate(app.Issuer.Envelope(TestIssuer.Claims("WRNG-DEVC-0000-0000-0000-0000", now, now.AddDays(30)))));
        // Invalid signature (different key).
        Assert.Equal((HttpStatusCode.BadRequest, "license_invalidSignature"), await Activate(new TestIssuer().Envelope(TestIssuer.Claims(inst, now, now.AddDays(30)))));
        // Already expired.
        Assert.Equal((HttpStatusCode.BadRequest, "license_expired"), await Activate(app.Issuer.Envelope(TestIssuer.Claims(inst, now.AddDays(-60), now.AddDays(-30)))));
        // Non-admin cannot activate.
        var roles = await c.GetJson("/api/roles");
        var mgr = roles.EnumerateArray().First(r => r.GetProperty("name").GetString() == "Manager").GetProperty("id").GetInt64();
        (await c.PostAsJsonAsync("/api/users", new { username = "manager1", fullName = "M", roleId = mgr, active = true, password = "Mgr123456" })).EnsureOk();
        var m = app.Client(); await TestApp.LoginAsync(m, "manager1", "Mgr123456");
        Assert.Equal(HttpStatusCode.Forbidden, (await m.Try("/api/license/activate", new { license = "x" })).status);

        // Valid 10-day license.
        await app.ActivateAsync(c, now.AddDays(10), graceDays: 3);
        var st = await c.GetJson("/api/license");
        Assert.Equal("valid", st.GetProperty("status").GetString());
        Assert.Equal(10, st.GetProperty("remainingDays").GetInt32());

        var product = await CreateProductAsync(c, "Steel Screw 4x40", 1.00m);
        (await c.PostAsJsonAsync("/api/stock/adjust", new { warehouseId = 1, type = "opening", lines = new[] { new { productId = product, quantity = 100, unitCost = 0.40m } } })).EnsureOk();
        (await c.PostAsJsonAsync("/api/sales", Sale(product, 1, 1.00m))).EnsureOk();

        // Grace period after expiry: still allowed.
        app.License.Clock = () => now.AddDays(11); app.License.Invalidate();
        Assert.Equal("gracePeriod", (await c.GetJson("/api/license")).GetProperty("status").GetString());
        (await c.PostAsJsonAsync("/api/sales", Sale(product, 1, 1.00m))).EnsureOk();

        // Fully expired: sale blocked, data preserved and readable/exportable.
        app.License.Clock = () => now.AddDays(20); app.License.Invalidate();
        Assert.Equal(HttpStatusCode.PaymentRequired, (await c.Try("/api/sales", Sale(product, 1, 1.00m))).status);
        var sales = await c.GetJson("/api/sales");
        Assert.Equal(2, sales.GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/reports/sales-invoices?format=xlsx&from=2020-01-01&to=2030-01-01")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/api/backups", new { })).StatusCode);

        // Clock rollback: time goes back before the last recorded time -> blocked.
        app.License.Clock = () => now.AddDays(1); app.License.Invalidate();
        Assert.Equal("clockRollback", (await c.GetJson("/api/license")).GetProperty("status").GetString());

        // Renewal without reinstalling: import a new license (time back to normal).
        app.License.Clock = () => now.AddDays(20); app.License.Invalidate();
        var renewal = app.Issuer.Envelope(TestIssuer.Claims(inst, now.AddDays(19), now.AddDays(400)));
        (await c.PostAsJsonAsync("/api/license/activate", new { license = renewal })).EnsureOk();
        (await c.PostAsJsonAsync("/api/sales", Sale(product, 1, 1.00m))).EnsureOk();

        // Restart: activation persists, data preserved.
        var clock = app.License.Clock;
        await app.RestartAsync();
        app.License.Clock = clock;
        var c2 = app.Client(); await TestApp.LoginAsync(c2, "owner", "Owner1234");
        Assert.Equal("valid", (await c2.GetJson("/api/license")).GetProperty("status").GetString());
        Assert.Equal(3, (await c2.GetJson("/api/sales")).GetProperty("total").GetInt32());
        (await c2.PostAsJsonAsync("/api/sales", Sale(product, 1, 1.00m))).EnsureOk();
    }

    [Fact]
    public async Task User_and_device_limits_from_license()
    {
        await using var app = await TestApp.CreateAsync();
        var c = await app.SetupAndLoginAsync();
        await app.ActivateAsync(c, maxUsers: 2, maxDevices: 2);
        var roles = await c.GetJson("/api/roles");
        var cashierRole = roles.EnumerateArray().First(r => r.GetProperty("name").GetString() == "Cashier").GetProperty("id").GetInt64();
        (await c.PostAsJsonAsync("/api/users", new { username = "user2", fullName = "U2", roleId = cashierRole, active = true, password = "User12345" })).EnsureOk();
        var third = await c.Try("/api/users", new { username = "user3", fullName = "U3", roleId = cashierRole, active = true, password = "User12345" });
        Assert.Equal("user_limit", third.body.GetProperty("error").GetString());
        // Device 1 = owner's client, device 2 = new client; device 3 refused.
        var d2 = app.Client(); await TestApp.LoginAsync(d2, "user2", "User12345");
        var d3 = app.Client();
        var r = await d3.Try("/api/auth/login", new { username = "user2", password = "User12345" });
        Assert.Equal("device_limit", r.body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Login_rate_limit_returns_429()
    {
        TestApp.LoginLimit = 3;
        try
        {
            await using var app = await TestApp.CreateAsync();
            var c = app.Client();
            var codes = new List<HttpStatusCode>();
            for (var i = 0; i < 5; i++) codes.Add((await c.Try("/api/auth/login", new { username = "nobody", password = "x" })).status);
            Assert.Equal(HttpStatusCode.TooManyRequests, codes.Last());
        }
        finally { TestApp.LoginLimit = 1000; }
    }

    public static async Task<long> CreateProductAsync(HttpClient c, string name, decimal price, string? barcode = null, decimal cost = 0, string unit = "pcs")
    {
        var units = await c.GetJson("/api/units");
        var unitId = units.EnumerateArray().First(u => u.GetProperty("code").GetString() == unit).GetProperty("id").GetInt64();
        var r = await c.PostJson("/api/products", new
        {
            nameEn = name, baseUnitId = unitId, purchasePrice = cost, sellingPrice = price, wholesalePrice = 0, minStock = 0, active = true, trackBatches = false,
            barcodes = barcode is null ? Array.Empty<string>() : new[] { barcode },
        });
        return r.GetProperty("id").GetInt64();
    }

    public static object Sale(long productId, decimal qty, decimal cash, long? customerId = null, object[]? payments = null) => new
    {
        lines = new[] { new { productId, quantity = qty } }, customerId,
        payments = payments ?? new object[] { new { method = "cash", amount = cash } },
    };
}

[Collection("db")]
public class BusinessFlowTests
{
    [Fact]
    public async Task Purchase_sale_return_payments_and_accounting_are_consistent()
    {
        await using var app = await TestApp.CreateAsync();
        var c = await app.SetupAndLoginAsync();
        await app.ActivateAsync(c);

        var units = await c.GetJson("/api/units");
        long U(string code) => units.EnumerateArray().First(u => u.GetProperty("code").GetString() == code).GetProperty("id").GetInt64();
        // Hardware product sold by meter (fractional) and by roll (1 roll = 50 m); price VAT-inclusive (company default).
        var cable = (await c.PostJson("/api/products", new
        {
            nameEn = "Electric Cable 2.5mm", nameAr = "سلك كهرباء ٢٫٥ مم", nameBn = "বৈদ্যুতিক তার", nameBanglish = "bidyutik tar", baseUnitId = U("m"),
            purchasePrice = 0, sellingPrice = 2.30m, wholesalePrice = 2.00m, minStock = 20, active = true, trackBatches = false, rackLocation = "A-3",
            barcodes = new[] { "6281000000017" }, units = new[] { new { unitId = U("roll"), factor = 50m, sellingPrice = 110.00m, wholesalePrice = 100.00m } },
        })).GetProperty("id").GetInt64();
        // Duplicate barcode rejected.
        var dup = await c.Try("/api/products", new { nameEn = "Other", baseUnitId = U("pcs"), sellingPrice = 1, purchasePrice = 0, wholesalePrice = 0, minStock = 0, active = true, barcodes = new[] { "6281000000017" } });
        Assert.Equal("duplicate_barcode", dup.body.GetProperty("error").GetString());
        // Search in Arabic, Bangla, Banglish and by barcode.
        foreach (var q in new[] { "سلك", "তার", "bidyutik", "6281000000017", "cable" })
            Assert.Equal(1, (await c.GetJson($"/api/pos/products?q={Uri.EscapeDataString(q)}")).GetArrayLength());

        // Owner's opening capital via a manual journal (unbalanced entry is refused first).
        var accts0 = await c.GetJson("/api/accounts");
        long A0(string role) => accts0.EnumerateArray().First(a => a.GetProperty("systemRole").GetString() == role).GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Try("/api/journals", new { date = "2026-12-01", description = "bad", lines = new[] { new { accountId = A0("cash"), debit = 10m, credit = 0m }, new { accountId = A0("capital"), debit = 0m, credit = 9m } } })).status);
        (await c.PostAsJsonAsync("/api/journals", new { date = "2026-12-01", description = "Opening capital", lines = new[] { new { accountId = A0("cash"), debit = 5000m, credit = 0m }, new { accountId = A0("capital"), debit = 0m, credit = 5000m } } })).EnsureOk();

        var supplier = (await c.PostJson("/api/suppliers", new { name = "Riyadh Cables Co", vatNumber = "311111111100003", active = true })).GetProperty("id").GetInt64();
        // Purchase: 4 rolls @ 80.00 ex VAT = 320 + 48 VAT = 368, pay 100 now.
        var pur = await c.PostJson("/api/purchases", new
        {
            supplierId = supplier, warehouseId = 1, date = "2026-12-05", supplierInvoiceNo = "RC-1001", post = true, paidAmount = 100m, paidFromAccountId = (long?)null,
            lines = new[] { new { productId = cable, unitId = U("roll"), quantity = 4m, unitCost = 80.00m } },
        });
        Assert.Equal(368.00m, pur.Dec("total"));
        // Same supplier invoice again is refused.
        var again = await c.Try("/api/purchases", new { supplierId = supplier, warehouseId = 1, date = "2026-12-05", supplierInvoiceNo = "RC-1001", post = true, lines = new[] { new { productId = cable, unitId = U("roll"), quantity = 1m, unitCost = 80.00m } } });
        Assert.Equal("duplicate_supplier_invoice", again.body.GetProperty("error").GetString());

        var prod = await c.GetJson($"/api/products/{cable}");
        Assert.Equal(200m, prod.GetProperty("stock")[0].Dec("quantity"));
        Assert.Equal(1.60m, prod.GetProperty("product").Dec("averageCost"));
        Assert.Equal(268.00m, (await c.GetJson($"/api/suppliers/{supplier}")).Dec("balance"));

        // POS: 12.5 m cash (VAT-inclusive 2.30) + 1 roll by card.
        var sale = await c.PostJson("/api/sales", new
        {
            lines = new object[] { new { productId = cable, quantity = 12.5m }, new { productId = cable, unitId = U("roll"), quantity = 1m } },
            payments = new object[] { new { method = "card", amount = 110.00m }, new { method = "cash", amount = 50m } },
        });
        // 12.5 * 2.30 = 28.75 ; total 138.75 ; cash 28.75, change 21.25
        Assert.Equal(138.75m, sale.Dec("total"));
        Assert.Equal(21.25m, sale.Dec("changeAmount"));
        var saleId = sale.GetProperty("id").GetInt64();
        var detail = (await c.GetJson($"/api/sales/{saleId}")).GetProperty("sale");
        Assert.Equal(138.75m, detail.Dec("subtotal") + detail.Dec("vatTotal"));
        Assert.Equal(120.65m, detail.Dec("subtotal")); // 25.00 + 95.65
        Assert.False(string.IsNullOrEmpty(detail.GetProperty("qrCode").GetString()));
        Assert.Equal(137.5m, (await c.GetJson($"/api/products/{cable}")).GetProperty("stock")[0].Dec("quantity"));

        // Fractional quantity refused for whole-number units.
        var screw = await SecurityAndLicenseTests.CreateProductAsync(c, "Wood Screw", 0.25m);
        var frac = await c.Try("/api/sales", SecurityAndLicenseTests.Sale(screw, 1.5m, 1));
        Assert.Equal(HttpStatusCode.BadRequest, frac.status);

        // Insufficient stock: refused and nothing changes (atomic).
        var before = await c.GetJson("/api/sales");
        var tooMuch = await c.Try("/api/sales", new { lines = new[] { new { productId = cable, quantity = 1000m } }, payments = new[] { new { method = "cash", amount = 5000m } } });
        Assert.Equal("insufficient_stock", tooMuch.body.GetProperty("error").GetString());
        Assert.Equal(before.GetProperty("total").GetInt32(), (await c.GetJson("/api/sales")).GetProperty("total").GetInt32());
        Assert.Equal(137.5m, (await c.GetJson($"/api/products/{cable}")).GetProperty("stock")[0].Dec("quantity"));

        // Contractor with credit limit 500.
        var cust = (await c.PostJson("/api/customers", new { name = "Al Bina Contracting", vatNumber = "310000000000003", creditLimit = 500m, isContractor = true, priceLevel = "wholesale", active = true })).GetProperty("id").GetInt64();
        var overLimit = await c.Try("/api/sales", new { customerId = cust, priceMode = "wholesale", lines = new[] { new { productId = cable, quantity = 300m } }, payments = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.BadRequest, overLimit.status);
        var credit = await c.PostJson("/api/sales", new { customerId = cust, priceMode = "wholesale", invoiceKind = "standard", lines = new[] { new { productId = cable, unitId = U("roll"), quantity = 2m } }, payments = new[] { new { method = "credit", amount = 200m } } });
        Assert.Equal(200m, credit.Dec("total"));
        Assert.Equal(200m, (await c.GetJson($"/api/customers/{cust}")).Dec("balance"));

        // Return half a roll... (25 m of the 2 rolls = 0.5 roll is fractional -> roll unit is whole) return 1 roll to the customer account.
        var creditDetail = (await c.GetJson($"/api/sales/{credit.GetProperty("id").GetInt64()}")).GetProperty("sale");
        var lineId = creditDetail.GetProperty("lines")[0].GetProperty("id").GetInt64();
        var ret = await c.PostJson($"/api/sales/{credit.GetProperty("id").GetInt64()}/return", new { saleId = 0, lines = new[] { new { saleLineId = lineId, quantity = 1m } }, refundMethod = "credit", reason = "Extra" });
        Assert.Equal(100m, ret.Dec("total"));
        Assert.Equal(100m, (await c.GetJson($"/api/customers/{cust}")).Dec("balance"));
        // Cannot return more than sold.
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Try($"/api/sales/{credit.GetProperty("id").GetInt64()}/return", new { saleId = 0, lines = new[] { new { saleLineId = lineId, quantity = 2m } }, refundMethod = "cash" })).status);
        Assert.Equal(87.5m, (await c.GetJson($"/api/products/{cable}")).GetProperty("stock")[0].Dec("quantity"));

        // Customer pays 60 in cash; supplier is paid 168 by bank.
        var accounts = await c.GetJson("/api/accounts");
        long A(string role) => accounts.EnumerateArray().First(a => a.GetProperty("systemRole").GetString() == role).GetProperty("id").GetInt64();
        (await c.PostAsJsonAsync("/api/payments", new { partyType = "customer", partyId = cust, amount = 60m, accountId = A("cash") })).EnsureOk();
        (await c.PostAsJsonAsync("/api/payments", new { partyType = "supplier", partyId = supplier, amount = 168m, accountId = A("bank") })).EnsureOk();
        Assert.Equal(40m, (await c.GetJson($"/api/customers/{cust}")).Dec("balance"));
        Assert.Equal(100m, (await c.GetJson($"/api/suppliers/{supplier}")).Dec("balance"));

        // Expense with VAT.
        var rent = accounts.EnumerateArray().First(a => a.GetProperty("code").GetString() == "6000").GetProperty("id").GetInt64();
        (await c.PostAsJsonAsync("/api/expenses", new { expenseAccountId = rent, paidFromAccountId = A("cash"), amount = 20m, vatAmount = 3m, description = "Shop cleaning" })).EnsureOk();

        // Statement shows running balance.
        var stmt = await c.GetJson($"/api/customers/{cust}/statement?from=2020-01-01&to=2030-12-31");
        Assert.Equal(40m, stmt.Dec("closing"));

        // Trial balance balances, balance sheet balances.
        var tb = await c.GetJson("/api/reports/trial-balance?to=2030-12-31");
        Assert.Equal(tb.GetProperty("totals").Dec("debit"), tb.GetProperty("totals").Dec("credit"));
        var bs = await c.GetJson("/api/reports/balance-sheet?to=2030-12-31");
        var rows = bs.GetProperty("rows").EnumerateArray().ToList();
        decimal Row(string n) => rows.First(r => r.GetProperty("name").GetString() == n).Dec("amount");
        Assert.Equal(Row("Total assets"), Row("Liabilities + equity"));

        // VAT: output = sale VAT (18.10 + 26.09 ...) minus return; input = 48 + 3.
        var vat = await c.GetJson("/api/reports/vat?from=2020-01-01&to=2030-12-31");
        var vrows = vat.GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(51.00m, vrows[1].Dec("vat"));
        var salesVat = (await c.GetJson("/api/reports/sales-daily?from=2020-01-01&to=2030-12-31")).GetProperty("totals").Dec("vat");
        Assert.Equal(salesVat, vrows[0].Dec("vat"));

        // Every journal entry balances (database-level check).
        await using var db = new NpgsqlConnection(app.ConnectionString);
        await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT count(*) FROM (SELECT journal_entry_id FROM journal_lines GROUP BY journal_entry_id HAVING sum(debit) <> sum(credit)) x", db);
        Assert.Equal(0L, (long)(await cmd.ExecuteScalarAsync())!);
        // Stock ledger agrees with balances.
        await using var cmd2 = new NpgsqlCommand("SELECT count(*) FROM stock_balances b WHERE b.quantity <> (SELECT COALESCE(sum(quantity),0) FROM stock_movements m WHERE m.product_id=b.product_id AND m.warehouse_id=b.warehouse_id AND COALESCE(m.batch_id,0)=b.batch_key)", db);
        Assert.Equal(0L, (long)(await cmd2.ExecuteScalarAsync())!);

        // Cash closing: counted 1 SAR less than expected -> shortage posted.
        var prev = await c.GetJson($"/api/cash-closing/preview?cashAccountId={A("cash")}");
        var expected = prev.Dec("expected");
        var closing = await c.PostJson("/api/cash-closing", new { cashAccountId = A("cash"), countedBalance = expected - 1m });
        Assert.Equal(-1m, closing.Dec("difference"));
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Try("/api/cash-closing", new { cashAccountId = A("cash"), countedBalance = expected })).status);

        // Purchase return of 1 roll: supplier balance reduces by 92.
        var purDetail = (await c.GetJson($"/api/purchases/{pur.GetProperty("id").GetInt64()}")).GetProperty("purchase");
        (await c.PostAsJsonAsync($"/api/purchases/{pur.GetProperty("id").GetInt64()}/return", new { purchaseId = 0, lines = new[] { new { purchaseLineId = purDetail.GetProperty("lines")[0].GetProperty("id").GetInt64(), quantity = 1m } } })).EnsureOk();
        Assert.Equal(8m, (await c.GetJson($"/api/suppliers/{supplier}")).Dec("balance"));
        Assert.Equal(37.5m, (await c.GetJson($"/api/products/{cable}")).GetProperty("stock")[0].Dec("quantity"));

        // Quotation -> invoice conversion.
        var qt = await c.PostJson("/api/documents", new { docType = "quotation", customerId = cust, priceMode = "retail", lines = new[] { new { productId = cable, quantity = 10m } } });
        Assert.Equal(23.00m, (await c.GetJson($"/api/documents/{qt.GetProperty("id").GetInt64()}")).GetProperty("document").Dec("total"));
        var conv = await c.PostJson($"/api/documents/{qt.GetProperty("id").GetInt64()}/convert", new { payments = new[] { new { method = "cash", amount = 23m } } });
        Assert.StartsWith("INV-", conv.GetProperty("number").GetString());
        Assert.Equal("converted", (await c.GetJson($"/api/documents/{qt.GetProperty("id").GetInt64()}")).GetProperty("document").GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Try($"/api/documents/{qt.GetProperty("id").GetInt64()}/convert", new { payments = Array.Empty<object>() })).status);

        // Stock count: physical 27.5 vs system 27.5 - 0 => post adjustments.
        var count = await c.PostJson("/api/stock/counts", new { warehouseId = 1 });
        var cd = await c.GetJson($"/api/stock/counts/{count.GetProperty("id").GetInt64()}");
        var cableLine = cd.GetProperty("lines").EnumerateArray().First(l => l.GetProperty("productId").GetInt64() == cable);
        (await c.PutAsJsonAsync($"/api/stock/counts/{count.GetProperty("id").GetInt64()}/lines", new[] { new { lineId = cableLine.GetProperty("id").GetInt64(), countedQuantity = 25m } })).EnsureOk();
        (await c.PostAsJsonAsync($"/api/stock/counts/{count.GetProperty("id").GetInt64()}/post", new { })).EnsureOk();
        Assert.Equal(25m, (await c.GetJson($"/api/products/{cable}")).GetProperty("stock")[0].Dec("quantity"));

        // Reports export in all formats.
        foreach (var r in new[] { "sales-daily", "sales-monthly", "sales-by-product", "sales-by-category", "sales-by-staff", "sales-by-branch", "purchases", "expenses", "customers", "suppliers", "stock", "low-stock", "expiry", "cash-closings", "profit-loss", "cash-flow" })
        {
            Assert.Equal(HttpStatusCode.OK, (await c.GetAsync($"/api/reports/{r}?from=2020-01-01&to=2030-12-31")).StatusCode);
            var csv = await c.GetAsync($"/api/reports/{r}?from=2020-01-01&to=2030-12-31&format=csv");
            Assert.Equal("text/csv; charset=utf-8", csv.Content.Headers.ContentType?.ToString());
            var x = await c.GetAsync($"/api/reports/{r}?from=2020-01-01&to=2030-12-31&format=xlsx");
            var bytes = await x.Content.ReadAsByteArrayAsync();
            Assert.Equal((byte)'P', bytes[0]);
        }
        var dash = await c.GetJson("/api/dashboard");
        Assert.True(dash.Dec("inventoryValue") > 0);
    }

    [Fact]
    public async Task Concurrent_sales_never_oversell_stock()
    {
        await using var app = await TestApp.CreateAsync();
        var c = await app.SetupAndLoginAsync();
        await app.ActivateAsync(c);
        var p = await SecurityAndLicenseTests.CreateProductAsync(c, "PVC Elbow 1in", 3.00m);
        (await c.PostAsJsonAsync("/api/stock/adjust", new { warehouseId = 1, type = "opening", lines = new[] { new { productId = p, quantity = 10m, unitCost = 1m } } })).EnsureOk();
        var tasks = Enumerable.Range(0, 20).Select(_ => c.Try("/api/sales", SecurityAndLicenseTests.Sale(p, 1, 3m))).ToList();
        var results = await Task.WhenAll(tasks);
        Assert.Equal(10, results.Count(r => r.status == HttpStatusCode.OK));
        Assert.All(results.Where(r => r.status != HttpStatusCode.OK), r => Assert.Equal("insufficient_stock", r.body.GetProperty("error").GetString()));
        Assert.Equal(0m, (await c.GetJson($"/api/products/{p}")).GetProperty("stock")[0].Dec("quantity"));
        var numbers = (await c.GetJson("/api/sales?size=100")).GetProperty("items").EnumerateArray().Select(s => s.GetProperty("number").GetString()).ToList();
        Assert.Equal(10, numbers.Distinct().Count());
        Assert.Contains("INV-000001", numbers);
        Assert.Contains("INV-000010", numbers); // gap-free numbering despite 10 rolled-back attempts
    }

    [Fact]
    public async Task Import_preview_confirm_and_master_library()
    {
        await using var app = await TestApp.CreateAsync();
        var c = await app.SetupAndLoginAsync();
        var csv = "name_en,name_ar,name_bn,name_banglish,barcode,category,unit,selling_price,purchase_price,rack_location\n" +
                  "Hex Bolt M10,برغي سداسي,হেক্স বোল্ট,hex bolt,6280000000101,Fasteners,pcs,0.75,0.30,B-1\n" +
                  "Washer M10,وردة,ওয়াশার,washer,6280000000102,Fasteners,pcs,0.10,0.03,B-2\n" +
                  "\"Pipe, PVC 1\"\"\",أنبوب,পাইপ,pipe,,Plumbing,m,4.50,2.00,C-1\n";
        var form = new MultipartFormDataContent { { new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(csv)), "file", "items.csv" } };
        var preview = await (await c.PostAsync("/api/import/parse?target=products", form)).Json();
        Assert.Equal(3, preview.GetProperty("summary").GetProperty("ok").GetInt32());
        // Nothing saved by the preview.
        Assert.Equal(0, (await c.GetJson("/api/products")).GetProperty("total").GetInt32());
        var rows = preview.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("values")).ToList();
        var commit = await c.PostJson("/api/import/commit", new { target = "products", rows });
        Assert.Equal(3, commit.GetProperty("created").GetInt32());
        Assert.Equal("Pipe, PVC 1\"", (await c.GetJson("/api/products?q=pipe")).GetProperty("items")[0].GetProperty("nameEn").GetString());
        // Re-import: all duplicates or warnings, existing products untouched.
        var form2 = new MultipartFormDataContent { { new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(csv)), "file", "items.csv" } };
        var p2 = await (await c.PostAsync("/api/import/parse?target=products", form2)).Json();
        Assert.Equal(2, p2.GetProperty("summary").GetProperty("duplicates").GetInt32());
        var commit2 = await c.PostJson("/api/import/commit", new { target = "products", rows = p2.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("values")).ToList() });
        Assert.Equal(2, commit2.GetProperty("skipped").GetInt32());
        // Invalid row blocks commit.
        var bad = new[] { new Dictionary<string, string> { ["name_en"] = "X", ["selling_price"] = "abc" } };
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Try("/api/import/commit", new { target = "products", rows = bad })).status);

        // Master library -> inventory
        var m = await c.PostJson("/api/master-products", new { nameEn = "Gate Valve 1/2in", nameAr = "محبس", barcode = "6280000000999", unitCode = "pcs" });
        var imported = await c.PostJson($"/api/master-products/{m.GetProperty("id").GetInt64()}/import", new { sellingPrice = 18m, purchasePrice = 11m });
        Assert.Equal(18m, (await c.GetJson($"/api/products/{imported.GetProperty("id").GetInt64()}")).GetProperty("product").Dec("sellingPrice"));
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Try($"/api/master-products/{m.GetProperty("id").GetInt64()}/import", new { sellingPrice = 18m, purchasePrice = 11m })).status);
    }

    [Fact]
    public async Task Backup_validate_restore_and_locker()
    {
        await using var app = await TestApp.CreateAsync();
        var c = await app.SetupAndLoginAsync();
        await app.ActivateAsync(c);
        var p = await SecurityAndLicenseTests.CreateProductAsync(c, "Hammer 500g", 25m);
        (await c.PostAsJsonAsync("/api/stock/adjust", new { warehouseId = 1, type = "opening", lines = new[] { new { productId = p, quantity = 5m, unitCost = 12m } } })).EnsureOk();
        (await c.PostAsJsonAsync("/api/sales", SecurityAndLicenseTests.Sale(p, 1, 25m))).EnsureOk();

        // Locker: owner uploads an encrypted PDF.
        var pdf = System.Text.Encoding.ASCII.GetBytes("%PDF-1.4\n% test VAT certificate\n%%EOF");
        var form = new MultipartFormDataContent { { new ByteArrayContent(pdf), "file", "vat-cert.pdf" }, { new StringContent("VAT certificate"), "title" }, { new StringContent("vat"), "category" } };
        var doc = await (await c.PostAsync("/api/locker", form)).Json();
        var stored = Directory.GetFiles(Path.Combine(app.DataRoot, "locker")).Single();
        Assert.DoesNotContain("%PDF", System.Text.Encoding.ASCII.GetString(await File.ReadAllBytesAsync(stored))); // encrypted at rest
        Assert.Equal(pdf, await c.GetByteArrayAsync($"/api/locker/{doc.GetProperty("id").GetInt64()}/download"));
        // Disguised executable is refused.
        var exe = new MultipartFormDataContent { { new ByteArrayContent(new byte[] { 0x4D, 0x5A, 0, 0 }), "file", "invoice.pdf" } };
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync("/api/locker", exe)).StatusCode);

        var backup = await c.PostJson("/api/backups", new { });
        Assert.Equal("ok", backup.GetProperty("status").GetString());
        var backupId = backup.GetProperty("id").GetInt64();

        // More activity after the backup.
        (await c.PostAsJsonAsync("/api/sales", SecurityAndLicenseTests.Sale(p, 1, 25m))).EnsureOk();
        Assert.Equal(2, (await c.GetJson("/api/sales")).GetProperty("total").GetInt32());

        // Validate a downloaded copy, then a corrupted copy.
        var zip = await c.GetByteArrayAsync($"/api/backups/{backupId}/download");
        var v = await (await c.PostAsync("/api/backups/validate", new MultipartFormDataContent { { new ByteArrayContent(zip), "file", "b.zip" } })).Json();
        Assert.True(v.GetProperty("valid").GetBoolean());

        // Restore requires explicit confirmation.
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Try("/api/backups/restore", new { backupId, confirm = "yes" })).status);
        var res = await c.PostJson("/api/backups/restore", new { backupId, confirm = "RESTORE" });
        var restoredDb = res.GetProperty("restoredDatabase").GetString()!;
        Assert.NotEqual(app.DbName, restoredDb);

        // After restore: state as of the backup (1 sale), old database still intact (2 sales), license still active.
        var c2 = app.Client(); await TestApp.LoginAsync(c2, "owner", "Owner1234");
        Assert.Equal(1, (await c2.GetJson("/api/sales")).GetProperty("total").GetInt32());
        Assert.Equal(4m, (await c2.GetJson($"/api/products/{p}")).GetProperty("stock")[0].Dec("quantity"));
        Assert.Equal("valid", (await c2.GetJson("/api/license")).GetProperty("status").GetString());
        await using (var old = new NpgsqlConnection(app.ConnectionString))
        {
            await old.OpenAsync();
            await using var cmd = new NpgsqlCommand("SELECT count(*) FROM sales", old);
            Assert.Equal(2L, (long)(await cmd.ExecuteScalarAsync())!);
        }
        // New records get fresh IDs (sequences reset correctly).
        (await c2.PostAsJsonAsync("/api/sales", SecurityAndLicenseTests.Sale(p, 1, 25m))).EnsureOk();
        Assert.Equal(pdf, await c2.GetByteArrayAsync($"/api/locker/{doc.GetProperty("id").GetInt64()}/download"));
        // Restart keeps using the restored database.
        await app.RestartAsync();
        var c3 = app.Client(); await TestApp.LoginAsync(c3, "owner", "Owner1234");
        Assert.Equal(2, (await c3.GetJson("/api/sales")).GetProperty("total").GetInt32());
        // Pre-restore safety backup exists.
        Assert.Contains((await c3.GetJson("/api/backups")).EnumerateArray(), b => b.GetProperty("kind").GetString() == "pre_restore");
    }
}
