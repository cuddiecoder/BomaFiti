using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Trustline.Boma.Data;
using Trustline.Boma.Models;

namespace Trustline.Boma.Services
{
    public class ArrearsRow
    {
        public int LeaseId { get; set; }
        public string TenantName { get; set; } = string.Empty;
        public string? TenantPhone { get; set; }
        public string PropertyName { get; set; } = string.Empty;
        public string UnitNumber { get; set; } = string.Empty;
        public bool LeaseActive { get; set; }

        // What is owed, by how long it is past its due date. "Current" is not yet due.
        public decimal Current { get; set; }
        public decimal Days1To30 { get; set; }
        public decimal Days31To60 { get; set; }
        public decimal Days61To90 { get; set; }
        public decimal Over90 { get; set; }

        public decimal Total => Current + Days1To30 + Days31To60 + Days61To90 + Over90;
        public decimal Overdue => Total - Current;

        /// <summary>Money received from the tenant that is not yet applied to any invoice.</summary>
        public decimal Credit { get; set; }

        public DateTime OldestDueDate { get; set; }
        public int MaxDaysOverdue { get; set; }
        public int InvoiceCount { get; set; }
    }

    public class ArrearsReport
    {
        public DateTime AsOf { get; set; }
        public List<ArrearsRow> Rows { get; set; } = new();

        public decimal TotalCurrent => Rows.Sum(r => r.Current);
        public decimal Total1To30 => Rows.Sum(r => r.Days1To30);
        public decimal Total31To60 => Rows.Sum(r => r.Days31To60);
        public decimal Total61To90 => Rows.Sum(r => r.Days61To90);
        public decimal TotalOver90 => Rows.Sum(r => r.Over90);
        public decimal Total => Rows.Sum(r => r.Total);
        public decimal TotalOverdue => Rows.Sum(r => r.Overdue);
        public decimal TotalCredit => Rows.Sum(r => r.Credit);
        public int TenantsOverdue => Rows.Count(r => r.Overdue > 0);
    }

    public interface IBomaReportService
    {
        Task<ArrearsReport> GetArrearsAsync(
            int companyId, int? propertyId, string? search, bool overdueOnly, CancellationToken ct = default);
    }

    public class BomaReportService : IBomaReportService
    {
        private readonly BomaDbContext _db;

        public BomaReportService(BomaDbContext db)
        {
            _db = db;
        }

        /// <summary>
        /// Everything unpaid today, one row per lease, split by how many days past its
        /// due date each invoice is. An invoice due today is still current.
        /// </summary>
        public async Task<ArrearsReport> GetArrearsAsync(
            int companyId, int? propertyId, string? search, bool overdueOnly, CancellationToken ct = default)
        {
            var today = DateTime.UtcNow.Date;

            var query = _db.Invoices.AsNoTracking()
                .Include(i => i.Lease).ThenInclude(l => l.Tenant)
                .Include(i => i.Lease).ThenInclude(l => l.Unit).ThenInclude(u => u.Property)
                .Where(i => i.CompanyId == companyId
                         && (i.Status == InvoiceStatus.Issued || i.Status == InvoiceStatus.PartiallyPaid));

            if (propertyId != null)
            {
                query = query.Where(i => i.Lease.Unit.PropertyId == propertyId);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var like = Like(search);
                query = query.Where(i =>
                    EF.Functions.ILike(i.Lease.Tenant.Name, like)
                    || (i.Lease.Tenant.Phone != null && EF.Functions.ILike(i.Lease.Tenant.Phone, like))
                    || EF.Functions.ILike(i.Lease.Unit.UnitNumber, like)
                    || EF.Functions.ILike(i.Lease.Unit.Property.Name, like));
            }

            var open = (await query.ToListAsync(ct))
                .Where(i => i.BalanceDue > 0)
                .ToList();

            var rows = new List<ArrearsRow>();

            foreach (var group in open.GroupBy(i => i.LeaseId))
            {
                var lease = group.First().Lease;

                var row = new ArrearsRow
                {
                    LeaseId = lease.Id,
                    TenantName = lease.Tenant.Name,
                    TenantPhone = lease.Tenant.Phone,
                    PropertyName = lease.Unit.Property.Name,
                    UnitNumber = lease.Unit.UnitNumber,
                    LeaseActive = lease.IsActive,
                    InvoiceCount = group.Count(),
                    OldestDueDate = group.Min(i => i.DueDate).Date
                };

                foreach (var invoice in group)
                {
                    var balance = invoice.BalanceDue;
                    var daysPastDue = (today - invoice.DueDate.Date).Days;

                    switch (BucketIndex(daysPastDue))
                    {
                        case 0: row.Current += balance; break;
                        case 1: row.Days1To30 += balance; break;
                        case 2: row.Days31To60 += balance; break;
                        case 3: row.Days61To90 += balance; break;
                        default: row.Over90 += balance; break;
                    }

                    if (daysPastDue > row.MaxDaysOverdue) row.MaxDaysOverdue = daysPastDue;
                }

                rows.Add(row);
            }

            // Credit held, for the leases on the report: payments still posted, less what was applied.
            var leaseIds = rows.Select(r => r.LeaseId).ToList();

            if (leaseIds.Count > 0)
            {
                var credits = await _db.Payments.AsNoTracking()
                    .Where(p => p.CompanyId == companyId
                             && p.Status == PaymentStatus.Posted
                             && p.LeaseId != null
                             && leaseIds.Contains(p.LeaseId.Value))
                    .Select(p => new
                    {
                        LeaseId = p.LeaseId!.Value,
                        Unapplied = p.Amount - (p.Allocations.Sum(a => (decimal?)a.Amount) ?? 0m)
                    })
                    .ToListAsync(ct);

                foreach (var row in rows)
                {
                    row.Credit = credits
                        .Where(c => c.LeaseId == row.LeaseId && c.Unapplied > 0)
                        .Sum(c => c.Unapplied);
                }
            }

            if (overdueOnly)
            {
                rows = rows.Where(r => r.Overdue > 0).ToList();
            }

            return new ArrearsReport
            {
                AsOf = today,
                Rows = rows
                    .OrderByDescending(r => r.MaxDaysOverdue)
                    .ThenByDescending(r => r.Total)
                    .ThenBy(r => r.TenantName)
                    .ToList()
            };
        }

        // 0 = not yet due, 1 = 1-30 days late, 2 = 31-60, 3 = 61-90, 4 = over 90.
        private static int BucketIndex(int daysPastDue) =>
            daysPastDue <= 0 ? 0
            : daysPastDue <= 30 ? 1
            : daysPastDue <= 60 ? 2
            : daysPastDue <= 90 ? 3
            : 4;

        // A search term as a safe ILIKE pattern: the user's % and _ are matched literally.
        private static string Like(string term) =>
            "%" + term.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
    }
}