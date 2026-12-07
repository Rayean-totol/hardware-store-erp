using Microsoft.EntityFrameworkCore;
using SmartBusinessHub.Api.Data;
using SmartBusinessHub.Api.Domain;

namespace SmartBusinessHub.Api.Services;

public static class Permissions
{
    public static readonly (string Code, string Group)[] All =
    {
        ("dashboard.view", "General"),
        ("products.view", "Products"), ("products.manage", "Products"), ("products.prices", "Products"), ("products.import", "Products"),
        ("pos.sell", "Sales"), ("pos.discount", "Sales"), ("pos.credit", "Sales"), ("sales.view", "Sales"), ("sales.return", "Sales"),
        ("quotations.manage", "Sales"),
        ("customers.view", "Customers"), ("customers.manage", "Customers"),
        ("suppliers.view", "Suppliers"), ("suppliers.manage", "Suppliers"),
        ("purchases.view", "Purchases"), ("purchases.manage", "Purchases"),
        ("payments.manage", "Payments"),
        ("inventory.view", "Inventory"), ("inventory.adjust", "Inventory"), ("inventory.transfer", "Inventory"), ("inventory.count", "Inventory"),
        ("accounting.view", "Accounting"), ("accounting.journal", "Accounting"), ("accounting.accounts", "Accounting"),
        ("expenses.manage", "Accounting"), ("cash.closing", "Accounting"),
        ("reports.view", "Reports"), ("reports.financial", "Reports"),
        ("users.manage", "Administration"), ("roles.manage", "Administration"), ("settings.manage", "Administration"),
        ("audit.view", "Administration"), ("backup.manage", "Administration"), ("license.manage", "Administration"),
        ("server.manage", "Administration"),
        ("locker.access", "Owner"),
    };

    public static string[] Codes => All.Select(x => x.Code).ToArray();

    public static readonly Dictionary<string, string[]> SystemRoles = new()
    {
        ["Owner"] = Codes,
        ["Administrator"] = Codes.Where(c => c != "locker.access").ToArray(),
        ["Manager"] = Codes.Where(c => !c.StartsWith("users.") && !c.StartsWith("roles.") && c is not ("locker.access" or "license.manage" or "backup.manage" or "server.manage" or "settings.manage" or "accounting.accounts")).ToArray(),
        ["Cashier"] = new[] { "dashboard.view", "products.view", "pos.sell", "customers.view", "sales.view", "inventory.view" },
        ["Accountant"] = new[] { "dashboard.view", "products.view", "sales.view", "customers.view", "suppliers.view", "purchases.view", "payments.manage",
            "accounting.view", "accounting.journal", "expenses.manage", "cash.closing", "reports.view", "reports.financial", "inventory.view" },
        ["Inventory staff"] = new[] { "dashboard.view", "products.view", "products.manage", "products.import", "inventory.view", "inventory.adjust",
            "inventory.transfer", "inventory.count", "suppliers.view", "purchases.view", "purchases.manage" },
    };
}

/// <summary>Business modules (can be enabled/disabled by the administrator and by the license).</summary>
public static class Modules
{
    public static readonly string[] All = { "pos", "sales", "quotations", "purchases", "inventory", "accounting", "reports", "customers", "suppliers", "locker", "multi_branch", "hardware", "batches_expiry" };

    public static readonly Dictionary<string, string[]> ByBusinessType = new()
    {
        ["supermarket"] = new[] { "pos", "sales", "purchases", "inventory", "accounting", "reports", "customers", "suppliers", "locker", "batches_expiry" },
        ["grocery"] = new[] { "pos", "sales", "purchases", "inventory", "accounting", "reports", "customers", "suppliers", "locker", "batches_expiry" },
        ["cafeteria"] = new[] { "pos", "sales", "purchases", "inventory", "accounting", "reports", "customers", "suppliers", "locker" },
        ["bakery"] = new[] { "pos", "sales", "purchases", "inventory", "accounting", "reports", "customers", "suppliers", "locker", "batches_expiry" },
        ["hardware"] = new[] { "pos", "sales", "quotations", "purchases", "inventory", "accounting", "reports", "customers", "suppliers", "locker", "hardware" },
        ["building_materials"] = new[] { "pos", "sales", "quotations", "purchases", "inventory", "accounting", "reports", "customers", "suppliers", "locker", "hardware" },
        ["electrical"] = new[] { "pos", "sales", "quotations", "purchases", "inventory", "accounting", "reports", "customers", "suppliers", "locker", "hardware" },
        ["plumbing"] = new[] { "pos", "sales", "quotations", "purchases", "inventory", "accounting", "reports", "customers", "suppliers", "locker", "hardware" },
        ["wholesale"] = new[] { "pos", "sales", "quotations", "purchases", "inventory", "accounting", "reports", "customers", "suppliers", "locker", "multi_branch" },
        ["retail"] = new[] { "pos", "sales", "purchases", "inventory", "accounting", "reports", "customers", "suppliers", "locker" },
        ["general_trading"] = All,
    };
}

