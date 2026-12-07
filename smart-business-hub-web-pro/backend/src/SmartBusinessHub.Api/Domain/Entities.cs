namespace SmartBusinessHub.Api.Domain;

// Money: decimal (numeric(18,2)); quantities: decimal numeric(18,4). Never float/double.

public abstract class Entity
{
    public long Id { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// ---------------------------------------------------------------- organization & settings

public class CompanySettings : Entity
{
    public string Name { get; set; } = "";
    public string? NameAr { get; set; }
    public string? VatNumber { get; set; }
    public string? CrNumber { get; set; }
    public string? Address { get; set; }
    public string? AddressAr { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? LogoPath { get; set; }
    public string Currency { get; set; } = "SAR";
    public decimal DefaultVatRate { get; set; } = 15m;
    public bool PricesIncludeVat { get; set; } = true;
    public string TimeZone { get; set; } = "Asia/Riyadh";
    public string BusinessType { get; set; } = "hardware";
    public List<string> EnabledModules { get; set; } = new();
    public bool AllowNegativeStock { get; set; }
    public string? InvoiceFooter { get; set; }
    public string? InvoiceFooterAr { get; set; }
    public string? SupportContact { get; set; }
    public string BackupTime { get; set; } = "23:00";
    public bool ScheduledBackupEnabled { get; set; } = true;
    public int BackupKeepCount { get; set; } = 30;
    /// <summary>POS screen: "retail" (default, list + barcode) or "cafeteria" (touch cards with photos).</summary>
    public string PosMode { get; set; } = "retail";
    /// <summary>Cafeteria mode: open the kitchen ticket automatically after each sale.</summary>
    public bool KitchenTicketAuto { get; set; }
    public uint Version { get; set; }
}

public class Branch : Entity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? NameAr { get; set; }
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public bool Active { get; set; } = true;
}

public class Warehouse : Entity
{
    public long BranchId { get; set; }
    public Branch? Branch { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Active { get; set; } = true;
}

public class DocumentSequence : Entity
{
    public string DocType { get; set; } = "";
    public string Prefix { get; set; } = "";
    public long NextNumber { get; set; } = 1;
    public int Padding { get; set; } = 6;
}

// ---------------------------------------------------------------- identity & security

public class Role : Entity
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public bool IsSystem { get; set; }
    public List<string> Permissions { get; set; } = new();
}

public class AppUser : Entity
{
    public string Username { get; set; } = "";
    public string FullName { get; set; } = "";
    public string? Phone { get; set; }
    public string PasswordHash { get; set; } = "";
    public long RoleId { get; set; }
    public Role? Role { get; set; }
    public long? BranchId { get; set; }
    public bool Active { get; set; } = true;
    public int FailedLogins { get; set; }
    public DateTime? LockedUntil { get; set; }
    public string Language { get; set; } = "en";
    public DateTime? LastLoginAt { get; set; }
    public bool MustChangePassword { get; set; }
}

public class UserSession : Entity
{
    public long UserId { get; set; }
    public AppUser? User { get; set; }
    public string TokenHash { get; set; } = "";
    public string? DeviceId { get; set; }
    public string? UserAgent { get; set; }
    public string? IpAddress { get; set; }
    public DateTime LastSeenAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}

public class RegisteredDevice : Entity
{
    public string DeviceId { get; set; } = "";
    public string? Name { get; set; }
    public string? UserAgent { get; set; }
    public string? LastIp { get; set; }
    public DateTime LastSeenAt { get; set; } = DateTime.UtcNow;
    public bool Blocked { get; set; }
}

public class LoginHistory : Entity
{
    public long? UserId { get; set; }
    public string Username { get; set; } = "";
    public bool Success { get; set; }
    public string? Reason { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
}

public class AuditLog : Entity
{
    public long? UserId { get; set; }
    public string? Username { get; set; }
    public string Action { get; set; } = "";
    public string EntityType { get; set; } = "";
    public string? EntityId { get; set; }
    public string? Details { get; set; }
    public string? IpAddress { get; set; }
}

// ---------------------------------------------------------------- catalog

public class Unit : Entity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? NameAr { get; set; }
    public string? NameBn { get; set; }
    public bool AllowsFraction { get; set; }
    public bool IsSystem { get; set; }
}

public class Category : Entity
{
    public string Name { get; set; } = "";
    public string? NameAr { get; set; }
    public string? NameBn { get; set; }
    public long? ParentId { get; set; }
    public Category? Parent { get; set; }
}

public class Brand : Entity
{
    public string Name { get; set; } = "";
    public string? NameAr { get; set; }
}

public class Product : Entity
{
    public string Sku { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string? NameAr { get; set; }
    public string? NameBn { get; set; }
    public string? NameBanglish { get; set; }
    public string? Description { get; set; }
    public long? CategoryId { get; set; }
    public Category? Category { get; set; }
    public long? BrandId { get; set; }
    public Brand? Brand { get; set; }
    public long BaseUnitId { get; set; }
    public Unit? BaseUnit { get; set; }
    public string? Size { get; set; }
    public string? Variant { get; set; }
    public decimal PurchasePrice { get; set; }
    public decimal SellingPrice { get; set; }
    public decimal WholesalePrice { get; set; }
    public decimal VatRate { get; set; } = 15m;
    public decimal MinStock { get; set; }
    public decimal AverageCost { get; set; }
    public long? DefaultSupplierId { get; set; }
    public Supplier? DefaultSupplier { get; set; }
    public string? RackLocation { get; set; }
    public bool TrackBatches { get; set; }
    public string? ImagePath { get; set; }
    public bool Active { get; set; } = true;
    /// <summary>False for made-to-order items (e.g. cafeteria food): sales do not move stock.</summary>
    public bool TrackStock { get; set; } = true;
    public string SearchText { get; set; } = "";
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public uint Version { get; set; }
    public List<ProductBarcode> Barcodes { get; set; } = new();
    public List<ProductUnit> Units { get; set; } = new();
    public List<ProductOption> Options { get; set; } = new();
}

/// <summary>
/// A size (Kind "size": Price is the full selling price of that size) or an add-on / extra charge
/// (Kind "addon": Price is added to the item price). Prices include or exclude VAT like the product price.
/// </summary>
public class ProductOption : Entity
{
    public long ProductId { get; set; }
    public string Kind { get; set; } = "size";
    public string Name { get; set; } = "";
    public string? NameAr { get; set; }
    public decimal Price { get; set; }
    public int SortOrder { get; set; }
    public bool Active { get; set; } = true;
}

public class ProductBarcode : Entity
{
    public long ProductId { get; set; }
    public string Barcode { get; set; } = "";
    public long? UnitId { get; set; }
}

/// <summary>Alternative selling unit: 1 of UnitId = Factor x base unit.</summary>
public class ProductUnit : Entity
{
    public long ProductId { get; set; }
    public long UnitId { get; set; }
    public Unit? Unit { get; set; }
    public decimal Factor { get; set; }
    public decimal? SellingPrice { get; set; }
    public decimal? WholesalePrice { get; set; }
}

public class ProductPriceHistory : Entity
{
    public long ProductId { get; set; }
    public string Field { get; set; } = "";
    public decimal OldValue { get; set; }
    public decimal NewValue { get; set; }
    public string Source { get; set; } = "";
    public long? UserId { get; set; }
}

public class MasterProduct : Entity
{
    public string NameEn { get; set; } = "";
    public string? NameAr { get; set; }
    public string? NameBn { get; set; }
    public string? NameBanglish { get; set; }
    public string? Barcode { get; set; }
    public string? CategoryName { get; set; }
    public string? BrandName { get; set; }
    public string? UnitCode { get; set; }
    public string? Size { get; set; }
    public string? Description { get; set; }
    public decimal? SuggestedPrice { get; set; }
    public string? ImagePath { get; set; }
    public long? ImportedProductId { get; set; }
}

// ---------------------------------------------------------------- parties

public class Customer : Entity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? NameAr { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string? VatNumber { get; set; }
    public string? CrNumber { get; set; }
    public decimal CreditLimit { get; set; }
    public bool IsContractor { get; set; }
    public string PriceLevel { get; set; } = "retail"; // retail | wholesale
    public bool Active { get; set; } = true;
    public string? Notes { get; set; }
}

public class CustomerProject : Entity
{
    public long CustomerId { get; set; }
    public string Name { get; set; } = "";
    public string? SiteAddress { get; set; }
    public bool Active { get; set; } = true;
}

public class CustomerPrice : Entity
{
    public long CustomerId { get; set; }
    public long ProductId { get; set; }
    public Product? Product { get; set; }
    public decimal Price { get; set; }
}

public class Supplier : Entity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? NameAr { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string? VatNumber { get; set; }
    public bool Active { get; set; } = true;
    public string? Notes { get; set; }
}

// ---------------------------------------------------------------- inventory

public class Batch : Entity
{
    public long ProductId { get; set; }
    public string BatchNo { get; set; } = "";
    public DateOnly? ExpiryDate { get; set; }
}

public class StockBalance
{
    public long Id { get; set; }
    public long ProductId { get; set; }
    public Product? Product { get; set; }
    public long WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }
    /// <summary>0 when not batch-tracked (keeps the unique key simple).</summary>
    public long BatchKey { get; set; }
    public decimal Quantity { get; set; }
}

public static class MovementTypes
{
    public const string Opening = "opening", Purchase = "purchase", PurchaseReturn = "purchase_return",
        Sale = "sale", SaleReturn = "sale_return", AdjustIn = "adjust_in", AdjustOut = "adjust_out",
        Damage = "damage", Expired = "expired", TransferIn = "transfer_in", TransferOut = "transfer_out",
        Count = "count";
}

public class StockMovement : Entity
{
    public long ProductId { get; set; }
    public Product? Product { get; set; }
    public long WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }
    public long? BatchId { get; set; }
    public decimal Quantity { get; set; } // signed, base unit
    public decimal UnitCost { get; set; }
    public decimal BalanceAfter { get; set; }
    public string Type { get; set; } = "";
    public string? RefType { get; set; }
    public long? RefId { get; set; }
    public string? RefNumber { get; set; }
    public string? Note { get; set; }
    public long? UserId { get; set; }
}

public class StockTransfer : Entity
{
    public string Number { get; set; } = "";
    public long FromWarehouseId { get; set; }
    public long ToWarehouseId { get; set; }
    public DateOnly Date { get; set; }
    public string? Notes { get; set; }
    public long? UserId { get; set; }
    public List<StockTransferLine> Lines { get; set; } = new();
}

public class StockTransferLine
{
    public long Id { get; set; }
    public long StockTransferId { get; set; }
    public long ProductId { get; set; }
    public long? BatchId { get; set; }
    public decimal Quantity { get; set; }
}

public class StockCount : Entity
{
    public string Number { get; set; } = "";
    public long WarehouseId { get; set; }
    public string Status { get; set; } = "draft"; // draft | posted
    public string? Notes { get; set; }
    public DateTime? PostedAt { get; set; }
    public long? UserId { get; set; }
    public List<StockCountLine> Lines { get; set; } = new();
}

public class StockCountLine
{
    public long Id { get; set; }
    public long StockCountId { get; set; }
    public long ProductId { get; set; }
    public Product? Product { get; set; }
    public decimal SystemQuantity { get; set; }
    public decimal? CountedQuantity { get; set; }
}

// ---------------------------------------------------------------- purchasing

public class Purchase : Entity
{
    public string Number { get; set; } = "";
    public bool IsReturn { get; set; }
    public long? OriginalPurchaseId { get; set; }
    public long SupplierId { get; set; }
    public Supplier? Supplier { get; set; }
    public string? SupplierInvoiceNo { get; set; }
    public long BranchId { get; set; }
    public long WarehouseId { get; set; }
    public DateOnly Date { get; set; }
    public DateOnly? DueDate { get; set; }
    public string Status { get; set; } = "posted"; // draft | posted
    public decimal Subtotal { get; set; }
    public decimal DiscountTotal { get; set; }
    public decimal VatTotal { get; set; }
    public decimal Total { get; set; }
    public decimal PaidAmount { get; set; }
    public string? Notes { get; set; }
    public long? UserId { get; set; }
    public long? JournalEntryId { get; set; }
    public List<PurchaseLine> Lines { get; set; } = new();
}

public class PurchaseLine
{
    public long Id { get; set; }
    public long PurchaseId { get; set; }
    public long ProductId { get; set; }
    public Product? Product { get; set; }
    public long UnitId { get; set; }
    public decimal Factor { get; set; } = 1;
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal Discount { get; set; }
    public decimal VatRate { get; set; }
    public decimal NetAmount { get; set; }
    public decimal VatAmount { get; set; }
    public decimal LineTotal { get; set; }
    public string? BatchNo { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public long? BatchId { get; set; }
}

public class Attachment : Entity
{
    public string OwnerType { get; set; } = "";
    public long OwnerId { get; set; }
    public string FileName { get; set; } = "";
    public string StoredName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = "";
    public long? UserId { get; set; }
}

// ---------------------------------------------------------------- sales

public class Sale : Entity
{
    public string Number { get; set; } = "";
    public string Uuid { get; set; } = Guid.NewGuid().ToString();
    public bool IsReturn { get; set; }
    public long? OriginalSaleId { get; set; }
    /// <summary>simplified (B2C) or standard (B2B tax invoice).</summary>
    public string InvoiceKind { get; set; } = "simplified";
    public long BranchId { get; set; }
    public Branch? Branch { get; set; }
    public long WarehouseId { get; set; }
    public long? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public long? ProjectId { get; set; }
    public DateTime IssuedAt { get; set; } = DateTime.UtcNow;
    public string PriceMode { get; set; } = "retail";
    public bool PricesIncludeVat { get; set; }
    public decimal Subtotal { get; set; }      // net of line discounts, excl VAT
    public decimal DiscountTotal { get; set; }
    public decimal VatTotal { get; set; }
    public decimal Total { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal ChangeAmount { get; set; }
    public decimal CostTotal { get; set; }
    public string? Notes { get; set; }
    /// <summary>Cafeteria orders: "dine_in" or "takeaway"; null for retail sales.</summary>
    public string? OrderType { get; set; }
    public long? CashierId { get; set; }
    public AppUser? Cashier { get; set; }
    public string? QrCode { get; set; }
    public long? SourceDocumentId { get; set; }
    public long? JournalEntryId { get; set; }
    public List<SaleLine> Lines { get; set; } = new();
    public List<SalePayment> Payments { get; set; } = new();
}

public class SaleLine
{
    public long Id { get; set; }
    public long SaleId { get; set; }
    public long ProductId { get; set; }
    public Product? Product { get; set; }
    public string Description { get; set; } = "";
    public long UnitId { get; set; }
    public string UnitCode { get; set; } = "";
    public decimal Factor { get; set; } = 1;
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Discount { get; set; }
    public decimal VatRate { get; set; }
    public decimal NetAmount { get; set; }
    public decimal VatAmount { get; set; }
    public decimal LineTotal { get; set; }
    public decimal CostAmount { get; set; }
    public long? OriginalLineId { get; set; }
    /// <summary>Chosen size and add-ons, as printed (e.g. "Large; + Extra cheese 2.00").</summary>
    public string? OptionsText { get; set; }
    /// <summary>Kitchen note for this item (e.g. "no onions").</summary>
    public string? Note { get; set; }
}

public static class PaymentMethods
{
    public const string Cash = "cash", Card = "card", Bank = "bank", Credit = "credit";
    public static readonly string[] All = { Cash, Card, Bank, Credit };
}

public class SalePayment
{
    public long Id { get; set; }
    public long SaleId { get; set; }
    public string Method { get; set; } = PaymentMethods.Cash;
    public long? AccountId { get; set; }
    public decimal Amount { get; set; }
    public string? Reference { get; set; }
}

public class HeldSale : Entity
{
    public string Label { get; set; } = "";
    public long UserId { get; set; }
    public long BranchId { get; set; }
    public string Payload { get; set; } = "{}";
}

/// <summary>Quotation, proforma invoice or delivery note.</summary>
public class SalesDocument : Entity
{
    public string Number { get; set; } = "";
    public string DocType { get; set; } = "quotation"; // quotation | proforma | delivery_note
    public long BranchId { get; set; }
    public long? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public long? ProjectId { get; set; }
    public DateOnly Date { get; set; }
    public DateOnly? ValidUntil { get; set; }
    public string Status { get; set; } = "open"; // open | converted | cancelled
    public string PriceMode { get; set; } = "retail";
    public bool PricesIncludeVat { get; set; }
    public decimal Subtotal { get; set; }
    public decimal DiscountTotal { get; set; }
    public decimal VatTotal { get; set; }
    public decimal Total { get; set; }
    public string? Notes { get; set; }
    public long? ConvertedSaleId { get; set; }
    public long? SourceSaleId { get; set; }
    public long? UserId { get; set; }
    public List<SalesDocumentLine> Lines { get; set; } = new();
}

public class SalesDocumentLine
{
    public long Id { get; set; }
    public long SalesDocumentId { get; set; }
    public long ProductId { get; set; }
    public string Description { get; set; } = "";
    public long UnitId { get; set; }
    public string UnitCode { get; set; } = "";
    public decimal Factor { get; set; } = 1;
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Discount { get; set; }
    public decimal VatRate { get; set; }
    public decimal NetAmount { get; set; }
    public decimal VatAmount { get; set; }
    public decimal LineTotal { get; set; }
}

/// <summary>Receipt from a customer or payment to a supplier outside a sale/purchase.</summary>
public class Payment : Entity
{
    public string Number { get; set; } = "";
    public string PartyType { get; set; } = "customer"; // customer | supplier
    public long PartyId { get; set; }
    public DateOnly Date { get; set; }
    public string Method { get; set; } = PaymentMethods.Cash;
    public long AccountId { get; set; }
    public decimal Amount { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public long BranchId { get; set; }
    public long? UserId { get; set; }
    public long? JournalEntryId { get; set; }
}

// ---------------------------------------------------------------- accounting

public static class AccountTypes
{
    public const string Asset = "asset", Liability = "liability", Equity = "equity", Income = "income", Expense = "expense";
    public static readonly string[] All = { Asset, Liability, Equity, Income, Expense };
    public static bool DebitNormal(string t) => t is Asset or Expense;
}

/// <summary>System account roles used by automatic posting.</summary>
public static class AccountRoles
{
    public const string Cash = "cash", Bank = "bank", Card = "card_clearing", Receivable = "receivable", Payable = "payable",
        Inventory = "inventory", VatInput = "vat_input", VatOutput = "vat_output", Sales = "sales", SalesReturns = "sales_returns",
        Cogs = "cogs", InventoryAdjust = "inventory_adjust", InventoryLoss = "inventory_loss", OpeningEquity = "opening_equity",
        RetainedEarnings = "retained_earnings", CashOverShort = "cash_over_short", Capital = "capital";
}

public class Account : Entity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? NameAr { get; set; }
    public string Type { get; set; } = AccountTypes.Asset;
    public string? SystemRole { get; set; }
    public bool IsCashOrBank { get; set; }
    public long? ParentId { get; set; }
    public bool IsSystem { get; set; }
    public bool Active { get; set; } = true;
}

public class JournalEntry : Entity
{
    public string Number { get; set; } = "";
    public DateOnly Date { get; set; }
    public string Description { get; set; } = "";
    public string SourceType { get; set; } = "manual";
    public long? SourceId { get; set; }
    public long? BranchId { get; set; }
    public long? UserId { get; set; }
    public long? ReversesEntryId { get; set; }
    public bool Reversed { get; set; }
    public List<JournalLine> Lines { get; set; } = new();
}

public class JournalLine
{
    public long Id { get; set; }
    public long JournalEntryId { get; set; }
    public JournalEntry? JournalEntry { get; set; }
    public long AccountId { get; set; }
    public Account? Account { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public long? CustomerId { get; set; }
    public long? SupplierId { get; set; }
    public string? Memo { get; set; }
}

public class Expense : Entity
{
    public string Number { get; set; } = "";
    public DateOnly Date { get; set; }
    public long ExpenseAccountId { get; set; }
    public Account? ExpenseAccount { get; set; }
    public long PaidFromAccountId { get; set; }
    public Account? PaidFromAccount { get; set; }
    public decimal Amount { get; set; }      // excl VAT
    public decimal VatAmount { get; set; }
    public long? SupplierId { get; set; }
    public string Description { get; set; } = "";
    public long BranchId { get; set; }
    public long? UserId { get; set; }
    public long? JournalEntryId { get; set; }
}

public class CashClosing : Entity
{
    public DateOnly Date { get; set; }
    public long BranchId { get; set; }
    public long CashAccountId { get; set; }
    public decimal OpeningBalance { get; set; }
    public decimal CashIn { get; set; }
    public decimal CashOut { get; set; }
    public decimal ExpectedBalance { get; set; }
    public decimal CountedBalance { get; set; }
    public decimal Difference { get; set; }
    public string? Notes { get; set; }
    public long? UserId { get; set; }
    public long? JournalEntryId { get; set; }
}

// ---------------------------------------------------------------- locker, backups, license

public class LockerDocument : Entity
{
    public string Title { get; set; } = "";
    public string Category { get; set; } = "other";
    public string? Tags { get; set; }
    public string? Notes { get; set; }
    public string FileName { get; set; } = "";
    public string StoredName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = "";
    public long? UserId { get; set; }
}

public class BackupRecord : Entity
{
    public string FileName { get; set; } = "";
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = "";
    public string Kind { get; set; } = "manual"; // manual | scheduled | pre_restore | pre_upgrade
    public string Status { get; set; } = "ok";
    public string? Message { get; set; }
    public string? SchemaVersion { get; set; }
    public long? UserId { get; set; }
}

public class LicenseActivation : Entity
{
    public string LicenseId { get; set; } = "";
    public string RawLicense { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public string InstallationId { get; set; } = "";
    public bool IsCurrent { get; set; }
    public long? UserId { get; set; }
}

/// <summary>Single-row table storing the latest observed time, signed with a local HMAC key.</summary>
public class ClockGuardState
{
    public int Id { get; set; }
    public DateTime LastSeenUtc { get; set; }
    public string Mac { get; set; } = "";
}
