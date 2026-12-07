using System.Text;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using SmartBusinessHub.Api.Data;
using SmartBusinessHub.Api.Domain;

namespace SmartBusinessHub.Api.Services;

public record ProductUnitDto(long UnitId, decimal Factor, decimal? SellingPrice, decimal? WholesalePrice);
public record ProductOptionDto(string Kind, string Name, string? NameAr, decimal Price, bool Active = true);
public record ProductDto(
    string? Sku, string NameEn, string? NameAr, string? NameBn, string? NameBanglish, string? Description, long? CategoryId, long? BrandId,
    long BaseUnitId, string? Size, string? Variant, decimal PurchasePrice, decimal SellingPrice, decimal WholesalePrice, decimal? VatRate,
    decimal MinStock, long? DefaultSupplierId, string? RackLocation, bool TrackBatches, bool Active, List<string>? Barcodes, List<ProductUnitDto>? Units,
    uint? Version = null, bool? TrackStock = null, List<ProductOptionDto>? Options = null);

public class ProductService(AppDbContext db, NumberingService numbers, SettingsService settings, ICurrentUser user, AuditService audit)
{
    public static string NormalizeBarcode(string b) => new string(b.Where(c => !char.IsWhiteSpace(c)).ToArray());

    public async Task<Product> SaveAsync(long? id, ProductDto d)
    {
        if (string.IsNullOrWhiteSpace(d.NameEn) && string.IsNullOrWhiteSpace(d.NameAr)) throw new BusinessException("Enter a product name (English or Arabic).");
        if (d.SellingPrice < 0 || d.PurchasePrice < 0 || d.WholesalePrice < 0) throw new BusinessException("Prices cannot be negative.");
        if (d.MinStock < 0) throw new BusinessException("Minimum stock cannot be negative.");
        if (!await db.Units.AnyAsync(u => u.Id == d.BaseUnitId)) throw new BusinessException("Choose a valid unit.");
        var barcodes = (d.Barcodes ?? new()).Select(NormalizeBarcode).Where(b => b.Length > 0).Distinct().ToList();
        if (barcodes.Any(b => b.Length > 64)) throw new BusinessException("Barcode is too long.");
        foreach (var u in d.Units ?? new())
        {
            if (u.Factor <= 0) throw new BusinessException("Unit conversion factor must be greater than zero.");
            if (u.UnitId == d.BaseUnitId) throw new BusinessException("An extra unit cannot be the same as the base unit.");
        }
        if ((d.Units ?? new()).GroupBy(u => u.UnitId).Any(g => g.Count() > 1)) throw new BusinessException("Each unit can only be added once.");
        var options = d.Options?.Select(o => o with { Kind = o.Kind.Trim().ToLowerInvariant(), Name = o.Name.Trim(), NameAr = string.IsNullOrWhiteSpace(o.NameAr) ? null : o.NameAr.Trim() }).ToList();
        if (options is not null)
        {
            if (options.Count > 50) throw new BusinessException("At most 50 sizes and add-ons per product.");
            foreach (var o in options)
            {
                if (o.Kind is not ("size" or "addon")) throw new BusinessException("Option type must be size or addon.");
                if (o.Name.Length is 0 or > 100) throw new BusinessException("Each size or add-on needs a name (max 100 characters).");
                if (o.Price < 0) throw new BusinessException($"Price of '{o.Name}' cannot be negative.");
            }
            if (options.GroupBy(o => (o.Kind, o.Name.ToLowerInvariant())).Any(g => g.Count() > 1)) throw new BusinessException("Each size or add-on name can only be used once.");
        }

        Product p;
        var isNew = id is null;
        if (isNew)
        {
            p = new Product();
            db.Products.Add(p);
        }
        else
        {
            p = await db.Products.Include(x => x.Barcodes).Include(x => x.Units).Include(x => x.Options).FirstOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException();
            if (d.Version is { } v && v != p.Version) throw new BusinessException("This product was changed by someone else. Reload and try again.", "conflict");
        }

        var sku = string.IsNullOrWhiteSpace(d.Sku) ? (isNew ? await numbers.NextAsync("product") : p.Sku) : d.Sku.Trim().ToUpperInvariant();
        if (await db.Products.AnyAsync(x => x.Sku == sku && x.Id != p.Id)) throw new BusinessException($"SKU {sku} is already used.", "duplicate_sku");
        var conflicts = await db.ProductBarcodes.Where(b => barcodes.Contains(b.Barcode) && b.ProductId != p.Id).Select(b => b.Barcode).ToListAsync();
        if (conflicts.Count > 0) throw new BusinessException($"Barcode already used by another product: {string.Join(", ", conflicts)}", "duplicate_barcode");

        var canPrice = user.Has("products.prices");
        if (!isNew && !canPrice && (p.SellingPrice != d.SellingPrice || p.PurchasePrice != d.PurchasePrice || p.WholesalePrice != d.WholesalePrice))
            throw new BusinessException("You are not allowed to change prices.", "forbidden_price");

        if (!isNew)
        {
            void H(string f, decimal o, decimal n) { if (o != n) db.ProductPriceHistory.Add(new ProductPriceHistory { ProductId = p.Id, Field = f, OldValue = o, NewValue = n, Source = "manual", UserId = user.UserId }); }
            H("selling", p.SellingPrice, d.SellingPrice); H("purchase", p.PurchasePrice, d.PurchasePrice); H("wholesale", p.WholesalePrice, d.WholesalePrice);
        }

        p.Sku = sku; p.NameEn = (d.NameEn ?? d.NameAr ?? "").Trim(); p.NameAr = d.NameAr?.Trim(); p.NameBn = d.NameBn?.Trim();
        p.NameBanglish = d.NameBanglish?.Trim(); p.Description = d.Description; p.CategoryId = d.CategoryId; p.BrandId = d.BrandId;
        p.BaseUnitId = d.BaseUnitId; p.Size = d.Size?.Trim(); p.Variant = d.Variant?.Trim(); p.PurchasePrice = Money.R2(d.PurchasePrice);
        p.SellingPrice = Money.R2(d.SellingPrice); p.WholesalePrice = Money.R2(d.WholesalePrice);
        p.VatRate = d.VatRate ?? (await settings.GetAsync()).DefaultVatRate; p.MinStock = d.MinStock; p.DefaultSupplierId = d.DefaultSupplierId;
        p.RackLocation = d.RackLocation?.Trim(); p.TrackBatches = d.TrackBatches; p.Active = d.Active; p.UpdatedAt = DateTime.UtcNow;
        if (d.TrackStock is { } ts) p.TrackStock = ts;
        if (options is not null)
        {
            // Sizes/add-ons: null in the request leaves them unchanged; a list replaces them (sale history keeps its own text copy).
            db.ProductOptions.RemoveRange(p.Options.Where(o => !options.Any(x => x.Kind == o.Kind && x.Name.Equals(o.Name, StringComparison.OrdinalIgnoreCase))));
            var order = 0;
            foreach (var o in options)
            {
                var existing = p.Options.FirstOrDefault(x => x.Kind == o.Kind && x.Name.Equals(o.Name, StringComparison.OrdinalIgnoreCase));
                if (existing is null) p.Options.Add(existing = new ProductOption { Kind = o.Kind });
                existing.Name = o.Name; existing.NameAr = o.NameAr; existing.Price = Money.R2(o.Price); existing.Active = o.Active; existing.SortOrder = order++;
            }
        }
        if (isNew && p.AverageCost == 0) p.AverageCost = p.PurchasePrice;

        db.ProductBarcodes.RemoveRange(p.Barcodes.Where(b => !barcodes.Contains(b.Barcode)));
        foreach (var b in barcodes.Where(b => p.Barcodes.All(x => x.Barcode != b))) p.Barcodes.Add(new ProductBarcode { Barcode = b });
        var units = d.Units ?? new();
        db.ProductUnits.RemoveRange(p.Units.Where(u => units.All(x => x.UnitId != u.UnitId)));
        foreach (var u in units)
        {
            var existing = p.Units.FirstOrDefault(x => x.UnitId == u.UnitId);
            if (existing is null) p.Units.Add(new ProductUnit { UnitId = u.UnitId, Factor = u.Factor, SellingPrice = u.SellingPrice, WholesalePrice = u.WholesalePrice });
            else { existing.Factor = u.Factor; existing.SellingPrice = u.SellingPrice; existing.WholesalePrice = u.WholesalePrice; }
        }
        var cat = d.CategoryId is { } cid ? await db.Categories.Where(c => c.Id == cid).Select(c => c.Name + " " + c.NameAr).FirstOrDefaultAsync() : null;
        p.SearchText = TextSearch.Build(p.Sku, p.NameEn, p.NameAr, p.NameBn, p.NameBanglish, p.Size, p.Variant, cat, string.Join(' ', barcodes));
        await db.SaveChangesAsync();
        audit.Log(isNew ? "product.create" : "product.update", "product", p.Id, new { p.Sku, p.NameEn, p.SellingPrice });
        await db.SaveChangesAsync();
        return p;
    }

