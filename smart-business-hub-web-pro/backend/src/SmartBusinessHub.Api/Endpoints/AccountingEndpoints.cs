using Microsoft.EntityFrameworkCore;
using SmartBusinessHub.Api.Data;
using SmartBusinessHub.Api.Domain;
using SmartBusinessHub.Api.Services;

namespace SmartBusinessHub.Api.Endpoints;

public record AccountRequest(string Code, string Name, string? NameAr, string Type, bool IsCashOrBank, long? ParentId, bool Active);
public record ReverseRequest(string Reason);

public static class AccountingEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/accounts", async (AppDbContext db) =>
        {
            var balances = await db.JournalLines.GroupBy(l => l.AccountId).Select(g => new { g.Key, B = g.Sum(x => x.Debit - x.Credit) }).ToDictionaryAsync(x => x.Key, x => x.B);
            return (await db.Accounts.OrderBy(a => a.Code).ToListAsync()).Select(a => new
            {
                a.Id, a.Code, a.Name, a.NameAr, a.Type, a.SystemRole, a.IsCashOrBank, a.ParentId, a.IsSystem, a.Active,
                balance = AccountTypes.DebitNormal(a.Type) ? balances.GetValueOrDefault(a.Id) : -balances.GetValueOrDefault(a.Id),
            });
        }).RequireAuthorization();

        api.MapPost("/accounts", async (AccountRequest r, AppDbContext db, AuditService audit) =>
        {
            if (!AccountTypes.All.Contains(r.Type)) throw new BusinessException("Unknown account type.");
            if (string.IsNullOrWhiteSpace(r.Code) || string.IsNullOrWhiteSpace(r.Name)) throw new BusinessException("Code and name are required.");
            if (await db.Accounts.AnyAsync(a => a.Code == r.Code.Trim())) throw new BusinessException("Account code already exists.");
            if (r.IsCashOrBank && r.Type != AccountTypes.Asset) throw new BusinessException("Cash and bank accounts must be assets.");
            var a = new Account { Code = r.Code.Trim(), Name = r.Name.Trim(), NameAr = r.NameAr, Type = r.Type, IsCashOrBank = r.IsCashOrBank, ParentId = r.ParentId, Active = r.Active };
            db.Accounts.Add(a); await db.SaveChangesAsync();
            audit.Log("account.create", "account", a.Id, r); await db.SaveChangesAsync();
            return Results.Ok(new { a.Id });
        }).Perm("accounting.accounts");

        api.MapPut("/accounts/{id:long}", async (long id, AccountRequest r, AppDbContext db, AuditService audit) =>
        {
            var a = await db.Accounts.FindAsync(id) ?? throw new NotFoundException();
            var used = await db.JournalLines.AnyAsync(l => l.AccountId == id);
            if ((a.IsSystem || used) && (a.Type != r.Type || a.Code != r.Code.Trim())) throw new BusinessException("Code and type of a system or used account cannot change.");
            if (a.SystemRole is not null && !r.Active) throw new BusinessException("System accounts cannot be deactivated.");
            a.Code = r.Code.Trim(); a.Name = r.Name.Trim(); a.NameAr = r.NameAr; a.Type = r.Type; a.ParentId = r.ParentId; a.Active = r.Active;
            if (a.SystemRole is null) a.IsCashOrBank = r.IsCashOrBank && r.Type == AccountTypes.Asset;
            audit.Log("account.update", "account", id, r); await db.SaveChangesAsync();
            return Results.Ok();
        }).Perm("accounting.accounts");

        api.MapGet("/journals", async (AppDbContext db, DateOnly? from, DateOnly? to, string? source, string? q, int? page, int? size) =>
        {
            var query = db.JournalEntries.AsQueryable();
            if (from is { } f) query = query.Where(e => e.Date >= f);
            if (to is { } t) query = query.Where(e => e.Date <= t);
            if (!string.IsNullOrWhiteSpace(source)) query = query.Where(e => e.SourceType == source);
            if (!string.IsNullOrWhiteSpace(q)) query = query.Where(e => e.Number.Contains(q.ToUpper()) || e.Description.ToLower().Contains(q.ToLower()));
            return await query.OrderByDescending(e => e.Id).Select(e => new { e.Id, e.Number, e.Date, e.Description, e.SourceType, e.SourceId, e.Reversed, total = e.Lines.Sum(l => l.Debit) }).ToPageAsync(page, size);
        }).Perm("accounting.view");

        api.MapGet("/journals/{id:long}", async (long id, AppDbContext db) =>
        {
            var e = await db.JournalEntries.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException();
            var lines = await db.JournalLines.Where(l => l.JournalEntryId == id).Select(l => new
            {
                l.Id, l.AccountId, account = l.Account!.Code + " " + l.Account.Name, l.Debit, l.Credit, l.Memo,
                customer = db.Customers.Where(c => c.Id == l.CustomerId).Select(c => c.Name).FirstOrDefault(),
                supplier = db.Suppliers.Where(c => c.Id == l.SupplierId).Select(c => c.Name).FirstOrDefault(),
            }).ToListAsync();
            return new { entry = e, lines };
        }).Perm("accounting.view");

        api.MapPost("/journals", async (ManualJournalRequest r, FinanceService f) => { var e = await f.ManualJournalAsync(r); return Results.Ok(new { e.Id, e.Number }); })
            .Perm("accounting.journal").Licensed("accounting");
        api.MapPost("/journals/{id:long}/reverse", async (long id, ReverseRequest r, LedgerService ledger, SettingsService ss, AuditService audit, AppDbContext db) =>
        {
            if (string.IsNullOrWhiteSpace(r.Reason)) throw new BusinessException("Enter a reason.");
            await using var tx = await db.Database.BeginTransactionAsync();
            var e = await ledger.ReverseAsync(id, await ss.TodayAsync(), r.Reason);
            audit.Log("journal.reverse", "journal", id, new { reversal = e.Number, r.Reason });
            await db.SaveChangesAsync(); await tx.CommitAsync();
            return Results.Ok(new { e.Id, e.Number });
        }).Perm("accounting.journal").Licensed("accounting");

        api.MapGet("/ledger/{accountId:long}", async (long accountId, DateOnly? from, DateOnly? to, AppDbContext db, SettingsService ss) =>
        {
            var a = await db.Accounts.FindAsync(accountId) ?? throw new NotFoundException();
            var today = await ss.TodayAsync();
            var f = from ?? new DateOnly(today.Year, today.Month, 1); var t = to ?? today;
            var sign = AccountTypes.DebitNormal(a.Type) ? 1 : -1;
            var opening = sign * (await db.JournalLines.Where(l => l.AccountId == accountId && l.JournalEntry!.Date < f).SumAsync(l => (decimal?)(l.Debit - l.Credit)) ?? 0);
            var lines = await db.JournalLines.Where(l => l.AccountId == accountId && l.JournalEntry!.Date >= f && l.JournalEntry.Date <= t)
                .OrderBy(l => l.JournalEntry!.Date).ThenBy(l => l.Id)
                .Select(l => new { l.JournalEntryId, l.JournalEntry!.Date, l.JournalEntry.Number, l.JournalEntry.Description, l.Debit, l.Credit, l.Memo }).ToListAsync();
            var bal = opening;
            return new { account = a, from = f, to = t, opening, rows = lines.Select(l => { bal += sign * (l.Debit - l.Credit); return new { l.JournalEntryId, l.Date, l.Number, l.Description, l.Debit, l.Credit, l.Memo, balance = bal }; }).ToList(), closing = bal };
        }).Perm("accounting.view");

        // ------------------------------------------------------------ payments, expenses, cash closing
        api.MapGet("/payments", async (AppDbContext db, string? partyType, long? partyId, int? page, int? size) =>
        {
            var q = db.Payments.AsQueryable();
            if (!string.IsNullOrWhiteSpace(partyType)) q = q.Where(p => p.PartyType == partyType);
            if (partyId is { } id) q = q.Where(p => p.PartyId == id);
            return await q.OrderByDescending(p => p.Id).Select(p => new
            {
                p.Id, p.Number, p.Date, p.PartyType, p.PartyId, p.Amount, p.Method, p.Reference, p.Notes,
                party = p.PartyType == "customer" ? db.Customers.Where(c => c.Id == p.PartyId).Select(c => c.Name).FirstOrDefault() : db.Suppliers.Where(c => c.Id == p.PartyId).Select(c => c.Name).FirstOrDefault(),
                account = db.Accounts.Where(a => a.Id == p.AccountId).Select(a => a.Name).FirstOrDefault(),
            }).ToPageAsync(page, size);
        }).Perm("payments.manage");
        api.MapGet("/payments/{id:long}", async (long id, AppDbContext db, SettingsService ss) =>
        {
            var p = await db.Payments.FindAsync(id) ?? throw new NotFoundException();
            object? party = p.PartyType == "customer" ? await db.Customers.FindAsync(p.PartyId) : await db.Suppliers.FindAsync(p.PartyId);
            return new { payment = p, party, account = (await db.Accounts.FindAsync(p.AccountId))?.Name, company = await ss.GetAsync() };
        }).Perm("payments.manage");
        api.MapPost("/payments", async (PartyPaymentRequest r, FinanceService f) => { var p = await f.PartyPaymentAsync(r); return Results.Ok(new { p.Id, p.Number }); })
            .Perm("payments.manage").Licensed("accounting");

        api.MapGet("/expenses", async (AppDbContext db, DateOnly? from, DateOnly? to, int? page, int? size) =>
        {
            var q = db.Expenses.AsQueryable();
            if (from is { } f) q = q.Where(e => e.Date >= f);
            if (to is { } t) q = q.Where(e => e.Date <= t);
            return await q.OrderByDescending(e => e.Id).Select(e => new { e.Id, e.Number, e.Date, account = e.ExpenseAccount!.Name, paidFrom = e.PaidFromAccount!.Name, e.Amount, e.VatAmount, e.Description }).ToPageAsync(page, size);
        }).Perm("expenses.manage");
        api.MapPost("/expenses", async (ExpenseRequest r, FinanceService f) => { var e = await f.ExpenseAsync(r); return Results.Ok(new { e.Id, e.Number }); })
            .Perm("expenses.manage").Licensed("accounting");

        api.MapGet("/cash-closing/preview", async (long cashAccountId, DateOnly? date, FinanceService f, SettingsService ss) => await f.CashClosingPreviewAsync(cashAccountId, date ?? await ss.TodayAsync()))
            .Perm("cash.closing");
        api.MapPost("/cash-closing", async (CashClosingRequest r, FinanceService f) => { var c = await f.CloseCashAsync(r); return Results.Ok(c); })
            .Perm("cash.closing").Licensed("accounting");
        api.MapGet("/cash-closing", async (AppDbContext db) => await db.CashClosings.OrderByDescending(c => c.Id).Take(100).ToListAsync()).Perm("cash.closing");
    }
}

