using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartBusinessHub.Api.Data;
using SmartBusinessHub.Api.Domain;
using SmartBusinessHub.Api.Services;

namespace SmartBusinessHub.Api.Endpoints;

public record HeldSaleRequest(string Label, JsonElement Payload);
public record DocLineRequest(long ProductId, long? UnitId, decimal Quantity, decimal? UnitPrice, decimal Discount = 0);
public record SalesDocumentRequest(string DocType, long? CustomerId, long? ProjectId, DateOnly? Date, DateOnly? ValidUntil, string PriceMode,
    bool? PricesIncludeVat, string? Notes, List<DocLineRequest> Lines, long? SourceSaleId = null);
public record ConvertRequest(List<PaymentRequest> Payments, string InvoiceKind = "simplified", long? WarehouseId = null);

public static class SalesEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        // Fast POS product search: names in all languages, Banglish, SKU, barcode; includes stock and unit options.
        api.MapGet("/pos/products", async (AppDbContext db, string? q, long? categoryId, long? warehouseId, int? take) =>
        {
            var query = db.Products.Where(p => p.Active);
            if (!string.IsNullOrWhiteSpace(q))
            {
                var n = TextSearch.Normalize(q); var code = ProductService.NormalizeBarcode(q);
                query = query.Where(p => p.SearchText.Contains(n) || p.Barcodes.Any(b => b.Barcode == code) || p.Sku == q.ToUpper());
            }
            if (categoryId is { } c) query = query.Where(p => p.CategoryId == c);
            return await query.OrderBy(p => p.NameEn).Take(Math.Clamp(take ?? 60, 1, 1000)).Select(p => new
            {
                p.Id, p.Sku, p.NameEn, p.NameAr, p.NameBn, p.NameBanglish, p.Size, p.Variant, p.SellingPrice, p.WholesalePrice, p.VatRate, p.ImagePath, p.RackLocation, p.CategoryId,
                p.TrackStock, p.Description,
                options = p.Options.Where(o => o.Active).OrderBy(o => o.SortOrder).Select(o => new { o.Id, o.Kind, o.Name, o.NameAr, o.Price }).ToList(),
                baseUnitId = p.BaseUnitId, baseUnit = p.BaseUnit!.Code, allowsFraction = p.BaseUnit.AllowsFraction,
                units = p.Units.Select(u => new { u.UnitId, code = u.Unit!.Code, u.Factor, u.SellingPrice, u.WholesalePrice, allowsFraction = u.Unit.AllowsFraction }).ToList(),
                barcodes = p.Barcodes.Select(b => b.Barcode).ToList(),
                stock = db.StockBalances.Where(s => s.ProductId == p.Id && (warehouseId == null || s.WarehouseId == warehouseId)).Sum(s => (decimal?)s.Quantity) ?? 0,
            }).ToListAsync();
        }).Perm("pos.sell");

        api.MapPost("/sales/preview", async (SaleRequest r, SalesService s) => await s.PreviewAsync(r)).Perm("pos.sell");
        api.MapPost("/sales", async (SaleRequest r, SalesService s) =>
        {
            var sale = await s.CreateSaleAsync(r);
            return Results.Ok(new { sale.Id, sale.Number, sale.Total, sale.ChangeAmount });
        }).Perm("pos.sell").Licensed("pos");

        api.MapGet("/sales", async (AppDbContext db, SettingsService ss, string? q, DateOnly? from, DateOnly? to, long? customerId, bool? returns, int? page, int? size) =>
        {
            var query = db.Sales.AsQueryable();
            if (from is not null || to is not null)
            {
                var (f, t) = await ss.UtcRangeAsync(from ?? DateOnly.MinValue.AddYears(2000), to ?? DateOnly.MaxValue.AddYears(-1));
                query = query.Where(s => s.IssuedAt >= f && s.IssuedAt < t);
            }
            if (!string.IsNullOrWhiteSpace(q)) query = query.Where(s => s.Number.Contains(q.ToUpper()) || (s.Customer != null && s.Customer.Name.ToLower().Contains(q.ToLower())));
            if (customerId is { } c) query = query.Where(s => s.CustomerId == c);
            if (returns is { } r) query = query.Where(s => s.IsReturn == r);
            return await query.OrderByDescending(s => s.Id).Select(s => new
            {
                s.Id, s.Number, s.IssuedAt, s.IsReturn, s.InvoiceKind, customer = s.Customer != null ? s.Customer.Name : null, s.Subtotal, s.VatTotal, s.Total, s.PaidAmount,
                cashier = s.Cashier != null ? s.Cashier.FullName : null, methods = s.Payments.Select(p => p.Method).Distinct().ToList(),
            }).ToPageAsync(page, size);
        }).Perm("sales.view");

        api.MapGet("/sales/{id:long}", async (long id, AppDbContext db, SettingsService ss) =>
        {
            var s = await db.Sales.Include(x => x.Lines).ThenInclude(l => l.Product).Include(x => x.Payments).Include(x => x.Customer).Include(x => x.Cashier).Include(x => x.Branch)
                .AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException();
            var returned = await db.SaleLines.Where(l => l.OriginalLineId != null && s.Lines.Select(x => x.Id).Contains(l.OriginalLineId.Value))
                .GroupBy(l => l.OriginalLineId).Select(g => new { id = g.Key, qty = g.Sum(x => x.Quantity) }).ToListAsync();
            var original = s.OriginalSaleId is { } o ? await db.Sales.Where(x => x.Id == o).Select(x => new { x.Id, x.Number, x.IssuedAt }).FirstOrDefaultAsync() : null;
            var project = s.ProjectId is { } pid ? await db.CustomerProjects.FindAsync(pid) : null;
            return new
            {
                sale = new
                {
                    s.Id, s.Number, s.Uuid, s.IsReturn, s.InvoiceKind, s.IssuedAt, s.PriceMode, s.PricesIncludeVat, s.Subtotal, s.DiscountTotal, s.VatTotal, s.Total, s.PaidAmount,
                    s.ChangeAmount, s.Notes, s.OrderType, s.QrCode, branch = s.Branch?.Name, cashier = s.Cashier?.FullName,
                    customer = s.Customer is null ? null : new { s.Customer.Id, s.Customer.Name, s.Customer.NameAr, s.Customer.VatNumber, s.Customer.CrNumber, s.Customer.Address, s.Customer.Phone },
                    project = project?.Name,
                    lines = s.Lines.Select(l => new { l.Id, l.ProductId, l.Description, l.OptionsText, l.Note, nameAr = l.Product?.NameAr, sku = l.Product?.Sku, l.UnitCode, l.Quantity, l.UnitPrice, l.Discount, l.VatRate, l.NetAmount, l.VatAmount, l.LineTotal,
                        returned = returned.FirstOrDefault(r => r.id == l.Id)?.qty ?? 0 }),
                    payments = s.Payments.Select(p => new { p.Method, p.Amount, p.Reference }), original,
                },
                company = await ss.GetAsync(),
            };
        }).Perm("sales.view");

        api.MapPost("/sales/{id:long}/return", async (long id, SaleReturnRequest r, SalesService s) =>
        {
            var ret = await s.CreateReturnAsync(r with { SaleId = id });
            return Results.Ok(new { ret.Id, ret.Number, ret.Total });
        }).Perm("sales.return").Licensed("sales");

        // ------------------------------------------------------------ hold / resume
        api.MapGet("/held-sales", async (AppDbContext db, HttpContext http) =>
            await db.HeldSales.Where(h => h.UserId == http.User.UserId()).OrderByDescending(h => h.Id).Select(h => new { h.Id, h.Label, h.CreatedAt, h.Payload }).ToListAsync()).Perm("pos.sell");
        api.MapPost("/held-sales", async (HeldSaleRequest r, AppDbContext db, HttpContext http, ICurrentUser u) =>
        {
            var raw = r.Payload.GetRawText();
            if (raw.Length > 200_000) throw new BusinessException("Held sale is too large.");
            var h = new HeldSale { Label = string.IsNullOrWhiteSpace(r.Label) ? DateTime.UtcNow.ToString("HH:mm") : r.Label.Trim(), UserId = http.User.UserId(), BranchId = u.BranchId ?? 0, Payload = raw };
            db.HeldSales.Add(h); await db.SaveChangesAsync(); return Results.Ok(new { h.Id });
        }).Perm("pos.sell");
        api.MapDelete("/held-sales/{id:long}", async (long id, AppDbContext db, HttpContext http) =>
        {
            await db.HeldSales.Where(h => h.Id == id && h.UserId == http.User.UserId()).ExecuteDeleteAsync(); return Results.Ok();
        }).Perm("pos.sell");

        // ------------------------------------------------------------ quotations / proforma / delivery notes
        api.MapGet("/documents", async (AppDbContext db, string? type, string? status, string? q, int? page, int? size) =>
        {
            var query = db.SalesDocuments.AsQueryable();
            if (!string.IsNullOrWhiteSpace(type)) query = query.Where(d => d.DocType == type);
            if (!string.IsNullOrWhiteSpace(status)) query = query.Where(d => d.Status == status);
            if (!string.IsNullOrWhiteSpace(q)) query = query.Where(d => d.Number.Contains(q.ToUpper()) || (d.Customer != null && d.Customer.Name.ToLower().Contains(q.ToLower())));
            return await query.OrderByDescending(d => d.Id).Select(d => new { d.Id, d.Number, d.DocType, d.Date, d.ValidUntil, d.Status, customer = d.Customer != null ? d.Customer.Name : null, d.Total, d.ConvertedSaleId })
                .ToPageAsync(page, size);
        }).Perm("sales.view");

        api.MapGet("/documents/{id:long}", async (long id, AppDbContext db, SettingsService ss) =>
        {
            var d = await db.SalesDocuments.Include(x => x.Lines).Include(x => x.Customer).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException();
            var nameAr = await db.Products.Where(p => d.Lines.Select(l => l.ProductId).Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.NameAr);
            var project = d.ProjectId is { } pid ? (await db.CustomerProjects.FindAsync(pid))?.Name : null;
            return new { document = d, project, lineNamesAr = nameAr, company = await ss.GetAsync() };
        }).Perm("sales.view");

        api.MapPost("/documents", async (SalesDocumentRequest r, AppDbContext db, SalesService sales, NumberingService n, SettingsService ss, ICurrentUser u, AuditService audit) =>
        {
            var d = new SalesDocument { Number = await n.NextAsync(r.DocType is "quotation" or "proforma" or "delivery_note" ? r.DocType : throw new BusinessException("Unknown document type.")), UserId = u.UserId };
            await ApplyDocument(d, r, db, sales, ss, u);
            db.SalesDocuments.Add(d); await db.SaveChangesAsync();
            audit.Log(r.DocType + ".create", "document", d.Id, new { d.Number, d.Total }); await db.SaveChangesAsync();
            return Results.Ok(new { d.Id, d.Number });
        }).Perm("quotations.manage").Licensed("quotations");

        api.MapPut("/documents/{id:long}", async (long id, SalesDocumentRequest r, AppDbContext db, SalesService sales, SettingsService ss, ICurrentUser u, AuditService audit) =>
        {
            var d = await db.SalesDocuments.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException();
            if (d.Status != "open") throw new BusinessException("Only open documents can be edited.");
            db.RemoveRange(d.Lines); d.Lines = new();
            await ApplyDocument(d, r with { DocType = d.DocType }, db, sales, ss, u);
            audit.Log(d.DocType + ".update", "document", d.Id, new { d.Number, d.Total }); await db.SaveChangesAsync();
            return Results.Ok();
        }).Perm("quotations.manage").Licensed("quotations");

        api.MapPost("/documents/{id:long}/cancel", async (long id, AppDbContext db, AuditService audit) =>
        {
            var d = await db.SalesDocuments.FindAsync(id) ?? throw new NotFoundException();
            if (d.Status != "open") throw new BusinessException("Only open documents can be cancelled.");
            d.Status = "cancelled"; audit.Log(d.DocType + ".cancel", "document", id); await db.SaveChangesAsync(); return Results.Ok();
        }).Perm("quotations.manage");

        api.MapPost("/documents/{id:long}/convert", async (long id, ConvertRequest r, AppDbContext db, SalesService sales) =>
        {
            var d = await db.SalesDocuments.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException();
            if (d.DocType == "delivery_note") throw new BusinessException("Delivery notes are not converted to invoices.");
            if (d.Status != "open") throw new BusinessException("This document is already converted or cancelled.");
            if (d.ValidUntil is { } vu && vu < DateOnly.FromDateTime(DateTime.UtcNow)) throw new BusinessException("This quotation has expired. Update its validity date first.");
            var sale = await sales.CreateSaleAsync(new SaleRequest(
                d.Lines.Select(l => new SaleLineRequest(l.ProductId, l.UnitId, l.Quantity, l.UnitPrice, l.Discount)).ToList(), r.Payments,
                d.CustomerId, d.ProjectId, r.WarehouseId, d.PriceMode, d.PricesIncludeVat, r.InvoiceKind, $"From {d.Number}", null, d.Id));
            return Results.Ok(new { sale.Id, sale.Number });
        }).Perm("pos.sell").Licensed("quotations");

        api.MapPost("/sales/{id:long}/delivery-note", async (long id, AppDbContext db, NumberingService n, ICurrentUser u, SettingsService ss) =>
        {
            var s = await db.Sales.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException();
            if (s.IsReturn) throw new BusinessException("Delivery notes are created from invoices.");
            var d = new SalesDocument
            {
                Number = await n.NextAsync("delivery_note"), DocType = "delivery_note", BranchId = s.BranchId, CustomerId = s.CustomerId, ProjectId = s.ProjectId,
                Date = await ss.TodayAsync(), Status = "converted", SourceSaleId = s.Id, ConvertedSaleId = s.Id, PriceMode = s.PriceMode, PricesIncludeVat = s.PricesIncludeVat,
                Subtotal = s.Subtotal, VatTotal = s.VatTotal, Total = s.Total, UserId = u.UserId, Notes = $"Delivery for invoice {s.Number}",
                Lines = s.Lines.Select(l => new SalesDocumentLine { ProductId = l.ProductId, Description = l.Description, UnitId = l.UnitId, UnitCode = l.UnitCode, Factor = l.Factor,
                    Quantity = l.Quantity, UnitPrice = l.UnitPrice, Discount = l.Discount, VatRate = l.VatRate, NetAmount = l.NetAmount, VatAmount = l.VatAmount, LineTotal = l.LineTotal }).ToList(),
            };
            db.SalesDocuments.Add(d); await db.SaveChangesAsync();
            return Results.Ok(new { d.Id, d.Number });
        }).Perm("sales.view").Licensed("sales");
    }

    private static async Task ApplyDocument(SalesDocument d, SalesDocumentRequest r, AppDbContext db, SalesService sales, SettingsService ss, ICurrentUser u)
    {
        if (r.Lines is null || r.Lines.Count == 0) throw new BusinessException("Add at least one item.");
        var s = await ss.GetAsync();
        var incl = r.PricesIncludeVat ?? s.PricesIncludeVat;
        var customer = r.CustomerId is { } cid ? await db.Customers.FindAsync(cid) ?? throw new BusinessException("Customer not found.") : null;
        d.DocType = r.DocType; d.CustomerId = customer?.Id; d.ProjectId = r.ProjectId; d.Date = r.Date ?? await ss.TodayAsync(); d.ValidUntil = r.ValidUntil;
        d.PriceMode = r.PriceMode; d.PricesIncludeVat = incl; d.Notes = r.Notes; d.SourceSaleId = r.SourceSaleId;
        d.BranchId = u.BranchId ?? await db.Branches.OrderBy(b => b.Id).Select(b => b.Id).FirstAsync();
        foreach (var l in r.Lines)
        {
            var p = await sales.PriceLineAsync(new SaleLineRequest(l.ProductId, l.UnitId, l.Quantity, l.UnitPrice, l.Discount), r.PriceMode, incl, customer, u.Has("pos.discount") || u.Has("products.prices"));
            d.Lines.Add(new SalesDocumentLine { ProductId = p.Product.Id, Description = p.Product.NameEn, UnitId = p.UnitId, UnitCode = p.UnitCode, Factor = p.Factor, Quantity = p.Quantity,
                UnitPrice = p.UnitPrice, Discount = p.Discount, VatRate = p.VatRate, NetAmount = p.Amounts.Net, VatAmount = p.Amounts.Vat, LineTotal = p.Amounts.Total });
        }
        d.Subtotal = d.Lines.Sum(l => l.NetAmount); d.VatTotal = d.Lines.Sum(l => l.VatAmount); d.Total = d.Lines.Sum(l => l.LineTotal); d.DiscountTotal = d.Lines.Sum(l => l.Discount);
    }
}
