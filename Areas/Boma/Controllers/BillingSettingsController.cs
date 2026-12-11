using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Threading;
using System.Threading.Tasks;
using Trustline.Boma.Data;
using Trustline.Boma.Models;
using BomaFiti.Services;
using BomaFiti.Services.Boma;

namespace BomaFiti.Areas.Boma.Controllers
{
    [Area("Boma")]
    [Authorize(Policy = "ModuleAccess:boma")]
    [Authorize(Policy = "AreaAccess:boma:billing-settings")]
    public class BillingSettingsController : Controller
    {
        private readonly BomaDbContext _boma;
        private readonly ICurrentCompanyContext _companyContext;
        private readonly IBomaBillingRunService _runs;

        public BillingSettingsController(
            BomaDbContext boma,
            ICurrentCompanyContext companyContext,
            IBomaBillingRunService runs)
        {
            _boma = boma;
            _companyContext = companyContext;
            _runs = runs;
        }

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            // No row yet means the defaults apply (due on the 5th, 3 days minimum).
            var row = await _boma.CompanySettings.AsNoTracking()
                .FirstOrDefaultAsync(s => s.CompanyId == companyId);

            ViewBag.LastRun = await _boma.BillingRuns.AsNoTracking()
                .Where(r => r.CompanyId == companyId)
                .OrderByDescending(r => r.PeriodStart)
                .FirstOrDefaultAsync();

            return View(row ?? new BomaCompanySettings { CompanyId = companyId.Value });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Index(
            [Bind("RentDueDay,MinimumDaysToPay,BillingRunTime,SendInvoiceSms,SendInvoiceEmail,SendPaymentReceiptSms,SendPaymentReceiptEmail,EnableMpesaRentReconciliation,InvoiceSenderName,PaymentInstructions,SmsPaymentLine,HelpPhone,FinancialRecordRetentionYears")]
            BomaCompanySettings model)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            if (!ModelState.IsValid)
            {
                ViewBag.LastRun = await _boma.BillingRuns.AsNoTracking()
                    .Where(r => r.CompanyId == companyId)
                    .OrderByDescending(r => r.PeriodStart)
                    .FirstOrDefaultAsync();
                return View(model);
            }

            var row = await _boma.CompanySettings.FirstOrDefaultAsync(s => s.CompanyId == companyId);
            if (row == null)
            {
                row = new BomaCompanySettings { CompanyId = companyId.Value };
                _boma.CompanySettings.Add(row);
            }

            row.RentDueDay = model.RentDueDay;
            row.MinimumDaysToPay = model.MinimumDaysToPay;
            row.BillingRunTime = model.BillingRunTime;
            row.SendInvoiceSms = model.SendInvoiceSms;
            row.SendInvoiceEmail = model.SendInvoiceEmail;
            row.SendPaymentReceiptSms = model.SendPaymentReceiptSms;
            row.SendPaymentReceiptEmail = model.SendPaymentReceiptEmail;
            row.EnableMpesaRentReconciliation = model.EnableMpesaRentReconciliation;
            row.InvoiceSenderName = string.IsNullOrWhiteSpace(model.InvoiceSenderName)
                ? "Boma Fiti"
                : model.InvoiceSenderName.Trim();
            row.PaymentInstructions = model.PaymentInstructions;
            row.SmsPaymentLine = model.SmsPaymentLine;
            row.HelpPhone = model.HelpPhone;
            row.FinancialRecordRetentionYears = model.FinancialRecordRetentionYears;
            row.UpdatedAtUtc = DateTime.UtcNow;

            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = "Billing settings saved.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RunNow(CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var summary = await _runs.RunCompanyAsync(companyId.Value, BomaBillingClock.CurrentPeriodStart(), ct);
            TempData["StatusMessage"] =
                $"Billing run: {summary.Created} invoice(s) created, {summary.Skipped} skipped, " +
                $"{summary.Failed} failed. Notices: {summary.NoticesSent} sent, {summary.NoticesFailed} failed.";

            return RedirectToAction(nameof(Index));
        }
    }
}