public static class ReportEndpoints
{
    private static readonly string[] Financial = { "profit-loss", "trial-balance", "balance-sheet", "cash-flow", "vat" };

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/reports/{name}", async (string name, DateOnly? from, DateOnly? to, long? branchId, long? warehouseId, string? format, ReportService rs, SettingsService ss, HttpContext http, AuditService audit, AppDbContext db) =>
        {
            if (Financial.Contains(name) && !http.User.HasClaim("perm", "reports.financial")) return Results.Json(new { error = "forbidden", message = "You do not have permission for financial reports." }, statusCode: 403);
            var today = await ss.TodayAsync();
            var r = await rs.RunAsync(name, from ?? new DateOnly(today.Year, today.Month, 1), to ?? today, branchId, warehouseId);
            if (format is "csv" or "xlsx") { audit.Log("report.export", "report", name, new { format, from, to }); await db.SaveChangesAsync(); }
            return format switch
            {
                "csv" => Results.File(ReportService.ToCsv(r), "text/csv; charset=utf-8", $"{name}-{today:yyyyMMdd}.csv"),
                "xlsx" => Results.File(ReportService.ToXlsx(r), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{name}-{today:yyyyMMdd}.xlsx"),
                _ => Results.Ok(r),
            };
        }).Perm("reports.view");

