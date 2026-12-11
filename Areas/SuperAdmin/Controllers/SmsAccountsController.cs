using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Threading;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services.Sms;

namespace BomaFiti.Areas.SuperAdmin.Controllers
{
    /// <summary>
    /// SuperAdmin management of tenant SMS and airtime accounts: provisioning
    /// sender IDs, per-tenant credentials, commercial rates, and manual unit
    /// adjustments.
    ///
    /// SuperAdmin only, deliberately - a company admin must never be able to
    /// set their own sell rate, credit their own balance, or switch on their
    /// own airtime disbursement.
    /// </summary>
    [Area("SuperAdmin")]
    [Authorize(Policy = "AreaAccess:console:sms-accounts")]
    public class SmsAccountsController : Controller
    {
        private readonly BomaPlatformDbContext _db;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IConfiguration _configuration;
        private readonly ISmsBalanceService _balanceService;

        public SmsAccountsController(
            BomaPlatformDbContext db,
            UserManager<ApplicationUser> userManager,
            IConfiguration configuration,
            ISmsBalanceService balanceService)
        {
            _db = db;
            _userManager = userManager;
            _configuration = configuration;
            _balanceService = balanceService;
        }

        /// <summary>
        /// Lists tenant SMS accounts, with Boma Fiti's platform account shown
        /// separately.
        ///
        /// Trustline is EXCLUDED from the tenant list and from the tenant
        /// totals, because it is the reseller whose pool funds every tenant
        /// credit - counting it alongside its own children would double count
        /// the same units and make "held by tenants" meaningless.
        /// </summary>
        public async Task<IActionResult> Index()
        {
            var trustlineSlug = BomaFiti.Data.Seed.DbSeeder.BomaPlatformCompanySlug;

            var companies = await _db.Companies
                .Where(c => c.Slug != trustlineSlug)
                .OrderBy(c => c.Name)
                .ToListAsync();

            var accounts = await _db.SmsAccounts.ToListAsync();
            ViewBag.AccountsByCompany = accounts.ToDictionary(a => a.CompanyId);

            var trustline = await _db.Companies.FirstOrDefaultAsync(c => c.Slug == trustlineSlug);
            var trustlineAccount = trustline == null
                ? null
                : accounts.FirstOrDefault(a => a.CompanyId == trustline.Id);

            ViewBag.ParentBalance = trustlineAccount?.AdvantaReportedBalance;
            ViewBag.ParentCheckedAtUtc = trustlineAccount?.AdvantaBalanceCheckedAtUtc;
            ViewBag.ParentSenderId = trustlineAccount?.SenderId;
            ViewBag.TrustlineCompanyId = trustline?.Id;

            var tenantAccounts = accounts
                .Where(a => trustline == null || a.CompanyId != trustline.Id)
                .ToList();

            ViewBag.TenantAdvantaTotal = tenantAccounts.Sum(a => a.AdvantaReportedBalance ?? 0m);
            ViewBag.CompaniesWithCredentials = tenantAccounts
                .Count(a => !string.IsNullOrWhiteSpace(a.AdvantaApiKey));

            return View(companies);
        }