/// <summary>
/// System reference data only (roles, units, chart of accounts, number sequences).
/// No business records (products, customers, sales...) are ever created here.
/// Idempotent: existing rows are never modified.
/// </summary>
public class SystemSeeder(AppDbContext db)
{
    public async Task SeedAsync()
    {
        foreach (var (name, perms) in Permissions.SystemRoles)
            if (!await db.Roles.AnyAsync(r => r.Name == name))
                db.Roles.Add(new Role { Name = name, IsSystem = true, Permissions = perms.ToList() });
        // Owner always receives newly introduced permissions (additive only).
        var owner = await db.Roles.FirstOrDefaultAsync(r => r.Name == "Owner");
        if (owner is not null)
        {
            var missing = Permissions.Codes.Except(owner.Permissions).ToList();
            if (missing.Count > 0) owner.Permissions = owner.Permissions.Concat(missing).ToList();
        }

        var units = new (string code, string en, string ar, string bn, bool frac)[]
        {
            ("pcs", "Piece", "حبة", "পিস", false), ("box", "Box", "صندوق", "বাক্স", false), ("ctn", "Carton", "كرتون", "কার্টন", false),
            ("m", "Meter", "متر", "মিটার", true), ("roll", "Roll", "لفة", "রোল", false), ("kg", "Kilogram", "كيلوغرام", "কিলোগ্রাম", true),
            ("g", "Gram", "غرام", "গ্রাম", true), ("bag", "Bag", "كيس", "ব্যাগ", false), ("bundle", "Bundle", "حزمة", "বান্ডিল", false),
            ("ft", "Feet", "قدم", "ফুট", true), ("in", "Inch", "إنش", "ইঞ্চি", true), ("l", "Liter", "لتر", "লিটার", true),
            ("pack", "Pack", "باكيت", "প্যাক", false), ("dozen", "Dozen", "دزينة", "ডজন", false), ("set", "Set", "طقم", "সেট", false),
            ("sheet", "Sheet", "لوح", "শিট", false), ("ton", "Ton", "طن", "টন", true),
        };
        foreach (var u in units)
            if (!await db.Units.AnyAsync(x => x.Code == u.code))
                db.Units.Add(new Unit { Code = u.code, Name = u.en, NameAr = u.ar, NameBn = u.bn, AllowsFraction = u.frac, IsSystem = true });

        var accounts = new (string code, string name, string ar, string type, string? role, bool cash)[]
        {
            ("1000", "Cash on Hand", "النقدية بالصندوق", AccountTypes.Asset, AccountRoles.Cash, true),
            ("1010", "Bank Account", "الحساب البنكي", AccountTypes.Asset, AccountRoles.Bank, true),
            ("1020", "Card Payments Clearing", "مقاصة مدفوعات البطاقات", AccountTypes.Asset, AccountRoles.Card, true),
            ("1100", "Accounts Receivable", "الذمم المدينة", AccountTypes.Asset, AccountRoles.Receivable, false),
            ("1200", "Inventory", "المخزون", AccountTypes.Asset, AccountRoles.Inventory, false),
            ("1300", "VAT Input (Recoverable)", "ضريبة القيمة المضافة - مدخلات", AccountTypes.Asset, AccountRoles.VatInput, false),
            ("2000", "Accounts Payable", "الذمم الدائنة", AccountTypes.Liability, AccountRoles.Payable, false),
            ("2100", "VAT Output (Payable)", "ضريبة القيمة المضافة - مخرجات", AccountTypes.Liability, AccountRoles.VatOutput, false),
            ("3000", "Owner's Capital", "رأس المال", AccountTypes.Equity, AccountRoles.Capital, false),
            ("3100", "Retained Earnings", "الأرباح المبقاة", AccountTypes.Equity, AccountRoles.RetainedEarnings, false),
            ("3200", "Opening Balance Equity", "أرصدة افتتاحية", AccountTypes.Equity, AccountRoles.OpeningEquity, false),
            ("4000", "Sales Revenue", "إيرادات المبيعات", AccountTypes.Income, AccountRoles.Sales, false),
            ("4100", "Sales Returns", "مردودات المبيعات", AccountTypes.Income, AccountRoles.SalesReturns, false),
            ("4200", "Inventory Gains", "أرباح فروقات المخزون", AccountTypes.Income, AccountRoles.InventoryAdjust, false),
            ("5000", "Cost of Goods Sold", "تكلفة البضاعة المباعة", AccountTypes.Expense, AccountRoles.Cogs, false),
            ("5100", "Inventory Losses (Damage/Expiry)", "خسائر المخزون", AccountTypes.Expense, AccountRoles.InventoryLoss, false),
            ("5200", "Cash Over/Short", "عجز وزيادة الصندوق", AccountTypes.Expense, AccountRoles.CashOverShort, false),
            ("6000", "Rent Expense", "مصروف الإيجار", AccountTypes.Expense, null, false),
            ("6010", "Salaries and Wages", "الرواتب والأجور", AccountTypes.Expense, null, false),
            ("6020", "Electricity and Water", "الكهرباء والماء", AccountTypes.Expense, null, false),
            ("6030", "Transportation", "النقل", AccountTypes.Expense, null, false),
            ("6040", "Telephone and Internet", "الهاتف والإنترنت", AccountTypes.Expense, null, false),
            ("6050", "Maintenance", "الصيانة", AccountTypes.Expense, null, false),
            ("6060", "Government Fees", "الرسوم الحكومية", AccountTypes.Expense, null, false),
            ("6090", "Other Expenses", "مصروفات أخرى", AccountTypes.Expense, null, false),
        };
        foreach (var a in accounts)
            if (!await db.Accounts.AnyAsync(x => x.Code == a.code || (a.role != null && x.SystemRole == a.role)))
                db.Accounts.Add(new Account { Code = a.code, Name = a.name, NameAr = a.ar, Type = a.type, SystemRole = a.role, IsCashOrBank = a.cash, IsSystem = true });

        await db.SaveChangesAsync();
    }
}
