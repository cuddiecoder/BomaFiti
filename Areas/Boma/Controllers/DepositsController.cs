using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Security.Claims;
using System.Threading.Tasks;
using Trustline.Boma.Data;
using Trustline.Boma.Models;
using BomaFiti.Services;

namespace BomaFiti.Areas.Boma.Controllers
{
    [Area("Boma")]
    [Authorize(Policy = "ModuleAccess:boma")]
    [Authorize(Policy = "AreaAccess:boma:leases")]
    public class DepositsController : Controller
    {
        private readonly BomaDbContext _boma;
        private readonly ICurrentCompanyContext _companyContext;

        public DepositsController(BomaDbContext boma, ICurrentCompanyContext companyContext)
        {
            _boma = boma;
            _companyContext = companyContext;
        }

        private async Task<Deposit?> LoadOwnedDepositAsync(int leaseId, int companyId) =>
            await _boma.Deposits
                .Include(d => d.Lease).ThenInclude(l => l.Tenant)
                .Include(d => d.Lease).ThenInclude(l => l.Unit).ThenInclude(u => u.Property)
                .Include(d => d.Deductions)
                .Include(d => d.Refund)
                .FirstOrDefaultAsync(d => d.LeaseId == leaseId && d.Lease.Unit.Property.CompanyId == companyId);

        [HttpGet]
        public async Task<IActionResult> Process(int leaseId)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var deposit = await LoadOwnedDepositAsync(leaseId, companyId.Value);
            if (deposit == null) return NotFound();

            if (deposit.Refund != null || deposit.Status != DepositStatus.Held)
            {
                TempData["StatusMessage"] = "This deposit has already been refunded.";
                return RedirectToAction("Detail", "Leases", new { id = leaseId });
            }

            return View(deposit);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddDeduction(int depositId, string reason, DeductionType type, decimal value)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var deposit = await _boma.Deposits
                .Include(d => d.Lease).ThenInclude(l => l.Unit).ThenInclude(u => u.Property)
                .FirstOrDefaultAsync(d => d.Id == depositId && d.Lease.Unit.Property.CompanyId == companyId);

            if (deposit == null) return NotFound();

            if (string.IsNullOrWhiteSpace(reason))
            {
                TempData["StatusMessage"] = "A reason is required for every deduction.";
                return RedirectToAction(nameof(Process), new { leaseId = deposit.LeaseId });
            }

            // Resolved to a KSh amount and locked in at the moment of entry -
            // a percentage deduction never silently recalculates later if
            // more lines get added afterward.
            var computedAmount = type == DeductionType.Percentage
                ? Math.Round(deposit.AmountPaid * (value / 100m), 2)
                : value;

            _boma.DepositDeductions.Add(new DepositDeduction
            {
                DepositId = depositId,
                Reason = reason.Trim(),
                Type = type,
                Value = value,
                ComputedAmount = computedAmount
            });

            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = $"Deduction added: KSh {computedAmount:N2} — {reason}.";
            return RedirectToAction(nameof(Process), new { leaseId = deposit.LeaseId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RemoveDeduction(int id, int leaseId)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var deduction = await _boma.DepositDeductions
                .Include(d => d.Deposit).ThenInclude(dep => dep.Lease).ThenInclude(l => l.Unit).ThenInclude(u => u.Property)
                .FirstOrDefaultAsync(d => d.Id == id && d.Deposit.Lease.Unit.Property.CompanyId == companyId);

            if (deduction == null) return NotFound();

            _boma.DepositDeductions.Remove(deduction);
            await _boma.SaveChangesAsync();

            return RedirectToAction(nameof(Process), new { leaseId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Finalize(int depositId, RefundMethod method, string? transactionReference, decimal confirmedAmount)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var deposit = await _boma.Deposits
                .Include(d => d.Lease).ThenInclude(l => l.Unit).ThenInclude(u => u.Property)
                .Include(d => d.Deductions)
                .Include(d => d.Refund)
                .FirstOrDefaultAsync(d => d.Id == depositId && d.Lease.Unit.Property.CompanyId == companyId);

            if (deposit == null) return NotFound();
            if (deposit.Refund != null)
            {
                TempData["StatusMessage"] = "This deposit has already been refunded.";
                return RedirectToAction("Detail", "Leases", new { id = deposit.LeaseId });
            }

            var totalDeductions = deposit.Deductions.Sum(d => d.ComputedAmount);
            var refundable = Math.Max(0, deposit.AmountPaid - totalDeductions);

            // The typed confirmation is checked server-side, same discipline
            // as the Airtime disbursement flow - the displayed total must be
            // what actually gets processed, not just what the UI shows.
            if (confirmedAmount != refundable)
            {
                TempData["StatusMessage"] = $"Confirmation did not match. The refundable amount is KSh {refundable:N2} — please re-check and confirm again.";
                return RedirectToAction(nameof(Process), new { leaseId = deposit.LeaseId });
            }

            if (refundable > 0)
            {
                _boma.DepositRefunds.Add(new DepositRefund
                {
                    DepositId = depositId,
                    AmountRefunded = refundable,
                    Method = method,
                    TransactionReference = transactionReference
                });
            }

            deposit.Status = totalDeductions == 0
                ? DepositStatus.FullyRefunded
                : refundable == 0
                    ? DepositStatus.Forfeited
                    : DepositStatus.PartiallyRefunded;

            // Excess deductions beyond the deposit itself become a debt the
            // tenant still owes, not a negative refund - surfaced here for
            // now; Phase 3's invoicing will turn this into a real Invoice
            // once that exists.
            var excessOwed = Math.Max(0, totalDeductions - deposit.AmountPaid);
            if (excessOwed > 0)
            {
                deposit.Status = DepositStatus.Owing;

                _boma.LeaseCharges.Add(new LeaseCharge
                {
                    LeaseId = deposit.LeaseId,
                    Description = "Deposit deductions exceeding the deposit held",
                    Amount = excessOwed,
                    ChargeDate = DateTime.UtcNow,
                    Status = LeaseChargeStatus.Pending,
                    CreatedByUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)
                });

                TempData["StatusMessage"] = $"Deposit forfeited in full. The excess of KSh {excessOwed:N2} has been added as a pending charge and will appear on the tenant's next invoice.";
            }
            else
            {
                TempData["StatusMessage"] = refundable > 0
                    ? $"Refund of KSh {refundable:N2} recorded."
                    : "Deposit fully forfeited — no refund due.";
            }

            await _boma.SaveChangesAsync();

            return RedirectToAction("Detail", "Leases", new { id = deposit.LeaseId });
        }
    }
}