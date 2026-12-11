using System;
using System.ComponentModel.DataAnnotations;

namespace Trustline.Boma.Models
{
    public enum BomaBillingRunStatus
    {
        Running = 0,
        Completed = 1,
        Partial = 2,
        Failed = 3
    }

    /// <summary>
    /// One row per company per billing month. The unique index on
    /// (CompanyId, PeriodStart) is the lock that stops the 08:00 job running
    /// twice if the app pool restarts or two schedulers fire at once.
    /// </summary>
    public class BomaBillingRun
    {
        public int Id { get; set; }

        public int CompanyId { get; set; }

        public DateTime PeriodStart { get; set; }

        public DateTime StartedAtUtc { get; set; } = DateTime.UtcNow;

        public DateTime? CompletedAtUtc { get; set; }

        public BomaBillingRunStatus Status { get; set; } = BomaBillingRunStatus.Running;

        public int InvoicesCreated { get; set; }
        public int InvoicesSkipped { get; set; }
        public int InvoicesFailed { get; set; }
        public int NoticesSent { get; set; }
        public int NoticesFailed { get; set; }

        [MaxLength(1000)]
        public string? Notes { get; set; }
    }
}
