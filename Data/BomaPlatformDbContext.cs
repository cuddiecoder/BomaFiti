using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using BomaFiti.Models;
using Trustline.Audit;

namespace BomaFiti.Data
{
    public class BomaPlatformDbContext : IdentityDbContext<ApplicationUser>
    {
        private readonly IAuditIdentityProvider? _auditIdentity;

        public BomaPlatformDbContext(DbContextOptions<BomaPlatformDbContext> options, IAuditIdentityProvider? auditIdentity = null)
            : base(options)
        {
            _auditIdentity = auditIdentity;
        }

        public DbSet<Company> Companies => Set<Company>();
        public DbSet<CompanySubscription> CompanySubscriptions => Set<CompanySubscription>();
        public DbSet<CompanySubscriptionInvoice> CompanySubscriptionInvoices => Set<CompanySubscriptionInvoice>();
        public DbSet<CompanySubscriptionPayment> CompanySubscriptionPayments => Set<CompanySubscriptionPayment>();
        public DbSet<AppModule> Modules => Set<AppModule>();
        public DbSet<CompanyModule> CompanyModules => Set<CompanyModule>();
        public DbSet<UserModuleAccess> UserModuleAccess => Set<UserModuleAccess>();
        public DbSet<UserPermission> UserPermissions => Set<UserPermission>();
        public DbSet<PermissionChangeLog> PermissionChangeLogs => Set<PermissionChangeLog>();
        public DbSet<CompanyAuditLog> CompanyAuditLogs => Set<CompanyAuditLog>();
        public DbSet<ImpersonationLog> ImpersonationLogs => Set<ImpersonationLog>();
        public DbSet<AirtimeDisbursement> AirtimeDisbursements => Set<AirtimeDisbursement>();
        public DbSet<AirtimeRecipient> AirtimeRecipients => Set<AirtimeRecipient>();
        public DbSet<MpesaTransaction> MpesaTransactions => Set<MpesaTransaction>();

        // ---------- Communications module ----------
        public DbSet<SmsAccount> SmsAccounts => Set<SmsAccount>();
        public DbSet<UnitTransaction> UnitTransactions => Set<UnitTransaction>();
        public DbSet<SmsCampaign> SmsCampaigns => Set<SmsCampaign>();
        public DbSet<SmsMessage> SmsMessages => Set<SmsMessage>();
        public DbSet<PlatformSettings> PlatformSettings => Set<PlatformSettings>();
        public DbSet<Contact> Contacts => Set<Contact>();
        public DbSet<ContactGroup> ContactGroups => Set<ContactGroup>();
        public DbSet<ContactGroupMember> ContactGroupMembers => Set<ContactGroupMember>();
        public DbSet<SmsTemplate> SmsTemplates => Set<SmsTemplate>();

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            builder.Entity<CompanyModule>()
                .HasKey(cm => new { cm.CompanyId, cm.ModuleId });

            builder.Entity<CompanyModule>()
                .HasOne(cm => cm.Company)
                .WithMany(c => c.CompanyModules)
                .HasForeignKey(cm => cm.CompanyId);

            builder.Entity<CompanyModule>()
                .HasOne(cm => cm.Module)
                .WithMany(m => m.CompanyModules)
                .HasForeignKey(cm => cm.ModuleId);

            builder.Entity<Company>()
                .HasIndex(c => c.Slug)
                .IsUnique();

            builder.Entity<CompanySubscription>()
                .HasIndex(subscription => subscription.CompanyId)
                .IsUnique();