    /// <summary>Possible duplicates by barcode, SKU or near-identical name (for warnings before saving).</summary>
    public async Task<List<object>> FindDuplicatesAsync(string? name, string? barcode, long? excludeId)
    {
        var res = new List<object>();
        if (!string.IsNullOrWhiteSpace(barcode))
        {
            var b = NormalizeBarcode(barcode);
            res.AddRange(await db.ProductBarcodes.Where(x => x.Barcode == b && x.ProductId != (excludeId ?? 0))
                .Join(db.Products, x => x.ProductId, p => p.Id, (x, p) => new { p.Id, p.Sku, p.NameEn, reason = "barcode" }).ToListAsync());
        }
        if (!string.IsNullOrWhiteSpace(name))
        {
            var n = TextSearch.Normalize(name);
            res.AddRange(await db.Products.Where(p => p.Id != (excludeId ?? 0) && (p.NameEn.ToLower() == n || p.NameAr == name.Trim()))
                .Select(p => new { p.Id, p.Sku, p.NameEn, reason = "name" }).Take(10).ToListAsync());
        }
        return res;
    }

    // ---------------------------------------------------------------- bulk import

    public static readonly string[] ImportColumns =
    {
        "sku", "name_en", "name_ar", "name_bn", "name_banglish", "barcode", "category", "brand", "unit", "size", "variant",
        "purchase_price", "selling_price", "wholesale_price", "vat_rate", "min_stock", "rack_location", "description",
        // Optional since 1.1.0. Older templates without these columns import exactly as before.
        "image_filename", "sizes", "addons", "track_stock",
    };

