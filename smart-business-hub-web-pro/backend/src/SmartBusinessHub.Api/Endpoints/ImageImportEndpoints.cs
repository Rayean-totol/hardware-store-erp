using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using SmartBusinessHub.Api.Data;
using SmartBusinessHub.Api.Services;

namespace SmartBusinessHub.Api.Endpoints;

public record ImageMatchItem(string Key, string FileName, string? Sku = null, string? Barcode = null, string? Name = null);
public record ImageMatchRequest(string Target, List<ImageMatchItem> Items);

/// <summary>
/// Bulk product images: match uploaded files to products (by SKU, barcode or name; from the file name or a mapping sheet),
/// then attach each image after the user reviewed the matches. An existing image is replaced only with explicit approval.
/// </summary>
public static class ImageImportEndpoints
{
    public record Candidate(long Id, string? Sku, string Name, string? NameAr, string? ImagePath, string By);

    public static void Map(RouteGroupBuilder api)
    {
        api.MapPost("/images/match", async (ImageMatchRequest r, AppDbContext db) =>
        {
            if (r.Target is not ("products" or "master")) throw new BusinessException("Unknown target.");
            if (r.Items.Count > 5000) throw new BusinessException("Match at most 5,000 images at a time.");
            var catalog = r.Target == "products"
                ? await db.Products.Select(p => new Entry(p.Id, p.Sku, p.NameEn, p.NameAr, p.ImagePath, p.Barcodes.Select(b => b.Barcode).ToList())).ToListAsync()
                : await db.MasterProducts.Select(m => new Entry(m.Id, null, m.NameEn, m.NameAr, m.ImagePath, m.Barcode == null ? new List<string>() : new List<string> { m.Barcode })).ToListAsync();
            var index = new MatchIndex(catalog);
            return new { items = r.Items.Select(i => { var m = index.Match(i); return new { i.Key, i.FileName, status = m.Count == 0 ? "none" : m.Count == 1 ? "matched" : "ambiguous", matches = m }; }).ToList() };
        }).Perm("products.manage");

        api.MapPost("/images/apply", async (IFormFile file, string target, long id, bool? replace, AppDbContext db, FileStorage fs, AppPaths paths, AuditService audit) =>
        {
            string? old;
            if (target == "products")
            {
                var p = await db.Products.FindAsync(id) ?? throw new NotFoundException("Product not found.");
                old = p.ImagePath;
                if (old is not null && replace != true) throw new BusinessException($"'{p.NameEn}' already has an image. Approve replacing it first.", "image_exists");
                var s = await fs.SaveAsync(file, paths.ProductImages, FileStorage.ImageExt, FileStorage.MaxImageBytes);
                p.ImagePath = s.StoredName; p.UpdatedAt = DateTime.UtcNow;
                audit.Log("product.image", "product", p.Id, new { file = s.FileName, previous = old, stored = s.StoredName, s.Size });
                await db.SaveChangesAsync();
                return Results.Ok(new { p.ImagePath, replaced = old is not null });
            }
            if (target == "master")
            {
                var m = await db.MasterProducts.FindAsync(id) ?? throw new NotFoundException("Library item not found.");
                old = m.ImagePath;
                if (old is not null && replace != true) throw new BusinessException($"'{m.NameEn}' already has an image. Approve replacing it first.", "image_exists");
                var s = await fs.SaveAsync(file, paths.ProductImages, FileStorage.ImageExt, FileStorage.MaxImageBytes);
                m.ImagePath = s.StoredName;
                audit.Log("master.image", "master_product", m.Id, new { file = s.FileName, previous = old, stored = s.StoredName, s.Size });
                await db.SaveChangesAsync();
                return Results.Ok(new { m.ImagePath, replaced = old is not null });
            }
            throw new BusinessException("Unknown target.");
        }).Perm("products.manage").DisableAntiforgery();

        // Reads an image mapping sheet (image_filename + sku / barcode / name_en). Nothing is written.
        api.MapPost("/images/mapping", async (IFormFile file) =>
        {
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (ext is not (".csv" or ".txt" or ".tsv" or ".xlsx")) throw new BusinessException("Use an Excel (.xlsx), CSV or text file.");
            if (file.Length > 10 * 1024 * 1024) throw new BusinessException("File is too large (max 10 MB).");
            using var ms = new MemoryStream(); await file.CopyToAsync(ms);
            var rows = ProductService.ParseFile(file.FileName, ms.ToArray(), requireName: false);
            if (rows.Count > 0 && !rows.Any(r => r.ContainsKey("image_filename"))) throw new BusinessException("The sheet needs an image_filename column.");
            return new
            {
                rows = rows.Where(r => r.GetValueOrDefault("image_filename") is { Length: > 0 }).Select(r => new
                {
                    imageFilename = r["image_filename"].Trim(), sku = r.GetValueOrDefault("sku")?.Trim(), barcode = r.GetValueOrDefault("barcode")?.Trim(),
                    name = (r.GetValueOrDefault("name_en") is { Length: > 0 } n ? n : r.GetValueOrDefault("name_ar"))?.Trim(),
                }).ToList(),
            };
        }).Perm("products.manage").DisableAntiforgery();

        api.MapGet("/import/templates/{kind}", (string kind) =>
        {
            var (cols, example, note) = Template(kind);
            using var wb = new XLWorkbook();
            var ws = wb.AddWorksheet(kind == "images" ? "Images" : "Products");
            for (var i = 0; i < cols.Length; i++) { ws.Cell(1, i + 1).Value = cols[i]; ws.Cell(1, i + 1).Style.Font.Bold = true; }
            ws.Columns().AdjustToContents();
            // Examples are on a separate sheet: only the FIRST sheet is ever imported, so they can never reach the database.
            var ex = wb.AddWorksheet("Example - not imported");
            ex.Cell(1, 1).Value = note;
            ex.Cell(1, 1).Style.Font.Italic = true;
            for (var i = 0; i < cols.Length; i++) ex.Cell(3, i + 1).Value = cols[i];
            for (var r = 0; r < example.Length; r++) for (var i = 0; i < cols.Length && i < example[r].Length; i++) ex.Cell(4 + r, i + 1).Value = example[r][i];
            ex.Columns().AdjustToContents();
            using var ms = new MemoryStream(); wb.SaveAs(ms);
            return Results.File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{kind}-import-template.xlsx");
        }).Perm("products.import");
    }

