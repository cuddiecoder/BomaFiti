using Microsoft.EntityFrameworkCore;
using System;
using System.Threading;
using System.Threading.Tasks;
using Trustline.Boma.Data;

namespace Trustline.Boma.Services
{
    public sealed record RetentionResult(int Anonymized, int Skipped);

    public sealed class TenantDataRetentionService
    {
        private readonly BomaDbContext _db;
        public TenantDataRetentionService(BomaDbContext db) => _db = db;

        public async Task<RetentionResult> AnonymizeAsync(int companyId, DateTime asOfUtc, CancellationToken ct = default)
        {
            var settings = await _db.CompanySettings.AsNoTracking().FirstOrDefaultAsync(s => s.CompanyId == companyId, ct);
            var years = settings?.FinancialRecordRetentionYears ?? 7;
            var cutoff = asOfUtc.Date.AddYears(-years);
            var tenants = await _db.Tenants.Where(t => t.CompanyId == companyId
                && !string.IsNullOrEmpty(t.Name)
                && !_db.Leases.Any(l => l.TenantId == t.Id && l.IsActive)
                && _db.Leases.Any(l => l.TenantId == t.Id)
                && !_db.Leases.Any(l => l.TenantId == t.Id && (l.EndDate == null || l.EndDate >= cutoff))
                && !_db.Invoices.Any(i => i.CompanyId == companyId && i.Lease.TenantId == t.Id && i.PeriodEnd >= cutoff)
                && !_db.Invoices.Any(i => i.CompanyId == companyId && i.Lease.TenantId == t.Id
                    && i.Status != Models.InvoiceStatus.Void && i.TotalAmount > i.AmountPaid))
                .ToListAsync(ct);

            foreach (var tenant in tenants)
            {
                tenant.Name = $"Former tenant #{tenant.Id}";
                tenant.Phone = null;
                tenant.NationalId = null;
                tenant.Email = null;
                tenant.EmergencyContact = null;
            }
            await _db.SaveChangesAsync(ct);
            return new RetentionResult(tenants.Count, 0);
        }
    }
}
