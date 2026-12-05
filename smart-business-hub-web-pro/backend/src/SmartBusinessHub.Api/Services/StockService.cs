using Microsoft.EntityFrameworkCore;
using SmartBusinessHub.Api.Data;
using SmartBusinessHub.Api.Domain;

namespace SmartBusinessHub.Api.Services;

/// <summary>
/// The only way stock quantities change. Must run inside the caller's database transaction so the
/// balance update, the ledger row and the business document commit or roll back together.
/// Balances are updated with a single atomic UPSERT, so concurrent sales cannot lose updates.
/// </summary>
public class StockService(AppDbContext db, ICurrentUser user, SettingsService settings)
{
    public record MovementRequest(long ProductId, long WarehouseId, long? BatchId, decimal Quantity, decimal UnitCost,
        string Type, string? RefType = null, long? RefId = null, string? RefNumber = null, string? Note = null);

    public async Task<StockMovement> ApplyAsync(MovementRequest r, bool? allowNegative = null)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Stock changes require a transaction.");
        if (r.Quantity == 0) throw new BusinessException("Stock movement quantity cannot be zero.");
        var batchKey = r.BatchId ?? 0;
        var rows = await db.Database.SqlQueryRaw<decimal>(
            """
            INSERT INTO stock_balances (product_id, warehouse_id, batch_key, quantity)
            VALUES ({0}, {1}, {2}, {3})
            ON CONFLICT (product_id, warehouse_id, batch_key)
            DO UPDATE SET quantity = stock_balances.quantity + EXCLUDED.quantity
            RETURNING quantity AS "Value"
            """, r.ProductId, r.WarehouseId, batchKey, r.Quantity).ToListAsync();
        var balance = rows.Single();

        if (r.Quantity < 0 && balance < 0)
        {
            var allow = allowNegative ?? (await settings.GetAsync()).AllowNegativeStock;
            if (!allow)
            {
                var name = await db.Products.Where(p => p.Id == r.ProductId).Select(p => p.NameEn).FirstOrDefaultAsync();
                throw new BusinessException($"Not enough stock for '{name}'. Available: {balance - r.Quantity:0.####}, requested: {-r.Quantity:0.####}.", "insufficient_stock");
            }
        }

        var m = new StockMovement
        {
            ProductId = r.ProductId, WarehouseId = r.WarehouseId, BatchId = r.BatchId, Quantity = r.Quantity,
            UnitCost = Money.R4(r.UnitCost), BalanceAfter = balance, Type = r.Type, RefType = r.RefType, RefId = r.RefId,
            RefNumber = r.RefNumber, Note = r.Note, UserId = user.UserId,
        };
        db.StockMovements.Add(m);
        return m;
    }

    /// <summary>Total on-hand quantity of a product across all warehouses (base unit).</summary>
    public Task<decimal> TotalOnHandAsync(long productId) =>
        db.StockBalances.Where(b => b.ProductId == productId).SumAsync(b => (decimal?)b.Quantity).ContinueWith(t => t.Result ?? 0);

    /// <summary>Moving-average cost after receiving <paramref name="qty"/> at <paramref name="unitCost"/>.</summary>
    public async Task UpdateAverageCostOnReceiptAsync(Product p, decimal qty, decimal unitCost)
    {
        // Called BEFORE the receipt is applied.
        var onHand = await TotalOnHandAsync(p.Id);
        var existingQty = Math.Max(onHand, 0);
        var newQty = existingQty + qty;
        p.AverageCost = newQty <= 0 ? Money.R4(unitCost) : Money.R4(((existingQty * p.AverageCost) + (qty * unitCost)) / newQty);
    }

    public async Task<long?> ResolveBatchAsync(long productId, string? batchNo, DateOnly? expiry)
    {
        if (string.IsNullOrWhiteSpace(batchNo) && expiry is null) return null;
        var no = string.IsNullOrWhiteSpace(batchNo) ? $"EXP-{expiry:yyyyMMdd}" : batchNo.Trim();
        var b = await db.Batches.FirstOrDefaultAsync(x => x.ProductId == productId && x.BatchNo == no);
        if (b is null)
        {
            b = new Batch { ProductId = productId, BatchNo = no, ExpiryDate = expiry };
            db.Batches.Add(b);
            await db.SaveChangesAsync();
        }
        else if (expiry is not null && b.ExpiryDate != expiry)
            throw new BusinessException($"Batch {no} already exists with a different expiry date.");
        return b.Id;
    }
}