    public static (string[] cols, string[][] example, string note) Template(string kind) => kind switch
    {
        "hardware" => (new[] { "sku", "name_en", "name_ar", "barcode", "category", "brand", "unit", "size", "purchase_price", "selling_price", "wholesale_price", "vat_rate", "min_stock", "rack_location", "image_filename" },
            new[] { new[] { "HW-0001", "Steel screw 4x40", "مسمار حديد 4x40", "6281000000017", "Fasteners", "Generic", "pcs", "4x40", "0.10", "0.25", "0.20", "15", "100", "A-01", "HW-0001.jpg" } },
            "Hardware store example. Fill the first sheet; this sheet is never imported. Units must exist (e.g. pcs, box, m, kg)."),
        "supermarket" => (new[] { "sku", "name_en", "name_ar", "barcode", "category", "brand", "unit", "size", "purchase_price", "selling_price", "vat_rate", "min_stock", "image_filename" },
            new[] { new[] { "SM-0001", "Mineral water 330ml", "مياه معدنية 330 مل", "6281000000024", "Drinks", "Generic", "pcs", "330ml", "0.40", "1.00", "15", "48", "6281000000024.jpg" } },
            "Supermarket example. Fill the first sheet; this sheet is never imported. Several barcodes: separate with |."),
        "cafeteria" => (new[] { "sku", "name_en", "name_ar", "category", "selling_price", "sizes", "addons", "description", "vat_rate", "track_stock", "image_filename" },
            new[] { new[] { "FOOD001", "Chicken shawarma", "شاورما دجاج", "Shawarma", "", "Small/صغير=8|Large/كبير=12", "Extra cheese/جبنة إضافية=2|Extra garlic/ثوم إضافي=1", "Arabic bread, garlic sauce", "15", "no", "FOOD001.jpg" } },
            "Cafeteria example. sizes: Name=Price separated by | (the first size is the default price). addons: extra charges. track_stock: no for made-to-order food. This sheet is never imported."),
        "images" => (new[] { "image_filename", "sku", "barcode", "name_en" },
            new[] { new[] { "Food001.jpg", "FOOD001", "", "" }, new[] { "photo-17.png", "", "6281000000024", "" }, new[] { "tea.webp", "", "", "Karak tea" } },
            "Bulk image mapping. Fill one of sku, barcode or name_en for each image file. Without this sheet, file names are matched to SKU, barcode or name automatically (Food001.jpg matches SKU FOOD001)."),
        _ => throw new NotFoundException("Unknown template."),
    };

    public sealed record Entry(long Id, string? Sku, string Name, string? NameAr, string? ImagePath, List<string> Barcodes);

    /// <summary>In-memory index used for matching. Comparison ignores case, spaces and punctuation.</summary>
    public sealed class MatchIndex
    {
        private readonly Dictionary<string, List<Entry>> _sku = new(), _barcode = new(), _name = new();

        public MatchIndex(IEnumerable<Entry> entries)
        {
            foreach (var e in entries)
            {
                if (e.Sku is { Length: > 0 }) Add(_sku, Key(e.Sku), e);
                foreach (var b in e.Barcodes) Add(_barcode, Key(b), e);
                Add(_name, Key(e.Name), e);
                if (e.NameAr is { Length: > 0 }) Add(_name, Key(e.NameAr), e);
            }
        }

        private static void Add(Dictionary<string, List<Entry>> d, string k, Entry e)
        {
            if (k.Length == 0) return;
            if (!d.TryGetValue(k, out var l)) d[k] = l = new();
            if (!l.Contains(e)) l.Add(e);
        }

        /// <summary>Letters and digits only, upper case, Arabic-Indic digits converted, Arabic letter variants unified.</summary>
        public static string Key(string s) =>
            new(TextSearch.Normalize(Digits.ToLatin(s)).Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

        public List<Candidate> Match(ImageMatchItem i)
        {
            List<Candidate> Hits(Dictionary<string, List<Entry>> d, string? value, string by) =>
                value is { Length: > 0 } && d.TryGetValue(Key(value), out var l) ? l.Select(e => new Candidate(e.Id, e.Sku, e.Name, e.NameAr, e.ImagePath, by)).ToList() : new();

            // 1) explicit mapping (spreadsheet), 2) file name.
            if (i.Sku is { Length: > 0 } || i.Barcode is { Length: > 0 } || i.Name is { Length: > 0 })
            {
                var explicitHits = Hits(_sku, i.Sku, "sku");
                if (explicitHits.Count == 0) explicitHits = Hits(_barcode, i.Barcode, "barcode");
                if (explicitHits.Count == 0) explicitHits = Hits(_name, i.Name, "name");
                return explicitHits;
            }
            var stem = Path.GetFileNameWithoutExtension(i.FileName);
            var hits = Hits(_sku, stem, "file name = SKU");
            if (hits.Count == 0) hits = Hits(_barcode, stem, "file name = barcode");
            if (hits.Count == 0) hits = Hits(_name, stem, "file name = name");
            return hits;
        }
    }
}
