using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services;
using BomaFiti.Services.Payments;
using BomaFiti.Services.Sms;

namespace BomaFiti.Areas.Communications.Controllers
{
    /// <summary>
    /// Tenant-facing M-Pesa top-up. Sits alongside the manual crediting path
    /// in SuperAdmin - this is a second way units enter the same ledger, not
    /// a replacement for it. If Advanta or Daraja is briefly unreachable, a
    /// tenant should not be locked out of being topped up entirely.
    /// </summary>
    [Area("Communications")]
    [Authorize(Policy = "ModuleAccess:communications")]
    [Authorize(Policy = "AreaAccess:communications:top-up")]
    public class TopUpController : Controller
    {
        private readonly BomaPlatformDbContext _db;
        private readonly ICurrentCompanyContext _companyContext;
        private readonly IMpesaService _mpesa;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IConfiguration _configuration;

        public TopUpController(
            BomaPlatformDbContext db,
            ICurrentCompanyContext companyContext,
            IMpesaService mpesa,
            UserManager<ApplicationUser> userManager,
            IConfiguration configuration)
        {
            _db = db;
            _companyContext = companyContext;
            _mpesa = mpesa;
            _userManager = userManager;
            _configuration = configuration;
        }

        public async Task<IActionResult> Index()
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var account = await _db.SmsAccounts
                .FirstOrDefaultAsync(a => a.CompanyId == companyId);

            // Without a PaybillAccountRef there is no reliable way to match an
            // incoming payment back to this tenant - the phone number alone is
            // not enough, since whoever pays is not always the account owner.
            // Rather than accept a payment that cannot be reconciled, the
            // option is hidden until the reference exists.
            ViewBag.CanTopUp = account != null && !string.IsNullOrWhiteSpace(account.PaybillAccountRef);
            ViewBag.PaybillAccountRef = account?.PaybillAccountRef;
            ViewBag.PaybillAccountRef = account?.PaybillAccountRef;
            ViewBag.PaybillNumber = _configuration["Mpesa:ShortCode"];


        var recentTransactions = await _db.MpesaTransactions
                .Where(t => t.CompanyId == companyId)
                .OrderByDescending(t => t.CreatedAtUtc)
                .Take(10)
                .ToListAsync();

            return View(recentTransactions);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Initiate(string phoneNumber, decimal amount)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var account = await _db.SmsAccounts
                .FirstOrDefaultAsync(a => a.CompanyId == companyId);

            if (account == null || string.IsNullOrWhiteSpace(account.PaybillAccountRef))
            {
                TempData["Error"] = "M-Pesa top-up is not set up for your account yet. Contact support.";
                return RedirectToAction(nameof(Index));
            }

            if (amount < 10)
            {
                TempData["Error"] = "Minimum top-up is KES 10.";
                return RedirectToAction(nameof(Index));
            }

            // Normalize returns a result type, not a bare string - the same
            // Ok/Fail pattern used throughout the SMS pipeline, so a failure
            // carries a reason rather than just becoming a null.
            var normalized = PhoneNumberNormalizer.Normalize(phoneNumber);

            // Normalized is nullable on the record even when IsValid is true,
            // so both are checked - the compiler cannot otherwise prove the
            // string isn't null on the success path.
            if (!normalized.IsValid || normalized.Normalized == null)
            {
                TempData["Error"] = normalized.Error ?? "That phone number doesn't look right.";
                return RedirectToAction(nameof(Index));
            }

            var user = await _userManager.GetUserAsync(User);

            // The row is created BEFORE the STK push is sent, in Pending
            // state. If Safaricom's callback never arrives - a real
            // possibility with Daraja - there is still evidence the attempt
            // happened, rather than nothing at all.
            var transaction = new MpesaTransaction
            {
                CompanyId = companyId.Value,
                PhoneNumber = normalized.Normalized,
                AmountKes = amount,
                Status = MpesaTransactionStatus.Pending,
                InitiatedByUserId = user?.Id
            };

            _db.MpesaTransactions.Add(transaction);
            await _db.SaveChangesAsync();

            var result = await _mpesa.InitiateStkPushAsync(
                normalized.Normalized, amount, account.PaybillAccountRef,
                "SMS unit top-up");

            if (!result.Success)
            {
                transaction.Status = MpesaTransactionStatus.Failed;
                transaction.ResultDescription = result.Error;
                await _db.SaveChangesAsync();

                TempData["Error"] = result.Error ?? "Could not start the M-Pesa payment.";
                return RedirectToAction(nameof(Index));
            }

            // CheckoutRequestId is the idempotency key the callback carries
            // back. Stored now so the callback can find this exact row
            // regardless of how many times Safaricom retries the webhook.
            transaction.MerchantRequestId = result.MerchantRequestId;
            transaction.CheckoutRequestId = result.CheckoutRequestId;
            await _db.SaveChangesAsync();

            TempData["Info"] = "Check your phone and enter your M-Pesa PIN to complete the payment.";
            return RedirectToAction(nameof(Index));
        }
    }
}