    /// <summary>
    /// Parses "Small=10|Medium=12.5|Large=15" (sizes) or "Extra cheese=2|Mayo=0" (add-ons).
    /// A name may carry an Arabic name after "/": "Large/كبير=15".
    /// </summary>
    public static List<ProductOptionDto> ParseOptions(string text, string kind, List<string>? errors = null)
    {
        var list = new List<ProductOptionDto>();
        foreach (var part in text.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.LastIndexOf('=');
            if (eq <= 0 || !decimal.TryParse(Digits.ToLatin(part[(eq + 1)..].Trim()), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var price) || price < 0)
            { errors?.Add($"{kind}: '{part}' must look like Name=Price."); continue; }
            var names = part[..eq].Split('/', 2, StringSplitOptions.TrimEntries);
            list.Add(new ProductOptionDto(kind, names[0], names.Length > 1 && names[1].Length > 0 ? names[1] : null, price));
        }
        return list;
    }

    public static bool ParseBool(string v, bool def) => v.Trim().ToLowerInvariant() switch
    {
        "" => def, "yes" or "y" or "true" or "1" or "نعم" => true, "no" or "n" or "false" or "0" or "لا" => false, _ => def,
    };

    public record ImportRow(int Line, Dictionary<string, string> Values, List<string> Errors, List<string> Warnings, string Status);

