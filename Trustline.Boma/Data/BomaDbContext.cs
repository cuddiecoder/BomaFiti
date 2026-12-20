using Microsoft.EntityFrameworkCore;
using Trustline.Boma.Models;
using Trustline.Audit;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Trustline.Boma.Data
{
    public class BomaDbContext : DbContext
    {
        private readonly IAuditIdentityProvider? _auditIdentity;
        private readonly IPropertyAccessScope? _propertyScope;
        public BomaDbContext(DbContextOptions<BomaDbContext> options, IAuditIdentityProvider? auditIdentity = null, IPropertyAccessScope? propertyScope = null) : base(options)
        {
            _auditIdentity = auditIdentity;
            _propertyScope = propertyScope;
        }

        private bool PropertyScopeRestricted => _propertyScope?.IsRestricted ?? false;
        private int[] AccessiblePropertyIds => _propertyScope?.PropertyIds ?? Array.Empty<int>();

        public DbSet<Property> Properties => Set<Property>();
        public DbSet<PropertyBlock> PropertyBlocks => Set<PropertyBlock>();
        public DbSet<PropertyImage> PropertyImages => Set<PropertyImage>();
        public DbSet<MaintenanceRequest> MaintenanceRequests => Set<MaintenanceRequest>();
        public DbSet<PropertyExpense> PropertyExpenses => Set<PropertyExpense>();
        public DbSet<UnitType> UnitTypes => Set<UnitType>();
        public DbSet<Unit> Units => Set<Unit>();
        public DbSet<ChargeType> ChargeTypes => Set<ChargeType>();
        public DbSet<ChargeTypeAssignment> ChargeTypeAssignments => Set<ChargeTypeAssignment>();
        public DbSet<WaterRateSetting> WaterRateSettings => Set<WaterRateSetting>();
        public DbSet<Tenant> Tenants => Set<Tenant>();
        public DbSet<Lease> Leases => Set<Lease>();
        public DbSet<Deposit> Deposits => Set<Deposit>();
        public DbSet<DepositDeduction> DepositDeductions => Set<DepositDeduction>();
        public DbSet<DepositRefund> DepositRefunds => Set<DepositRefund>();
        public DbSet<LeaseCharge> LeaseCharges => Set<LeaseCharge>();
        public DbSet<WaterMeterReading> WaterMeterReadings => Set<WaterMeterReading>();
        public DbSet<WaterBill> WaterBills => Set<WaterBill>();
        public DbSet<BomaWaterBillNotice> WaterBillNotices => Set<BomaWaterBillNotice>();
        public DbSet<Invoice> Invoices => Set<Invoice>();
        public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();
        public DbSet<BomaCompanySettings> CompanySettings => Set<BomaCompanySettings>();
        public DbSet<BomaBillingRun> BillingRuns => Set<BomaBillingRun>();
        public DbSet<BomaInvoiceNotice> InvoiceNotices => Set<BomaInvoiceNotice>();
        public DbSet<Payment> Payments => Set<Payment>();
        public DbSet<PaymentAllocation> PaymentAllocations => Set<PaymentAllocation>();
        public DbSet<BomaPaymentReceiptNotice> PaymentReceiptNotices => Set<BomaPaymentReceiptNotice>();
        public DbSet<WaterMeterReadingAudit> WaterMeterReadingAudits => Set<WaterMeterReadingAudit>();
        public DbSet<BomaReminderLog> ReminderLogs => Set<BomaReminderLog>();
        public DbSet<CompanyAuditLog> CompanyAuditLogs => Set<CompanyAuditLog>();
        public DbSet<UserPropertyAccess> UserPropertyAccess => Set<UserPropertyAccess>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<UserPropertyAccess>().HasKey(x => new { x.UserId, x.PropertyId });

            // One request scope applies consistently to every property-owned record.
            modelBuilder.Entity<Property>().HasQueryFilter(x => !PropertyScopeRestricted || AccessiblePropertyIds.Contains(x.Id));
            modelBuilder.Entity<PropertyBlock>().HasQueryFilter(x => !PropertyScopeRestricted || AccessiblePropertyIds.Contains(x.PropertyId));
            modelBuilder.Entity<PropertyImage>().HasQueryFilter(x => !PropertyScopeRestricted || AccessiblePropertyIds.Contains(x.PropertyId));
            modelBuilder.Entity<MaintenanceRequest>().HasQueryFilter(x => !PropertyScopeRestricted || AccessiblePropertyIds.Contains(x.PropertyId));
            modelBuilder.Entity<PropertyExpense>().HasQueryFilter(x => !PropertyScopeRestricted || AccessiblePropertyIds.Contains(x.PropertyId));
            modelBuilder.Entity<Unit>().HasQueryFilter(x => !PropertyScopeRestricted || AccessiblePropertyIds.Contains(x.PropertyId));
            modelBuilder.Entity<UnitType>().HasQueryFilter(x => !PropertyScopeRestricted || Units.Any(u => u.UnitTypeId == x.Id && AccessiblePropertyIds.Contains(u.PropertyId)));
            modelBuilder.Entity<Tenant>().HasQueryFilter(x => !PropertyScopeRestricted || Leases.Any(l => l.TenantId == x.Id && AccessiblePropertyIds.Contains(l.Unit.PropertyId)));
            modelBuilder.Entity<Lease>().HasQueryFilter(x => !PropertyScopeRestricted || AccessiblePropertyIds.Contains(x.Unit.PropertyId));
            modelBuilder.Entity<Deposit>().HasQueryFilter(x => !PropertyScopeRestricted || AccessiblePropertyIds.Contains(x.Lease.Unit.PropertyId));
            modelBuilder.Entity<DepositDeduction>().HasQueryFilter(x => !PropertyScopeRestricted || AccessiblePropertyIds.Contains(x.Deposit.Lease.Unit.PropertyId));
            modelBuilder.Entity<DepositRefund>().HasQueryFilter(x => !PropertyScopeRestricted || AccessiblePropertyIds.Contains(x.Deposit.Lease.Unit.PropertyId));
            modelBuilder.Entity<Invoice>().HasQueryFilter(x => !PropertyScopeRestricted || AccessiblePropertyIds.Contains(x.Lease.Unit.PropertyId));
            modelBuilder.Entity<InvoiceLine>().HasQueryFilter(x => !PropertyScopeRestricted || AccessiblePropertyIds.Contains(x.Invoice.Lease.Unit.PropertyId));
            modelBuilder.Entity<LeaseCharge>().HasQueryFilter(x => !PropertyScopeRestricted || AccessiblePropertyIds.Contains(x.Lease.Unit.PropertyId));
            modelBuilder.Entity<WaterMeterReading>().HasQueryFilter(x => !PropertyScopeRestricted || AccessiblePropertyIds.Contains(x.Unit.PropertyId));
            modelBuilder.Entity<WaterMeterReadingAudit>().HasQueryFilter(x => !PropertyScopeRestricted || AccessiblePropertyIds.Contains(x.Reading.Unit.PropertyId));
            modelBuilder.Entity<WaterBill>().HasQueryFilter(x => !PropertyScopeRestricted || AccessiblePropertyIds.Contains(x.Lease.Unit.PropertyId));
            modelBuilder.Entity<BomaWaterBillNotice>().HasQueryFilter(x => !PropertyScopeRestricted || AccessiblePropertyIds.Contains(x.WaterBill.Lease.Unit.PropertyId));
            modelBuilder.Entity<BomaInvoiceNotice>().HasQueryFilter(x => !PropertyScopeRestricted || AccessiblePropertyIds.Contains(x.Invoice.Lease.Unit.PropertyId));
            modelBuilder.Entity<WaterRateSetting>().HasQueryFilter(x => !PropertyScopeRestricted || x.PropertyId == null || AccessiblePropertyIds.Contains(x.PropertyId.Value));
            modelBuilder.Entity<ChargeTypeAssignment>().HasQueryFilter(x => !PropertyScopeRestricted || x.AppliesCompanyWide
                || (x.PropertyId.HasValue && AccessiblePropertyIds.Contains(x.PropertyId.Value))
                || (x.UnitId.HasValue && Units.Any(u => u.Id == x.UnitId.Value && AccessiblePropertyIds.Contains(u.PropertyId)))
                || (x.BlockId.HasValue && PropertyBlocks.Any(b => b.Id == x.BlockId.Value && AccessiblePropertyIds.Contains(b.PropertyId)))
                || (x.LeaseId.HasValue && Leases.Any(l => l.Id == x.LeaseId.Value && AccessiblePropertyIds.Contains(l.Unit.PropertyId))));
            modelBuilder.Entity<Payment>().HasQueryFilter(x => !PropertyScopeRestricted
                || (x.LeaseId.HasValue && AccessiblePropertyIds.Contains(x.Lease!.Unit.PropertyId))
                || PaymentAllocations.Any(a => a.PaymentId == x.Id &&
                    ((a.InvoiceId.HasValue && Invoices.Any(i => i.Id == a.InvoiceId.Value && AccessiblePropertyIds.Contains(i.Lease.Unit.PropertyId)))
                    || (a.WaterBillId.HasValue && WaterBills.Any(w => w.Id == a.WaterBillId.Value && AccessiblePropertyIds.Contains(w.Lease.Unit.PropertyId))))));
            modelBuilder.Entity<PaymentAllocation>().HasQueryFilter(x => !PropertyScopeRestricted
                || (x.InvoiceId.HasValue && AccessiblePropertyIds.Contains(x.Invoice!.Lease.Unit.PropertyId))
                || (x.WaterBillId.HasValue && AccessiblePropertyIds.Contains(x.WaterBill!.Lease.Unit.PropertyId)));
            modelBuilder.Entity<BomaPaymentReceiptNotice>().HasQueryFilter(x => !PropertyScopeRestricted
                || (x.Payment.LeaseId.HasValue && AccessiblePropertyIds.Contains(x.Payment.Lease!.Unit.PropertyId))
                || PaymentAllocations.Any(a => a.PaymentId == x.PaymentId &&
                    ((a.InvoiceId.HasValue && Invoices.Any(i => i.Id == a.InvoiceId.Value && AccessiblePropertyIds.Contains(i.Lease.Unit.PropertyId)))
                    || (a.WaterBillId.HasValue && WaterBills.Any(w => w.Id == a.WaterBillId.Value && AccessiblePropertyIds.Contains(w.Lease.Unit.PropertyId))))));
            modelBuilder.Entity<BomaReminderLog>().HasQueryFilter(x => !PropertyScopeRestricted || AccessiblePropertyIds.Contains(x.PropertyId));
            modelBuilder.Entity<BomaBillingRun>().HasQueryFilter(x => !PropertyScopeRestricted);
            modelBuilder.Entity<CompanyAuditLog>().HasQueryFilter(x => !PropertyScopeRestricted);

            modelBuilder.Entity<Unit>()
                .HasOne(u => u.Property)
                .WithMany(p => p.Units)
                .HasForeignKey(u => u.PropertyId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<PropertyBlock>().HasIndex(x => new { x.PropertyId, x.Name }).IsUnique();
            modelBuilder.Entity<PropertyBlock>().HasOne(x => x.Property).WithMany(x => x.Blocks)
                .HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<PropertyImage>().HasIndex(x => new { x.PropertyId, x.CreatedAtUtc });
            modelBuilder.Entity<PropertyImage>().HasOne(x => x.Property).WithMany(x => x.Images)
                .HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<MaintenanceRequest>().HasIndex(x => new { x.CompanyId, x.Status, x.CreatedAtUtc });
            modelBuilder.Entity<MaintenanceRequest>().HasOne(x => x.Property).WithMany().HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<MaintenanceRequest>().HasOne(x => x.Unit).WithMany().HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<PropertyExpense>().HasIndex(x => new { x.CompanyId, x.ExpenseDate, x.Status });
            modelBuilder.Entity<PropertyExpense>().HasOne(x => x.Property).WithMany().HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<PropertyExpense>().HasOne(x => x.Block).WithMany().HasForeignKey(x => x.BlockId).OnDelete(DeleteBehavior.SetNull);
            modelBuilder.Entity<Unit>().HasOne(x => x.Block).WithMany(x => x.Units)
                .HasForeignKey(x => x.BlockId).OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<Unit>()
                .HasOne(u => u.UnitType)
                .WithMany(t => t.Units)
                .HasForeignKey(u => u.UnitTypeId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Property>()
                .HasIndex(p => p.CompanyId);

            modelBuilder.Entity<UnitType>()
                .HasIndex(t => t.CompanyId);

            modelBuilder.Entity<ChargeTypeAssignment>()
                .HasOne(a => a.ChargeType)
                .WithMany(t => t.Assignments)
                .HasForeignKey(a => a.ChargeTypeId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<ChargeTypeAssignment>()
                .HasOne(a => a.Property)
                .WithMany()
                .HasForeignKey(a => a.PropertyId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<ChargeTypeAssignment>()
                .HasOne(a => a.Unit)
                .WithMany()
                .HasForeignKey(a => a.UnitId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<ChargeTypeAssignment>().HasOne(a => a.Block).WithMany()
                .HasForeignKey(a => a.BlockId).OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<ChargeTypeAssignment>()
                .HasOne(a => a.Lease)
                .WithMany()
                .HasForeignKey(a => a.LeaseId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<ChargeTypeAssignment>().HasIndex(x => new { x.ChargeTypeId, x.PropertyId }).IsUnique()
                .HasFilter("\"IsActive\" = TRUE AND \"PropertyId\" IS NOT NULL");
            modelBuilder.Entity<ChargeTypeAssignment>().HasIndex(x => new { x.ChargeTypeId, x.BlockId }).IsUnique()
                .HasFilter("\"IsActive\" = TRUE AND \"BlockId\" IS NOT NULL");
            modelBuilder.Entity<ChargeTypeAssignment>().HasIndex(x => new { x.ChargeTypeId, x.UnitId }).IsUnique()
                .HasFilter("\"IsActive\" = TRUE AND \"UnitId\" IS NOT NULL");
            modelBuilder.Entity<ChargeTypeAssignment>().HasIndex(x => new { x.ChargeTypeId, x.LeaseId }).IsUnique()
                .HasFilter("\"IsActive\" = TRUE AND \"LeaseId\" IS NOT NULL");
            modelBuilder.Entity<ChargeTypeAssignment>().HasIndex(x => x.ChargeTypeId).IsUnique()
                .HasFilter("\"IsActive\" = TRUE AND \"AppliesCompanyWide\" = TRUE");

            modelBuilder.Entity<ChargeType>()
                .HasIndex(t => t.CompanyId);

            modelBuilder.Entity<WaterRateSetting>()
                .HasIndex(w => w.CompanyId);

            modelBuilder.Entity<Lease>()
                .HasOne(l => l.Unit)
                .WithMany()
                .HasForeignKey(l => l.UnitId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Lease>()
                .HasOne(l => l.Tenant)
                .WithMany()
                .HasForeignKey(l => l.TenantId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Deposit>()
                .HasOne(d => d.Lease)
                .WithOne(l => l.Deposit)
                .HasForeignKey<Deposit>(d => d.LeaseId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<DepositDeduction>()
                .HasOne(dd => dd.Deposit)
                .WithMany(d => d.Deductions)
                .HasForeignKey(dd => dd.DepositId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<DepositRefund>()
                .HasOne(r => r.Deposit)
                .WithOne(d => d.Refund)
                .HasForeignKey<DepositRefund>(r => r.DepositId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Tenant>()
                .HasIndex(t => t.CompanyId);

            modelBuilder.Entity<LeaseCharge>()
                .HasOne(c => c.Lease)
                .WithMany()
                .HasForeignKey(c => c.LeaseId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<LeaseCharge>()
                .HasOne(c => c.ChargeType)
                .WithMany()
                .HasForeignKey(c => c.ChargeTypeId)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<LeaseCharge>()
                .HasOne(c => c.Invoice).WithMany().HasForeignKey(c => c.InvoiceId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<LeaseCharge>()
                .HasIndex(c => new { c.LeaseId, c.Status });

            modelBuilder.Entity<WaterMeterReading>()
                .HasOne(r => r.Unit)
                .WithMany()
                .HasForeignKey(r => r.UnitId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<WaterMeterReading>()
                .HasOne(r => r.Invoice).WithMany().HasForeignKey(r => r.InvoiceId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<WaterMeterReading>()
                .HasIndex(r => new { r.UnitId, r.ReadingDate });
            modelBuilder.Entity<WaterMeterReading>()
                .HasIndex(r => new { r.UnitId, r.MonthStart }).IsUnique()
                .HasFilter("\"MonthStart\" IS NOT NULL");
            modelBuilder.Entity<WaterRateSetting>()
                .HasOne(w => w.Property).WithMany().HasForeignKey(w => w.PropertyId)
                .OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<WaterMeterReadingAudit>()
                .HasOne(a => a.Reading).WithMany(r => r.AuditEntries).HasForeignKey(a => a.ReadingId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<BomaReminderLog>().HasIndex(l => new { l.CompanyId, l.SentAtUtc });

            modelBuilder.Entity<Invoice>()
                .HasOne(i => i.Lease).WithMany().HasForeignKey(i => i.LeaseId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Invoice>()
                .HasIndex(i => new { i.CompanyId, i.InvoiceNumber }).IsUnique();

            modelBuilder.Entity<Invoice>()
                .HasIndex(i => new { i.CompanyId, i.Status, i.DueDate });

            // One live invoice per lease per period. A voided invoice doesn't count, so a
            // voided period can be billed again. Void = 3 (see InvoiceStatus).
            modelBuilder.Entity<Invoice>()
                .HasIndex(i => new { i.LeaseId, i.PeriodStart })
                .IsUnique()
                .HasFilter("\"Status\" <> 3");

            modelBuilder.Entity<InvoiceLine>()
                .HasOne(l => l.Invoice).WithMany(i => i.Lines).HasForeignKey(l => l.InvoiceId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<BomaCompanySettings>().HasIndex(s => s.CompanyId).IsUnique();

            modelBuilder.Entity<BomaBillingRun>()
                .HasIndex(r => new { r.CompanyId, r.PeriodStart })
                .IsUnique();

            modelBuilder.Entity<BomaInvoiceNotice>()
                .HasOne(n => n.Invoice)
                .WithMany()
                .HasForeignKey(n => n.InvoiceId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<BomaInvoiceNotice>()
                .HasIndex(n => new { n.InvoiceId, n.Channel })
                .IsUnique();
            modelBuilder.Entity<Payment>()
                .HasOne(p => p.Lease).WithMany().HasForeignKey(p => p.LeaseId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Payment>().HasIndex(p => new { p.CompanyId, p.ReceiptNumber }).IsUnique();

            // The same bank or M-Pesa transaction can never be recorded twice.
            modelBuilder.Entity<Payment>()
                .HasIndex(p => new { p.CompanyId, p.ExternalReference })
                .IsUnique()
                .HasFilter("\"ExternalReference\" IS NOT NULL");

            modelBuilder.Entity<Payment>().HasIndex(p => new { p.CompanyId, p.ReceivedDate });
            modelBuilder.Entity<Payment>().HasIndex(p => new { p.CompanyId, p.LeaseId });

            modelBuilder.Entity<BomaPaymentReceiptNotice>()
                .HasOne(n => n.Payment).WithMany().HasForeignKey(n => n.PaymentId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<BomaPaymentReceiptNotice>()
                .HasIndex(n => new { n.PaymentId, n.Channel }).IsUnique();
            modelBuilder.Entity<BomaPaymentReceiptNotice>()
                .HasIndex(n => new { n.CompanyId, n.CreatedAtUtc });

            modelBuilder.Entity<PaymentAllocation>()
                .HasOne(a => a.Payment).WithMany(p => p.Allocations).HasForeignKey(a => a.PaymentId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<PaymentAllocation>()
                .HasOne(a => a.Invoice).WithMany().HasForeignKey(a => a.InvoiceId).IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<PaymentAllocation>()
                .HasOne(a => a.WaterBill).WithMany(b => b.Allocations).HasForeignKey(a => a.WaterBillId).IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<PaymentAllocation>().HasIndex(a => a.InvoiceId);
            modelBuilder.Entity<PaymentAllocation>().HasIndex(a => new { a.PaymentId, a.InvoiceId, a.Type }).IsUnique();
            modelBuilder.Entity<PaymentAllocation>().HasIndex(a => new { a.PaymentId, a.WaterBillId }).IsUnique();
            modelBuilder.Entity<PaymentAllocation>().ToTable(t => t.HasCheckConstraint("CK_PaymentAllocations_OneTarget", "(\"InvoiceId\" IS NOT NULL AND \"WaterBillId\" IS NULL) OR (\"InvoiceId\" IS NULL AND \"WaterBillId\" IS NOT NULL)"));

            modelBuilder.Entity<WaterBill>().HasIndex(b => b.ReadingId).IsUnique();
            modelBuilder.Entity<WaterBill>().HasIndex(b => new { b.CompanyId, b.UsageMonth });
            modelBuilder.Entity<WaterBill>().HasOne(b => b.Reading).WithOne(r => r.WaterBill)
                .HasForeignKey<WaterBill>(b => b.ReadingId).OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<WaterBill>().HasOne(b => b.Lease).WithMany().HasForeignKey(b => b.LeaseId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<BomaWaterBillNotice>().HasOne(n => n.WaterBill).WithMany().HasForeignKey(n => n.WaterBillId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<BomaWaterBillNotice>().HasIndex(n => new { n.WaterBillId, n.Channel }).IsUnique();
            modelBuilder.Entity<Invoice>().HasOne(i => i.WaterBill).WithMany().HasForeignKey(i => i.WaterBillId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Unit>()
                .HasIndex(u => new { u.PropertyId, u.AccountReference })
                .IsUnique();

            modelBuilder.Entity<CompanyAuditLog>().ToTable("CompanyAuditLogs", table => table.ExcludeFromMigrations());
        }

        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            ApplyUnitReferences();
            var pending = AuditChangeRecorder.Capture(this, _auditIdentity);
            var saved = base.SaveChanges(acceptAllChangesOnSuccess);
            if (pending.Count == 0 || !acceptAllChangesOnSuccess) return saved;
            AuditChangeRecorder.FillGeneratedIds(pending);
            return saved + base.SaveChanges(acceptAllChangesOnSuccess);
        }

        public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            ApplyUnitReferences();
            return SaveAuditedChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        private async Task<int> SaveAuditedChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken)
        {
            var pending = AuditChangeRecorder.Capture(this, _auditIdentity);
            var saved = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            if (pending.Count == 0 || !acceptAllChangesOnSuccess) return saved;
            AuditChangeRecorder.FillGeneratedIds(pending);
            return saved + await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        // Keeps Unit.AccountReference in step with the unit number, whichever screen saves the unit.
        private void ApplyUnitReferences()
        {
            foreach (var entry in ChangeTracker.Entries<Unit>()
                         .Where(e => e.State == EntityState.Added || e.State == EntityState.Modified))
            {
                entry.Entity.AccountReference = UnitReferences.Normalize(entry.Entity.UnitNumber);
            }
        }
    }
}
