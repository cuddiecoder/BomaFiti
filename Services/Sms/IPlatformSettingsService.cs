using Microsoft.EntityFrameworkCore;
using System.Threading;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;

namespace BomaFiti.Services.Sms
{
    public interface IPlatformSettingsService
    {
        /// <summary>
        /// Returns the single settings row, creating it on first access.
        /// Callers never have to handle a null - an unconfigured platform
        /// yields a row with empty credentials rather than nothing at all,
        /// which keeps every call site free of null checks.
        /// </summary>
        Task<PlatformSettings> GetAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// Boma Fiti's own reseller credentials, or null when they have not
        /// been configured yet. Null is meaningful here (unlike GetAsync)
        /// because a caller about to hit the gateway genuinely cannot proceed
        /// without them, and should say so rather than send empty strings and
        /// get back an opaque "invalid credentials" error.
        /// </summary>
        Task<AdvantaCredentials?> GetResellerCredentialsAsync(CancellationToken cancellationToken = default);
    }

    public class PlatformSettingsService : IPlatformSettingsService
    {
        private readonly BomaPlatformDbContext _db;

        public PlatformSettingsService(BomaPlatformDbContext db)
        {
            _db = db;
        }

        public async Task<PlatformSettings> GetAsync(CancellationToken cancellationToken = default)
        {
            // OrderBy(Id) rather than FirstOrDefault on an unordered set: if a
            // duplicate row ever existed, this at least makes which one wins
            // deterministic instead of dependent on storage order.
            var settings = await _db.PlatformSettings
                .OrderBy(s => s.Id)
                .FirstOrDefaultAsync(cancellationToken);

            if (settings != null)
            {
                return settings;
            }

            settings = new PlatformSettings();
            _db.PlatformSettings.Add(settings);
            await _db.SaveChangesAsync(cancellationToken);

            return settings;
        }

        public async Task<AdvantaCredentials?> GetResellerCredentialsAsync(
            CancellationToken cancellationToken = default)
        {
            var settings = await GetAsync(cancellationToken);

            if (string.IsNullOrWhiteSpace(settings.AdvantaApiKey) ||
                string.IsNullOrWhiteSpace(settings.AdvantaPartnerId))
            {
                return null;
            }

            return new AdvantaCredentials(settings.AdvantaApiKey, settings.AdvantaPartnerId,
                settings.AdvantaBaseUrl);
        }
    }
}
