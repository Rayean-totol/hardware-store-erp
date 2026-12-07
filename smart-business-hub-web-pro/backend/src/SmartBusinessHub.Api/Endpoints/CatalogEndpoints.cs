using Microsoft.EntityFrameworkCore;
using SmartBusinessHub.Api.Data;
using SmartBusinessHub.Api.Domain;
using SmartBusinessHub.Api.Services;

namespace SmartBusinessHub.Api.Endpoints;

public record NamedRequest(string Name, string? NameAr, string? NameBn, long? ParentId);
public record UnitRequest(string Code, string Name, string? NameAr, string? NameBn, bool AllowsFraction);
public record ImportRequest(string Target, List<Dictionary<string, string>> Rows);
public record MasterImportRequest(decimal SellingPrice, decimal PurchasePrice, long? CategoryId);
public record MasterRequest(string NameEn, string? NameAr, string? NameBn, string? NameBanglish, string? Barcode, string? CategoryName, string? BrandName,
    string? UnitCode, string? Size, string? Description, decimal? SuggestedPrice);

public static class CatalogEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        // ------------------------------------------------------------ units, categories, brands
        api.MapGet("/units", async (AppDbContext db) => await db.Units.OrderBy(u => u.Id).ToListAsync()).RequireAuthorization();
        api.MapPost("/units", async (UnitRequest r, AppDbContext db, AuditService audit) =>
        {
            var code = r.Code.Trim().ToLowerInvariant();
            if (code.Length is 0 or > 20) throw new BusinessException("Unit code is required (max 20).");
            if (await db.Units.AnyAsync(u => u.Code == code)) throw new BusinessException("Unit code already exists.");
            var u = new Unit { Code = code, Name = r.Name.Trim(), NameAr = r.NameAr, NameBn = r.NameBn, AllowsFraction = r.AllowsFraction };
            db.Units.Add(u); await db.SaveChangesAsync();
            audit.Log("unit.create", "unit", u.Id, r); await db.SaveChangesAsync();
            return Results.Ok(new { u.Id });
        }).Perm("products.manage");
        api.MapPut("/units/{id:long}", async (long id, UnitRequest r, AppDbContext db) =>
        {
            var u = await db.Units.FindAsync(id) ?? throw new NotFoundException();
            u.Name = r.Name.Trim(); u.NameAr = r.NameAr; u.NameBn = r.NameBn; u.AllowsFraction = r.AllowsFraction;
            await db.SaveChangesAsync(); return Results.Ok();
        }).Perm("products.manage");

        api.MapGet("/categories", async (AppDbContext db) => await db.Categories.OrderBy(c => c.Name)
            .Select(c => new { c.Id, c.Name, c.NameAr, c.NameBn, c.ParentId, products = db.Products.Count(p => p.CategoryId == c.Id) }).ToListAsync()).RequireAuthorization();
        api.MapPost("/categories", async (NamedRequest r, AppDbContext db) =>
        {
            if (string.IsNullOrWhiteSpace(r.Name)) throw new BusinessException("Enter a name.");
            var c = new Category { Name = r.Name.Trim(), NameAr = r.NameAr, NameBn = r.NameBn, ParentId = r.ParentId };
            db.Categories.Add(c); await db.SaveChangesAsync(); return Results.Ok(new { c.Id });
        }).Perm("products.manage");
        api.MapPut("/categories/{id:long}", async (long id, NamedRequest r, AppDbContext db) =>
        {
            var c = await db.Categories.FindAsync(id) ?? throw new NotFoundException();
            if (r.ParentId == id) throw new BusinessException("A category cannot be its own parent.");
            c.Name = r.Name.Trim(); c.NameAr = r.NameAr; c.NameBn = r.NameBn; c.ParentId = r.ParentId;
            await db.SaveChangesAsync(); return Results.Ok();
        }).Perm("products.manage");

        api.MapGet("/brands", async (AppDbContext db) => await db.Brands.OrderBy(c => c.Name).ToListAsync()).RequireAuthorization();
        api.MapPost("/brands", async (NamedRequest r, AppDbContext db) =>
        {
            if (string.IsNullOrWhiteSpace(r.Name)) throw new BusinessException("Enter a name.");
            var b = new Brand { Name = r.Name.Trim(), NameAr = r.NameAr };
            db.Brands.Add(b); await db.SaveChangesAsync(); return Results.Ok(new { b.Id });
        }).Perm("products.manage");

        // ------------------------------------------------------------ products
        api.MapGet("/products", async (AppDbContext db, string? q, long? categoryId, bool? active, bool? lowStock, int? page, int? size) =>
        {
            var query = db.Products.AsQueryable();
            if (!string.IsNullOrWhiteSpace(q))
            {
                var n = TextSearch.Normalize(q);
                var code = ProductService.NormalizeBarcode(q);
                query = query.Where(p => p.SearchText.Contains(n) || p.Barcodes.Any(b => b.Barcode == code) || p.Sku == q.ToUpper());
            }
            if (categoryId is { } c) query = query.Where(p => p.CategoryId == c);
            if (active is { } a) query = query.Where(p => p.Active == a);
            var withStock = query.Select(p => new
            {
                p.Id, p.Sku, p.NameEn, p.NameAr, p.NameBn, p.NameBanglish, p.Size, p.Variant, p.SellingPrice, p.WholesalePrice, p.PurchasePrice, p.AverageCost,
                p.VatRate, p.MinStock, p.RackLocation, p.Active, p.ImagePath, p.TrackStock, unit = p.BaseUnit!.Code, category = p.Category != null ? p.Category.Name : null,
                barcodes = p.Barcodes.Select(b => b.Barcode).ToList(),
                stock = db.StockBalances.Where(s => s.ProductId == p.Id).Sum(s => (decimal?)s.Quantity) ?? 0,
            });
            if (lowStock == true) withStock = withStock.Where(p => p.stock <= p.MinStock);
            return await withStock.OrderBy(p => p.NameEn).ToPageAsync(page, size);
        }).Perm("products.view");

        api.MapGet("/products/{id:long}", async (long id, AppDbContext db) =>
        {
            var p = await db.Products.Include(x => x.Barcodes).Include(x => x.Units).ThenInclude(u => u.Unit).Include(x => x.BaseUnit).Include(x => x.Options.OrderBy(o => o.SortOrder))
                .AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException();
            var stock = await db.StockBalances.Where(s => s.ProductId == id).Select(s => new { s.WarehouseId, warehouse = s.Warehouse!.Name, s.BatchKey, s.Quantity }).ToListAsync();
            return new { product = p, stock };
        }).Perm("products.view");

        api.MapGet("/products/lookup", async (AppDbContext db, string code) =>
        {
            var c = ProductService.NormalizeBarcode(code);
            var hit = await db.ProductBarcodes.Where(b => b.Barcode == c).Select(b => new { b.ProductId, b.UnitId }).FirstOrDefaultAsync();
            if (hit is null)
            {
                var sku = await db.Products.Where(p => p.Sku == code.Trim().ToUpper()).Select(p => (long?)p.Id).FirstOrDefaultAsync();
                if (sku is null) throw new NotFoundException("No product with this barcode.");
                return new { productId = sku.Value, unitId = (long?)null };
            }
            return new { productId = hit.ProductId, unitId = hit.UnitId };
        }).Perm("products.view");

        api.MapPost("/products", async (ProductDto d, ProductService ps) => { var p = await ps.SaveAsync(null, d); return Results.Ok(new { p.Id, p.Sku }); }).Perm("products.manage");
        api.MapPut("/products/{id:long}", async (long id, ProductDto d, ProductService ps) => { var p = await ps.SaveAsync(id, d); return Results.Ok(new { p.Id, p.Sku }); }).Perm("products.manage");
        api.MapGet("/products/duplicates", async (ProductService ps, string? name, string? barcode, long? excludeId) => await ps.FindDuplicatesAsync(name, barcode, excludeId)).Perm("products.view");
        api.MapGet("/products/{id:long}/price-history", async (long id, AppDbContext db) =>
            await db.ProductPriceHistory.Where(h => h.ProductId == id).OrderByDescending(h => h.Id).Take(200).ToListAsync()).Perm("products.view");
        api.MapGet("/products/{id:long}/purchase-history", async (long id, AppDbContext db) =>
            await db.PurchaseLines.Where(l => l.ProductId == id).Join(db.Purchases, l => l.PurchaseId, p => p.Id, (l, p) => new { p.Number, p.Date, p.IsReturn, supplier = p.Supplier!.Name, l.Quantity, l.UnitCost, l.Factor })
                .OrderByDescending(x => x.Date).Take(100).ToListAsync()).Perm("purchases.view");

        api.MapPost("/products/{id:long}/image", async (long id, IFormFile file, AppDbContext db, FileStorage fs, AppPaths paths) =>
        {
            var p = await db.Products.FindAsync(id) ?? throw new NotFoundException();
            var s = await fs.SaveAsync(file, paths.ProductImages, FileStorage.ImageExt, FileStorage.MaxImageBytes);
            p.ImagePath = s.StoredName; p.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            return Results.Ok(new { p.ImagePath });
        }).Perm("products.manage").DisableAntiforgery();
        api.MapGet("/images/products/{name}", (string name, AppPaths paths) =>
        {
            var f = FileStorage.Resolve(paths.ProductImages, name);
            if (!File.Exists(f)) return Results.NotFound();
            var ext = Path.GetExtension(f).TrimStart('.').ToLowerInvariant();
            return Results.File(f, "image/" + (ext == "jpg" ? "jpeg" : ext), enableRangeProcessing: false);
        }).RequireAuthorization();

        // ------------------------------------------------------------ bulk import (preview -> confirm)
        api.MapPost("/import/parse", async (IFormFile file, string target, ProductService ps, FileStorage fs) =>
        {
            if (target is not ("products" or "master")) throw new BusinessException("Unknown import target.");
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (ext is not (".csv" or ".txt" or ".tsv" or ".xlsx")) throw new BusinessException("Use an Excel (.xlsx), CSV or text file.");
            if (file.Length > 10 * 1024 * 1024) throw new BusinessException("File is too large (max 10 MB).");
            using var ms = new MemoryStream(); await file.CopyToAsync(ms);
            var rows = ProductService.ParseFile(file.FileName, ms.ToArray());
            var validated = await ps.ValidateImportAsync(rows, target);
            return new { rows = validated, summary = new { total = validated.Count, ok = validated.Count(r => r.Status == "new"), duplicates = validated.Count(r => r.Status == "duplicate"), errors = validated.Count(r => r.Status == "error") } };
        }).Perm("products.import").DisableAntiforgery();
        // Rows that were not read from a file (Smart PDF menu import): same validation, nothing is written.
        api.MapPost("/import/validate", async (ImportRequest r, ProductService ps) =>
        {
            if (r.Target is not ("products" or "master")) throw new BusinessException("Unknown import target.");
            if (r.Rows.Count > 5000) throw new BusinessException("Validate at most 5,000 rows at a time.");
            var validated = await ps.ValidateImportAsync(r.Rows.Select(x => x.Where(kv => ProductService.ImportColumns.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => (kv.Value ?? "").Trim())).ToList(), r.Target);
            return new { rows = validated, summary = new { total = validated.Count, ok = validated.Count(x => x.Status == "new"), duplicates = validated.Count(x => x.Status == "duplicate"), errors = validated.Count(x => x.Status == "error") } };
        }).Perm("products.import");
        api.MapPost("/import/commit", async (ImportRequest r, ProductService ps) => await ps.CommitImportAsync(r.Rows, r.Target)).Perm("products.import");
        api.MapGet("/import/template", () =>
        {
            var csv = string.Join(',', ProductService.ImportColumns) + "\n";
            return Results.File(System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv", "product-import-template.csv");
        }).Perm("products.import");

        // ------------------------------------------------------------ master product library
        api.MapGet("/master-products", async (AppDbContext db, string? q, bool? notImported, int? page, int? size) =>
        {
            var query = db.MasterProducts.AsQueryable();
            if (!string.IsNullOrWhiteSpace(q)) { var l = q.ToLower(); query = query.Where(m => m.NameEn.ToLower().Contains(l) || (m.NameAr ?? "").Contains(q) || (m.NameBn ?? "").Contains(q) || (m.NameBanglish ?? "").ToLower().Contains(l) || m.Barcode == q); }
            if (notImported == true) query = query.Where(m => m.ImportedProductId == null);
            return await query.OrderBy(m => m.NameEn).ToPageAsync(page, size);
        }).Perm("products.view");
        api.MapPost("/master-products", async (MasterRequest r, AppDbContext db) =>
        {
            if (string.IsNullOrWhiteSpace(r.NameEn)) throw new BusinessException("Enter a name.");
            if (r.Barcode is { Length: > 0 } b && await db.MasterProducts.AnyAsync(m => m.Barcode == b)) throw new BusinessException("Barcode already in the library.");
            var m = new MasterProduct();
            ApplyMaster(m, r); db.MasterProducts.Add(m); await db.SaveChangesAsync();
            return Results.Ok(new { m.Id });
        }).Perm("products.manage");
        api.MapPut("/master-products/{id:long}", async (long id, MasterRequest r, AppDbContext db) =>
        {
            var m = await db.MasterProducts.FindAsync(id) ?? throw new NotFoundException();
            ApplyMaster(m, r); await db.SaveChangesAsync(); return Results.Ok();
        }).Perm("products.manage");
        api.MapDelete("/master-products/{id:long}", async (long id, AppDbContext db) =>
        {
            var m = await db.MasterProducts.FindAsync(id) ?? throw new NotFoundException();
            db.MasterProducts.Remove(m); await db.SaveChangesAsync(); return Results.Ok();
        }).Perm("products.manage");
        api.MapPost("/master-products/{id:long}/import", async (long id, MasterImportRequest r, ProductService ps) =>
        {
            var p = await ps.ImportFromMasterAsync(id, r.SellingPrice, r.PurchasePrice, r.CategoryId);
            return Results.Ok(new { p.Id, p.Sku });
        }).Perm("products.manage");
    }

    private static void ApplyMaster(MasterProduct m, MasterRequest r)
    {
        m.NameEn = r.NameEn.Trim(); m.NameAr = r.NameAr; m.NameBn = r.NameBn; m.NameBanglish = r.NameBanglish;
        m.Barcode = string.IsNullOrWhiteSpace(r.Barcode) ? null : ProductService.NormalizeBarcode(r.Barcode); m.CategoryName = r.CategoryName; m.BrandName = r.BrandName;
        m.UnitCode = r.UnitCode; m.Size = r.Size; m.Description = r.Description; m.SuggestedPrice = r.SuggestedPrice;
    }
}
