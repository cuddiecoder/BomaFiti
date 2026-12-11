using System.Threading.Tasks;

namespace BomaFiti.Services
{
    public interface ICurrentCompanyContext
    {
        /// <summary>
        /// The CompanyId every Dashboard/Team page should actually operate
        /// against for this request - the signed-in user's own company,
        /// UNLESS a SuperAdmin is currently in "Acting As" support mode,
        /// in which case this returns the company being accessed instead.
        /// </summary>
        Task<int?> GetEffectiveCompanyIdAsync();

        Task<bool> IsActingAsAsync();
    }
}