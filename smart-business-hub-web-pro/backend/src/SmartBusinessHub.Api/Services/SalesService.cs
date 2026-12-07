using Microsoft.EntityFrameworkCore;
using SmartBusinessHub.Api.Data;
using SmartBusinessHub.Api.Domain;

namespace SmartBusinessHub.Api.Services;

public record SaleLineRequest(long ProductId, long? UnitId, decimal Quantity, decimal? UnitPrice, decimal Discount = 0,
    long? SizeOptionId = null, List<long>? AddonIds = null, string? Note = null);
public record PaymentRequest(string Method, decimal Amount, long? AccountId = null, string? Reference = null);
public record SaleRequest(
    List<SaleLineRequest> Lines, List<PaymentRequest> Payments, long? CustomerId = null, long? ProjectId = null,
    long? WarehouseId = null, string PriceMode = "retail", bool? PricesIncludeVat = null, string InvoiceKind = "simplified",
    string? Notes = null, string? ClientUuid = null, long? SourceDocumentId = null, string? OrderType = null);
public record ReturnLineRequest(long SaleLineId, decimal Quantity);
public record SaleReturnRequest(long SaleId, List<ReturnLineRequest> Lines, string RefundMethod, long? AccountId = null, string? Reason = null);

public record PricedLine(Product Product, long UnitId, string UnitCode, decimal Factor, decimal Quantity, decimal UnitPrice,
    decimal Discount, decimal VatRate, Money.LineAmounts Amounts, string Description = "", string? OptionsText = null, string? Note = null);

