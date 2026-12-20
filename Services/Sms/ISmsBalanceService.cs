using Microsoft.EntityFrameworkCore;
using System;
using System.Threading;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;

namespace BomaFiti.Services.Sms
{
    /// <summary>
    /// Outcome of a balance read, carrying enough detail for the UI to
    /// explain a failure rather than just showing a stale number with no
    /// indication that the refresh did not work.
    /// </summary>
    public record BalanceRefreshResult(
        bool Success,
        decimal? Balance,
        DateTime? CheckedAtUtc,
        string? Error);

    public interface ISmsBalanceService
    {
        /// <summary>Refreshes Boma Fiti's own reseller balance from Advanta.</summary>
        Task<BalanceRefreshResult> RefreshParentBalanceAsync(CancellationToken cancellationToken = default);

        /// <summary>Refreshes one tenant company's Advanta balance.</summary>
        Task<BalanceRefreshResult> RefreshTenantBalanceAsync(int companyId, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Reads real balances from Advanta and stores the result locally.
    ///
    /// EXPLICIT REFRESH ONLY:
    /// Balances update only when someone presses a refresh button - there is
    /// deliberately no automatic polling. The trade-off is that a displayed
    /// balance may be out of date, which is why every figure is shown with
    /// the timestamp of when it was last read. Showing a stale number that
    /// is honestly labelled as stale is better than either making every page
    /// load wait on Advanta, or showing a stale number as though it were live.
    ///
    /// WHY THIS IS SEPARATE FROM THE LEDGER:
    /// The figure fetched here is what Advanta says is actually spendable.
    /// SmsAccount.UnitBalance is what Boma Fiti's own ledger says the tenant
    /// bought. They are not the same number and are not expected to match -
    /// see the note on SmsAccount.AdvantaReportedBalance. Overwriting one
    /// with the other would destroy the ability to reconcile them.
    /// </summary>
    public class SmsBalanceService : ISmsBalanceService
    {
        private readonly BomaPlatformDbContext _db;
        private readonly IAdvantaSmsClient _gateway;
        private readonly IPlatformSettingsService _platformSettings;
        private readonly ILogger<SmsBalanceService> _logger;
        private readonly CustomSmsGatewaySettingsProtector _customSettingsProtector;

        public SmsBalanceService(
            BomaPlatformDbContext db,
            IAdvantaSmsClient gateway,
            IPlatformSettingsService platformSettings,
            ILogger<SmsBalanceService> logger,
            CustomSmsGatewaySettingsProtector customSettingsProtector)
        {
            _db = db;
            _gateway = gateway;
            _platformSettings = platformSettings;
            _logger = logger;
            _customSettingsProtector = customSettingsProtector;
        }

        public async Task<BalanceRefreshResult> RefreshParentBalanceAsync(
            CancellationToken cancellationToken = default)
        {
            var settings = await _platformSettings.GetAsync(cancellationToken);
            var credentials = await _platformSettings.GetResellerCredentialsAsync(cancellationToken);

            if (credentials == null)
            {
                return new BalanceRefreshResult(false, settings.ParentBalance,
                    settings.ParentBalanceCheckedAtUtc,
                    "Boma Fiti's Advanta reseller credentials have not been configured yet.");
            }

            var result = await _gateway.GetBalanceAsync(credentials, cancellationToken);

            if (!result.Success)
            {
                _logger.LogWarning("Parent balance refresh failed: {Error}", result.Error);

                // The previously-stored figure is deliberately left untouched
                // on failure. Clearing it would replace a slightly stale but
                // real number with nothing, which is strictly less useful.
                return new BalanceRefreshResult(false, settings.ParentBalance,
                    settings.ParentBalanceCheckedAtUtc, result.Error);
            }

            settings.ParentBalance = result.Credit;
            settings.ParentBalanceCheckedAtUtc = DateTime.UtcNow;
            await _db.SaveChangesAsync(cancellationToken);

            return new BalanceRefreshResult(true, result.Credit, settings.ParentBalanceCheckedAtUtc, null);
        }

        public async Task<BalanceRefreshResult> RefreshTenantBalanceAsync(
            int companyId, CancellationToken cancellationToken = default)
        {
            var account = await _db.SmsAccounts
                .FirstOrDefaultAsync(a => a.CompanyId == companyId, cancellationToken);

            if (account == null)
            {
                return new BalanceRefreshResult(false, null, null,
                    "This company has no SMS account configured.");
            }

            if (string.Equals(account.SmsProvider, "Custom", StringComparison.OrdinalIgnoreCase) ? _customSettingsProtector.Unprotect(account.CustomSmsGatewaySettingsProtected) == null : string.IsNullOrWhiteSpace(account.AdvantaApiKey) || string.IsNullOrWhiteSpace(account.AdvantaPartnerId))
            {
                return new BalanceRefreshResult(false, account.AdvantaReportedBalance,
                    account.AdvantaBalanceCheckedAtUtc,
                    "This company's Advanta credentials have not been configured yet.");
            }

            var credentials = SmsGatewayAccountCredentials.Create(account, _customSettingsProtector);
            var result = await _gateway.GetBalanceAsync(credentials, cancellationToken);

            if (!result.Success)
            {
                _logger.LogWarning(
                    "Balance refresh failed for company {CompanyId}: {Error}", companyId, result.Error);

                return new BalanceRefreshResult(false, account.AdvantaReportedBalance,
                    account.AdvantaBalanceCheckedAtUtc, result.Error);
            }

            account.AdvantaReportedBalance = result.Credit;
            account.AdvantaBalanceCheckedAtUtc = DateTime.UtcNow;
            await _db.SaveChangesAsync(cancellationToken);

            return new BalanceRefreshResult(true, result.Credit, account.AdvantaBalanceCheckedAtUtc, null);
        }
    }
}
