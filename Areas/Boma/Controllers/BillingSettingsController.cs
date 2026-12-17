using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection;
using System;
using System.Threading;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;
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
        private readonly BomaPlatformDbContext _platform;
        private readonly ICurrentCompanyContext _companyContext;
        private readonly IBomaBillingRunService _runs;
        private readonly IDataProtector _whatsAppProtector;

        public BillingSettingsController(
            BomaDbContext boma,
            BomaPlatformDbContext platform,
            ICurrentCompanyContext companyContext,
            IBomaBillingRunService runs,
            IDataProtectionProvider protection)
        {
            _boma = boma;
            _platform = platform;
            _companyContext = companyContext;
            _runs = runs;
            _whatsAppProtector = protection.CreateProtector("BomaFiti.CompanyWhatsAppAccessToken.v1");
        }

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            // No row yet means the defaults apply (due on the 5th, 3 days minimum).
            var row = await _boma.CompanySettings.AsNoTracking()
                .FirstOrDefaultAsync(s => s.CompanyId == companyId);

            var smsAccount = await _platform.SmsAccounts.AsNoTracking()
                .FirstOrDefaultAsync(a => a.CompanyId == companyId);
            ViewBag.SmsSettings = new SmsProviderSettingsViewModel
            {
                BaseUrl = smsAccount?.AdvantaBaseUrl ?? string.Empty,
                SenderId = smsAccount?.SenderId,
                PartnerId = smsAccount?.AdvantaPartnerId,
                HasApiKey = !string.IsNullOrWhiteSpace(smsAccount?.AdvantaApiKey),
                IsActive = smsAccount?.IsActive ?? true
            };

            ViewBag.LastRun = await _boma.BillingRuns.AsNoTracking()
                .Where(r => r.CompanyId == companyId)
                .OrderByDescending(r => r.PeriodStart)
                .FirstOrDefaultAsync();

            row ??= new BomaCompanySettings { CompanyId = companyId.Value };
            row.HasWhatsAppAccessToken = !string.IsNullOrWhiteSpace(row.WhatsAppAccessTokenProtected);
            return View(row);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveSmsSettings(SmsProviderSettingsViewModel model, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            if (!ModelState.IsValid || !Uri.TryCreate(model.BaseUrl, UriKind.Absolute, out var baseUri) ||
                (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
            {
                TempData["StatusMessage"] = "SMS settings were not saved. Enter a complete gateway URL starting with http:// or https://.";
                return RedirectToAction(nameof(Index));
            }

            var account = await _platform.SmsAccounts.FirstOrDefaultAsync(a => a.CompanyId == companyId, ct);
            if (account == null)
            {
                account = new SmsAccount { CompanyId = companyId.Value, SellRatePerUnit = 0.80m };
                _platform.SmsAccounts.Add(account);
            }

            account.AdvantaBaseUrl = baseUri.ToString().TrimEnd('/');
            account.SenderId = string.IsNullOrWhiteSpace(model.SenderId) ? null : model.SenderId.Trim();
            account.AdvantaPartnerId = string.IsNullOrWhiteSpace(model.PartnerId) ? null : model.PartnerId.Trim();
            if (!string.IsNullOrWhiteSpace(model.ApiKey)) account.AdvantaApiKey = model.ApiKey.Trim();
            if (model.ClearApiKey) account.AdvantaApiKey = null;
            account.IsActive = model.IsActive;
            await _platform.SaveChangesAsync(ct);

            TempData["StatusMessage"] = "This company's SMS gateway settings were saved.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Index(
            [Bind("RentDueDay,MinimumDaysToPay,BillingRunTime,SendInvoiceSms,SendInvoiceEmail,SendPaymentReceiptSms,SendPaymentReceiptEmail,SendInvoiceWhatsApp,SendPaymentReceiptWhatsApp,SendWaterBillSms,SendWaterBillEmail,SendWaterBillWhatsApp,WhatsAppAccessToken,HasWhatsAppAccessToken,ClearWhatsAppAccessToken,WhatsAppPhoneNumberId,WhatsAppGraphApiVersion,WhatsAppInvoiceTemplateName,WhatsAppReceiptTemplateName,WhatsAppWaterBillTemplateName,WhatsAppLanguageCode,EnableMpesaRentReconciliation,InvoiceSenderName,PaymentInstructions,SmsPaymentLine,HelpPhone,FinancialRecordRetentionYears")]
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
            row.SendInvoiceWhatsApp = model.SendInvoiceWhatsApp;
            row.SendPaymentReceiptWhatsApp = model.SendPaymentReceiptWhatsApp;
            row.SendWaterBillSms = model.SendWaterBillSms;
            row.SendWaterBillEmail = model.SendWaterBillEmail;
            row.SendWaterBillWhatsApp = model.SendWaterBillWhatsApp;
            row.WhatsAppPhoneNumberId = model.WhatsAppPhoneNumberId?.Trim();
            row.WhatsAppGraphApiVersion = string.IsNullOrWhiteSpace(model.WhatsAppGraphApiVersion) ? "v27.0" : model.WhatsAppGraphApiVersion.Trim();
            row.WhatsAppInvoiceTemplateName = model.WhatsAppInvoiceTemplateName?.Trim();
            row.WhatsAppReceiptTemplateName = model.WhatsAppReceiptTemplateName?.Trim();
            row.WhatsAppWaterBillTemplateName = model.WhatsAppWaterBillTemplateName?.Trim();
            row.WhatsAppLanguageCode = string.IsNullOrWhiteSpace(model.WhatsAppLanguageCode) ? "en" : model.WhatsAppLanguageCode.Trim();
            if (!string.IsNullOrWhiteSpace(model.WhatsAppAccessToken))
                row.WhatsAppAccessTokenProtected = _whatsAppProtector.Protect(model.WhatsAppAccessToken.Trim());
            if (model.ClearWhatsAppAccessToken) row.WhatsAppAccessTokenProtected = null;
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
