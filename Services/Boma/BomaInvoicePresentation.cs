using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Trustline.Boma.Data;
using Trustline.Boma.Models;
using Trustline.Boma.Services;

namespace BomaFiti.Services.Boma
{
    public static class BomaInvoicePresentation
    {
        public static async Task<BomaBalanceForward> BalanceForwardAsync(
            BomaDbContext db, Invoice invoice, CancellationToken ct = default)
        {
            var previousInvoiceBalances = await db.Invoices.AsNoTracking()
                .Where(i => i.CompanyId == invoice.CompanyId && i.LeaseId == invoice.LeaseId
                         && i.PeriodStart < invoice.PeriodStart && i.Status != InvoiceStatus.Void)
                .Select(i => i.TotalAmount - i.AmountPaid)
                .ToListAsync(ct);

            var unappliedPostedPayments = await db.Payments.AsNoTracking()
                .Where(p => p.CompanyId == invoice.CompanyId && p.LeaseId == invoice.LeaseId
                         && p.Status == PaymentStatus.Posted)
                .Select(p => p.Amount - (p.Allocations
                    .Where(a => (a.Invoice != null && a.Invoice.CompanyId == invoice.CompanyId && a.Invoice.LeaseId == invoice.LeaseId)
                        || (a.WaterBill != null && a.WaterBill.CompanyId == invoice.CompanyId && a.WaterBill.LeaseId == invoice.LeaseId))
                    .Sum(a => (decimal?)a.Amount) ?? 0m))
                .ToListAsync(ct);

            var waterMonth = invoice.WaterUsageMonth ?? invoice.PeriodStart.AddMonths(-1);
            var priorWaterBalances = await db.WaterBills.AsNoTracking()
                .Where(b => b.CompanyId == invoice.CompanyId && b.LeaseId == invoice.LeaseId && b.UsageMonth < waterMonth)
                .Select(b => (decimal?)(b.Amount - b.Allocations.Where(a => a.Payment.Status == PaymentStatus.Posted)
                    .Sum(a => (decimal?)a.Amount))).ToListAsync(ct);
            previousInvoiceBalances.AddRange(priorWaterBalances.Select(balance => Math.Max(0, balance ?? 0)));

            return BomaBalanceForwardRules.Calculate(previousInvoiceBalances, unappliedPostedPayments);
        }

        public static string HelpPhone(Property property, BomaCompanySettings? settings) =>
            FirstValue(property.HelpPhone, settings?.HelpPhone) ?? "Contact your property manager";

        public static string PaymentInstructions(
            Property property, BomaCompanySettings? settings, Invoice invoice, string helpPhone)
        {
            var month = invoice.PeriodStart.ToString("MMMM yyyy");
            var candidates = new[] { property.PaymentInstructions, settings?.PaymentInstructions, settings?.SmsPaymentLine };
            foreach (var candidate in candidates)
            {
                var expanded = BomaSmsText.FormatPaymentInstructions(candidate,
                    invoice.Lease.Tenant.Name, invoice.Lease.Unit.UnitNumber, property.Name,
                    invoice.InvoiceNumber, month, helpPhone);
                if (!string.IsNullOrWhiteSpace(expanded)) return expanded;
            }
            return "Contact the property manager for payment instructions.";
        }

        public static string TenantDisplayName(string? name) => string.Join(" ",
            (name ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2));

        private static string? FirstValue(params string?[] values) =>
            values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();
    }
}
