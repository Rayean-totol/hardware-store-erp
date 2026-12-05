using Microsoft.EntityFrameworkCore;
using SmartBusinessHub.Api.Data;
using SmartBusinessHub.Api.Domain;
using SmartBusinessHub.Api.Services;

namespace SmartBusinessHub.Api.Endpoints;

public record CustomerRequest(string Name, string? NameAr, string? Phone, string? Email, string? Address, string? VatNumber, string? CrNumber,
    decimal CreditLimit, bool IsContractor, string PriceLevel, bool Active, string? Notes);
public record SupplierRequest(string Name, string? NameAr, string? Phone, string? Email, string? Address, string? VatNumber, bool Active, string? Notes);
public record ProjectRequest(string Name, string? SiteAddress, bool Active);
public record CustomerPriceRequest(long ProductId, decimal Price);

public static class PartyEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/customers", async (AppDbContext db, LedgerService ledger, string? q, bool? contractors, int? page, int? size) =>
        {
            var ar = (await ledger.ByRoleAsync(AccountRoles.Receivable)).Id;
            var query = db.Customers.AsQueryable();
            if (!string.IsNullOrWhiteSpace(q)) { var l = q.ToLower(); query = query.Where(c => c.Name.ToLower().Contains(l) || (c.NameAr ?? "").Contains(q) || (c.Phone ?? "").Contains(q) || c.Code.ToLower() == l || (c.VatNumber ?? "") == q); }
            if (contractors == true) query = query.Where(c => c.IsContractor);
            return await query.OrderBy(c => c.Name).Select(c => new
            {
                c.Id, c.Code, c.Name, c.NameAr, c.Phone, c.Email, c.Address, c.VatNumber, c.CrNumber, c.CreditLimit, c.IsContractor, c.PriceLevel, c.Active, c.Notes,
                balance = db.JournalLines.Where(l => l.AccountId == ar && l.CustomerId == c.Id).Sum(l => (decimal?)(l.Debit - l.Credit)) ?? 0,
            }).ToPageAsync(page, size);
        }).Perm("customers.view");

        api.MapGet("/customers/{id:long}", async (long id, AppDbContext db, LedgerService ledger) =>
        {
            var c = await db.Customers.FindAsync(id) ?? throw new NotFoundException();
            var projects = await db.CustomerProjects.Where(p => p.CustomerId == id).ToListAsync();
            var prices = await db.CustomerPrices.Where(p => p.CustomerId == id).Select(p => new { p.Id, p.ProductId, p.Product!.NameEn, p.Product.Sku, p.Price, regular = p.Product.SellingPrice }).ToListAsync();
            return new { customer = c, balance = await ledger.CustomerBalanceAsync(id), projects, prices };
        }).Perm("customers.view");

        api.MapPost("/customers", async (CustomerRequest r, AppDbContext db, NumberingService n, AuditService audit) =>
        {
            var c = new Customer { Code = await n.NextAsync("customer") };
            ApplyCustomer(c, r); db.Customers.Add(c); await db.SaveChangesAsync();
            audit.Log("customer.create", "customer", c.Id, new { c.Name }); await db.SaveChangesAsync();
            return Results.Ok(new { c.Id, c.Code });
        }).Perm("customers.manage");
        api.MapPut("/customers/{id:long}", async (long id, CustomerRequest r, AppDbContext db, AuditService audit) =>
        {
            var c = await db.Customers.FindAsync(id) ?? throw new NotFoundException();
            if (c.CreditLimit != r.CreditLimit) audit.Log("customer.credit_limit", "customer", id, new { from = c.CreditLimit, to = r.CreditLimit });
            ApplyCustomer(c, r); audit.Log("customer.update", "customer", id, new { c.Name }); await db.SaveChangesAsync();
            return Results.Ok();
        }).Perm("customers.manage");

        api.MapPost("/customers/{id:long}/projects", async (long id, ProjectRequest r, AppDbContext db) =>
        {
            if (!await db.Customers.AnyAsync(c => c.Id == id)) throw new NotFoundException();
            if (string.IsNullOrWhiteSpace(r.Name)) throw new BusinessException("Enter a project name.");
            var p = new CustomerProject { CustomerId = id, Name = r.Name.Trim(), SiteAddress = r.SiteAddress, Active = r.Active };
            db.CustomerProjects.Add(p); await db.SaveChangesAsync(); return Results.Ok(new { p.Id });
        }).Perm("customers.manage");
        api.MapPut("/customers/{id:long}/projects/{pid:long}", async (long id, long pid, ProjectRequest r, AppDbContext db) =>
        {
            var p = await db.CustomerProjects.FirstOrDefaultAsync(x => x.Id == pid && x.CustomerId == id) ?? throw new NotFoundException();
            p.Name = r.Name.Trim(); p.SiteAddress = r.SiteAddress; p.Active = r.Active; await db.SaveChangesAsync(); return Results.Ok();
        }).Perm("customers.manage");

        api.MapPut("/customers/{id:long}/prices", async (long id, CustomerPriceRequest r, AppDbContext db, AuditService audit) =>
        {
            if (r.Price < 0) throw new BusinessException("Price cannot be negative.");
            if (!await db.Products.AnyAsync(p => p.Id == r.ProductId)) throw new BusinessException("Product not found.");
            var e = await db.CustomerPrices.FirstOrDefaultAsync(x => x.CustomerId == id && x.ProductId == r.ProductId);
            if (e is null) db.CustomerPrices.Add(new CustomerPrice { CustomerId = id, ProductId = r.ProductId, Price = Money.R2(r.Price) });
            else e.Price = Money.R2(r.Price);
            audit.Log("customer.price", "customer", id, r); await db.SaveChangesAsync(); return Results.Ok();
        }).Perm("products.prices");
        api.MapDelete("/customers/{id:long}/prices/{productId:long}", async (long id, long productId, AppDbContext db, AuditService audit) =>
        {
            await db.CustomerPrices.Where(x => x.CustomerId == id && x.ProductId == productId).ExecuteDeleteAsync();
            audit.Log("customer.price.remove", "customer", id, new { productId }); await db.SaveChangesAsync(); return Results.Ok();
        }).Perm("products.prices");

        api.MapGet("/customers/{id:long}/statement", async (long id, DateOnly? from, DateOnly? to, AppDbContext db, LedgerService ledger, SettingsService ss) =>
        {
            var c = await db.Customers.FindAsync(id) ?? throw new NotFoundException();
            var ar = await ledger.ByRoleAsync(AccountRoles.Receivable);
            return await Statement(db, ar.Id, from, to, ss, customerId: id, party: new { c.Id, c.Code, c.Name, c.NameAr, c.Phone, c.VatNumber, c.Address, c.CreditLimit }, sign: 1);
        }).Perm("customers.view");

        api.MapGet("/customers/{id:long}/sales", async (long id, AppDbContext db) =>
            await db.Sales.Where(s => s.CustomerId == id).OrderByDescending(s => s.Id).Take(200)
                .Select(s => new { s.Id, s.Number, s.IssuedAt, s.IsReturn, s.Total, s.PaidAmount }).ToListAsync()).Perm("customers.view");
        api.MapGet("/customers/{id:long}/payments", async (long id, AppDbContext db) =>
            await db.Payments.Where(p => p.PartyType == "customer" && p.PartyId == id).OrderByDescending(p => p.Id).Take(200).ToListAsync()).Perm("customers.view");

        // ------------------------------------------------------------ suppliers
        api.MapGet("/suppliers", async (AppDbContext db, LedgerService ledger, string? q, int? page, int? size) =>
        {
            var ap = (await ledger.ByRoleAsync(AccountRoles.Payable)).Id;
            var query = db.Suppliers.AsQueryable();
            if (!string.IsNullOrWhiteSpace(q)) { var l = q.ToLower(); query = query.Where(c => c.Name.ToLower().Contains(l) || (c.NameAr ?? "").Contains(q) || (c.Phone ?? "").Contains(q) || c.Code.ToLower() == l); }
            return await query.OrderBy(c => c.Name).Select(c => new
            {
                c.Id, c.Code, c.Name, c.NameAr, c.Phone, c.Email, c.Address, c.VatNumber, c.Active, c.Notes,
                balance = db.JournalLines.Where(l => l.AccountId == ap && l.SupplierId == c.Id).Sum(l => (decimal?)(l.Credit - l.Debit)) ?? 0,
            }).ToPageAsync(page, size);
        }).Perm("suppliers.view");
        api.MapGet("/suppliers/{id:long}", async (long id, AppDbContext db, LedgerService ledger) =>
        {
            var s = await db.Suppliers.FindAsync(id) ?? throw new NotFoundException();
            return new { supplier = s, balance = await ledger.SupplierBalanceAsync(id) };
        }).Perm("suppliers.view");
        api.MapPost("/suppliers", async (SupplierRequest r, AppDbContext db, NumberingService n, AuditService audit) =>
        {
            var s = new Supplier { Code = await n.NextAsync("supplier") };
            ApplySupplier(s, r); db.Suppliers.Add(s); await db.SaveChangesAsync();
            audit.Log("supplier.create", "supplier", s.Id, new { s.Name }); await db.SaveChangesAsync();
            return Results.Ok(new { s.Id, s.Code });
        }).Perm("suppliers.manage");
        api.MapPut("/suppliers/{id:long}", async (long id, SupplierRequest r, AppDbContext db, AuditService audit) =>
        {
            var s = await db.Suppliers.FindAsync(id) ?? throw new NotFoundException();
            ApplySupplier(s, r); audit.Log("supplier.update", "supplier", id, new { s.Name }); await db.SaveChangesAsync();
            return Results.Ok();
        }).Perm("suppliers.manage");
        api.MapGet("/suppliers/{id:long}/statement", async (long id, DateOnly? from, DateOnly? to, AppDbContext db, LedgerService ledger, SettingsService ss) =>
        {
            var s = await db.Suppliers.FindAsync(id) ?? throw new NotFoundException();
            var ap = await ledger.ByRoleAsync(AccountRoles.Payable);
            return await Statement(db, ap.Id, from, to, ss, supplierId: id, party: new { s.Id, s.Code, s.Name, s.NameAr, s.Phone, s.VatNumber, s.Address }, sign: -1);
        }).Perm("suppliers.view");
    }

    /// <summary>Party ledger with opening balance and running balance. sign=1: debit-normal (customer), -1: credit-normal (supplier).</summary>
    private static async Task<object> Statement(AppDbContext db, long accountId, DateOnly? from, DateOnly? to, SettingsService ss, object party, int sign, long? customerId = null, long? supplierId = null)
    {
        var today = await ss.TodayAsync();
        var f = from ?? today.AddMonths(-3); var t = to ?? today;
        var q = db.JournalLines.Where(l => l.AccountId == accountId && (customerId == null || l.CustomerId == customerId) && (supplierId == null || l.SupplierId == supplierId));
        var opening = sign * (await q.Where(l => l.JournalEntry!.Date < f).SumAsync(l => (decimal?)(l.Debit - l.Credit)) ?? 0);
        var lines = await q.Where(l => l.JournalEntry!.Date >= f && l.JournalEntry.Date <= t).OrderBy(l => l.JournalEntry!.Date).ThenBy(l => l.Id)
            .Select(l => new { l.JournalEntry!.Date, l.JournalEntry.Number, l.JournalEntry.Description, l.JournalEntry.SourceType, l.JournalEntry.SourceId, l.Debit, l.Credit }).ToListAsync();
        var bal = opening;
        var rows = lines.Select(l => { bal += sign * (l.Debit - l.Credit); return new { l.Date, l.Number, l.Description, l.SourceType, l.SourceId, l.Debit, l.Credit, balance = bal }; }).ToList();
        return new { party, from = f, to = t, opening, rows, closing = bal, company = await ss.GetAsync() };
    }

    private static void ApplyCustomer(Customer c, CustomerRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) throw new BusinessException("Enter the customer name.");
        if (r.CreditLimit < 0) throw new BusinessException("Credit limit cannot be negative.");
        if (r.PriceLevel is not ("retail" or "wholesale")) throw new BusinessException("Price level must be retail or wholesale.");
        if (r.VatNumber is { Length: > 0 } v && (v.Length != 15 || !v.All(char.IsDigit))) throw new BusinessException("VAT number must be 15 digits.");
        c.Name = r.Name.Trim(); c.NameAr = r.NameAr; c.Phone = r.Phone?.Trim(); c.Email = r.Email; c.Address = r.Address; c.VatNumber = r.VatNumber;
        c.CrNumber = r.CrNumber; c.CreditLimit = Money.R2(r.CreditLimit); c.IsContractor = r.IsContractor; c.PriceLevel = r.PriceLevel; c.Active = r.Active; c.Notes = r.Notes;
    }

    private static void ApplySupplier(Supplier s, SupplierRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) throw new BusinessException("Enter the supplier name.");
        if (r.VatNumber is { Length: > 0 } v && (v.Length != 15 || !v.All(char.IsDigit))) throw new BusinessException("VAT number must be 15 digits.");
        s.Name = r.Name.Trim(); s.NameAr = r.NameAr; s.Phone = r.Phone?.Trim(); s.Email = r.Email; s.Address = r.Address; s.VatNumber = r.VatNumber; s.Active = r.Active; s.Notes = r.Notes;
    }
}
