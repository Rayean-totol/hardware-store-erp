using System.Text;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using SmartBusinessHub.Api.Data;
using SmartBusinessHub.Api.Domain;

namespace SmartBusinessHub.Api.Services;

public record ReportColumn(string Key, string Label, string Type = "text"); // text | money | number | date
public record ReportResult(string Title, string? Subtitle, List<ReportColumn> Columns, List<Dictionary<string, object?>> Rows, Dictionary<string, object?>? Totals = null);

public class ReportService(AppDbContext db, SettingsService settings, LedgerService ledger)
{
    private static Dictionary<string, object?> Row(params (string k, object? v)[] kv) => kv.ToDictionary(x => x.k, x => x.v);

    private static Dictionary<string, object?> Totals(List<Dictionary<string, object?>> rows, params string[] keys) =>
        keys.ToDictionary(k => k, k => (object?)rows.Sum(r => r[k] is decimal d ? d : 0m));

    public async Task<ReportResult> RunAsync(string name, DateOnly from, DateOnly to, long? branchId, long? warehouseId)
    {
        var (f, t) = await settings.UtcRangeAsync(from, to);
        var sub = $"{from:yyyy-MM-dd} — {to:yyyy-MM-dd}";
        var sales = db.Sales.Where(s => s.IssuedAt >= f && s.IssuedAt < t && (branchId == null || s.BranchId == branchId));
        switch (name)
        {
            case "sales-daily":
            case "sales-monthly":
            case "sales-yearly":
            {
                var tz = settings.TimeZone(await settings.GetAsync());
                var list = await sales.Select(s => new { s.IssuedAt, s.IsReturn, s.Subtotal, s.VatTotal, s.Total, s.CostTotal }).ToListAsync();
                string Key(DateTime d) { var l = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(d, DateTimeKind.Utc), tz); return name == "sales-daily" ? l.ToString("yyyy-MM-dd") : name == "sales-monthly" ? l.ToString("yyyy-MM") : l.ToString("yyyy"); }
                var rows = list.GroupBy(s => Key(s.IssuedAt)).OrderBy(g => g.Key).Select(g =>
                {
                    var net = g.Where(x => !x.IsReturn).Sum(x => x.Subtotal) - g.Where(x => x.IsReturn).Sum(x => x.Subtotal);
                    var vat = g.Where(x => !x.IsReturn).Sum(x => x.VatTotal) - g.Where(x => x.IsReturn).Sum(x => x.VatTotal);
                    var cost = g.Where(x => !x.IsReturn).Sum(x => x.CostTotal) - g.Where(x => x.IsReturn).Sum(x => x.CostTotal);
                    return Row(("period", g.Key), ("invoices", g.Count(x => !x.IsReturn)), ("returns", g.Count(x => x.IsReturn)),
                        ("net", net), ("vat", vat), ("total", net + vat), ("cost", cost), ("profit", net - cost));
                }).ToList();
                return new("Sales summary", sub, new() { new("period", "Period"), new("invoices", "Invoices", "number"), new("returns", "Returns", "number"),
                    new("net", "Net sales", "money"), new("vat", "VAT", "money"), new("total", "Total", "money"), new("cost", "Cost", "money"), new("profit", "Gross profit", "money") },
                    rows, Totals(rows, "net", "vat", "total", "cost", "profit"));
            }
            case "sales-by-product":
            case "sales-by-category":
            {
                var lines = await db.SaleLines.Where(l => sales.Select(s => s.Id).Contains(l.SaleId))
                    .Join(db.Sales, l => l.SaleId, s => s.Id, (l, s) => new { l, s.IsReturn })
                    .Select(x => new { x.l.ProductId, x.l.Product!.Sku, x.l.Product.NameEn, Cat = x.l.Product.Category != null ? x.l.Product.Category.Name : "—",
                        Q = x.l.Quantity * x.l.Factor, x.l.NetAmount, x.l.CostAmount, x.IsReturn }).ToListAsync();
                var groups = name == "sales-by-product" ? lines.GroupBy(x => $"{x.Sku}|{x.NameEn}") : lines.GroupBy(x => x.Cat);
                var rows = groups.Select(g =>
                {
                    decimal sign(bool r) => r ? -1 : 1;
                    var net = g.Sum(x => x.NetAmount * sign(x.IsReturn)); var cost = g.Sum(x => x.CostAmount * sign(x.IsReturn));
                    return Row(("name", g.Key.Replace("|", " — ")), ("quantity", g.Sum(x => x.Q * sign(x.IsReturn))), ("net", net), ("cost", cost), ("profit", net - cost));
                }).OrderByDescending(r => (decimal)r["net"]!).ToList();
                return new(name == "sales-by-product" ? "Sales by product" : "Sales by category", sub,
                    new() { new("name", name == "sales-by-product" ? "Product" : "Category"), new("quantity", "Qty (base unit)", "number"), new("net", "Net sales", "money"), new("cost", "Cost", "money"), new("profit", "Profit", "money") },
                    rows, Totals(rows, "net", "cost", "profit"));
            }
            case "sales-by-staff":
            {
                var rows = (await sales.Select(s => new { User = s.Cashier != null ? s.Cashier.FullName : "—", s.IsReturn, s.Subtotal, s.Total }).ToListAsync())
                    .GroupBy(x => x.User).Select(g => Row(("staff", g.Key), ("invoices", g.Count(x => !x.IsReturn)), ("returns", g.Count(x => x.IsReturn)),
                        ("net", g.Sum(x => x.IsReturn ? -x.Subtotal : x.Subtotal)), ("total", g.Sum(x => x.IsReturn ? -x.Total : x.Total)))).ToList();
                return new("Sales by staff", sub, new() { new("staff", "Staff"), new("invoices", "Invoices", "number"), new("returns", "Returns", "number"), new("net", "Net sales", "money"), new("total", "Total", "money") }, rows, Totals(rows, "net", "total"));
            }
            case "sales-by-branch":
            {
                var rows = (await db.Sales.Where(s => s.IssuedAt >= f && s.IssuedAt < t).Select(s => new { B = s.Branch!.Name, s.IsReturn, s.Subtotal, s.Total, s.CostTotal }).ToListAsync())
                    .GroupBy(x => x.B).Select(g => Row(("branch", g.Key), ("net", g.Sum(x => x.IsReturn ? -x.Subtotal : x.Subtotal)),
                        ("total", g.Sum(x => x.IsReturn ? -x.Total : x.Total)), ("profit", g.Sum(x => (x.IsReturn ? -1 : 1) * (x.Subtotal - x.CostTotal))))).ToList();
                return new("Sales by branch", sub, new() { new("branch", "Branch"), new("net", "Net sales", "money"), new("total", "Total", "money"), new("profit", "Gross profit", "money") }, rows, Totals(rows, "net", "total", "profit"));
            }
            case "sales-invoices":
            {
                var rows = (await sales.OrderBy(s => s.IssuedAt).Select(s => new { s.Number, s.IssuedAt, s.IsReturn, C = s.Customer != null ? s.Customer.Name : "", s.Subtotal, s.VatTotal, s.Total, s.PaidAmount }).ToListAsync())
                    .Select(s => Row(("number", s.Number), ("date", s.IssuedAt), ("type", s.IsReturn ? "Credit note" : "Invoice"), ("customer", s.C),
                        ("net", s.IsReturn ? -s.Subtotal : s.Subtotal), ("vat", s.IsReturn ? -s.VatTotal : s.VatTotal), ("total", s.IsReturn ? -s.Total : s.Total))).ToList();
                return new("Sales invoices", sub, new() { new("number", "Number"), new("date", "Date", "date"), new("type", "Type"), new("customer", "Customer"), new("net", "Net", "money"), new("vat", "VAT", "money"), new("total", "Total", "money") }, rows, Totals(rows, "net", "vat", "total"));
            }
            case "purchases":
            {
                var rows = (await db.Purchases.Where(p => p.Date >= from && p.Date <= to && p.Status == "posted" && (branchId == null || p.BranchId == branchId))
                    .OrderBy(p => p.Date).Select(p => new { p.Number, p.Date, p.IsReturn, S = p.Supplier!.Name, p.SupplierInvoiceNo, p.Subtotal, p.VatTotal, p.Total }).ToListAsync())
                    .Select(p => Row(("number", p.Number), ("date", p.Date), ("type", p.IsReturn ? "Return" : "Purchase"), ("supplier", p.S), ("supplierInvoice", p.SupplierInvoiceNo),
                        ("net", p.IsReturn ? -p.Subtotal : p.Subtotal), ("vat", p.IsReturn ? -p.VatTotal : p.VatTotal), ("total", p.IsReturn ? -p.Total : p.Total))).ToList();
                return new("Purchases", sub, new() { new("number", "Number"), new("date", "Date", "date"), new("type", "Type"), new("supplier", "Supplier"), new("supplierInvoice", "Supplier inv."), new("net", "Net", "money"), new("vat", "VAT", "money"), new("total", "Total", "money") }, rows, Totals(rows, "net", "vat", "total"));
            }
            case "expenses":
            {
                var rows = (await db.Expenses.Where(e => e.Date >= from && e.Date <= to).OrderBy(e => e.Date)
                    .Select(e => new { e.Number, e.Date, A = e.ExpenseAccount!.Name, e.Description, e.Amount, e.VatAmount }).ToListAsync())
                    .Select(e => Row(("number", e.Number), ("date", e.Date), ("account", e.A), ("description", e.Description), ("amount", e.Amount), ("vat", e.VatAmount), ("total", e.Amount + e.VatAmount))).ToList();
                return new("Expenses", sub, new() { new("number", "Number"), new("date", "Date", "date"), new("account", "Account"), new("description", "Description"), new("amount", "Amount", "money"), new("vat", "VAT", "money"), new("total", "Total", "money") }, rows, Totals(rows, "amount", "vat", "total"));
            }
            case "vat":
            {
                var outAcc = await ledger.ByRoleAsync(AccountRoles.VatOutput); var inAcc = await ledger.ByRoleAsync(AccountRoles.VatInput);
                var lines = db.JournalLines.Where(l => l.JournalEntry!.Date >= from && l.JournalEntry.Date <= to);
                var output = await lines.Where(l => l.AccountId == outAcc.Id).SumAsync(l => (decimal?)(l.Credit - l.Debit)) ?? 0;
                var input = await lines.Where(l => l.AccountId == inAcc.Id).SumAsync(l => (decimal?)(l.Debit - l.Credit)) ?? 0;
                var salesNet = (await sales.Where(s => !s.IsReturn).SumAsync(s => (decimal?)s.Subtotal) ?? 0) - (await sales.Where(s => s.IsReturn).SumAsync(s => (decimal?)s.Subtotal) ?? 0);
                var purNet = (await db.Purchases.Where(p => p.Date >= from && p.Date <= to && p.Status == "posted" && !p.IsReturn).SumAsync(p => (decimal?)p.Subtotal) ?? 0)
                    - (await db.Purchases.Where(p => p.Date >= from && p.Date <= to && p.IsReturn).SumAsync(p => (decimal?)p.Subtotal) ?? 0);
                var expNet = await db.Expenses.Where(e => e.Date >= from && e.Date <= to && e.VatAmount > 0).SumAsync(e => (decimal?)e.Amount) ?? 0;
                var rows = new List<Dictionary<string, object?>>
                {
                    Row(("item", "Standard-rated sales (net of returns)"), ("amount", salesNet), ("vat", output)),
                    Row(("item", "Purchases and expenses with recoverable VAT"), ("amount", purNet + expNet), ("vat", input)),
                    Row(("item", "Net VAT due (output − input)"), ("amount", null), ("vat", output - input)),
                };
                return new("VAT report", sub + " · for review before filing; not a ZATCA submission", new() { new("item", "Item"), new("amount", "Taxable amount", "money"), new("vat", "VAT", "money") }, rows);
            }
            case "customers":
            {
                var ar = await ledger.ByRoleAsync(AccountRoles.Receivable);
                var bal = await db.JournalLines.Where(l => l.AccountId == ar.Id && l.CustomerId != null).GroupBy(l => l.CustomerId!.Value)
                    .Select(g => new { g.Key, B = g.Sum(x => x.Debit - x.Credit) }).ToDictionaryAsync(x => x.Key, x => x.B);
                var rows = (await db.Customers.OrderBy(c => c.Name).ToListAsync()).Select(c => Row(("code", c.Code), ("name", c.Name), ("phone", c.Phone), ("vat", c.VatNumber),
                    ("creditLimit", c.CreditLimit), ("balance", bal.GetValueOrDefault(c.Id)))).ToList();
                return new("Customer balances", null, new() { new("code", "Code"), new("name", "Customer"), new("phone", "Phone"), new("vat", "VAT no."), new("creditLimit", "Credit limit", "money"), new("balance", "Outstanding", "money") }, rows, Totals(rows, "balance"));
            }
            case "suppliers":
            {
                var ap = await ledger.ByRoleAsync(AccountRoles.Payable);
                var bal = await db.JournalLines.Where(l => l.AccountId == ap.Id && l.SupplierId != null).GroupBy(l => l.SupplierId!.Value)
                    .Select(g => new { g.Key, B = g.Sum(x => x.Credit - x.Debit) }).ToDictionaryAsync(x => x.Key, x => x.B);
                var rows = (await db.Suppliers.OrderBy(c => c.Name).ToListAsync()).Select(c => Row(("code", c.Code), ("name", c.Name), ("phone", c.Phone), ("vat", c.VatNumber), ("balance", bal.GetValueOrDefault(c.Id)))).ToList();
                return new("Supplier balances", null, new() { new("code", "Code"), new("name", "Supplier"), new("phone", "Phone"), new("vat", "VAT no."), new("balance", "Payable", "money") }, rows, Totals(rows, "balance"));
            }
            case "stock":
            case "low-stock":
            {
                var q = db.StockBalances.Where(b => warehouseId == null || b.WarehouseId == warehouseId).GroupBy(b => b.ProductId).Select(g => new { g.Key, Q = g.Sum(x => x.Quantity) });
                var bal = await q.ToDictionaryAsync(x => x.Key, x => x.Q);
                var prods = await db.Products.Where(p => p.Active).Include(p => p.BaseUnit).Include(p => p.Category).OrderBy(p => p.NameEn).ToListAsync();
                var rows = prods.Select(p => new { p, q = bal.GetValueOrDefault(p.Id) })
                    .Where(x => name == "stock" || x.q <= x.p.MinStock)
                    .Select(x => Row(("sku", x.p.Sku), ("name", x.p.NameEn), ("category", x.p.Category?.Name), ("rack", x.p.RackLocation), ("unit", x.p.BaseUnit?.Code),
                        ("quantity", x.q), ("minStock", x.p.MinStock), ("avgCost", x.p.AverageCost), ("value", Money.R2(x.q * x.p.AverageCost)))).ToList();
                return new(name == "stock" ? "Stock and valuation" : "Low stock", null, new() { new("sku", "SKU"), new("name", "Product"), new("category", "Category"), new("rack", "Rack"), new("unit", "Unit"),
                    new("quantity", "On hand", "number"), new("minStock", "Min", "number"), new("avgCost", "Avg cost", "money"), new("value", "Value", "money") }, rows, Totals(rows, "value"));
            }
            case "expiry":
            {
                var limit = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(60));
                var rows = (await db.StockBalances.Where(b => b.BatchKey != 0 && b.Quantity > 0)
                    .Join(db.Batches, b => b.BatchKey, x => x.Id, (b, x) => new { b, x }).Where(j => j.x.ExpiryDate != null && j.x.ExpiryDate <= limit)
                    .Select(j => new { j.b.Product!.NameEn, j.b.Product.Sku, j.x.BatchNo, j.x.ExpiryDate, j.b.Quantity, W = j.b.Warehouse!.Name }).OrderBy(j => j.ExpiryDate).ToListAsync())
                    .Select(j => Row(("sku", j.Sku), ("name", j.NameEn), ("batch", j.BatchNo), ("expiry", j.ExpiryDate), ("warehouse", j.W), ("quantity", j.Quantity))).ToList();
                return new("Expiring and expired stock (next 60 days)", null, new() { new("sku", "SKU"), new("name", "Product"), new("batch", "Batch"), new("expiry", "Expiry", "date"), new("warehouse", "Warehouse"), new("quantity", "Qty", "number") }, rows);
            }
            case "cash-closings":
            {
                var rows = (await db.CashClosings.Where(c => c.Date >= from && c.Date <= to).OrderBy(c => c.Date).ToListAsync())
                    .Select(c => Row(("date", c.Date), ("opening", c.OpeningBalance), ("in", c.CashIn), ("out", c.CashOut), ("expected", c.ExpectedBalance), ("counted", c.CountedBalance), ("difference", c.Difference))).ToList();
                return new("Cash closings", sub, new() { new("date", "Date", "date"), new("opening", "Opening", "money"), new("in", "Cash in", "money"), new("out", "Cash out", "money"), new("expected", "Expected", "money"), new("counted", "Counted", "money"), new("difference", "Difference", "money") }, rows, Totals(rows, "difference"));
            }
            case "profit-loss": return await ProfitAndLossAsync(from, to);
            case "trial-balance": return await TrialBalanceAsync(to);
            case "balance-sheet": return await BalanceSheetAsync(to);
            case "cash-flow": return await CashFlowAsync(from, to);
            default: throw new NotFoundException("Unknown report.");
        }
    }

    private async Task<List<(Account a, decimal dr, decimal cr)>> AccountTotalsAsync(DateOnly? from, DateOnly to)
    {
        var q = db.JournalLines.Where(l => l.JournalEntry!.Date <= to);
        if (from is { } f) q = q.Where(l => l.JournalEntry!.Date >= f);
        var sums = await q.GroupBy(l => l.AccountId).Select(g => new { g.Key, Dr = g.Sum(x => x.Debit), Cr = g.Sum(x => x.Credit) }).ToListAsync();
        var accounts = await db.Accounts.OrderBy(a => a.Code).ToListAsync();
        return accounts.Select(a => { var s = sums.FirstOrDefault(x => x.Key == a.Id); return (a, s?.Dr ?? 0, s?.Cr ?? 0); }).ToList();
    }

    public async Task<ReportResult> TrialBalanceAsync(DateOnly asOf)
    {
        var rows = (await AccountTotalsAsync(null, asOf)).Where(x => x.dr != 0 || x.cr != 0).Select(x =>
        {
            var net = x.dr - x.cr;
            return Row(("code", x.a.Code), ("name", x.a.Name), ("type", x.a.Type), ("debit", net > 0 ? net : 0m), ("credit", net < 0 ? -net : 0m));
        }).ToList();
        return new("Trial balance", $"As of {asOf:yyyy-MM-dd}", new() { new("code", "Code"), new("name", "Account"), new("type", "Type"), new("debit", "Debit", "money"), new("credit", "Credit", "money") }, rows, Totals(rows, "debit", "credit"));
    }

    public async Task<ReportResult> ProfitAndLossAsync(DateOnly from, DateOnly to)
    {
        var t = await AccountTotalsAsync(from, to);
        var rows = new List<Dictionary<string, object?>>();
        decimal income = 0, expense = 0;
        foreach (var x in t.Where(x => x.a.Type == AccountTypes.Income && (x.dr != 0 || x.cr != 0)))
        { var v = x.cr - x.dr; income += v; rows.Add(Row(("section", "Income"), ("code", x.a.Code), ("name", x.a.Name), ("amount", v))); }
        rows.Add(Row(("section", "Income"), ("code", ""), ("name", "Total income"), ("amount", income)));
        var cogs = t.Where(x => x.a.SystemRole == AccountRoles.Cogs).Sum(x => x.dr - x.cr);
        rows.Add(Row(("section", "Gross profit"), ("code", ""), ("name", "Gross profit (income − cost of goods sold)"), ("amount", income - cogs)));
        foreach (var x in t.Where(x => x.a.Type == AccountTypes.Expense && (x.dr != 0 || x.cr != 0)))
        { var v = x.dr - x.cr; expense += v; rows.Add(Row(("section", "Expenses"), ("code", x.a.Code), ("name", x.a.Name), ("amount", v))); }
        rows.Add(Row(("section", "Expenses"), ("code", ""), ("name", "Total expenses (incl. COGS)"), ("amount", expense)));
        rows.Add(Row(("section", "Net profit"), ("code", ""), ("name", "Net profit"), ("amount", income - expense)));
        return new("Profit and loss", $"{from:yyyy-MM-dd} — {to:yyyy-MM-dd}", new() { new("section", "Section"), new("code", "Code"), new("name", "Account"), new("amount", "Amount", "money") }, rows);
    }

    public async Task<ReportResult> BalanceSheetAsync(DateOnly asOf)
    {
        var t = await AccountTotalsAsync(null, asOf);
        var rows = new List<Dictionary<string, object?>>();
        decimal assets = 0, liabilities = 0, equity = 0;
        foreach (var x in t.Where(x => x.a.Type == AccountTypes.Asset && (x.dr != 0 || x.cr != 0)))
        { var v = x.dr - x.cr; assets += v; rows.Add(Row(("section", "Assets"), ("code", x.a.Code), ("name", x.a.Name), ("amount", v))); }
        rows.Add(Row(("section", "Assets"), ("code", ""), ("name", "Total assets"), ("amount", assets)));
        foreach (var x in t.Where(x => x.a.Type == AccountTypes.Liability && (x.dr != 0 || x.cr != 0)))
        { var v = x.cr - x.dr; liabilities += v; rows.Add(Row(("section", "Liabilities"), ("code", x.a.Code), ("name", x.a.Name), ("amount", v))); }
        rows.Add(Row(("section", "Liabilities"), ("code", ""), ("name", "Total liabilities"), ("amount", liabilities)));
        foreach (var x in t.Where(x => x.a.Type == AccountTypes.Equity && (x.dr != 0 || x.cr != 0)))
        { var v = x.cr - x.dr; equity += v; rows.Add(Row(("section", "Equity"), ("code", x.a.Code), ("name", x.a.Name), ("amount", v))); }
        var earnings = t.Where(x => x.a.Type == AccountTypes.Income).Sum(x => x.cr - x.dr) - t.Where(x => x.a.Type == AccountTypes.Expense).Sum(x => x.dr - x.cr);
        rows.Add(Row(("section", "Equity"), ("code", ""), ("name", "Current earnings (unclosed profit)"), ("amount", earnings)));
        rows.Add(Row(("section", "Equity"), ("code", ""), ("name", "Total equity"), ("amount", equity + earnings)));
        rows.Add(Row(("section", "Check"), ("code", ""), ("name", "Liabilities + equity"), ("amount", liabilities + equity + earnings)));
        return new("Balance sheet", $"As of {asOf:yyyy-MM-dd}", new() { new("section", "Section"), new("code", "Code"), new("name", "Account"), new("amount", "Amount", "money") }, rows);
    }

    /// <summary>Direct method: cash/bank account movements classified by the counter-account of each entry.</summary>
    public async Task<ReportResult> CashFlowAsync(DateOnly from, DateOnly to)
    {
        var cashIds = await db.Accounts.Where(a => a.IsCashOrBank).Select(a => a.Id).ToListAsync();
        var opening = await db.JournalLines.Where(l => cashIds.Contains(l.AccountId) && l.JournalEntry!.Date < from).SumAsync(l => (decimal?)(l.Debit - l.Credit)) ?? 0;
        var entries = await db.JournalEntries.Where(e => e.Date >= from && e.Date <= to && e.Lines.Any(l => cashIds.Contains(l.AccountId)))
            .Select(e => new { e.SourceType, Net = e.Lines.Where(l => cashIds.Contains(l.AccountId)).Sum(l => l.Debit - l.Credit), Others = e.Lines.Count(l => !cashIds.Contains(l.AccountId)) }).ToListAsync();
        string Cls(string s) => s switch
        {
            "sale" => "Receipts from cash sales", "sale_return" => "Refunds to customers", "payment" => "Customer receipts and supplier payments",
            "purchase" => "Payments to suppliers", "expense" => "Operating expenses paid", "cash_closing" => "Cash over/short", "manual" => "Manual entries (financing/other)",
            _ => s,
        };
        var rows = entries.Where(e => e.Others > 0).GroupBy(e => Cls(e.SourceType)).Select(g => Row(("item", g.Key), ("amount", g.Sum(x => x.Net)))).ToList();
        var net = rows.Sum(r => (decimal)r["amount"]!);
        rows.Insert(0, Row(("item", "Opening cash and bank"), ("amount", opening)));
        rows.Add(Row(("item", "Net change in cash"), ("amount", net)));
        rows.Add(Row(("item", "Closing cash and bank"), ("amount", opening + net)));
        return new("Cash flow (direct)", $"{from:yyyy-MM-dd} — {to:yyyy-MM-dd}", new() { new("item", "Item"), new("amount", "Amount", "money") }, rows);
    }

    // ---------------------------------------------------------------- export

    public static byte[] ToCsv(ReportResult r)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(',', r.Columns.Select(c => Csv.Escape(c.Label))));
        foreach (var row in r.Rows) sb.AppendLine(string.Join(',', r.Columns.Select(c => Csv.Escape(Fmt(row.GetValueOrDefault(c.Key))))));
        if (r.Totals is not null) sb.AppendLine(string.Join(',', r.Columns.Select((c, i) => Csv.Escape(i == 0 ? "Total" : Fmt(r.Totals.GetValueOrDefault(c.Key))))));
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    public static byte[] ToXlsx(ReportResult r)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Report");
        ws.Cell(1, 1).Value = r.Title; ws.Cell(1, 1).Style.Font.Bold = true; ws.Cell(1, 1).Style.Font.FontSize = 14;
        if (r.Subtitle is not null) ws.Cell(2, 1).Value = r.Subtitle;
        for (var i = 0; i < r.Columns.Count; i++) { ws.Cell(4, i + 1).Value = r.Columns[i].Label; ws.Cell(4, i + 1).Style.Font.Bold = true; }
        var rowNo = 5;
        foreach (var row in r.Rows.Append(r.Totals ?? new()))
        {
            if (row.Count == 0) continue;
            for (var i = 0; i < r.Columns.Count; i++)
            {
                var v = row.GetValueOrDefault(r.Columns[i].Key);
                var cell = ws.Cell(rowNo, i + 1);
                switch (v)
                {
                    case decimal d: cell.Value = d; cell.Style.NumberFormat.Format = r.Columns[i].Type == "money" ? "#,##0.00" : "#,##0.####"; break;
                    case int n: cell.Value = n; break;
                    case long n: cell.Value = n; break;
                    case DateTime dt: cell.Value = dt; cell.Style.DateFormat.Format = "yyyy-mm-dd hh:mm"; break;
                    case DateOnly dd: cell.Value = dd.ToDateTime(TimeOnly.MinValue); cell.Style.DateFormat.Format = "yyyy-mm-dd"; break;
                    default: cell.Value = v?.ToString() ?? ""; break;
                }
            }
            if (ReferenceEquals(row, r.Totals)) ws.Row(rowNo).Style.Font.Bold = true;
            rowNo++;
        }
        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static string Fmt(object? v) => v switch
    {
        null => "", decimal d => d.ToString("0.00##", System.Globalization.CultureInfo.InvariantCulture),
        DateTime dt => dt.ToString("yyyy-MM-dd HH:mm"), DateOnly d => d.ToString("yyyy-MM-dd"), _ => v.ToString() ?? "",
    };
}
