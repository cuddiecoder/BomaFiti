using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Trustline.Boma.Models
{
    public enum LeaseStatus { Active = 0, NoticeGiven = 1, Ended = 2, Renewed = 3 }

    public class Lease
    {
        public int Id { get; set; }

        public int UnitId { get; set; }
        public Unit Unit { get; set; } = null!;

        public int TenantId { get; set; }
        public Tenant Tenant { get; set; } = null!;

        public DateTime StartDate { get; set; }
        public DateTime? EndDate { get; set; }

        [Column(TypeName = "decimal(12,2)")]
        public decimal DepositAmount { get; set; }

        /// <summary>
        /// Day of month invoices generate for this lease. Defaults from a
        /// company-level setting but can be overridden per lease, since
        /// move-in dates don't all land on the same day.
        /// </summary>
        public int BillingDay { get; set; } = 1;

        public bool IsActive { get; set; } = true;

        /// <summary>Whether recurring rent is included in invoices for this lease.</summary>
        public bool BillRent { get; set; } = true;

        /// <summary>Whether metered water usage is included in rent invoices for this lease.</summary>
        public bool BillWater { get; set; } = true;

        public LeaseStatus Status { get; set; } = LeaseStatus.Active;

        public Deposit? Deposit { get; set; }
    }
}