        [HttpGet]
        public async Task<IActionResult> Provision(int companyId)
        {
            var company = await _db.Companies.FindAsync(companyId);
            if (company == null) return NotFound();

            var account = await _db.SmsAccounts.FirstOrDefaultAsync(a => a.CompanyId == companyId);

            var model = new ProvisionSmsAccountViewModel
            {
                CompanyId = company.Id,
                CompanyName = company.Name,
                CurrentBalance = account?.UnitBalance ?? 0m,
                SenderId = account?.SenderId ?? string.Empty,
                AdvantaChildId = account?.AdvantaChildId,
                AdvantaPartnerId = account?.AdvantaPartnerId,
                AdvantaApiKey = account?.AdvantaApiKey,
                AirtimeAppKey = account?.AirtimeAppKey,
                AirtimeAppToken = account?.AirtimeAppToken,
                AirtimeEnabled = account?.AirtimeEnabled ?? false,
                SellRatePerUnit = account?.SellRatePerUnit ?? 0.80m,
                PaybillAccountRef = account?.PaybillAccountRef,
                IsActive = account?.IsActive ?? true,
                AdvantaReportedBalance = account?.AdvantaReportedBalance,
                AdvantaBalanceCheckedAtUtc = account?.AdvantaBalanceCheckedAtUtc
            };

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Provision(ProvisionSmsAccountViewModel model)
        {
            var company = await _db.Companies.FindAsync(model.CompanyId);
            if (company == null) return NotFound();

            model.CompanyName = company.Name;

            var account = await _db.SmsAccounts.FirstOrDefaultAsync(a => a.CompanyId == model.CompanyId);

            model.CurrentBalance = account?.UnitBalance ?? 0m;
            model.AdvantaReportedBalance = account?.AdvantaReportedBalance;
            model.AdvantaBalanceCheckedAtUtc = account?.AdvantaBalanceCheckedAtUtc;

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            // Sender IDs must be unique across the platform: two companies
            // sending under the same ID would make delivery reports and
            // recipient replies impossible to attribute correctly.
            var senderTaken = await _db.SmsAccounts
                .AnyAsync(a => a.SenderId == model.SenderId && a.CompanyId != model.CompanyId);

            if (senderTaken)
            {
                ModelState.AddModelError(nameof(model.SenderId),
                    "That sender ID is already in use by another company.");
                return View(model);
            }

            if (!string.IsNullOrWhiteSpace(model.PaybillAccountRef))
            {
                var refTaken = await _db.SmsAccounts
                    .AnyAsync(a => a.PaybillAccountRef == model.PaybillAccountRef && a.CompanyId != model.CompanyId);

                if (refTaken)
                {
                    ModelState.AddModelError(nameof(model.PaybillAccountRef),
                        "That paybill reference is already in use - payments would be credited to the wrong company.");
                    return View(model);
                }
            }

            if (account == null)
            {
                account = new SmsAccount
                {
                    CompanyId = model.CompanyId,
                    UnitBalance = 0m // balance only ever moves via the ledger
                };
                _db.SmsAccounts.Add(account);
            }

            account.SenderId = model.SenderId?.Trim() ?? string.Empty;
            account.AdvantaChildId = model.AdvantaChildId?.Trim();
            account.AdvantaPartnerId = model.AdvantaPartnerId?.Trim();
            account.SellRatePerUnit = model.SellRatePerUnit;
            account.PaybillAccountRef = model.PaybillAccountRef?.Trim();
            account.IsActive = model.IsActive;

            // The API key field renders as a password input, which browsers do
            // not repopulate on redisplay. Overwriting the stored key with an
            // empty submission would silently wipe working credentials, so a
            // blank value means "leave unchanged" rather than "clear".
            if (!string.IsNullOrWhiteSpace(model.AdvantaApiKey))
            {
                account.AdvantaApiKey = model.AdvantaApiKey.Trim();
            }

            account.AirtimeAppKey = model.AirtimeAppKey?.Trim();
            account.AirtimeEnabled = model.AirtimeEnabled;

            // Same blank-means-unchanged handling as the SMS API key, and it
            // matters more here: Advanta shows an App-Token once at generation
            // and never again, so a wiped one cannot be recovered - only
            // replaced by generating a new one, which invalidates any other
            // token already in use.
            if (!string.IsNullOrWhiteSpace(model.AirtimeAppToken))
            {
                account.AirtimeAppToken = model.AirtimeAppToken.Trim();
            }

            await _db.SaveChangesAsync();

            TempData["StatusMessage"] = $"SMS account saved for {company.Name}.";
            return RedirectToAction(nameof(Provision), new { companyId = model.CompanyId });
        }

        /// <summary>
        /// Verifies one tenant's Advanta credentials by reading their balance.
        ///
        /// Read-only and free, which makes it the right way to prove a key
        /// works - the alternative is discovering a typo when a real send
        /// fails, which is slower and less clear about the cause.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> TestConnection(int companyId, CancellationToken cancellationToken)
        {
            var result = await _balanceService.RefreshTenantBalanceAsync(companyId, cancellationToken);

            TempData["StatusMessage"] = result.Success
                ? $"Connected successfully. Advanta reports {result.Balance:N2} units for this account."
                : $"Connection failed: {result.Error}";

            TempData["TestSucceeded"] = result.Success;

            return RedirectToAction(nameof(Provision), new { companyId });
        }

        [HttpGet]
        public async Task<IActionResult> Adjust(int companyId)
        {
            var company = await _db.Companies.FindAsync(companyId);
            if (company == null) return NotFound();

            var account = await _db.SmsAccounts.FirstOrDefaultAsync(a => a.CompanyId == companyId);
            if (account == null)
            {
                TempData["StatusMessage"] = "Provision an SMS account for this company first.";
                return RedirectToAction(nameof(Provision), new { companyId });
            }

            return View(new AdjustUnitsViewModel
            {
                CompanyId = companyId,
                CompanyName = company.Name,
                CurrentBalance = account.UnitBalance
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Adjust(AdjustUnitsViewModel model)
        {
            var company = await _db.Companies.FindAsync(model.CompanyId);
            if (company == null) return NotFound();

            model.CompanyName = company.Name;

            var account = await _db.SmsAccounts.FirstOrDefaultAsync(a => a.CompanyId == model.CompanyId);
            if (account == null) return NotFound();

            model.CurrentBalance = account.UnitBalance;

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            if (model.Units <= 0)
            {
                ModelState.AddModelError(nameof(model.Units),
                    "Enter a positive number and choose credit or debit above.");
                return View(model);
            }

            var signedUnits = model.IsCredit ? model.Units : -model.Units;

            if (!model.IsCredit && account.UnitBalance < model.Units)
            {
                ModelState.AddModelError(nameof(model.Units),
                    $"Cannot debit {model.Units:N0} units - the balance is only {account.UnitBalance:N0}.");
                return View(model);
            }

            // Idempotency: the same reference can never be applied twice to
            // one account. This is what stops a duplicate M-Pesa code being
            // credited a second time. A unique index enforces it at the
            // database level too, which is what actually closes the race
            // between two concurrent writes.
            if (!string.IsNullOrWhiteSpace(model.ExternalReference))
            {
                var duplicate = await _db.UnitTransactions
                    .AnyAsync(t => t.SmsAccountId == account.Id
                                && t.ExternalReference == model.ExternalReference);

                if (duplicate)
                {
                    ModelState.AddModelError(nameof(model.ExternalReference),
                        "That reference has already been recorded for this account.");
                    return View(model);
                }
            }

            var user = await _userManager.GetUserAsync(User);
            var costRate = _configuration.GetValue<decimal>("Advanta:CostRatePerUnit", 0.20m);

            await using var tx = await _db.Database.BeginTransactionAsync();

            account.UnitBalance += signedUnits;

            _db.UnitTransactions.Add(new UnitTransaction
            {
                SmsAccountId = account.Id,
                Type = model.IsCredit ? UnitTransactionType.Purchase : UnitTransactionType.Adjustment,
                Units = signedUnits,
                BalanceAfter = account.UnitBalance,
                AmountKes = model.AmountKes,
                // Rates are snapshotted onto the transaction so a later rate
                // change never rewrites what this one actually cost.
                SellRatePerUnit = model.IsCredit ? account.SellRatePerUnit : null,
                CostRatePerUnit = model.IsCredit ? costRate : null,
                ExternalReference = model.ExternalReference,
                Notes = model.Notes,
                PerformedByUserId = user?.Id
            });

            await _db.SaveChangesAsync();
            await tx.CommitAsync();

            TempData["StatusMessage"] =
                $"{(model.IsCredit ? "Credited" : "Debited")} {model.Units:N0} units " +
                $"{(model.IsCredit ? "to" : "from")} {company.Name}. New balance: {account.UnitBalance:N0}.";

            return RedirectToAction(nameof(Index));
        }

        /// <summary>
        /// Full ledger history for one company - the audit trail behind
        /// whatever their current balance says.
        ///
        /// Kept available by direct URL even though the ledger column has been
        /// removed from the accounts list, because the underlying record still
        /// matters for billing questions - it is simply not useful enough to
        /// occupy space on the overview page.
        /// </summary>
        public async Task<IActionResult> Ledger(int companyId)
        {
            var company = await _db.Companies.FindAsync(companyId);
            if (company == null) return NotFound();

            var account = await _db.SmsAccounts.FirstOrDefaultAsync(a => a.CompanyId == companyId);
            if (account == null) return NotFound();

            ViewBag.CompanyName = company.Name;
            ViewBag.CurrentBalance = account.UnitBalance;
            ViewBag.CompanyId = companyId;

            var transactions = await _db.UnitTransactions
                .Where(t => t.SmsAccountId == account.Id)
                .OrderByDescending(t => t.CreatedAtUtc)
                .Take(500)
                .ToListAsync();

            return View(transactions);
        }
    }
}