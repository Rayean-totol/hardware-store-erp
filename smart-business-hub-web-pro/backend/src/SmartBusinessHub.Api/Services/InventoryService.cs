using Microsoft.EntityFrameworkCore;
using SmartBusinessHub.Api.Data;
using SmartBusinessHub.Api.Domain;

namespace SmartBusinessHub.Api.Services;

public record AdjustmentLine(long ProductId, decimal Quantity, long? BatchId = null, decimal? UnitCost = null, string? BatchNo = null, DateOnly? ExpiryDate = null);
/// <summary>Type: opening | adjust_in | adjust_out | damage | expired. Quantities are positive, in base units.</summary>
public record AdjustmentRequest(long WarehouseId, string Type, List<AdjustmentLine> Lines, string? Note = null);
public record TransferRequest(long FromWarehouseId, long ToWarehouseId, List<AdjustmentLine> Lines, string? Notes = null);

public class InventoryService(AppDbContext db, StockService stock, LedgerService ledger, NumberingService numbers,
    SettingsService settings, ICurrentUser user, AuditService audit)
{
    private static readonly string[] InTypes = { MovementTypes.Opening, MovementTypes.AdjustIn };
    private static readonly string[] OutTypes = { MovementTypes.AdjustOut, MovementTypes.Damage, MovementTypes.Expired };

    public async Task<List<StockMovement>> AdjustAsync(AdjustmentRequest req)
    {
        if (!InTypes.Contains(req.Type) && !OutTypes.Contains(req.Type)) throw new BusinessException("Unknown adjustment type.");
        if (req.Lines is null || req.Lines.Count == 0) throw new BusinessException("Add at least one item.");
        if (string.IsNullOrWhiteSpace(req.Note) && req.Type != MovementTypes.Opening) throw new BusinessException("Enter a reason for the adjustment.");
        var wh = await db.Warehouses.FindAsync(req.WarehouseId) ?? throw new BusinessException("Warehouse not found.");
        await using var tx = await db.Database.BeginTransactionAsync();
        var isIn = InTypes.Contains(req.Type);
        decimal value = 0;
        var result = new List<StockMovement>();
        foreach (var l in req.Lines)
        {
            if (l.Quantity <= 0) throw new BusinessException("Quantities must be greater than zero.");
            var p = await db.Products.FindAsync(l.ProductId) ?? throw new BusinessException("Product not found.");
            var batchId = l.BatchId ?? await stock.ResolveBatchAsync(p.Id, l.BatchNo, l.ExpiryDate);
            decimal cost;
            if (isIn)
            {
                cost = l.UnitCost ?? (p.AverageCost > 0 ? p.AverageCost : p.PurchasePrice);
                if (cost < 0) throw new BusinessException("Cost cannot be negative.");
                await stock.UpdateAverageCostOnReceiptAsync(p, l.Quantity, cost);
            }
            else cost = p.AverageCost;
            var m = await stock.ApplyAsync(new(p.Id, wh.Id, batchId, isIn ? l.Quantity : -l.Quantity, cost, req.Type, "adjustment", null, null, req.Note));
            result.Add(m);
            value += Money.R2(l.Quantity * cost);
        }
        if (value > 0)
        {
            var inv = await ledger.ByRoleAsync(AccountRoles.Inventory);
            var b = new LedgerService.EntryBuilder();
            if (isIn) b.Dr(inv, value).Cr(await ledger.ByRoleAsync(req.Type == MovementTypes.Opening ? AccountRoles.OpeningEquity : AccountRoles.InventoryAdjust), value);
            else b.Dr(await ledger.ByRoleAsync(AccountRoles.InventoryLoss), value).Cr(inv, value);
            await ledger.PostAsync(await settings.TodayAsync(), $"Stock {req.Type.Replace('_', ' ')}: {req.Note}", "stock_adjustment", null, wh.BranchId, b);
        }
        audit.Log("stock." + req.Type, "warehouse", wh.Id, new { req.Note, lines = req.Lines.Count, value });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return result;
    }

    public async Task<StockTransfer> TransferAsync(TransferRequest req)
    {
        if (req.FromWarehouseId == req.ToWarehouseId) throw new BusinessException("Choose two different warehouses.");
        if (req.Lines is null || req.Lines.Count == 0) throw new BusinessException("Add at least one item.");
        var from = await db.Warehouses.FindAsync(req.FromWarehouseId) ?? throw new BusinessException("Source warehouse not found.");
        var to = await db.Warehouses.FindAsync(req.ToWarehouseId) ?? throw new BusinessException("Destination warehouse not found.");
        await using var tx = await db.Database.BeginTransactionAsync();
        var t = new StockTransfer { Number = await numbers.NextAsync("transfer"), FromWarehouseId = from.Id, ToWarehouseId = to.Id, Date = await settings.TodayAsync(), Notes = req.Notes, UserId = user.UserId };
        foreach (var l in req.Lines)
        {
            if (l.Quantity <= 0) throw new BusinessException("Quantities must be greater than zero.");
            t.Lines.Add(new StockTransferLine { ProductId = l.ProductId, BatchId = l.BatchId, Quantity = l.Quantity });
        }
        db.StockTransfers.Add(t);
        await db.SaveChangesAsync();
        foreach (var l in t.Lines)
        {
            var p = await db.Products.FindAsync(l.ProductId) ?? throw new BusinessException("Product not found.");
            await stock.ApplyAsync(new(p.Id, from.Id, l.BatchId, -l.Quantity, p.AverageCost, MovementTypes.TransferOut, "transfer", t.Id, t.Number));
            await stock.ApplyAsync(new(p.Id, to.Id, l.BatchId, l.Quantity, p.AverageCost, MovementTypes.TransferIn, "transfer", t.Id, t.Number));
        }
        if (from.BranchId != to.BranchId) audit.Log("stock.transfer.branch", "transfer", t.Id, new { from = from.Code, to = to.Code });
        audit.Log("stock.transfer", "transfer", t.Id, new { t.Number, lines = t.Lines.Count });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return t;
    }

    public async Task<StockCount> StartCountAsync(long warehouseId, long? categoryId, string? notes)
    {
        var wh = await db.Warehouses.FindAsync(warehouseId) ?? throw new BusinessException("Warehouse not found.");
        var products = db.Products.Where(p => p.Active);
        if (categoryId is { } c) products = products.Where(p => p.CategoryId == c);
        var ids = await products.Select(p => p.Id).ToListAsync();
        var balances = await db.StockBalances.Where(b => b.WarehouseId == wh.Id).GroupBy(b => b.ProductId)
            .Select(g => new { g.Key, Qty = g.Sum(x => x.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Qty);
        var count = new StockCount { Number = await numbers.NextAsync("stock_count"), WarehouseId = wh.Id, Notes = notes, UserId = user.UserId };
        count.Lines.AddRange(ids.Select(id => new StockCountLine { ProductId = id, SystemQuantity = balances.GetValueOrDefault(id) }));
        db.StockCounts.Add(count);
        await db.SaveChangesAsync();
        return count;
    }

    public async Task<StockCount> PostCountAsync(long id)
    {
        var count = await db.StockCounts.Include(c => c.Lines).FirstOrDefaultAsync(c => c.Id == id) ?? throw new NotFoundException();
        if (count.Status != "draft") throw new BusinessException("This count is already posted.");
        var wh = await db.Warehouses.FindAsync(count.WarehouseId) ?? throw new NotFoundException();
        await using var tx = await db.Database.BeginTransactionAsync();
        decimal gain = 0, loss = 0;
        foreach (var l in count.Lines.Where(l => l.CountedQuantity is not null))
        {
            // Compare with the balance NOW (sales may have happened since the count started).
            var current = await db.StockBalances.Where(b => b.WarehouseId == wh.Id && b.ProductId == l.ProductId).SumAsync(b => (decimal?)b.Quantity) ?? 0;
            var diff = l.CountedQuantity!.Value - current;
            if (diff == 0) continue;
            var p = await db.Products.FindAsync(l.ProductId) ?? throw new NotFoundException();
            await stock.ApplyAsync(new(p.Id, wh.Id, null, diff, p.AverageCost, MovementTypes.Count, "stock_count", count.Id, count.Number), allowNegative: true);
            var v = Money.R2(Math.Abs(diff) * p.AverageCost);
            if (diff > 0) gain += v; else loss += v;
        }
        var inv = await ledger.ByRoleAsync(AccountRoles.Inventory);
        if (gain > 0) await ledger.PostAsync(await settings.TodayAsync(), $"Stock count {count.Number} surplus", "stock_count", count.Id, wh.BranchId,
            new LedgerService.EntryBuilder().Dr(inv, gain).Cr(await ledger.ByRoleAsync(AccountRoles.InventoryAdjust), gain));
        if (loss > 0) await ledger.PostAsync(await settings.TodayAsync(), $"Stock count {count.Number} shortage", "stock_count", count.Id, wh.BranchId,
            new LedgerService.EntryBuilder().Dr(await ledger.ByRoleAsync(AccountRoles.InventoryLoss), loss).Cr(inv, loss));
        count.Status = "posted"; count.PostedAt = DateTime.UtcNow;
        audit.Log("stock.count.post", "stock_count", count.Id, new { count.Number, gain, loss });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return count;
    }
}

public record PartyPaymentRequest(string PartyType, long PartyId, decimal Amount, long AccountId, DateOnly? Date = null, string? Reference = null, string? Notes = null);
public record ExpenseRequest(long ExpenseAccountId, long PaidFromAccountId, decimal Amount, decimal VatAmount, string Description, DateOnly? Date = null, long? SupplierId = null);
public record CashClosingRequest(long CashAccountId, decimal CountedBalance, DateOnly? Date = null, string? Notes = null);
public record ManualJournalLine(long AccountId, decimal Debit, decimal Credit, long? CustomerId = null, long? SupplierId = null, string? Memo = null);
public record ManualJournalRequest(DateOnly Date, string Description, List<ManualJournalLine> Lines);

public class FinanceService(AppDbContext db, LedgerService ledger, NumberingService numbers, SettingsService settings, ICurrentUser user, AuditService audit)
{
    private async Task<long> BranchAsync() => user.BranchId ?? await db.Branches.OrderBy(b => b.Id).Select(b => b.Id).FirstAsync();

    public async Task<Payment> PartyPaymentAsync(PartyPaymentRequest r)
    {
        if (r.Amount <= 0) throw new BusinessException("Amount must be greater than zero.");
        if (r.PartyType == "customer") { if (!await db.Customers.AnyAsync(c => c.Id == r.PartyId)) throw new BusinessException("Customer not found."); }
        else if (r.PartyType == "supplier") { if (!await db.Suppliers.AnyAsync(c => c.Id == r.PartyId)) throw new BusinessException("Supplier not found."); }
        else throw new BusinessException("Party type must be customer or supplier.");
        var acct = await ledger.CashOrBankAsync(r.AccountId);
        await using var tx = await db.Database.BeginTransactionAsync();
        var isIn = r.PartyType == "customer";
        var p = new Payment
        {
            Number = await numbers.NextAsync(isIn ? "payment_in" : "payment_out"), PartyType = r.PartyType, PartyId = r.PartyId,
            Date = r.Date ?? await settings.TodayAsync(), Method = acct.SystemRole switch { AccountRoles.Cash => PaymentMethods.Cash, AccountRoles.Card => PaymentMethods.Card, _ => PaymentMethods.Bank },
            AccountId = acct.Id, Amount = Money.R2(r.Amount), Reference = r.Reference, Notes = r.Notes, BranchId = await BranchAsync(), UserId = user.UserId,
        };
        db.Payments.Add(p);
        await db.SaveChangesAsync();
        var b = new LedgerService.EntryBuilder();
        if (isIn) b.Dr(acct, p.Amount).Cr(await ledger.ByRoleAsync(AccountRoles.Receivable), p.Amount, customerId: p.PartyId);
        else b.Dr(await ledger.ByRoleAsync(AccountRoles.Payable), p.Amount, supplierId: p.PartyId).Cr(acct, p.Amount);
        p.JournalEntryId = (await ledger.PostAsync(p.Date, $"{(isIn ? "Receipt" : "Payment")} {p.Number}", "payment", p.Id, p.BranchId, b)).Id;
        audit.Log(isIn ? "payment.receive" : "payment.pay", r.PartyType, r.PartyId, new { p.Number, p.Amount });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return p;
    }

    public async Task<Expense> ExpenseAsync(ExpenseRequest r)
    {
        if (r.Amount <= 0) throw new BusinessException("Amount must be greater than zero.");
        if (r.VatAmount < 0) throw new BusinessException("VAT cannot be negative.");
        if (string.IsNullOrWhiteSpace(r.Description)) throw new BusinessException("Enter a description.");
        var exp = await db.Accounts.FindAsync(r.ExpenseAccountId) ?? throw new BusinessException("Expense account not found.");
        if (exp.Type != AccountTypes.Expense || exp.SystemRole is not null) throw new BusinessException("Choose an expense account.");
        var paid = await ledger.CashOrBankAsync(r.PaidFromAccountId);
        await using var tx = await db.Database.BeginTransactionAsync();
        var e = new Expense
        {
            Number = await numbers.NextAsync("expense"), Date = r.Date ?? await settings.TodayAsync(), ExpenseAccountId = exp.Id, PaidFromAccountId = paid.Id,
            Amount = Money.R2(r.Amount), VatAmount = Money.R2(r.VatAmount), SupplierId = r.SupplierId, Description = r.Description.Trim(),
            BranchId = await BranchAsync(), UserId = user.UserId,
        };
        db.Expenses.Add(e);
        await db.SaveChangesAsync();
        var b = new LedgerService.EntryBuilder().Dr(exp, e.Amount);
        if (e.VatAmount > 0) b.Dr(await ledger.ByRoleAsync(AccountRoles.VatInput), e.VatAmount);
        b.Cr(paid, e.Amount + e.VatAmount);
        e.JournalEntryId = (await ledger.PostAsync(e.Date, $"Expense {e.Number}: {e.Description}", "expense", e.Id, e.BranchId, b)).Id;
        audit.Log("expense.create", "expense", e.Id, new { e.Number, e.Amount, e.VatAmount });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return e;
    }

    public async Task<object> CashClosingPreviewAsync(long cashAccountId, DateOnly date)
    {
        var acct = await ledger.CashOrBankAsync(cashAccountId);
        var opening = await ledger.BalanceAsync(acct.Id, date.AddDays(-1));
        var day = db.JournalLines.Where(l => l.AccountId == acct.Id && l.JournalEntry!.Date == date);
        var cashIn = await day.SumAsync(l => (decimal?)l.Debit) ?? 0;
        var cashOut = await day.SumAsync(l => (decimal?)l.Credit) ?? 0;
        var closed = await db.CashClosings.AnyAsync(c => c.Date == date && c.CashAccountId == acct.Id);
        return new { account = acct.Name, date, opening, cashIn, cashOut, expected = opening + cashIn - cashOut, alreadyClosed = closed };
    }

    public async Task<CashClosing> CloseCashAsync(CashClosingRequest r)
    {
        var date = r.Date ?? await settings.TodayAsync();
        var acct = await ledger.CashOrBankAsync(r.CashAccountId);
        if (r.CountedBalance < 0) throw new BusinessException("Counted cash cannot be negative.");
        await using var tx = await db.Database.BeginTransactionAsync();
        var branch = await BranchAsync();
        if (await db.CashClosings.AnyAsync(c => c.Date == date && c.CashAccountId == acct.Id && c.BranchId == branch))
            throw new BusinessException("Cash for this day is already closed.");
        var opening = await ledger.BalanceAsync(acct.Id, date.AddDays(-1));
        var day = db.JournalLines.Where(l => l.AccountId == acct.Id && l.JournalEntry!.Date == date);
        var cashIn = await day.SumAsync(l => (decimal?)l.Debit) ?? 0;
        var cashOut = await day.SumAsync(l => (decimal?)l.Credit) ?? 0;
        var expected = opening + cashIn - cashOut;
        var c = new CashClosing
        {
            Date = date, BranchId = branch, CashAccountId = acct.Id, OpeningBalance = opening, CashIn = cashIn, CashOut = cashOut,
            ExpectedBalance = expected, CountedBalance = Money.R2(r.CountedBalance), Difference = Money.R2(r.CountedBalance) - expected,
            Notes = r.Notes, UserId = user.UserId,
        };
        db.CashClosings.Add(c);
        await db.SaveChangesAsync();
        if (c.Difference != 0)
        {
            var os = await ledger.ByRoleAsync(AccountRoles.CashOverShort);
            var b = new LedgerService.EntryBuilder();
            if (c.Difference > 0) b.Dr(acct, c.Difference).Cr(os, c.Difference); else b.Dr(os, -c.Difference).Cr(acct, -c.Difference);
            c.JournalEntryId = (await ledger.PostAsync(date, $"Cash closing difference {date:yyyy-MM-dd}", "cash_closing", c.Id, branch, b)).Id;
        }
        audit.Log("cash.close", "cash_closing", c.Id, new { c.Date, c.ExpectedBalance, c.CountedBalance, c.Difference });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return c;
    }

    public async Task<JournalEntry> ManualJournalAsync(ManualJournalRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Description)) throw new BusinessException("Enter a description.");
        var b = new LedgerService.EntryBuilder();
        var ar = await ledger.ByRoleAsync(AccountRoles.Receivable);
        var ap = await ledger.ByRoleAsync(AccountRoles.Payable);
        foreach (var l in r.Lines)
        {
            if (l.Debit < 0 || l.Credit < 0 || (l.Debit > 0 && l.Credit > 0)) throw new BusinessException("Each line must have either a debit or a credit.");
            var a = await db.Accounts.FindAsync(l.AccountId) ?? throw new BusinessException("Account not found.");
            if (!a.Active) throw new BusinessException($"Account {a.Code} is inactive.");
            if (a.Id == ar.Id && l.CustomerId is null) throw new BusinessException("Receivable lines need a customer.");
            if (a.Id == ap.Id && l.SupplierId is null) throw new BusinessException("Payable lines need a supplier.");
            if (l.Debit > 0) b.Dr(a, l.Debit, l.CustomerId, l.SupplierId, l.Memo); else b.Cr(a, l.Credit, l.CustomerId, l.SupplierId, l.Memo);
        }
        await using var tx = await db.Database.BeginTransactionAsync();
        var e = await ledger.PostAsync(r.Date, r.Description.Trim(), "manual", null, await BranchAsync(), b);
        audit.Log("journal.create", "journal", e.Id, new { e.Number, total = b.Lines.Sum(x => x.Debit) });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return e;
    }
}