            builder.Entity<CompanySubscription>()
                .HasOne(subscription => subscription.Company)
                .WithOne(company => company.Subscription)
                .HasForeignKey<CompanySubscription>(subscription => subscription.CompanyId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<CompanySubscription>()
                .Property(subscription => subscription.Rate)
                .HasPrecision(12, 4);
            builder.Entity<CompanySubscription>()
                .Property(subscription => subscription.BillingCycleMonths)
                .HasDefaultValue(1);
            builder.Entity<CompanySubscription>()
                .Property(subscription => subscription.DisconnectAfterUnpaidMonths)
                .HasDefaultValue(2);

            builder.Entity<CompanySubscriptionInvoice>()
                .HasIndex(invoice => new { invoice.CompanySubscriptionId, invoice.PeriodStartUtc })
                .IsUnique();
            builder.Entity<CompanySubscriptionInvoice>().Property(invoice => invoice.Amount).HasPrecision(12, 2);
            builder.Entity<CompanySubscriptionInvoice>().Property(invoice => invoice.AmountPaid).HasPrecision(12, 2);
            builder.Entity<CompanySubscriptionInvoice>()
                .HasOne(invoice => invoice.Subscription)
                .WithMany()
                .HasForeignKey(invoice => invoice.CompanySubscriptionId)
                .OnDelete(DeleteBehavior.Restrict);
            builder.Entity<CompanySubscriptionPayment>().Property(payment => payment.Amount).HasPrecision(12, 2);
            builder.Entity<CompanySubscriptionPayment>()
                .HasOne(payment => payment.Invoice)
                .WithMany(invoice => invoice.Payments)
                .HasForeignKey(payment => payment.InvoiceId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<AppModule>()
                .HasIndex(m => m.Key)
                .IsUnique();

            builder.Entity<ApplicationUser>()
                .HasOne(u => u.Company)
                .WithMany(c => c.Users)
                .HasForeignKey(u => u.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<ApplicationUser>()
                .HasIndex(u => u.TenantId)
                .IsUnique()
                .HasFilter("\"TenantId\" IS NOT NULL");

            builder.Entity<UserModuleAccess>()
                .HasKey(uma => new { uma.UserId, uma.ModuleId });

            builder.Entity<UserModuleAccess>()
                .HasOne(uma => uma.User)
                .WithMany()
                .HasForeignKey(uma => uma.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<UserModuleAccess>()
                .HasOne(uma => uma.Module)
                .WithMany()
                .HasForeignKey(uma => uma.ModuleId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<UserPermission>()
                .HasIndex(p => new { p.UserId, p.ModuleKey, p.AreaKey })
                .IsUnique();

            builder.Entity<ImpersonationLog>()
                .HasOne(il => il.SuperAdminUser)
                .WithMany()
                .HasForeignKey(il => il.SuperAdminUserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<ImpersonationLog>()
                .HasOne(il => il.Company)
                .WithMany()
                .HasForeignKey(il => il.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);


            // ================= Communications module =================

            // One SMS account per company. Enforced at the database level
            // rather than trusted to application code, because two accounts
            // for one company would mean two competing unit balances - a
            // silent financial corruption that would be hard to detect.
            builder.Entity<SmsAccount>()
                .HasIndex(sa => sa.CompanyId)
                .IsUnique();

            builder.Entity<SmsAccount>()
                .HasOne(sa => sa.Company)
                .WithMany()
                .HasForeignKey(sa => sa.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);

            // The paybill reference is how an incoming M-Pesa payment is
            // matched to a company. A duplicate would make that match
            // ambiguous and could credit the wrong company's balance, so
            // uniqueness is enforced here. Filtered so that multiple
            // accounts may legitimately have no reference set yet.
            builder.Entity<SmsAccount>()
                .HasIndex(sa => sa.PaybillAccountRef)
                .IsUnique()
                .HasFilter("\"PaybillAccountRef\" IS NOT NULL");

            builder.Entity<UnitTransaction>()
                .HasOne(ut => ut.SmsAccount)
                .WithMany(sa => sa.UnitTransactions)
                .HasForeignKey(ut => ut.SmsAccountId)
                .OnDelete(DeleteBehavior.Restrict); // ledger rows must never be cascade-deleted

            // Ledger queries are almost always "this account, newest first".
            builder.Entity<UnitTransaction>()
                .HasIndex(ut => new { ut.SmsAccountId, ut.CreatedAtUtc });

            // IDEMPOTENCY GUARD: the same M-Pesa transaction ID can never be
            // recorded twice for the same account. Payment gateways retry
            // callbacks, and without this a retry would credit the company a
            // second time for one payment. Enforcing it as a unique index
            // means the database rejects the duplicate even if two callbacks
            // are processed concurrently - application-level checks alone
            // cannot close that race.
            builder.Entity<UnitTransaction>()
                .HasIndex(ut => new { ut.SmsAccountId, ut.ExternalReference })
                .IsUnique()
                .HasFilter("\"ExternalReference\" IS NOT NULL");

            builder.Entity<SmsCampaign>()
                .HasOne(c => c.Company)
                .WithMany()
                .HasForeignKey(c => c.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<SmsCampaign>()
                .HasOne(c => c.SmsAccount)
                .WithMany()
                .HasForeignKey(c => c.SmsAccountId)
                .OnDelete(DeleteBehavior.Restrict);

            // Outbox is "my company's campaigns, newest first".
            builder.Entity<SmsCampaign>()
                .HasIndex(c => new { c.CompanyId, c.CreatedAtUtc });

            builder.Entity<SmsMessage>()
                .HasOne(m => m.Campaign)
                .WithMany(c => c.Messages)
                .HasForeignKey(m => m.SmsCampaignId)
                .OnDelete(DeleteBehavior.Cascade); // messages have no meaning without their campaign

            // SmsMessages will be the largest table in the system, so its
            // indexes are chosen against the actual query patterns:

            // 1. Outbox / campaign detail view.
            builder.Entity<SmsMessage>()
                .HasIndex(m => new { m.CompanyId, m.CreatedAtUtc });

            // 2. Delivery report callbacks arrive keyed on the gateway's
            //    message ID and must find their row fast. Without this index
            //    every incoming report would scan the whole table.
            builder.Entity<SmsMessage>()
                .HasIndex(m => m.GatewayMessageId);

            // 3. "Show me failed messages for this campaign" - the most
            //    common support query when a client reports non-delivery.
            builder.Entity<SmsMessage>()
                .HasIndex(m => new { m.SmsCampaignId, m.Status });
            // ================= Address Book =================

            builder.Entity<Contact>()
                .HasOne(c => c.Company)
                .WithMany()
                .HasForeignKey(c => c.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);

            // One contact per number PER COMPANY. Scoped to the company
            // rather than globally, because two different clients can
            // legitimately both have the same person in their address book -
            // they are separate relationships with separate consent.
            builder.Entity<Contact>()
                .HasIndex(c => new { c.CompanyId, c.Mobile })
                .IsUnique();

            builder.Entity<ContactGroup>()
                .HasOne(g => g.Company)
                .WithMany()
                .HasForeignKey(g => g.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);

            // Group names unique per company so "Employees" is unambiguous
            // when picking one to send to.
            builder.Entity<ContactGroup>()
                .HasIndex(g => new { g.CompanyId, g.Name })
                .IsUnique();

            builder.Entity<ContactGroupMember>()
                .HasKey(m => new { m.ContactId, m.ContactGroupId });

            builder.Entity<ContactGroupMember>()
                .HasOne(m => m.Contact)
                .WithMany(c => c.GroupMemberships)
                .HasForeignKey(m => m.ContactId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<ContactGroupMember>()
                .HasOne(m => m.ContactGroup)
                .WithMany(g => g.Members)
                .HasForeignKey(m => m.ContactGroupId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<SmsTemplate>()
                .HasOne(t => t.Company)
                .WithMany()
                .HasForeignKey(t => t.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);

            // Names unique per company so picking one from a dropdown is
            // unambiguous - two templates called "Bill reminder" would be
            // indistinguishable at the point of use.
            builder.Entity<SmsTemplate>()
                .HasIndex(t => new { t.CompanyId, t.Name })
                .IsUnique();

            // ================= Airtime =================

            builder.Entity<AirtimeDisbursement>()
                .HasOne(d => d.Company)
                .WithMany()
                .HasForeignKey(d => d.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<AirtimeDisbursement>()
                .HasIndex(d => new { d.CompanyId, d.CreatedAtUtc });

            builder.Entity<AirtimeRecipient>()
                .HasOne(r => r.Disbursement)
                .WithMany(d => d.Recipients)
                .HasForeignKey(r => r.AirtimeDisbursementId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<AirtimeRecipient>()
                .HasIndex(r => new { r.CompanyId, r.CreatedAtUtc });
            // ================= M-Pesa =================

            builder.Entity<MpesaTransaction>()
                .HasIndex(t => t.CheckoutRequestId)
                .IsUnique()
                .HasFilter("\"CheckoutRequestId\" IS NOT NULL");

            // The C2B equivalent of the above - Safaricom's TransID, unique
            // per payment on this path.
            builder.Entity<MpesaTransaction>()
                .HasIndex(t => t.TransId)
                .IsUnique()
                .HasFilter("\"TransId\" IS NOT NULL");

            builder.Entity<MpesaTransaction>()
                .HasIndex(t => new { t.CompanyId, t.CreatedAtUtc });

            // Lets the unreconciled queue be found without scanning every row.
            builder.Entity<MpesaTransaction>()
                .HasIndex(t => t.Status);

            // Advanta's request_id is the only handle for disputing an
            // individual payment, so it is indexed for lookup.
            builder.Entity<AirtimeRecipient>()
                .HasIndex(r => r.RequestId);
            builder.Entity<PermissionChangeLog>()
                .HasIndex(l => new { l.TargetUserId, l.ChangedAtUtc });

            builder.Entity<CompanyAuditLog>().ToTable("CompanyAuditLogs");
            builder.Entity<CompanyAuditLog>().HasIndex(l => new { l.CompanyId, l.OccurredAtUtc });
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