    public static List<Dictionary<string, string>> ParseFile(string fileName, byte[] bytes, bool requireName = true)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        List<List<string>> table;
        if (ext == ".xlsx")
        {
            using var wb = new XLWorkbook(new MemoryStream(bytes));
            var ws = wb.Worksheets.First();
            var lastCol = ws.LastColumnUsed()?.ColumnNumber() ?? 0;
            var lastRow = ws.LastRowUsed()?.RowNumber() ?? 0;
            table = Enumerable.Range(1, lastRow).Select(r => Enumerable.Range(1, lastCol).Select(c => ws.Cell(r, c).GetFormattedString()).ToList()).ToList();
        }
        else
        {
            var text = Encoding.UTF8.GetString(bytes).TrimStart('﻿');
            var firstLine = text.Split('\n')[0];
            var delim = firstLine.Contains('\t') ? '\t' : firstLine.Contains(';') && !firstLine.Contains(',') ? ';' : firstLine.Contains('|') && !firstLine.Contains(',') ? '|' : ',';
            table = Csv.Parse(text, delim);
        }
        if (table.Count == 0) throw new BusinessException("The file has no rows.");
        var header = table[0].Select(h => h.Trim().ToLowerInvariant().Replace(' ', '_')).ToList();
        if (requireName && !header.Contains("name_en") && !header.Contains("name_ar"))
            throw new BusinessException("The first row must be a header with at least name_en or name_ar. Allowed columns: " + string.Join(", ", ImportColumns));
        var unknown = header.Where(h => h.Length > 0 && !ImportColumns.Contains(h)).ToList();
        if (unknown.Count > 0) throw new BusinessException("Unknown columns: " + string.Join(", ", unknown));
        var rows = new List<Dictionary<string, string>>();
        foreach (var r in table.Skip(1))
        {
            if (r.All(string.IsNullOrWhiteSpace)) continue;
            var d = new Dictionary<string, string>();
            for (var i = 0; i < header.Count; i++) if (header[i].Length > 0) d[header[i]] = i < r.Count ? r[i].Trim() : "";
            rows.Add(d);
        }
        if (rows.Count > 20000) throw new BusinessException("Import at most 20,000 rows per file.");
        return rows;
    }

    /// <summary>Validates rows. Nothing is written. Existing products are never overwritten: duplicates are skipped.</summary>
    public async Task<List<ImportRow>> ValidateImportAsync(List<Dictionary<string, string>> rows, string target)
    {
        var units = await db.Units.ToDictionaryAsync(u => u.Code.ToLowerInvariant(), u => u.Id);
        var existingBarcodes = target == "products"
            ? (await db.ProductBarcodes.Select(b => b.Barcode).ToListAsync()).ToHashSet()
            : (await db.MasterProducts.Where(m => m.Barcode != null).Select(m => m.Barcode!).ToListAsync()).ToHashSet();
        var existingSkus = (await db.Products.Select(p => p.Sku).ToListAsync()).ToHashSet();
        var existingNames = target == "products"
            ? (await db.Products.Select(p => p.NameEn.ToLower()).ToListAsync()).ToHashSet()
            : (await db.MasterProducts.Select(p => p.NameEn.ToLower()).ToListAsync()).ToHashSet();
        var seenBarcodes = new HashSet<string>(); var seenSkus = new HashSet<string>();
        var result = new List<ImportRow>();
        var line = 1;
        foreach (var r in rows)
        {
            line++;
            var errors = new List<string>(); var warnings = new List<string>();
            string V(string k) => r.TryGetValue(k, out var v) ? v : "";
            if (V("name_en") == "" && V("name_ar") == "") errors.Add("Name is required.");
            foreach (var k in new[] { "purchase_price", "selling_price", "wholesale_price", "vat_rate", "min_stock" })
                if (V(k) != "" && (!decimal.TryParse(V(k), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var n) || n < 0))
                    errors.Add($"{k} must be a non-negative number.");
            if (V("unit") != "" && !units.ContainsKey(V("unit").ToLowerInvariant())) errors.Add($"Unknown unit '{V("unit")}'.");
            if (V("sizes") != "") ParseOptions(V("sizes"), "sizes", errors);
            if (V("addons") != "") ParseOptions(V("addons"), "addons", errors);
            if (V("track_stock") != "" && V("track_stock").Trim().ToLowerInvariant() is not ("yes" or "y" or "true" or "1" or "no" or "n" or "false" or "0" or "نعم" or "لا"))
                errors.Add("track_stock must be yes or no.");
            if (V("image_filename") is { Length: > 0 } img && (img.Contains('/') || img.Contains('\\') || img.Contains("..")))
                errors.Add("image_filename must be a file name only, without folders.");
            var status = "new";
            foreach (var b in V("barcode").Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(NormalizeBarcode))
            {
                if (existingBarcodes.Contains(b)) { status = "duplicate"; warnings.Add($"Barcode {b} already exists; row will be skipped."); }
                else if (!seenBarcodes.Add(b)) errors.Add($"Barcode {b} appears twice in the file.");
            }
            if (target == "products" && V("sku") != "")
            {
                var sku = V("sku").ToUpperInvariant();
                if (existingSkus.Contains(sku)) { status = "duplicate"; warnings.Add($"SKU {sku} already exists; row will be skipped."); }
                else if (!seenSkus.Add(sku)) errors.Add($"SKU {sku} appears twice in the file.");
            }
            if (status == "new" && existingNames.Contains((V("name_en") is { Length: > 0 } ne ? ne : V("name_ar")).ToLowerInvariant()))
                warnings.Add("A product with the same name already exists (possible duplicate).");
            if (errors.Count > 0) status = "error";
            result.Add(new ImportRow(line, r, errors, warnings, status));
        }
        return result;
    }

    /// <summary>Commits an import after the user reviewed the preview. Refuses if any row has errors.</summary>
    public async Task<object> CommitImportAsync(List<Dictionary<string, string>> rows, string target)
    {
        var validated = await ValidateImportAsync(rows, target);
        if (validated.Any(r => r.Status == "error")) throw new BusinessException("Fix all rows with errors before importing.");
        var settingsVat = (await settings.GetAsync()).DefaultVatRate;
        var units = await db.Units.ToDictionaryAsync(u => u.Code.ToLowerInvariant(), u => u.Id);
        var pcs = units.GetValueOrDefault("pcs");
        static decimal Dec(string s, decimal def) => decimal.TryParse(s, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : def;
        var created = 0; var skipped = 0;
        var results = new List<object>();
        await using var tx = await db.Database.BeginTransactionAsync();
        var catCache = new Dictionary<string, long>(); var brandCache = new Dictionary<string, long>();
        async Task<long?> Cat(string name)
        {
            if (name == "") return null;
            if (catCache.TryGetValue(name.ToLower(), out var id)) return id;
            var c = await db.Categories.FirstOrDefaultAsync(x => x.Name.ToLower() == name.ToLower()) ?? db.Categories.Add(new Category { Name = name }).Entity;
            await db.SaveChangesAsync(); return catCache[name.ToLower()] = c.Id;
        }
        async Task<long?> Brand(string name)
        {
            if (name == "") return null;
            if (brandCache.TryGetValue(name.ToLower(), out var id)) return id;
            var c = await db.Brands.FirstOrDefaultAsync(x => x.Name.ToLower() == name.ToLower()) ?? db.Brands.Add(new Brand { Name = name }).Entity;
            await db.SaveChangesAsync(); return brandCache[name.ToLower()] = c.Id;
        }
        foreach (var row in validated)
        {
            if (row.Status == "duplicate") { skipped++; results.Add(new { line = row.Line, status = "skipped", id = (long?)null, imageFilename = row.Values.GetValueOrDefault("image_filename") }); continue; }
            string V(string k) => row.Values.TryGetValue(k, out var v) ? v : "";
            var barcodes = V("barcode").Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(NormalizeBarcode).ToList();
            var sizes = ParseOptions(V("sizes"), "size");
            var addons = ParseOptions(V("addons"), "addon");
            var ids = new List<long>();
            if (target == "master")
            {
                // The library has one price per item: each size becomes its own library item ("Shawarma - Large").
                var name = V("name_en") is { Length: > 0 } n ? n : V("name_ar");
                var variants = sizes.Count == 0 ? new List<(string? size, string? sizeAr, decimal? price)> { (Null(V("size")), null, V("selling_price") == "" ? null : Dec(V("selling_price"), 0)) }
                    : sizes.Select(z => ((string?)z.Name, z.NameAr, (decimal?)z.Price)).ToList();
                var first = true;
                foreach (var (size, sizeAr, price) in variants)
                {
                    var m = new MasterProduct
                    {
                        NameEn = sizes.Count == 0 ? name : $"{name} - {size}", NameAr = Null(V("name_ar")) is { } ar && sizes.Count > 0 ? $"{ar} - {sizeAr ?? size}" : Null(V("name_ar")),
                        NameBn = Null(V("name_bn")), NameBanglish = Null(V("name_banglish")), Barcode = first ? barcodes.FirstOrDefault() : null,
                        CategoryName = Null(V("category")), BrandName = Null(V("brand")), UnitCode = Null(V("unit").ToLowerInvariant()), Size = size,
                        Description = Null(V("description")), SuggestedPrice = price,
                    };
                    db.MasterProducts.Add(m); await db.SaveChangesAsync(); ids.Add(m.Id); first = false;
                }
            }
            else
            {
                var sellingPrice = V("selling_price") == "" && sizes.Count > 0 ? sizes[0].Price : Dec(V("selling_price"), 0);
                var p = await SaveAsync(null, new ProductDto(Null(V("sku")), V("name_en") is { Length: > 0 } n ? n : V("name_ar"), Null(V("name_ar")), Null(V("name_bn")),
                    Null(V("name_banglish")), Null(V("description")), await Cat(V("category")), await Brand(V("brand")),
                    V("unit") == "" ? pcs : units[V("unit").ToLowerInvariant()], Null(V("size")), Null(V("variant")), Dec(V("purchase_price"), 0),
                    sellingPrice, Dec(V("wholesale_price"), 0), V("vat_rate") == "" ? settingsVat : Dec(V("vat_rate"), settingsVat),
                    Dec(V("min_stock"), 0), null, Null(V("rack_location")), false, true, barcodes, null,
                    TrackStock: ParseBool(V("track_stock"), true), Options: sizes.Count + addons.Count > 0 ? sizes.Concat(addons).ToList() : null));
                ids.Add(p.Id);
            }
            results.Add(new { line = row.Line, status = "created", id = (long?)ids[0], ids, imageFilename = Null(V("image_filename")) });
            created++;
        }
        audit.Log("import." + target, "import", null, new { created, skipped });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return new { created, skipped, results };
    }

    /// <summary>Copies a master library item into the real catalog after the user set its prices.</summary>
    public async Task<Product> ImportFromMasterAsync(long masterId, decimal sellingPrice, decimal purchasePrice, long? categoryId)
    {
        var m = await db.MasterProducts.FindAsync(masterId) ?? throw new NotFoundException();
        if (m.ImportedProductId is not null && await db.Products.AnyAsync(p => p.Id == m.ImportedProductId))
            throw new BusinessException("This library item was already added to inventory.");
        var unitId = await db.Units.Where(u => u.Code == (m.UnitCode ?? "pcs")).Select(u => u.Id).FirstOrDefaultAsync();
        if (unitId == 0) unitId = await db.Units.Where(u => u.Code == "pcs").Select(u => u.Id).FirstAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        var p = await SaveAsync(null, new ProductDto(null, m.NameEn, m.NameAr, m.NameBn, m.NameBanglish, m.Description, categoryId, null, unitId, m.Size, null,
            purchasePrice, sellingPrice, 0, null, 0, null, null, false, true, m.Barcode is null ? null : new() { m.Barcode }, null));
        if (m.ImagePath is not null) p.ImagePath = m.ImagePath;
        m.ImportedProductId = p.Id;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return p;
    }

    private static string? Null(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

public static class Csv
{
    public static List<List<string>> Parse(string text, char delim = ',')
    {
        var rows = new List<List<string>>(); var row = new List<string>(); var cell = new StringBuilder(); var q = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (q)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else if (c == '"') q = false;
                else cell.Append(c);
            }
            else if (c == '"' && cell.Length == 0) q = true;
            else if (c == delim) { row.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\n' || c == '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(cell.ToString()); cell.Clear(); rows.Add(row); row = new();
            }
            else cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row); }
        return rows;
    }

    public static string Escape(string? v)
    {
        v ??= "";
        // Neutralise spreadsheet formula injection.
        if (v.Length > 0 && "=+-@".Contains(v[0]) && !decimal.TryParse(v, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out _)) v = "'" + v;
        return v.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }
}

public static class Digits
{
    /// <summary>Converts Arabic-Indic (٠-٩) and Persian (۰-۹) digits and the Arabic decimal/thousands separators to ASCII.</summary>
    public static string ToLatin(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
            sb.Append(c switch
            {
                >= '٠' and <= '٩' => (char)('0' + (c - '٠')),
                >= '۰' and <= '۹' => (char)('0' + (c - '۰')),
                '٫' => '.', '٬' => ',',
                _ => c,
            });
        return sb.ToString();
    }
}
