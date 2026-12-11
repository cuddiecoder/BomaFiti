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
        public BomaDbContext(DbContextOptions<BomaDbContext> options, IAuditIdentityProvider? auditIdentity = null) : base(options)
        {
            _auditIdentity = auditIdentity;
        }

        public DbSet<Property> Properties => Set<Property>();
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

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Unit>()
                .HasOne(u => u.Property)
                .WithMany(p => p.Units)
                .HasForeignKey(u => u.PropertyId)
                .OnDelete(DeleteBehavior.Cascade);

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

            modelBuilder.Entity<ChargeTypeAssignment>()
                .HasOne(a => a.Lease)
                .WithMany()
                .HasForeignKey(a => a.LeaseId)
                .OnDelete(DeleteBehavior.Restrict);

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
