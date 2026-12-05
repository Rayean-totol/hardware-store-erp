using Microsoft.EntityFrameworkCore;
using SmartBusinessHub.Api.Data;
using SmartBusinessHub.Api.Domain;
using SmartBusinessHub.Api.Services;

namespace SmartBusinessHub.Api.Endpoints;

public record PostDraftRequest(decimal PaidAmount = 0, long? PaidFromAccountId = null, bool UpdateProductCosts = true);

public static class PurchaseEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/purchases", async (AppDbContext db, string? q, long? supplierId, DateOnly? from, DateOnly? to, string? status, bool? returns, int? page, int? size) =>
        {
            var query = db.Purchases.AsQueryable();
            if (!string.IsNullOrWhiteSpace(q)) query = query.Where(p => p.Number.Contains(q.ToUpper()) || (p.SupplierInvoiceNo ?? "").Contains(q) || p.Supplier!.Name.ToLower().Contains(q.ToLower()));
            if (supplierId is { } s) query = query.Where(p => p.SupplierId == s);
            if (from is { } f) query = query.Where(p => p.Date >= f);
            if (to is { } t) query = query.Where(p => p.Date <= t);
            if (!string.IsNullOrWhiteSpace(status)) query = query.Where(p => p.Status == status);
            if (returns is { } r) query = query.Where(p => p.IsReturn == r);
            return await query.OrderByDescending(p => p.Id).Select(p => new
            {
                p.Id, p.Number, p.Date, p.IsReturn, p.Status, supplier = p.Supplier!.Name, p.SupplierInvoiceNo, p.Subtotal, p.VatTotal, p.Total, p.PaidAmount,
                attachments = db.Attachments.Count(a => a.OwnerType == "purchase" && a.OwnerId == p.Id),
            }).ToPageAsync(page, size);
        }).Perm("purchases.view");

        api.MapGet("/purchases/{id:long}", async (long id, AppDbContext db) =>
        {
            var p = await db.Purchases.Include(x => x.Lines).ThenInclude(l => l.Product).Include(x => x.Supplier).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException();
            var attachments = await db.Attachments.Where(a => a.OwnerType == "purchase" && a.OwnerId == id).Select(a => new { a.Id, a.FileName, a.ContentType, a.SizeBytes, a.CreatedAt }).ToListAsync();
            var returns = await db.Purchases.Where(x => x.OriginalPurchaseId == id).Select(x => new { x.Id, x.Number, x.Total }).ToListAsync();
            return new
            {
                purchase = new
                {
                    p.Id, p.Number, p.Date, p.DueDate, p.IsReturn, p.Status, p.SupplierId, supplier = p.Supplier!.Name, p.SupplierInvoiceNo, p.WarehouseId, p.Subtotal, p.DiscountTotal,
                    p.VatTotal, p.Total, p.PaidAmount, p.Notes, p.OriginalPurchaseId,
                    lines = p.Lines.Select(l => new { l.Id, l.ProductId, name = l.Product!.NameEn, sku = l.Product.Sku, l.UnitId, l.Factor, l.Quantity, l.UnitCost, l.Discount, l.VatRate, l.NetAmount, l.VatAmount, l.LineTotal, l.BatchNo, l.ExpiryDate }),
                },
                attachments, returns,
            };
        }).Perm("purchases.view");

        api.MapPost("/purchases", async (PurchaseRequest r, PurchaseService s) =>
        {
            var p = await s.SaveAsync(r);
            return Results.Ok(new { p.Id, p.Number, p.Status, p.Total });
        }).Perm("purchases.manage").Licensed("purchases");
        api.MapPut("/purchases/{id:long}", async (long id, PurchaseRequest r, PurchaseService s) =>
        {
            var p = await s.SaveAsync(r, id);
            return Results.Ok(new { p.Id, p.Number, p.Status, p.Total });
        }).Perm("purchases.manage").Licensed("purchases");
        api.MapPost("/purchases/{id:long}/post", async (long id, PostDraftRequest r, PurchaseService s) =>
        {
            var p = await s.PostDraftAsync(id, r.PaidAmount, r.PaidFromAccountId, r.UpdateProductCosts);
            return Results.Ok(new { p.Id, p.Number, p.Status });
        }).Perm("purchases.manage").Licensed("purchases");
        api.MapPost("/purchases/{id:long}/return", async (long id, PurchaseReturnRequest r, PurchaseService s) =>
        {
            var p = await s.ReturnAsync(r with { PurchaseId = id });
            return Results.Ok(new { p.Id, p.Number, p.Total });
        }).Perm("purchases.manage").Licensed("purchases");

        api.MapPost("/purchases/{id:long}/attachments", async (long id, IFormFile file, AppDbContext db, FileStorage fs, AppPaths paths, HttpContext http) =>
        {
            if (!await db.Purchases.AnyAsync(p => p.Id == id)) throw new NotFoundException();
            var s = await fs.SaveAsync(file, paths.Attachments, FileStorage.DocumentExt, FileStorage.MaxDocumentBytes);
            var a = new Attachment { OwnerType = "purchase", OwnerId = id, FileName = s.FileName, StoredName = s.StoredName, ContentType = s.ContentType, SizeBytes = s.Size, Sha256 = s.Sha256, UserId = http.User.UserId() };
            db.Attachments.Add(a); await db.SaveChangesAsync();
            return Results.Ok(new { a.Id });
        }).Perm("purchases.manage").DisableAntiforgery();

        api.MapGet("/attachments/{id:long}", async (long id, AppDbContext db, AppPaths paths) =>
        {
            var a = await db.Attachments.FindAsync(id) ?? throw new NotFoundException();
            var f = FileStorage.Resolve(paths.Attachments, a.StoredName);
            return File.Exists(f) ? Results.File(f, a.ContentType, a.FileName) : Results.NotFound();
        }).Perm("purchases.view");
    }
}

