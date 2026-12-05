using Microsoft.EntityFrameworkCore;
using SmartBusinessHub.Api.Data;
using SmartBusinessHub.Api.Domain;

namespace SmartBusinessHub.Api.Services;

public record PurchaseLineRequest(long ProductId, long? UnitId, decimal Quantity, decimal UnitCost, decimal Discount = 0,
    decimal? VatRate = null, string? BatchNo = null, DateOnly? ExpiryDate = null);
public record PurchaseRequest(long SupplierId, long WarehouseId, DateOnly Date, List<PurchaseLineRequest> Lines,
    string? SupplierInvoiceNo = null, DateOnly? DueDate = null, string? Notes = null, bool Post = true,
    decimal PaidAmount = 0, long? PaidFromAccountId = null, bool UpdateProductCosts = true);
public record PurchaseReturnLineRequest(long PurchaseLineId, decimal Quantity);
public record PurchaseReturnRequest(long PurchaseId, List<PurchaseReturnLineRequest> Lines, long? RefundAccountId = null, string? Reason = null);

public class PurchaseService(AppDbContext db, StockService stock, LedgerService ledger, NumberingService numbers,
    SettingsService settings, ICurrentUser user, AuditService audit)
{
    public async Task<Purchase> SaveAsync(PurchaseRequest req, long? existingDraftId = null)
    {
        if (req.Lines is null || req.Lines.Count == 0) throw new BusinessException("Add at least one item.");
        var supplier = await db.Suppliers.FindAsync(req.SupplierId) ?? throw new BusinessException("Supplier not found.");
        var wh = await db.Warehouses.FindAsync(req.WarehouseId) ?? throw new BusinessException("Warehouse not found.");
        if (!string.IsNullOrWhiteSpace(req.SupplierInvoiceNo))
        {
            var dup = await db.Purchases.AnyAsync(p => p.SupplierId == req.SupplierId && !p.IsReturn && p.SupplierInvoiceNo == req.SupplierInvoiceNo.Trim() && p.Id != (existingDraftId ?? 0));
            if (dup) throw new BusinessException($"Supplier invoice {req.SupplierInvoiceNo} from {supplier.Name} is already recorded.", "duplicate_supplier_invoice");
        }
        if (req.PaidAmount < 0) throw new BusinessException("Paid amount cannot be negative.");

        await using var tx = await db.Database.BeginTransactionAsync();
        Purchase pur;
        if (existingDraftId is { } did)
        {
            pur = await db.Purchases.Include(p => p.Lines).FirstOrDefaultAsync(p => p.Id == did) ?? throw new NotFoundException();
            if (pur.Status != "draft") throw new BusinessException("Only draft purchases can be edited.");
            db.PurchaseLines.RemoveRange(pur.Lines);
            pur.Lines = new();
        }
        else
        {
            pur = new Purchase { Number = await numbers.NextAsync("purchase"), UserId = user.UserId };
            db.Purchases.Add(pur);
        }
        pur.SupplierId = supplier.Id; pur.SupplierInvoiceNo = req.SupplierInvoiceNo?.Trim(); pur.BranchId = wh.BranchId;
        pur.WarehouseId = wh.Id; pur.Date = req.Date; pur.DueDate = req.DueDate; pur.Notes = req.Notes; pur.Status = "draft";

        foreach (var l in req.Lines)
        {
            var p = await db.Products.Include(x => x.Units).FirstOrDefaultAsync(x => x.Id == l.ProductId) ?? throw new BusinessException($"Product {l.ProductId} not found.");
            var unitId = l.UnitId ?? p.BaseUnitId;
            var factor = unitId == p.BaseUnitId ? 1 : p.Units.FirstOrDefault(u => u.UnitId == unitId)?.Factor ?? throw new BusinessException($"Unit not configured for '{p.NameEn}'.");
            if (l.UnitCost < 0) throw new BusinessException("Cost cannot be negative.");
            var rate = l.VatRate ?? p.VatRate;
            var a = Money.Line(l.Quantity, l.UnitCost, l.Discount, rate, false);
            pur.Lines.Add(new PurchaseLine
            {
                ProductId = p.Id, UnitId = unitId, Factor = factor, Quantity = l.Quantity, UnitCost = l.UnitCost, Discount = l.Discount,
                VatRate = rate, NetAmount = a.Net, VatAmount = a.Vat, LineTotal = a.Total, BatchNo = l.BatchNo?.Trim(), ExpiryDate = l.ExpiryDate,
            });
        }
        pur.Subtotal = pur.Lines.Sum(x => x.NetAmount); pur.VatTotal = pur.Lines.Sum(x => x.VatAmount);
        pur.Total = pur.Lines.Sum(x => x.LineTotal); pur.DiscountTotal = pur.Lines.Sum(x => x.Discount);
        if (req.PaidAmount > pur.Total) throw new BusinessException("Paid amount cannot exceed the invoice total.");
        await db.SaveChangesAsync();

        if (req.Post) await PostAsync(pur, req.PaidAmount, req.PaidFromAccountId, req.UpdateProductCosts);
        audit.Log(req.Post ? "purchase.post" : "purchase.draft", "purchase", pur.Id, new { pur.Number, pur.Total, pur.SupplierInvoiceNo });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return pur;
    }

    public async Task<Purchase> PostDraftAsync(long id, decimal paid, long? accountId, bool updateCosts)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var pur = await db.Purchases.Include(p => p.Lines).FirstOrDefaultAsync(p => p.Id == id) ?? throw new NotFoundException();
        if (pur.Status != "draft") throw new BusinessException("Purchase is already posted.");
        await PostAsync(pur, paid, accountId, updateCosts);
        audit.Log("purchase.post", "purchase", pur.Id, new { pur.Number });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return pur;
    }

    private async Task PostAsync(Purchase pur, decimal paid, long? accountId, bool updateCosts)
    {
        foreach (var l in pur.Lines)
        {
            var p = await db.Products.FindAsync(l.ProductId) ?? throw new NotFoundException();
            var baseQty = l.Quantity * l.Factor;
            var baseCost = baseQty == 0 ? 0 : l.NetAmount / baseQty;
            l.BatchId = await stock.ResolveBatchAsync(p.Id, l.BatchNo, l.ExpiryDate);
            await stock.UpdateAverageCostOnReceiptAsync(p, baseQty, baseCost);
            await stock.ApplyAsync(new(p.Id, pur.WarehouseId, l.BatchId, baseQty, baseCost, MovementTypes.Purchase, "purchase", pur.Id, pur.Number));
            var newCost = Money.R2(baseCost);
            if (updateCosts && newCost != p.PurchasePrice)
            {
                db.ProductPriceHistory.Add(new ProductPriceHistory { ProductId = p.Id, Field = "purchase", OldValue = p.PurchasePrice, NewValue = newCost, Source = $"purchase {pur.Number}", UserId = user.UserId });
                p.PurchasePrice = newCost; p.UpdatedAt = DateTime.UtcNow;
            }
        }
        pur.Status = "posted";
        var b = new LedgerService.EntryBuilder();
        var ap = await ledger.ByRoleAsync(AccountRoles.Payable);
        b.Dr(await ledger.ByRoleAsync(AccountRoles.Inventory), pur.Subtotal);
        b.Dr(await ledger.ByRoleAsync(AccountRoles.VatInput), pur.VatTotal);
        b.Cr(ap, pur.Total, supplierId: pur.SupplierId);
        var je = await ledger.PostAsync(pur.Date, $"Purchase {pur.Number} ({pur.SupplierInvoiceNo})", "purchase", pur.Id, pur.BranchId, b);
        pur.JournalEntryId = je.Id;

        if (paid > 0)
        {
            var acct = accountId is { } aid ? await ledger.CashOrBankAsync(aid) : await ledger.ByRoleAsync(AccountRoles.Cash);
            var pay = new Payment
            {
                Number = await numbers.NextAsync("payment_out"), PartyType = "supplier", PartyId = pur.SupplierId, Date = pur.Date,
                Method = acct.SystemRole == AccountRoles.Cash ? PaymentMethods.Cash : PaymentMethods.Bank, AccountId = acct.Id, Amount = paid,
                Reference = pur.Number, BranchId = pur.BranchId, UserId = user.UserId,
            };
            db.Payments.Add(pay);
            await db.SaveChangesAsync();
            var pb = new LedgerService.EntryBuilder().Dr(ap, paid, supplierId: pur.SupplierId).Cr(acct, paid);
            pay.JournalEntryId = (await ledger.PostAsync(pur.Date, $"Payment {pay.Number} for {pur.Number}", "payment", pay.Id, pur.BranchId, pb)).Id;
            pur.PaidAmount = paid;
        }
    }

    public async Task<Purchase> ReturnAsync(PurchaseReturnRequest req)
    {
        var orig = await db.Purchases.Include(p => p.Lines).FirstOrDefaultAsync(p => p.Id == req.PurchaseId) ?? throw new NotFoundException();
        if (orig.IsReturn || orig.Status != "posted") throw new BusinessException("Only posted purchases can be returned.");
        await using var tx = await db.Database.BeginTransactionAsync();
        var prior = await db.Purchases.Where(p => p.OriginalPurchaseId == orig.Id).SelectMany(p => p.Lines).ToListAsync();
        var ret = new Purchase
        {
            Number = await numbers.NextAsync("purchase_return"), IsReturn = true, OriginalPurchaseId = orig.Id, SupplierId = orig.SupplierId,
            SupplierInvoiceNo = orig.SupplierInvoiceNo, BranchId = orig.BranchId, WarehouseId = orig.WarehouseId, Date = await settings.TodayAsync(),
            Status = "posted", Notes = req.Reason, UserId = user.UserId,
        };
        foreach (var rl in req.Lines.Where(l => l.Quantity > 0))
        {
            var ol = orig.Lines.FirstOrDefault(l => l.Id == rl.PurchaseLineId) ?? throw new BusinessException("Line does not belong to the purchase.");
            // Prior returns are matched by product + unit + batch on the original's lines.
            var already = prior.Where(p => p.ProductId == ol.ProductId && p.UnitId == ol.UnitId && p.BatchId == ol.BatchId).Sum(p => p.Quantity);
            if (rl.Quantity > ol.Quantity - already) throw new BusinessException($"Cannot return more than {ol.Quantity - already:0.####} of this item.");
            var net = Money.R2(ol.NetAmount * rl.Quantity / ol.Quantity); var vat = Money.R2(ol.VatAmount * rl.Quantity / ol.Quantity);
            ret.Lines.Add(new PurchaseLine
            {
                ProductId = ol.ProductId, UnitId = ol.UnitId, Factor = ol.Factor, Quantity = rl.Quantity, UnitCost = ol.UnitCost, VatRate = ol.VatRate,
                NetAmount = net, VatAmount = vat, LineTotal = net + vat, BatchId = ol.BatchId, BatchNo = ol.BatchNo, ExpiryDate = ol.ExpiryDate,
            });
        }
        if (ret.Lines.Count == 0) throw new BusinessException("Select the items to return.");
        ret.Subtotal = ret.Lines.Sum(x => x.NetAmount); ret.VatTotal = ret.Lines.Sum(x => x.VatAmount); ret.Total = ret.Lines.Sum(x => x.LineTotal);
        db.Purchases.Add(ret);
        await db.SaveChangesAsync();
        foreach (var l in ret.Lines)
        {
            var q = l.Quantity * l.Factor;
            await stock.ApplyAsync(new(l.ProductId, ret.WarehouseId, l.BatchId, -q, l.NetAmount / q, MovementTypes.PurchaseReturn, "purchase", ret.Id, ret.Number));
        }
        var b = new LedgerService.EntryBuilder();
        if (req.RefundAccountId is { } aid) { b.Dr(await ledger.CashOrBankAsync(aid), ret.Total); ret.PaidAmount = ret.Total; }
        else b.Dr(await ledger.ByRoleAsync(AccountRoles.Payable), ret.Total, supplierId: ret.SupplierId);
        b.Cr(await ledger.ByRoleAsync(AccountRoles.Inventory), ret.Subtotal);
        b.Cr(await ledger.ByRoleAsync(AccountRoles.VatInput), ret.VatTotal);
        ret.JournalEntryId = (await ledger.PostAsync(ret.Date, $"Purchase return {ret.Number} for {orig.Number}", "purchase_return", ret.Id, ret.BranchId, b)).Id;
        audit.Log("purchase.return", "purchase", ret.Id, new { ret.Number, original = orig.Number, ret.Total });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return ret;
    }
}
