using Microsoft.EntityFrameworkCore;
using SmartBusinessHub.Api.Domain;

namespace SmartBusinessHub.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<CompanySettings> CompanySettings => Set<CompanySettings>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<DocumentSequence> DocumentSequences => Set<DocumentSequence>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<UserSession> UserSessions => Set<UserSession>();
    public DbSet<RegisteredDevice> Devices => Set<RegisteredDevice>();
    public DbSet<LoginHistory> LoginHistory => Set<LoginHistory>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Unit> Units => Set<Unit>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Brand> Brands => Set<Brand>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductBarcode> ProductBarcodes => Set<ProductBarcode>();
    public DbSet<ProductOption> ProductOptions => Set<ProductOption>();
    public DbSet<ProductUnit> ProductUnits => Set<ProductUnit>();
    public DbSet<ProductPriceHistory> ProductPriceHistory => Set<ProductPriceHistory>();
    public DbSet<MasterProduct> MasterProducts => Set<MasterProduct>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<CustomerProject> CustomerProjects => Set<CustomerProject>();
    public DbSet<CustomerPrice> CustomerPrices => Set<CustomerPrice>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<Batch> Batches => Set<Batch>();
    public DbSet<StockBalance> StockBalances => Set<StockBalance>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<StockTransfer> StockTransfers => Set<StockTransfer>();
    public DbSet<StockCount> StockCounts => Set<StockCount>();
    public DbSet<StockCountLine> StockCountLines => Set<StockCountLine>();
    public DbSet<Purchase> Purchases => Set<Purchase>();
    public DbSet<PurchaseLine> PurchaseLines => Set<PurchaseLine>();
    public DbSet<Attachment> Attachments => Set<Attachment>();
    public DbSet<Sale> Sales => Set<Sale>();
    public DbSet<SaleLine> SaleLines => Set<SaleLine>();
    public DbSet<SalePayment> SalePayments => Set<SalePayment>();
    public DbSet<HeldSale> HeldSales => Set<HeldSale>();
    public DbSet<SalesDocument> SalesDocuments => Set<SalesDocument>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<JournalEntry> JournalEntries => Set<JournalEntry>();
    public DbSet<JournalLine> JournalLines => Set<JournalLine>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<CashClosing> CashClosings => Set<CashClosing>();
    public DbSet<LockerDocument> LockerDocuments => Set<LockerDocument>();
    public DbSet<BackupRecord> Backups => Set<BackupRecord>();
    public DbSet<LicenseActivation> LicenseActivations => Set<LicenseActivation>();
    public DbSet<ClockGuardState> ClockGuard => Set<ClockGuardState>();

    protected override void ConfigureConventions(ModelConfigurationBuilder b)
    {
        b.Properties<decimal>().HavePrecision(18, 4);
        b.Properties<string>().HaveMaxLength(500);
    }

    protected override void OnModelCreating(ModelBuilder m)
    {
        // Money columns use 2 decimals; quantities, factors, rates and unit costs keep 4.
        foreach (var et in m.Model.GetEntityTypes())
            foreach (var p in et.GetProperties().Where(p => (p.ClrType == typeof(decimal) || p.ClrType == typeof(decimal?)) && IsMoney(p.Name)))
                p.SetScale(2);

        m.Entity<CompanySettings>().Property(x => x.Version).IsRowVersion();
        m.Entity<CompanySettings>().Property(x => x.InvoiceFooter).HasMaxLength(2000);
        m.Entity<CompanySettings>().Property(x => x.InvoiceFooterAr).HasMaxLength(2000);
        m.Entity<Branch>().HasIndex(x => x.Code).IsUnique();
        m.Entity<Warehouse>().HasIndex(x => x.Code).IsUnique();
        m.Entity<DocumentSequence>().HasIndex(x => x.DocType).IsUnique();

        m.Entity<Role>().HasIndex(x => x.Name).IsUnique();
        m.Entity<AppUser>().HasIndex(x => x.Username).IsUnique();
        m.Entity<UserSession>().HasIndex(x => x.TokenHash).IsUnique();
        m.Entity<RegisteredDevice>().HasIndex(x => x.DeviceId).IsUnique();
        m.Entity<AuditLog>().Property(x => x.Details).HasMaxLength(8000);
        m.Entity<AuditLog>().HasIndex(x => x.CreatedAt);
        m.Entity<LoginHistory>().HasIndex(x => x.CreatedAt);

        m.Entity<Unit>().HasIndex(x => x.Code).IsUnique();
        m.Entity<Product>().HasIndex(x => x.Sku).IsUnique();
        m.Entity<Product>().Property(x => x.Version).IsRowVersion();
        m.Entity<Product>().Property(x => x.Description).HasMaxLength(4000);
        m.Entity<Product>().Property(x => x.SearchText).HasMaxLength(2000);
        m.Entity<Product>().HasIndex(x => x.SearchText);
        m.Entity<Product>().HasOne(x => x.BaseUnit).WithMany().HasForeignKey(x => x.BaseUnitId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<Product>().HasMany(x => x.Barcodes).WithOne().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        m.Entity<Product>().HasMany(x => x.Units).WithOne().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        m.Entity<ProductBarcode>().HasIndex(x => x.Barcode).IsUnique();
        m.Entity<Product>().HasMany(x => x.Options).WithOne().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        m.Entity<Product>().Property(x => x.TrackStock).HasDefaultValue(true).HasSentinel(true);
        m.Entity<ProductOption>().HasIndex(x => x.ProductId);
        m.Entity<ProductOption>().Property(x => x.Kind).HasMaxLength(10);
        m.Entity<ProductOption>().Property(x => x.Name).HasMaxLength(100);
        m.Entity<ProductOption>().Property(x => x.NameAr).HasMaxLength(100);
        m.Entity<CompanySettings>().Property(x => x.PosMode).HasMaxLength(20).HasDefaultValue("retail");
        m.Entity<Sale>().Property(x => x.OrderType).HasMaxLength(20);
        m.Entity<SaleLine>().Property(x => x.OptionsText).HasMaxLength(500);
        m.Entity<SaleLine>().Property(x => x.Note).HasMaxLength(300);
        m.Entity<ProductUnit>().HasIndex(x => new { x.ProductId, x.UnitId }).IsUnique();
        m.Entity<ProductPriceHistory>().HasIndex(x => x.ProductId);
        m.Entity<MasterProduct>().HasIndex(x => x.Barcode);
        m.Entity<MasterProduct>().Property(x => x.Description).HasMaxLength(4000);

        m.Entity<Customer>().HasIndex(x => x.Code).IsUnique();
        m.Entity<Supplier>().HasIndex(x => x.Code).IsUnique();
        m.Entity<CustomerPrice>().HasIndex(x => new { x.CustomerId, x.ProductId }).IsUnique();

        m.Entity<Batch>().HasIndex(x => new { x.ProductId, x.BatchNo }).IsUnique();
        m.Entity<StockBalance>().HasIndex(x => new { x.ProductId, x.WarehouseId, x.BatchKey }).IsUnique();
        m.Entity<StockMovement>().HasIndex(x => new { x.ProductId, x.CreatedAt });
        m.Entity<StockMovement>().HasIndex(x => new { x.RefType, x.RefId });
        m.Entity<StockTransfer>().HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.StockTransferId);
        m.Entity<StockCount>().HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.StockCountId);

        m.Entity<Purchase>().HasIndex(x => x.Number).IsUnique();
        m.Entity<Purchase>().HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.PurchaseId);
        m.Entity<Attachment>().HasIndex(x => new { x.OwnerType, x.OwnerId });

        m.Entity<Sale>().HasIndex(x => x.Number).IsUnique();
        m.Entity<Sale>().HasIndex(x => x.IssuedAt);
        m.Entity<Sale>().HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.SaleId);
        m.Entity<Sale>().HasMany(x => x.Payments).WithOne().HasForeignKey(x => x.SaleId);
        m.Entity<Sale>().HasOne(x => x.Cashier).WithMany().HasForeignKey(x => x.CashierId);
        m.Entity<Sale>().Property(x => x.QrCode).HasMaxLength(2000);
        m.Entity<HeldSale>().Property(x => x.Payload).HasColumnType("jsonb");
        m.Entity<SalesDocument>().HasIndex(x => x.Number).IsUnique();
        m.Entity<SalesDocument>().HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.SalesDocumentId);
        m.Entity<Payment>().HasIndex(x => x.Number).IsUnique();

        m.Entity<Account>().HasIndex(x => x.Code).IsUnique();
        m.Entity<Account>().HasIndex(x => x.SystemRole).IsUnique().HasFilter("system_role IS NOT NULL");
        m.Entity<JournalEntry>().HasIndex(x => x.Number).IsUnique();
        m.Entity<JournalEntry>().HasIndex(x => x.Date);
        m.Entity<JournalEntry>().HasMany(x => x.Lines).WithOne(x => x.JournalEntry).HasForeignKey(x => x.JournalEntryId);
        m.Entity<JournalLine>().HasIndex(x => new { x.AccountId });
        m.Entity<JournalLine>().HasIndex(x => x.CustomerId);
        m.Entity<JournalLine>().HasIndex(x => x.SupplierId);
        m.Entity<JournalLine>().ToTable(t => t.HasCheckConstraint("ck_journal_line_sides",
            "(debit >= 0 AND credit >= 0) AND (debit = 0 OR credit = 0)"));
        m.Entity<Expense>().HasIndex(x => x.Number).IsUnique();
        m.Entity<CashClosing>().HasIndex(x => new { x.Date, x.BranchId, x.CashAccountId }).IsUnique();

        m.Entity<LockerDocument>().Property(x => x.Notes).HasMaxLength(4000);
        m.Entity<BackupRecord>().Property(x => x.Message).HasMaxLength(4000);
        m.Entity<LicenseActivation>().Property(x => x.RawLicense).HasMaxLength(20000);
        m.Entity<ClockGuardState>().Property(x => x.Id).ValueGeneratedNever();
    }

    private static bool IsMoney(string name)
    {
        if (name is "UnitCost" or "AverageCost") return false;
        return name.EndsWith("Price") || name.EndsWith("Amount") || name.EndsWith("Total")
            || name is "Debit" or "Credit" or "CreditLimit" or "Discount" or "Subtotal" or "OldValue" or "NewValue"
                or "OpeningBalance" or "CashIn" or "CashOut" or "ExpectedBalance" or "CountedBalance" or "Difference" or "PurchasePrice";
    }
}
