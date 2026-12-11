using Microsoft.EntityFrameworkCore;
using Trustline.Shop.Models;
using Trustline.Audit;

namespace Trustline.Shop
{
    /// <summary>
    /// The shop's data access, shared by both applications.
    ///
    /// WHY A SEPARATE CONTEXT rather than adding these tables to
    /// TrustlineApp's existing one: the storefront in TrustlineWeb needs to
    /// read products, but has no business knowing that Identity, companies,
    /// SMS accounts or unit ledgers exist. A context scoped to the shop keeps
    /// that boundary honest, and means TrustlineWeb takes a dependency on the
    /// shop schema alone.
    ///
    /// Two contexts against one Postgres database is fine so long as they do
    /// not overlap - and these do not.
    ///
    /// MIGRATIONS ARE OWNED BY TrustlineApp. TrustlineWeb reads and writes
    /// rows but never alters schema. One owner avoids the situation where two
    /// projects generate conflicting migrations against the same tables.
    ///
    /// DEPLOYMENT NOTE: because both applications compile against these
    /// classes, a schema change means redeploying BOTH. Add a column here and
    /// TrustlineWeb will throw at runtime on its next query until it is
    /// rebuilt with the updated library. That is the coupling this
    /// arrangement buys in exchange for its simplicity.
    /// </summary>
    public class ShopDbContext : DbContext
    {
        private readonly IAuditIdentityProvider? _auditIdentity;
        public ShopDbContext(DbContextOptions<ShopDbContext> options, IAuditIdentityProvider? auditIdentity = null) : base(options)
        {
            _auditIdentity = auditIdentity;
        }

        public DbSet<Category> Categories => Set<Category>();
        public DbSet<Product> Products => Set<Product>();
        public DbSet<ProductImage> ProductImages => Set<ProductImage>();
        public DbSet<ContactSubmission> ContactSubmissions => Set<ContactSubmission>();
        public DbSet<Customer> Customers => Set<Customer>();
        public DbSet<Order> Orders => Set<Order>();
        public DbSet<OrderLine> OrderLines => Set<OrderLine>();
        public DbSet<OrderPayment> OrderPayments => Set<OrderPayment>();
        public DbSet<DocumentCounter> DocumentCounters => Set<DocumentCounter>();
        public DbSet<StockMovement> StockMovements => Set<StockMovement>();
        public DbSet<CompanyAuditLog> CompanyAuditLogs => Set<CompanyAuditLog>();

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            // Table names are set explicitly rather than left to convention,
            // because "Products" and "Categories" are generic enough that a
            // future module could plausibly want them. Prefixing makes the
            // ownership obvious in the database itself.
            builder.Entity<Category>().ToTable("ShopCategories");
            builder.Entity<Product>().ToTable("ShopProducts");
            builder.Entity<ProductImage>().ToTable("ShopProductImages");
            builder.Entity<ContactSubmission>().ToTable("ContactSubmissions");

            // Newest first is the only way this is ever read.
            builder.Entity<ContactSubmission>()
                .HasIndex(s => s.CreatedAtUtc);

            // Slugs are unique PER COMPANY, not globally - two tenants can
            // both have a "networking" category without one blocking the
            // other. This is why the constraint is composite even while only
            // one company sells.
            builder.Entity<Category>()
                .HasIndex(c => new { c.CompanyId, c.Slug })
                .IsUnique();

            builder.Entity<Product>()
                .HasIndex(p => new { p.CompanyId, p.Slug })
                .IsUnique();

            // The storefront's main query: a company's active products,
            // newest first.
            builder.Entity<Product>()
                .HasIndex(p => new { p.CompanyId, p.IsActive, p.CreatedAtUtc });

            // Removing a category leaves its products in place, merely
            // uncategorised. Cascade would mean a tidy-up of the category
            // list silently deleting stock records - recoverable only from
            // a backup.
            builder.Entity<Product>()
                .HasOne(p => p.Category)
                .WithMany(c => c.Products)
                .HasForeignKey(p => p.CategoryId)
                .OnDelete(DeleteBehavior.SetNull);

            // Images have no meaning without their product, so these do
            // cascade.
            builder.Entity<ProductImage>()
                .HasOne(i => i.Product)
                .WithMany(p => p.Images)
                .HasForeignKey(i => i.ProductId)
                .OnDelete(DeleteBehavior.Cascade);