public class SalesService(AppDbContext db, StockService stock, LedgerService ledger, NumberingService numbers,
    SettingsService settings, ICurrentUser user, AuditService audit)
{
    /// <summary>Resolves the price for one line from the catalog (customer price, unit price, wholesale/retail).</summary>
    public async Task<PricedLine> PriceLineAsync(SaleLineRequest r, string priceMode, bool pricesIncludeVat, Customer? customer, bool allowOverride)
    {
        var p = await db.Products.Include(x => x.Units).ThenInclude(u => u.Unit).Include(x => x.BaseUnit).Include(x => x.Options)
                    .FirstOrDefaultAsync(x => x.Id == r.ProductId) ?? throw new BusinessException($"Product {r.ProductId} not found.");
        if (!p.Active) throw new BusinessException($"'{p.NameEn}' is inactive and cannot be sold.");
        var unitId = r.UnitId ?? p.BaseUnitId;
        decimal factor = 1; string unitCode = p.BaseUnit?.Code ?? "";
        decimal? unitRetail = null, unitWholesale = null;
        if (unitId != p.BaseUnitId)
        {
            var pu = p.Units.FirstOrDefault(u => u.UnitId == unitId) ?? throw new BusinessException($"Unit is not configured for '{p.NameEn}'.");
            factor = pu.Factor; unitCode = pu.Unit?.Code ?? ""; unitRetail = pu.SellingPrice; unitWholesale = pu.WholesalePrice;
        }
        var unitAllowsFraction = unitId == p.BaseUnitId ? p.BaseUnit?.AllowsFraction ?? false
            : p.Units.First(u => u.UnitId == unitId).Unit?.AllowsFraction ?? false;
        if (!unitAllowsFraction && r.Quantity != Math.Truncate(r.Quantity))
            throw new BusinessException($"'{p.NameEn}' is sold in whole {unitCode} only.");

        decimal catalogPrice;
        var custPrice = customer is null ? null : await db.CustomerPrices.Where(c => c.CustomerId == customer.Id && c.ProductId == p.Id).Select(c => (decimal?)c.Price).FirstOrDefaultAsync();
        if (custPrice is { } cp) catalogPrice = Money.R2(cp * factor);
        else if (priceMode == "wholesale")
            catalogPrice = unitWholesale ?? Money.R2((p.WholesalePrice > 0 ? p.WholesalePrice : p.SellingPrice) * factor);
        else catalogPrice = unitRetail ?? Money.R2(p.SellingPrice * factor);

        // Sizes and add-ons: priced from the catalog on the server, never from the browser.
        var description = p.NameEn; var optionTexts = new List<string>();
        if (r.SizeOptionId is not null || r.AddonIds is { Count: > 0 })
        {
            if (unitId != p.BaseUnitId) throw new BusinessException($"Sizes and add-ons apply to the base unit of '{p.NameEn}' only.");
            if (custPrice is not null || priceMode == "wholesale") throw new BusinessException("Sizes and add-ons use retail prices only.");
        }
        if (r.SizeOptionId is { } sid)
        {
            var size = p.Options.FirstOrDefault(o => o.Id == sid && o.Kind == "size" && o.Active) ?? throw new BusinessException($"This size is not available for '{p.NameEn}'.");
            catalogPrice = size.Price; description = $"{p.NameEn} - {size.Name}"; optionTexts.Add(size.Name + (size.NameAr is { } sa ? " / " + sa : ""));
        }
        foreach (var aid in (r.AddonIds ?? new()).Distinct())
        {
            var addon = p.Options.FirstOrDefault(o => o.Id == aid && o.Kind == "addon" && o.Active) ?? throw new BusinessException($"This add-on is not available for '{p.NameEn}'.");
            catalogPrice += addon.Price; optionTexts.Add($"+ {addon.Name}{(addon.NameAr is { } aa ? " / " + aa : "")}{(addon.Price > 0 ? " " + addon.Price.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : "")}");
        }
        var note = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim();
        if (note is { Length: > 300 }) throw new BusinessException("Item note is too long (max 300 characters).");

        var price = catalogPrice;
        if (r.UnitPrice is { } given && given != catalogPrice)
        {
            if (!allowOverride) throw new BusinessException("You are not allowed to change prices.", "forbidden_price");
            price = given;
        }
        var amounts = Money.Line(r.Quantity, price, r.Discount, p.VatRate, pricesIncludeVat);
        var optionsText = optionTexts.Count == 0 ? null : string.Join("; ", optionTexts);
        if (optionsText is { Length: > 500 }) optionsText = optionsText[..500];
        return new PricedLine(p, unitId, unitCode, factor, r.Quantity, price, r.Discount, p.VatRate, amounts, description, optionsText, note);
    }

    public async Task<object> PreviewAsync(SaleRequest req)
    {
        var s = await settings.GetAsync();
        var incl = req.PricesIncludeVat ?? s.PricesIncludeVat;
        if (req.OrderType is not (null or "dine_in" or "takeaway")) throw new BusinessException("Order type must be dine_in or takeaway.");
        var customer = req.CustomerId is { } cid ? await db.Customers.FindAsync(cid) : null;
        var lines = new List<PricedLine>();
        foreach (var l in req.Lines) lines.Add(await PriceLineAsync(l, req.PriceMode, incl, customer, true));
        return new
        {
            lines = lines.Select(l => new { productId = l.Product.Id, l.Description, l.OptionsText, l.UnitPrice, l.Quantity, l.Discount, l.VatRate, net = l.Amounts.Net, vat = l.Amounts.Vat, total = l.Amounts.Total }),
            subtotal = lines.Sum(l => l.Amounts.Net), vatTotal = lines.Sum(l => l.Amounts.Vat), total = lines.Sum(l => l.Amounts.Total),
            discountTotal = lines.Sum(l => l.Discount),
        };
    }

    public async Task<Sale> CreateSaleAsync(SaleRequest req)
    {
        if (req.Lines is null || req.Lines.Count == 0) throw new BusinessException("Add at least one item.");
        if (req.Lines.Count > 500) throw new BusinessException("Too many lines in one invoice.");
        if (req.ClientUuid is { } cu && Guid.TryParse(cu, out _))
        {
            var existing = await db.Sales.Include(x => x.Lines).Include(x => x.Payments).FirstOrDefaultAsync(x => x.Uuid == cu);
            if (existing is not null) return existing; // idempotent retry
        }
        if (req.PriceMode is not ("retail" or "wholesale")) throw new BusinessException("Price mode must be retail or wholesale.");
        if (req.InvoiceKind is not ("simplified" or "standard")) throw new BusinessException("Invoice kind must be simplified or standard.");
        if (req.OrderType is not (null or "dine_in" or "takeaway")) throw new BusinessException("Order type must be dine_in or takeaway.");
        if (req.Lines.Any(l => l.Discount > 0) && !user.Has("pos.discount")) throw new BusinessException("You are not allowed to give discounts.", "forbidden_discount");

        var s = await settings.GetAsync();
        var incl = req.PricesIncludeVat ?? s.PricesIncludeVat;
        var branchId = user.BranchId ?? await db.Branches.OrderBy(b => b.Id).Select(b => b.Id).FirstAsync();
        var warehouseId = req.WarehouseId ?? await db.Warehouses.Where(w => w.BranchId == branchId && w.Active).OrderBy(w => w.Id).Select(w => w.Id).FirstOrDefaultAsync();
        if (warehouseId == 0) throw new BusinessException("No warehouse configured for this branch.");
        Customer? customer = null;
        if (req.CustomerId is { } cid)
        {
            customer = await db.Customers.FindAsync(cid) ?? throw new BusinessException("Customer not found.");
            if (!customer.Active) throw new BusinessException("Customer is inactive.");
        }
        if (req.InvoiceKind == "standard" && customer is null) throw new BusinessException("A standard tax invoice requires a customer.");
        if (req.ProjectId is { } pid && !await db.CustomerProjects.AnyAsync(p => p.Id == pid && p.CustomerId == req.CustomerId))
            throw new BusinessException("Project does not belong to the selected customer.");

        await using var tx = await db.Database.BeginTransactionAsync();
        var lines = new List<PricedLine>();
        foreach (var l in req.Lines) lines.Add(await PriceLineAsync(l, req.PriceMode, incl, customer, user.Has("pos.discount")));

        var subtotal = lines.Sum(l => l.Amounts.Net);
        var vatTotal = lines.Sum(l => l.Amounts.Vat);
        var total = lines.Sum(l => l.Amounts.Total);

        // Payments
        var payments = (req.Payments ?? new()).Where(p => p.Amount != 0).ToList();
        if (payments.Any(p => p.Amount < 0)) throw new BusinessException("Payment amounts must be positive.");
        if (payments.Any(p => !PaymentMethods.All.Contains(p.Method))) throw new BusinessException("Unknown payment method.");
        var nonCash = payments.Where(p => p.Method is PaymentMethods.Card or PaymentMethods.Bank).Sum(p => p.Amount);
        var cash = payments.Where(p => p.Method == PaymentMethods.Cash).Sum(p => p.Amount);
        var explicitCredit = payments.Where(p => p.Method == PaymentMethods.Credit).Sum(p => p.Amount);
        if (nonCash > total) throw new BusinessException("Card/bank payments cannot exceed the invoice total.");
        var cashApplied = Math.Min(cash, total - nonCash);
        var change = cash - cashApplied;
        var credit = total - nonCash - cashApplied;
        if (explicitCredit > 0 && explicitCredit != credit)
            throw new BusinessException($"Credit amount must equal the unpaid balance ({credit:0.00}).");
        if (credit > 0)
        {
            if (customer is null) throw new BusinessException($"Unpaid balance {credit:0.00}: select a customer for a credit sale, or collect full payment.");
            if (!user.Has("pos.credit")) throw new BusinessException("You are not allowed to make credit sales.", "forbidden_credit");
            var balance = await ledger.CustomerBalanceAsync(customer.Id);
            if (customer.CreditLimit <= 0) throw new BusinessException($"{customer.Name} has no credit limit set.");
            if (balance + credit > customer.CreditLimit)
                throw new BusinessException($"Credit limit exceeded: balance {balance:0.00} + {credit:0.00} > limit {customer.CreditLimit:0.00}.", "credit_limit");
        }

        var sale = new Sale
        {
            Number = await numbers.NextAsync("sale"),
            Uuid = req.ClientUuid is { } u && Guid.TryParse(u, out _) ? u : Guid.NewGuid().ToString(),
            InvoiceKind = req.InvoiceKind, BranchId = branchId, WarehouseId = warehouseId, CustomerId = customer?.Id, ProjectId = req.ProjectId,
            PriceMode = req.PriceMode, PricesIncludeVat = incl, Subtotal = subtotal, VatTotal = vatTotal, Total = total,
            DiscountTotal = lines.Sum(l => l.Discount), PaidAmount = nonCash + cashApplied, ChangeAmount = change,
            Notes = req.Notes, OrderType = req.OrderType, CashierId = user.UserId, SourceDocumentId = req.SourceDocumentId,
        };
        foreach (var l in lines)
            sale.Lines.Add(new SaleLine
            {
                ProductId = l.Product.Id, Description = l.Description.Length > 0 ? l.Description : l.Product.NameEn, OptionsText = l.OptionsText, Note = l.Note, UnitId = l.UnitId, UnitCode = l.UnitCode, Factor = l.Factor,
                Quantity = l.Quantity, UnitPrice = l.UnitPrice, Discount = l.Discount, VatRate = l.VatRate,
                NetAmount = l.Amounts.Net, VatAmount = l.Amounts.Vat, LineTotal = l.Amounts.Total,
                CostAmount = Money.R2(l.Quantity * l.Factor * l.Product.AverageCost),
            });
        sale.CostTotal = sale.Lines.Sum(l => l.CostAmount);

        // Resolve payment accounts
        var paymentLines = new List<(SalePayment p, Account a)>();
        var cashToAllocate = cashApplied;
        foreach (var p in payments.Where(p => p.Method != PaymentMethods.Credit))
        {
            decimal amount = p.Amount;
            if (p.Method == PaymentMethods.Cash) { amount = Math.Min(p.Amount, cashToAllocate); cashToAllocate -= amount; }
            if (amount <= 0) continue;
            var acct = p.AccountId is { } aid ? await ledger.CashOrBankAsync(aid) : await ledger.ByRoleAsync(p.Method switch
            {
                PaymentMethods.Cash => AccountRoles.Cash, PaymentMethods.Card => AccountRoles.Card, _ => AccountRoles.Bank,
            });
            var sp = new SalePayment { Method = p.Method, AccountId = acct.Id, Amount = amount, Reference = p.Reference };
            sale.Payments.Add(sp); paymentLines.Add((sp, acct));
        }
        if (credit > 0) sale.Payments.Add(new SalePayment { Method = PaymentMethods.Credit, Amount = credit });

        var co = await settings.GetAsync();
        sale.QrCode = ZatcaQr.Build(co.NameAr ?? co.Name, co.VatNumber ?? "", sale.IssuedAt, sale.Total, sale.VatTotal);
        db.Sales.Add(sale);
        await db.SaveChangesAsync();

        var untracked = lines.Where(l => !l.Product.TrackStock).Select(l => l.Product.Id).ToHashSet();
        foreach (var l in sale.Lines.Where(l => !untracked.Contains(l.ProductId)))
            await stock.ApplyAsync(new(l.ProductId, warehouseId, null, -(l.Quantity * l.Factor), l.Factor == 0 ? 0 : l.CostAmount / (l.Quantity * l.Factor),
                MovementTypes.Sale, "sale", sale.Id, sale.Number));

        var date = await settings.LocalDateAsync(sale.IssuedAt);
        var b = new LedgerService.EntryBuilder();
        foreach (var (p, a) in paymentLines) b.Dr(a, p.Amount, memo: p.Method);
        if (credit > 0) b.Dr(await ledger.ByRoleAsync(AccountRoles.Receivable), credit, customerId: customer!.Id);
        b.Cr(await ledger.ByRoleAsync(AccountRoles.Sales), subtotal);
        b.Cr(await ledger.ByRoleAsync(AccountRoles.VatOutput), vatTotal);
        if (sale.CostTotal > 0)
        {
            b.Dr(await ledger.ByRoleAsync(AccountRoles.Cogs), sale.CostTotal);
            b.Cr(await ledger.ByRoleAsync(AccountRoles.Inventory), sale.CostTotal);
        }
        var je = await ledger.PostAsync(date, $"Sale {sale.Number}", "sale", sale.Id, branchId, b);
        sale.JournalEntryId = je.Id;
        audit.Log("sale.create", "sale", sale.Id, new { sale.Number, sale.Total, credit });
        if (req.SourceDocumentId is { } sdid && await db.SalesDocuments.FindAsync(sdid) is { Status: "open" } doc)
        {
            doc.Status = "converted"; doc.ConvertedSaleId = sale.Id;
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return sale;
    }

    public async Task<Sale> CreateReturnAsync(SaleReturnRequest req)
    {
        var orig = await db.Sales.Include(s => s.Lines).Include(s => s.Payments).FirstOrDefaultAsync(s => s.Id == req.SaleId)
                   ?? throw new BusinessException("Original invoice not found.");
        if (orig.IsReturn) throw new BusinessException("A return cannot be returned again.");
        if (req.Lines is null || req.Lines.Count == 0 || req.Lines.All(l => l.Quantity == 0)) throw new BusinessException("Select the items to return.");
        if (req.RefundMethod is not (PaymentMethods.Cash or PaymentMethods.Card or PaymentMethods.Bank or PaymentMethods.Credit))
            throw new BusinessException("Unknown refund method.");
        if (req.RefundMethod == PaymentMethods.Credit && orig.CustomerId is null)
            throw new BusinessException("Refund to customer account requires the original invoice to have a customer.");

        await using var tx = await db.Database.BeginTransactionAsync();
        var origLineIds = orig.Lines.Select(o => o.Id).ToList();
        var prior = await db.SaleLines.Where(l => l.OriginalLineId != null && origLineIds.Contains(l.OriginalLineId.Value))
            .GroupBy(l => l.OriginalLineId!.Value)
            .Select(g => new { g.Key, Qty = g.Sum(x => x.Quantity), Net = g.Sum(x => x.NetAmount), Vat = g.Sum(x => x.VatAmount), Disc = g.Sum(x => x.Discount), Cost = g.Sum(x => x.CostAmount) })
            .ToDictionaryAsync(x => x.Key);

        var ret = new Sale
        {
            Number = await numbers.NextAsync("sale_return"), IsReturn = true, OriginalSaleId = orig.Id, InvoiceKind = orig.InvoiceKind,
            BranchId = orig.BranchId, WarehouseId = orig.WarehouseId, CustomerId = orig.CustomerId, ProjectId = orig.ProjectId,
            PriceMode = orig.PriceMode, PricesIncludeVat = orig.PricesIncludeVat, CashierId = user.UserId, Notes = req.Reason,
        };
        foreach (var rl in req.Lines.Where(l => l.Quantity != 0))
        {
            var ol = orig.Lines.FirstOrDefault(l => l.Id == rl.SaleLineId) ?? throw new BusinessException("Return line does not belong to the invoice.");
            if (rl.Quantity < 0) throw new BusinessException("Return quantity must be positive.");
            var p = prior.GetValueOrDefault(ol.Id);
            var remaining = ol.Quantity - (p?.Qty ?? 0);
            if (rl.Quantity > remaining)
                throw new BusinessException($"Cannot return {rl.Quantity:0.####} of '{ol.Description}': only {remaining:0.####} remaining.");
            decimal net, vat, disc, cost;
            if (rl.Quantity == remaining)
            {
                // Last part: take exactly what is left so returns never exceed the original by rounding.
                net = ol.NetAmount - (p?.Net ?? 0); vat = ol.VatAmount - (p?.Vat ?? 0); disc = ol.Discount - (p?.Disc ?? 0); cost = ol.CostAmount - (p?.Cost ?? 0);
            }
            else
            {
                disc = Money.R2(ol.Discount * rl.Quantity / ol.Quantity);
                var a = Money.Line(rl.Quantity, ol.UnitPrice, disc, ol.VatRate, orig.PricesIncludeVat);
                net = a.Net; vat = a.Vat; cost = Money.R2(ol.CostAmount * rl.Quantity / ol.Quantity);
            }
            ret.Lines.Add(new SaleLine
            {
                ProductId = ol.ProductId, Description = ol.Description, OptionsText = ol.OptionsText, UnitId = ol.UnitId, UnitCode = ol.UnitCode, Factor = ol.Factor,
                Quantity = rl.Quantity, UnitPrice = ol.UnitPrice, Discount = disc, VatRate = ol.VatRate,
                NetAmount = net, VatAmount = vat, LineTotal = net + vat, CostAmount = cost, OriginalLineId = ol.Id,
            });
        }
        ret.Subtotal = ret.Lines.Sum(l => l.NetAmount); ret.VatTotal = ret.Lines.Sum(l => l.VatAmount);
        ret.Total = ret.Lines.Sum(l => l.LineTotal); ret.DiscountTotal = ret.Lines.Sum(l => l.Discount);
        ret.CostTotal = ret.Lines.Sum(l => l.CostAmount); ret.PaidAmount = ret.Total;

        Account refundAccount;
        if (req.RefundMethod == PaymentMethods.Credit) refundAccount = await ledger.ByRoleAsync(AccountRoles.Receivable);
        else refundAccount = req.AccountId is { } aid ? await ledger.CashOrBankAsync(aid)
            : await ledger.ByRoleAsync(req.RefundMethod switch { PaymentMethods.Cash => AccountRoles.Cash, PaymentMethods.Card => AccountRoles.Card, _ => AccountRoles.Bank });
        ret.Payments.Add(new SalePayment { Method = req.RefundMethod, AccountId = refundAccount.Id, Amount = ret.Total });
        var co = await settings.GetAsync();
        ret.QrCode = ZatcaQr.Build(co.NameAr ?? co.Name, co.VatNumber ?? "", ret.IssuedAt, ret.Total, ret.VatTotal);
        db.Sales.Add(ret);
        await db.SaveChangesAsync();

        var retIds = ret.Lines.Select(l => l.ProductId).Distinct().ToList();
        var untrackedRet = (await db.Products.Where(p => retIds.Contains(p.Id) && !p.TrackStock).Select(p => p.Id).ToListAsync()).ToHashSet();
        foreach (var l in ret.Lines.Where(l => !untrackedRet.Contains(l.ProductId)))
        {
            var qty = l.Quantity * l.Factor;
            await stock.ApplyAsync(new(l.ProductId, ret.WarehouseId, null, qty, qty == 0 ? 0 : l.CostAmount / qty, MovementTypes.SaleReturn, "sale", ret.Id, ret.Number));
        }

        var b = new LedgerService.EntryBuilder();
        b.Dr(await ledger.ByRoleAsync(AccountRoles.SalesReturns), ret.Subtotal);
        b.Dr(await ledger.ByRoleAsync(AccountRoles.VatOutput), ret.VatTotal);
        b.Cr(refundAccount, ret.Total, customerId: req.RefundMethod == PaymentMethods.Credit ? ret.CustomerId : null);
        if (ret.CostTotal > 0)
        {
            b.Dr(await ledger.ByRoleAsync(AccountRoles.Inventory), ret.CostTotal);
            b.Cr(await ledger.ByRoleAsync(AccountRoles.Cogs), ret.CostTotal);
        }
        var je = await ledger.PostAsync(await settings.TodayAsync(), $"Return {ret.Number} for {orig.Number}", "sale_return", ret.Id, ret.BranchId, b);
        ret.JournalEntryId = je.Id;
        audit.Log("sale.return", "sale", ret.Id, new { ret.Number, original = orig.Number, ret.Total, req.RefundMethod });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return ret;
    }
}

/// <summary>
/// ZATCA Phase-1 style QR payload (TLV, base64): seller name, VAT number, timestamp, total with VAT, VAT total.
/// This is QR generation only; Phase-2 (XML, cryptographic stamp, clearance/reporting) is NOT implemented
/// and no compliance claim is made.
/// </summary>
public static class ZatcaQr
{
    public static string Build(string sellerName, string vatNumber, DateTime timestampUtc, decimal total, decimal vat)
    {
        using var ms = new MemoryStream();
        void Tag(byte tag, string value)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(value);
            if (bytes.Length > 255) throw new BusinessException("QR field too long.");
            ms.WriteByte(tag); ms.WriteByte((byte)bytes.Length); ms.Write(bytes);
        }
        Tag(1, sellerName);
        Tag(2, vatNumber);
        Tag(3, DateTime.SpecifyKind(timestampUtc, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ssZ"));
        Tag(4, total.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
        Tag(5, vat.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
        return Convert.ToBase64String(ms.ToArray());
    }

    public static Dictionary<int, string> Decode(string b64)
    {
        var data = Convert.FromBase64String(b64);
        var d = new Dictionary<int, string>();
        for (var i = 0; i < data.Length;)
        {
            int tag = data[i], len = data[i + 1];
            d[tag] = System.Text.Encoding.UTF8.GetString(data, i + 2, len);
            i += 2 + len;
        }
        return d;
    }
}