        api.MapGet("/dashboard", async (AppDbContext db, SettingsService ss, LedgerService ledger, LicenseService lic) =>
        {
            var today = await ss.TodayAsync();
            var (f, t) = await ss.UtcRangeAsync(today, today);
            var todaySales = db.Sales.Where(s => s.IssuedAt >= f && s.IssuedAt < t);
            decimal Net(IEnumerable<(bool r, decimal v)> x) => x.Sum(i => i.r ? -i.v : i.v);
            var ts = await todaySales.Select(s => new { s.IsReturn, s.Total, s.Subtotal, s.CostTotal }).ToListAsync();
            var purchasesToday = await db.Purchases.Where(p => p.Date == today && p.Status == "posted").Select(p => new { p.IsReturn, p.Total }).ToListAsync();
            var monthStart = new DateOnly(today.Year, today.Month, 1);
            async Task<decimal> RoleBal(string role, DateOnly? from = null)
            {
                var a = await ledger.ByRoleAsync(role);
                var q = db.JournalLines.Where(l => l.AccountId == a.Id);
                if (from is { } fr) q = q.Where(l => l.JournalEntry!.Date >= fr);
                return await q.SumAsync(l => (decimal?)(l.Debit - l.Credit)) ?? 0;
            }
            var cash = await db.JournalLines.Where(l => l.Account!.SystemRole == AccountRoles.Cash).SumAsync(l => (decimal?)(l.Debit - l.Credit)) ?? 0;
            var bank = await db.JournalLines.Where(l => l.Account!.IsCashOrBank && l.Account.SystemRole != AccountRoles.Cash).SumAsync(l => (decimal?)(l.Debit - l.Credit)) ?? 0;
            var expenseToday = await db.Expenses.Where(e => e.Date == today).SumAsync(e => (decimal?)e.Amount) ?? 0;
            var monthIncome = await db.JournalLines.Where(l => l.Account!.Type == AccountTypes.Income && l.JournalEntry!.Date >= monthStart).SumAsync(l => (decimal?)(l.Credit - l.Debit)) ?? 0;
            var monthExpense = await db.JournalLines.Where(l => l.Account!.Type == AccountTypes.Expense && l.JournalEntry!.Date >= monthStart).SumAsync(l => (decimal?)(l.Debit - l.Credit)) ?? 0;
            var inventoryValue = await db.StockBalances.SumAsync(b => (decimal?)(b.Quantity * b.Product!.AverageCost)) ?? 0;
            var lowStock = await db.Products.Where(p => p.Active && p.MinStock > 0 && (db.StockBalances.Where(s => s.ProductId == p.Id).Sum(s => (decimal?)s.Quantity) ?? 0) <= p.MinStock)
                .Select(p => new { p.Id, p.Sku, p.NameEn, p.MinStock, stock = db.StockBalances.Where(s => s.ProductId == p.Id).Sum(s => (decimal?)s.Quantity) ?? 0 }).Take(10).ToListAsync();
            var expLimit = today.AddDays(30);
            var expiring = await db.StockBalances.Where(b => b.BatchKey != 0 && b.Quantity > 0).Join(db.Batches, b => b.BatchKey, x => x.Id, (b, x) => new { b, x })
                .Where(j => j.x.ExpiryDate != null && j.x.ExpiryDate <= expLimit).OrderBy(j => j.x.ExpiryDate)
                .Select(j => new { j.b.ProductId, name = j.b.Product!.NameEn, j.x.BatchNo, j.x.ExpiryDate, j.b.Quantity }).Take(10).ToListAsync();
            // 30-day daily sales chart
            var (cf, _) = await ss.UtcRangeAsync(today.AddDays(-29), today);
            var tz = ss.TimeZone(await ss.GetAsync());
            var chartRaw = await db.Sales.Where(s => s.IssuedAt >= cf).Select(s => new { s.IssuedAt, s.IsReturn, s.Total }).ToListAsync();
            var chart = Enumerable.Range(0, 30).Select(i => today.AddDays(-29 + i)).Select(d => new
            {
                date = d,
                total = chartRaw.Where(s => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(s.IssuedAt, DateTimeKind.Utc), tz)) == d).Sum(s => s.IsReturn ? -s.Total : s.Total),
            }).ToList();
            // 12-month chart
            var yearStart = new DateOnly(today.Year, today.Month, 1).AddMonths(-11);
            var monthly = await db.JournalLines.Where(l => l.Account!.SystemRole == AccountRoles.Sales || l.Account.SystemRole == AccountRoles.SalesReturns)
                .Where(l => l.JournalEntry!.Date >= yearStart).GroupBy(l => new { l.JournalEntry!.Date.Year, l.JournalEntry.Date.Month })
                .Select(g => new { g.Key.Year, g.Key.Month, net = g.Sum(x => x.Credit - x.Debit) }).ToListAsync();
            var recent = await db.Sales.OrderByDescending(s => s.Id).Take(8).Select(s => new { s.Id, s.Number, s.IssuedAt, s.IsReturn, s.Total, customer = s.Customer != null ? s.Customer.Name : null }).ToListAsync();
            var license = await lic.StatusAsync();
            return new
            {
                today,
                todaySales = Net(ts.Select(s => (s.IsReturn, s.Total))), todayInvoices = ts.Count(s => !s.IsReturn),
                todayGrossProfit = Net(ts.Select(s => (s.IsReturn, s.Subtotal - s.CostTotal))),
                todayPurchases = Net(purchasesToday.Select(p => (p.IsReturn, p.Total))), todayExpenses = expenseToday,
                monthNetProfit = monthIncome - monthExpense, monthIncome, monthExpense,
                cashBalance = cash, bankBalance = bank,
                receivable = await RoleBal(AccountRoles.Receivable), payable = -await RoleBal(AccountRoles.Payable),
                inventoryValue = Money.R2(inventoryValue), lowStock, expiring, chart,
                monthly = Enumerable.Range(0, 12).Select(i => yearStart.AddMonths(i)).Select(m => new { month = $"{m:yyyy-MM}", net = monthly.FirstOrDefault(x => x.Year == m.Year && x.Month == m.Month)?.net ?? 0 }),
                recent, license = new { license.Status, license.RemainingDays, license.ExpiresAt, license.LicenseType, license.AllowsTransactions, license.Message },
            };
        }).Perm("dashboard.view");

        api.MapGet("/notifications", async (AppDbContext db, LicenseService lic) =>
        {
            var items = new List<object>();
            var l = await lic.StatusAsync();
            if (!l.AllowsTransactions) items.Add(new { level = "error", key = "license", text = l.Message, link = "/license" });
            else if (l.RemainingDays is int d && d <= 15) items.Add(new { level = "warning", key = "license", text = $"License expires in {d} day(s).", link = "/license" });
            var low = await db.Products.CountAsync(p => p.Active && p.MinStock > 0 && (db.StockBalances.Where(s => s.ProductId == p.Id).Sum(s => (decimal?)s.Quantity) ?? 0) <= p.MinStock);
            if (low > 0) items.Add(new { level = "warning", key = "low_stock", text = $"{low} product(s) at or below minimum stock.", link = "/reports?name=low-stock" });
            var lim = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30));
            var exp = await db.StockBalances.Where(b => b.BatchKey != 0 && b.Quantity > 0).Join(db.Batches, b => b.BatchKey, x => x.Id, (b, x) => x).CountAsync(x => x.ExpiryDate != null && x.ExpiryDate <= lim);
            if (exp > 0) items.Add(new { level = "warning", key = "expiry", text = $"{exp} batch(es) expire within 30 days.", link = "/reports?name=expiry" });
            var lastBackup = await db.Backups.Where(b => b.Status == "ok").OrderByDescending(b => b.Id).Select(b => (DateTime?)b.CreatedAt).FirstOrDefaultAsync();
            if (lastBackup is null || lastBackup < DateTime.UtcNow.AddDays(-2)) items.Add(new { level = "warning", key = "backup", text = "No backup in the last 2 days.", link = "/backup" });
            return items;
        }).RequireAuthorization();

        api.MapGet("/search", async (AppDbContext db, string q, HttpContext http) =>
        {
            if (string.IsNullOrWhiteSpace(q) || q.Length < 2) return Results.Ok(Array.Empty<object>());
            var n = TextSearch.Normalize(q); var l = q.ToLower(); var u = q.ToUpper();
            var res = new List<object>();
            bool Has(string p) => http.User.HasClaim("perm", p);
            if (Has("products.view")) res.AddRange(await db.Products.Where(p => p.SearchText.Contains(n) || p.Barcodes.Any(b => b.Barcode == q)).Take(6).Select(p => new { type = "product", id = p.Id, title = p.NameEn, sub = p.Sku }).ToListAsync());
            if (Has("customers.view")) res.AddRange(await db.Customers.Where(c => c.Name.ToLower().Contains(l) || (c.Phone ?? "").Contains(q) || (c.NameAr ?? "").Contains(q)).Take(5).Select(c => new { type = "customer", id = c.Id, title = c.Name, sub = c.Phone ?? c.Code }).ToListAsync());
            if (Has("suppliers.view")) res.AddRange(await db.Suppliers.Where(c => c.Name.ToLower().Contains(l) || (c.Phone ?? "").Contains(q)).Take(5).Select(c => new { type = "supplier", id = c.Id, title = c.Name, sub = c.Phone ?? c.Code }).ToListAsync());
            if (Has("sales.view")) res.AddRange(await db.Sales.Where(s => s.Number.Contains(u)).Take(5).Select(s => new { type = "sale", id = s.Id, title = s.Number, sub = s.Total.ToString("0.00") }).ToListAsync());
            if (Has("purchases.view")) res.AddRange(await db.Purchases.Where(s => s.Number.Contains(u) || (s.SupplierInvoiceNo ?? "") == q).Take(5).Select(s => new { type = "purchase", id = s.Id, title = s.Number, sub = s.SupplierInvoiceNo ?? "" }).ToListAsync());
            return Results.Ok(res);
        }).RequireAuthorization();
    }
}