            // ================= Sales =================

            builder.Entity<Customer>().ToTable("ShopCustomers");
            builder.Entity<Order>().ToTable("ShopOrders");
            builder.Entity<OrderLine>().ToTable("ShopOrderLines");
            builder.Entity<OrderPayment>().ToTable("ShopOrderPayments");
            builder.Entity<DocumentCounter>().ToTable("ShopDocumentCounters");

            builder.Entity<Customer>()
                .HasIndex(c => new { c.CompanyId, c.Email });

            builder.Entity<Order>()
                .HasOne(o => o.Customer)
                .WithMany(c => c.Orders)
                .HasForeignKey(o => o.CustomerId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<Order>()
                .HasIndex(o => new { o.CompanyId, o.CreatedAtUtc });

            // Document numbers are unique where present. Filtered because most
            // orders have some of these null - a draft has no invoice number,
            // and an unpaid order has no receipt number.
            builder.Entity<Order>()
                .HasIndex(o => o.QuotationNumber)
                .IsUnique()
                .HasFilter("\"QuotationNumber\" IS NOT NULL");

            builder.Entity<Order>()
                .HasIndex(o => o.InvoiceNumber)
                .IsUnique()
                .HasFilter("\"InvoiceNumber\" IS NOT NULL");

            builder.Entity<OrderLine>()
                .HasOne(l => l.Order)
                .WithMany(o => o.Lines)
                .HasForeignKey(l => l.OrderId)
                .OnDelete(DeleteBehavior.Cascade);

            // A product can be deleted without destroying the order lines that
            // reference it - the line carries its own description and price, so
            // it remains a complete record on its own.
            builder.Entity<OrderLine>()
                .HasOne(l => l.Product)
                .WithMany()
                .HasForeignKey(l => l.ProductId)
                .OnDelete(DeleteBehavior.SetNull);

            builder.Entity<OrderPayment>()
                .HasOne(p => p.Order)
                .WithMany(o => o.Payments)
                .HasForeignKey(p => p.OrderId)
                .OnDelete(DeleteBehavior.Restrict); // payment records are never cascade-deleted

            // THE CONSTRAINT THAT MAKES NUMBERING SAFE. Two concurrent callers
            // creating the first counter of a year cannot both succeed - one
            // gets a violation and retries, rather than two rows existing and
            // issuing duplicate numbers.
            builder.Entity<DocumentCounter>()
                .HasIndex(d => new { d.CompanyId, d.Type, d.Year })
                .IsUnique();

            builder.Entity<StockMovement>().ToTable("ShopStockMovements");

            builder.Entity<StockMovement>()
                .HasOne(m => m.Product)
                .WithMany()
                .HasForeignKey(m => m.ProductId)
                .OnDelete(DeleteBehavior.Cascade);

            // "This product, newest first" - the only way a movement history
            // is ever read.
            builder.Entity<StockMovement>()
                .HasIndex(m => new { m.ProductId, m.CreatedAtUtc });

            builder.Entity<StockMovement>()
                .HasIndex(m => new { m.CompanyId, m.CreatedAtUtc });

            // Self-references for the cancel-and-reissue chain. No cascade in
            // either direction - deleting one order must never take its
            // replacement or its predecessor with it.
            builder.Entity<Order>()
                .HasIndex(o => o.SupersededByOrderId);

            builder.Entity<Order>()
                .HasIndex(o => o.SupersedesOrderId);

            builder.Entity<CompanyAuditLog>().ToTable("CompanyAuditLogs", table => table.ExcludeFromMigrations());
        }

        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            var pending = AuditChangeRecorder.Capture(this, _auditIdentity);
            var saved = base.SaveChanges(acceptAllChangesOnSuccess);
            if (pending.Count == 0 || !acceptAllChangesOnSuccess) return saved;
            AuditChangeRecorder.FillGeneratedIds(pending);
            return saved + base.SaveChanges(acceptAllChangesOnSuccess);
        }

        public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            var pending = AuditChangeRecorder.Capture(this, _auditIdentity);
            var saved = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            if (pending.Count == 0 || !acceptAllChangesOnSuccess) return saved;
            AuditChangeRecorder.FillGeneratedIds(pending);
            return saved + await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }
    }
}