public static class InventoryEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/stock", async (AppDbContext db, long? warehouseId, string? q, int? page, int? size) =>
        {
            var query = db.StockBalances.Where(b => b.Quantity != 0 || b.BatchKey == 0);
            if (warehouseId is { } w) query = query.Where(b => b.WarehouseId == w);
            if (!string.IsNullOrWhiteSpace(q)) { var n = TextSearch.Normalize(q); query = query.Where(b => b.Product!.SearchText.Contains(n)); }
            return await query.OrderBy(b => b.Product!.NameEn).Select(b => new
            {
                b.Id, b.ProductId, b.Product!.Sku, name = b.Product.NameEn, b.WarehouseId, warehouse = b.Warehouse!.Name, b.Quantity, unit = b.Product.BaseUnit!.Code,
                batch = b.BatchKey == 0 ? null : db.Batches.Where(x => x.Id == b.BatchKey).Select(x => new { x.Id, x.BatchNo, x.ExpiryDate }).FirstOrDefault(),
                b.Product.AverageCost, value = b.Quantity * b.Product.AverageCost, b.Product.MinStock, b.Product.RackLocation,
            }).ToPageAsync(page, size);
        }).Perm("inventory.view");

        api.MapGet("/stock/movements", async (AppDbContext db, long? productId, long? warehouseId, string? type, DateOnly? from, DateOnly? to, int? page, int? size) =>
        {
            var query = db.StockMovements.AsQueryable();
            if (productId is { } p) query = query.Where(m => m.ProductId == p);
            if (warehouseId is { } w) query = query.Where(m => m.WarehouseId == w);
            if (!string.IsNullOrWhiteSpace(type)) query = query.Where(m => m.Type == type);
            if (from is { } f) query = query.Where(m => m.CreatedAt >= f.ToDateTime(TimeOnly.MinValue).AddHours(-3));
            if (to is { } t) query = query.Where(m => m.CreatedAt < t.AddDays(1).ToDateTime(TimeOnly.MinValue).AddHours(-3));
            return await query.OrderByDescending(m => m.Id).Select(m => new
            {
                m.Id, m.CreatedAt, m.Type, m.ProductId, product = m.Product!.NameEn, m.Product.Sku, warehouse = m.Warehouse!.Name, m.Quantity, m.UnitCost, m.BalanceAfter,
                m.RefType, m.RefId, m.RefNumber, m.Note, user = db.Users.Where(u => u.Id == m.UserId).Select(u => u.Username).FirstOrDefault(),
            }).ToPageAsync(page, size);
        }).Perm("inventory.view");

        api.MapPost("/stock/adjust", async (AdjustmentRequest r, InventoryService s) =>
        {
            var res = await s.AdjustAsync(r);
            return Results.Ok(new { movements = res.Count });
        }).Perm("inventory.adjust").Licensed("inventory");

        api.MapGet("/stock/transfers", async (AppDbContext db, int? page, int? size) =>
            await db.StockTransfers.OrderByDescending(t => t.Id).Select(t => new { t.Id, t.Number, t.Date, t.FromWarehouseId, t.ToWarehouseId, t.Notes, lines = t.Lines.Count }).ToPageAsync(page, size)).Perm("inventory.view");
        api.MapPost("/stock/transfers", async (TransferRequest r, InventoryService s) =>
        {
            var t = await s.TransferAsync(r);
            return Results.Ok(new { t.Id, t.Number });
        }).Perm("inventory.transfer").Licensed("inventory");

        api.MapGet("/stock/counts", async (AppDbContext db) =>
            await db.StockCounts.OrderByDescending(c => c.Id).Select(c => new { c.Id, c.Number, c.WarehouseId, c.Status, c.CreatedAt, c.PostedAt, c.Notes, lines = c.Lines.Count, counted = c.Lines.Count(l => l.CountedQuantity != null) }).Take(100).ToListAsync())
            .Perm("inventory.view");
        api.MapGet("/stock/counts/{id:long}", async (long id, AppDbContext db) =>
        {
            var c = await db.StockCounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException();
            var lines = await db.StockCountLines.Where(l => l.StockCountId == id).OrderBy(l => l.Product!.NameEn)
                .Select(l => new { l.Id, l.ProductId, l.Product!.Sku, l.Product.NameEn, l.Product.RackLocation, barcodes = l.Product.Barcodes.Select(b => b.Barcode).ToList(), l.SystemQuantity, l.CountedQuantity }).ToListAsync();
            return new { count = c, lines };
        }).Perm("inventory.view");
        api.MapPost("/stock/counts", async (StartCountRequest r, InventoryService s) => { var c = await s.StartCountAsync(r.WarehouseId, r.CategoryId, r.Notes); return Results.Ok(new { c.Id, c.Number }); })
            .Perm("inventory.count").Licensed("inventory");
        api.MapPut("/stock/counts/{id:long}/lines", async (long id, List<CountLineUpdate> lines, AppDbContext db) =>
        {
            var c = await db.StockCounts.FindAsync(id) ?? throw new NotFoundException();
            if (c.Status != "draft") throw new BusinessException("This count is already posted.");
            foreach (var u in lines)
            {
                if (u.CountedQuantity < 0) throw new BusinessException("Counted quantity cannot be negative.");
                await db.StockCountLines.Where(l => l.Id == u.LineId && l.StockCountId == id).ExecuteUpdateAsync(s => s.SetProperty(l => l.CountedQuantity, u.CountedQuantity));
            }
            return Results.Ok();
        }).Perm("inventory.count");
        api.MapPost("/stock/counts/{id:long}/post", async (long id, InventoryService s) => { var c = await s.PostCountAsync(id); return Results.Ok(new { c.Id, c.Status }); })
            .Perm("inventory.adjust").Licensed("inventory");

        api.MapGet("/batches", async (AppDbContext db, long? productId, int? expiringDays) =>
        {
            var q = db.Batches.AsQueryable();
            if (productId is { } p) q = q.Where(b => b.ProductId == p);
            if (expiringDays is { } d) { var lim = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(d)); q = q.Where(b => b.ExpiryDate != null && b.ExpiryDate <= lim); }
            return await q.OrderBy(b => b.ExpiryDate).Select(b => new
            {
                b.Id, b.ProductId, product = db.Products.Where(x => x.Id == b.ProductId).Select(x => x.NameEn).FirstOrDefault(), b.BatchNo, b.ExpiryDate,
                quantity = db.StockBalances.Where(s => s.BatchKey == b.Id).Sum(s => (decimal?)s.Quantity) ?? 0,
            }).Take(500).ToListAsync();
        }).Perm("inventory.view");
    }

    public record StartCountRequest(long WarehouseId, long? CategoryId, string? Notes);
    public record CountLineUpdate(long LineId, decimal? CountedQuantity);
}
