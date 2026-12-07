using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using Xunit;

namespace SmartBusinessHub.Tests;

/// <summary>1.1.0: cafeteria POS (sizes, add-ons, notes, order type, untracked stock), bulk images, templates, menu import rows.</summary>
[Collection("db")]
public class CafeteriaAndImageTests
{
    // Smallest valid images (magic bytes are checked by the server).
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private static async Task<long> PcsAsync(HttpClient c) =>
        (await c.GetJson("/api/units")).EnumerateArray().First(u => u.GetProperty("code").GetString() == "pcs").GetProperty("id").GetInt64();

    [Fact]
    public async Task Cafeteria_sale_prices_sizes_and_addons_on_the_server_and_skips_stock_for_made_to_order_items()
    {
        await using var app = await TestApp.CreateAsync();
        var c = await app.SetupAndLoginAsync("cafeteria");
        await app.ActivateAsync(c);
        var me = await c.GetJson("/api/auth/me");
        Assert.Equal("cafeteria", me.GetProperty("company").GetProperty("posMode").GetString());

        var unit = await PcsAsync(c);
        var created = await c.PostJson("/api/products", new
        {
            nameEn = "Chicken Shawarma", nameAr = "شاورما دجاج", baseUnitId = unit, purchasePrice = 0, sellingPrice = 8m, wholesalePrice = 0, minStock = 0, active = true,
            trackBatches = false, trackStock = false, barcodes = Array.Empty<string>(),
            options = new object[]
            {
                new { kind = "size", name = "Small", nameAr = "صغير", price = 8m }, new { kind = "size", name = "Large", nameAr = "كبير", price = 12m },
                new { kind = "addon", name = "Extra cheese", nameAr = "جبنة", price = 2m }, new { kind = "addon", name = "No onion", price = 0m },
            },
        });
        var id = created.GetProperty("id").GetInt64();
        var product = (await c.GetJson($"/api/products/{id}")).GetProperty("product");
        Assert.False(product.GetProperty("trackStock").GetBoolean());
        var opts = product.GetProperty("options").EnumerateArray().ToList();
        Assert.Equal(4, opts.Count);
        long Opt(string n) => opts.First(o => o.GetProperty("name").GetString() == n).GetProperty("id").GetInt64();

        // Duplicate option names and bad kinds are refused.
        var dup = await c.Try("/api/products", new { nameEn = "X", baseUnitId = unit, sellingPrice = 1m, active = true, barcodes = Array.Empty<string>(),
            options = new object[] { new { kind = "size", name = "S", price = 1m }, new { kind = "size", name = "S", price = 2m } } });
        Assert.Equal(HttpStatusCode.BadRequest, dup.status);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Try("/api/products", new { nameEn = "Y", baseUnitId = unit, sellingPrice = 1m, active = true, barcodes = Array.Empty<string>(),
            options = new object[] { new { kind = "topping", name = "S", price = 1m } } })).status);

        // POS catalog lists options.
        var pos = (await c.GetJson("/api/pos/products?take=1000")).EnumerateArray().First(p => p.GetProperty("id").GetInt64() == id);
        Assert.Equal(4, pos.GetProperty("options").GetArrayLength());

        // Large + extra cheese = 14 each; the browser's price is ignored (cashier cannot override): 2 x 14 = 28.
        var sale = new
        {
            lines = new object[] { new { productId = id, quantity = 2m, sizeOptionId = Opt("Large"), addonIds = new[] { Opt("Extra cheese"), Opt("No onion") }, note = "no tomato" } },
            payments = new object[] { new { method = "cash", amount = 30m } }, orderType = "takeaway", notes = "Table 4",
        };
        var preview = await c.PostJson("/api/sales/preview", sale);
        Assert.Equal(28m, preview.Dec("total"));
        var s = await c.PostJson("/api/sales", sale);
        var detail = await c.GetJson($"/api/sales/{s.GetProperty("id").GetInt64()}");
        var d = detail.GetProperty("sale");
        Assert.Equal("takeaway", d.GetProperty("orderType").GetString());
        Assert.Equal(28m, d.Dec("total"));
        Assert.Equal(2m, d.Dec("changeAmount"));
        var line = d.GetProperty("lines")[0];
        Assert.Equal("Chicken Shawarma - Large", line.GetProperty("description").GetString());
        Assert.Contains("Extra cheese", line.GetProperty("optionsText").GetString());
        Assert.Equal("no tomato", line.GetProperty("note").GetString());
        Assert.Equal(14m, line.Dec("unitPrice"));

        // No stock was needed or moved for a made-to-order item (negative stock is not allowed by default).
        var stock = (await c.GetJson($"/api/products/{id}")).GetProperty("stock");
        Assert.Equal(0, stock.GetArrayLength());

        // A size from another product, an inactive size, and a bad order type are refused.
        var other = await SecurityAndLicenseTests.CreateProductAsync(c, "Tea", 2m);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Try("/api/sales/preview", new { lines = new object[] { new { productId = other, quantity = 1m, sizeOptionId = Opt("Large") } }, payments = Array.Empty<object>() })).status);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Try("/api/sales/preview", new { lines = new object[] { new { productId = id, quantity = 1m } }, payments = Array.Empty<object>(), orderType = "drive" })).status);

        // Editing the product without options leaves them unchanged; a new list replaces them (Large deactivated).
        var p = (await c.GetJson($"/api/products/{id}")).GetProperty("product");
        (await c.PutAsJsonAsync($"/api/products/{id}", new { nameEn = "Chicken Shawarma", baseUnitId = unit, sellingPrice = 8m, active = true, trackStock = false, barcodes = Array.Empty<string>(), version = p.GetProperty("version").GetInt64() })).EnsureOk();
        Assert.Equal(4, (await c.GetJson($"/api/products/{id}")).GetProperty("product").GetProperty("options").GetArrayLength());
        p = (await c.GetJson($"/api/products/{id}")).GetProperty("product");
        (await c.PutAsJsonAsync($"/api/products/{id}", new { nameEn = "Chicken Shawarma", baseUnitId = unit, sellingPrice = 8m, active = true, trackStock = false, barcodes = Array.Empty<string>(), version = p.GetProperty("version").GetInt64(),
            options = new object[] { new { kind = "size", name = "Small", nameAr = "صغير", price = 8m }, new { kind = "size", name = "Large", price = 13m, active = false } } })).EnsureOk();
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Try("/api/sales/preview", new { lines = new object[] { new { productId = id, quantity = 1m, sizeOptionId = Opt("Large") } }, payments = Array.Empty<object>() })).status);
        // The historical sale is unchanged.
        Assert.Equal(28m, (await c.GetJson($"/api/sales/{s.GetProperty("id").GetInt64()}")).GetProperty("sale").Dec("total"));

        // Retail products still track stock as before.
        Assert.True((await c.GetJson($"/api/products/{other}")).GetProperty("product").GetProperty("trackStock").GetBoolean());
    }

    [Fact]
    public async Task Pos_mode_setting_is_saved_and_validated()
    {
        await using var app = await TestApp.CreateAsync();
        var c = await app.SetupAndLoginAsync();
        await app.ActivateAsync(c);
        var s = await c.GetJson("/api/settings");
        Assert.Equal("retail", s.GetProperty("posMode").GetString());
        var body = JsonSerializer.Deserialize<Dictionary<string, object?>>(s.GetRawText())!;
        body["posMode"] = "cafeteria"; body["kitchenTicketAuto"] = true;
        (await c.PutAsJsonAsync("/api/settings", body)).EnsureOk();
        var me = (await c.GetJson("/api/auth/me")).GetProperty("company");
        Assert.Equal("cafeteria", me.GetProperty("posMode").GetString());
        Assert.True(me.GetProperty("kitchenTicketAuto").GetBoolean());
        body["posMode"] = "bistro";
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync("/api/settings", body)).StatusCode);
    }

    [Fact]
    public async Task Users_list_works_for_users_that_were_never_locked()
    {
        await using var app = await TestApp.CreateAsync();
        var c = await app.SetupAndLoginAsync();
        var users = await c.GetJson("/api/users");
        Assert.False(users[0].GetProperty("locked").GetBoolean());
    }

    [Fact]
    public async Task Bulk_images_match_by_sku_barcode_and_name_and_replace_only_with_approval()
    {
        await using var app = await TestApp.CreateAsync();
        var c = await app.SetupAndLoginAsync();
        await app.ActivateAsync(c);
        var unit = await PcsAsync(c);
        var food = (await c.PostJson("/api/products", new { sku = "FOOD001", nameEn = "Falafel plate", baseUnitId = unit, sellingPrice = 9m, active = true, barcodes = Array.Empty<string>() })).GetProperty("id").GetInt64();
        var water = await SecurityAndLicenseTests.CreateProductAsync(c, "Mineral water", 1m, barcode: "6281000000024");
        var tea1 = await SecurityAndLicenseTests.CreateProductAsync(c, "Karak tea", 2m);
        var tea2 = (await c.PostJson("/api/products", new { sku = "T2", nameEn = "Karak  Tea", baseUnitId = unit, sellingPrice = 3m, active = true, barcodes = Array.Empty<string>() })).GetProperty("id").GetInt64();

        var m = await c.PostJson("/api/images/match", new
        {
            target = "products",
            items = new object[]
            {
                new { key = "a", fileName = "Food001.jpg" },                                  // file name = SKU (case-insensitive)
                new { key = "b", fileName = "6281000000024.png" },                            // file name = barcode
                new { key = "c", fileName = "karak-tea.webp" },                               // two products with this name
                new { key = "d", fileName = "photo-17.png", barcode = "6281000000024" },     // mapping sheet
                new { key = "e", fileName = "unknown.jpg" },
                new { key = "f", fileName = "food001.JPG" },
            },
        });
        var items = m.GetProperty("items").EnumerateArray().ToDictionary(i => i.GetProperty("key").GetString()!);
        Assert.Equal("matched", items["a"].GetProperty("status").GetString());
        Assert.Equal(food, items["a"].GetProperty("matches")[0].GetProperty("id").GetInt64());
        Assert.Equal(water, items["b"].GetProperty("matches")[0].GetProperty("id").GetInt64());
        Assert.Equal("ambiguous", items["c"].GetProperty("status").GetString());
        Assert.Equal(new[] { tea1, tea2 }.OrderBy(x => x), items["c"].GetProperty("matches").EnumerateArray().Select(x => x.GetProperty("id").GetInt64()).OrderBy(x => x));
        Assert.Equal(water, items["d"].GetProperty("matches")[0].GetProperty("id").GetInt64());
        Assert.Equal("none", items["e"].GetProperty("status").GetString());
        Assert.Equal("matched", items["f"].GetProperty("status").GetString());

        async Task<HttpResponseMessage> Apply(long id, bool? replace, byte[] bytes, string name = "Food001.png")
        {
            var form = new MultipartFormDataContent { { new ByteArrayContent(bytes), "file", name } };
            return await c.PostAsync($"/api/images/apply?target=products&id={id}" + (replace is null ? "" : "&replace=" + replace.Value.ToString().ToLower()), form);
        }
        (await Apply(food, null, Png)).EnsureOk();
        var first = (await c.GetJson($"/api/products/{food}")).GetProperty("product").GetProperty("imagePath").GetString();
        Assert.NotNull(first);
        // Second image without approval: refused, existing image unchanged.
        var refused = await Apply(food, false, Png);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("image_exists", await refused.Content.ReadAsStringAsync());
        Assert.Equal(first, (await c.GetJson($"/api/products/{food}")).GetProperty("product").GetProperty("imagePath").GetString());
        // With approval: replaced; the old file stays on disk.
        (await Apply(food, true, Png)).EnsureOk();
        var second = (await c.GetJson($"/api/products/{food}")).GetProperty("product").GetProperty("imagePath").GetString();
        Assert.NotEqual(first, second);
        Assert.True(File.Exists(Path.Combine(app.DataRoot, "uploads", "products", first!)) || Directory.GetFiles(app.DataRoot, first!, SearchOption.AllDirectories).Length == 1);
        // Not an image: refused by content check.
        Assert.Equal(HttpStatusCode.BadRequest, (await Apply(water, null, System.Text.Encoding.ASCII.GetBytes("MZ fake exe"), "x.png")).StatusCode);
        // Matching now reports the image.
        var again = await c.PostJson("/api/images/match", new { target = "products", items = new object[] { new { key = "a", fileName = "FOOD001.jpg" } } });
        Assert.Equal(second, again.GetProperty("items")[0].GetProperty("matches")[0].GetProperty("imagePath").GetString());

        // Mapping sheet without a name column is accepted.
        var csv = "image_filename,sku\nFood001.jpg,FOOD001\n";
        var mf = new MultipartFormDataContent { { new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(csv)), "file", "map.csv" } };
        var rows = (await (await c.PostAsync("/api/images/mapping", mf)).Json()).GetProperty("rows");
        Assert.Equal("FOOD001", rows[0].GetProperty("sku").GetString());

        // Library target.
        var lib = await c.PostJson("/api/master-products", new { nameEn = "Gate Valve", barcode = "6280000000999", unitCode = "pcs" });
        var lm = await c.PostJson("/api/images/match", new { target = "master", items = new object[] { new { key = "x", fileName = "6280000000999.jpg" } } });
        Assert.Equal(lib.GetProperty("id").GetInt64(), lm.GetProperty("items")[0].GetProperty("matches")[0].GetProperty("id").GetInt64());
    }

    [Fact]
    public async Task Templates_keep_examples_off_the_imported_sheet_and_cafeteria_rows_import_sizes()
    {
        await using var app = await TestApp.CreateAsync();
        var c = await app.SetupAndLoginAsync();
        await app.ActivateAsync(c);
        foreach (var kind in new[] { "hardware", "supermarket", "cafeteria", "images" })
        {
            var bytes = await (await c.GetAsync($"/api/import/templates/{kind}")).EnsureOk().Content.ReadAsByteArrayAsync();
            using var wb = new XLWorkbook(new MemoryStream(bytes));
            Assert.Equal(1, wb.Worksheets.First().LastRowUsed()!.RowNumber()); // header only
            Assert.Contains("image_filename", wb.Worksheets.First().Row(1).Cells().Select(x => x.GetString()));
            // Importing the template as-is creates nothing.
            if (kind != "images")
            {
                var form = new MultipartFormDataContent { { new ByteArrayContent(bytes), "file", kind + ".xlsx" } };
                var r = await (await c.PostAsync("/api/import/parse?target=products", form)).Json();
                Assert.Equal(0, r.GetProperty("summary").GetProperty("total").GetInt32());
            }
        }
        Assert.Equal(0, (await c.GetJson("/api/products")).GetProperty("total").GetInt32());

        // The old CSV format (no new columns) still imports.
        var old = "sku,name_en,unit,selling_price\nOLD1,Old style item,pcs,5\n";
        var p = await (await c.PostAsync("/api/import/parse?target=products", new MultipartFormDataContent { { new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(old)), "file", "old.csv" } })).Json();
        Assert.Equal(1, p.GetProperty("summary").GetProperty("ok").GetInt32());

        // Rows from the Smart PDF menu importer: validated without a file, then committed.
        var rows = new object[]
        {
            new Dictionary<string, string> { ["name_en"] = "Chicken Shawarma", ["name_ar"] = "شاورما دجاج", ["category"] = "Shawarma", ["sizes"] = "Small/صغير=8|Large/كبير=12", ["track_stock"] = "no", ["image_filename"] = "FOOD001.jpg" },
            new Dictionary<string, string> { ["name_en"] = "Karak tea", ["selling_price"] = "2", ["track_stock"] = "no" },
            new Dictionary<string, string> { ["name_en"] = "Bad", ["sizes"] = "Small=abc" },
        };
        var v = await c.PostJson("/api/import/validate", new { target = "products", rows });
        Assert.Equal(new[] { "new", "new", "error" }, v.GetProperty("rows").EnumerateArray().Select(x => x.GetProperty("status").GetString()));
        Assert.Equal(0, (await c.GetJson("/api/products")).GetProperty("total").GetInt32() - 0); // nothing written by validate
        var commit = await c.PostJson("/api/import/commit", new { target = "products", rows = rows.Take(2) });
        Assert.Equal(2, commit.GetProperty("created").GetInt32());
        var res = commit.GetProperty("results")[0];
        Assert.Equal("FOOD001.jpg", res.GetProperty("imageFilename").GetString());
        var shawarma = (await c.GetJson($"/api/products/{res.GetProperty("id").GetInt64()}")).GetProperty("product");
        Assert.Equal(8m, shawarma.Dec("sellingPrice"));
        Assert.False(shawarma.GetProperty("trackStock").GetBoolean());
        Assert.Equal(new[] { "Small", "Large" }, shawarma.GetProperty("options").EnumerateArray().Select(o => o.GetProperty("name").GetString()));

        // Library: each size becomes its own item. Re-importing is a duplicate (skipped), existing items untouched.
        var lib = await c.PostJson("/api/import/commit", new { target = "master", rows = rows.Take(1) });
        Assert.Equal(2, lib.GetProperty("results")[0].GetProperty("ids").GetArrayLength());
        var again = await c.PostJson("/api/import/validate", new { target = "products", rows = rows.Take(1) });
        Assert.Contains("same name", again.GetProperty("rows")[0].GetProperty("warnings")[0].GetString());
    }
}
