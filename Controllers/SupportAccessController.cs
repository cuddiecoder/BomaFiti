using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services;

namespace BomaFiti.Controllers
{
    [Authorize(Roles = AppRoles.AnyPlatform)]
    public class SupportAccessController : Controller
    {
        private readonly BomaPlatformDbContext _db;
        private readonly UserManager<ApplicationUser> _userManager;

        public SupportAccessController(BomaPlatformDbContext db, UserManager<ApplicationUser> userManager)
        {
            _db = db;
            _userManager = userManager;
        }

        // Class level lets any platform user in; this adds the console-level
        // gate, so a platform admin needs Read on Companies to open a session.
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Policy = "AreaAccess:console:companies:read")]
        public async Task<IActionResult> AccessCompany(int companyId)
        {
            var company = await _db.Companies.FindAsync(companyId);
            if (company == null)
            {
                return NotFound();
            }
            if (!company.IsActive || company.AccountStatus != CompanyAccountStatus.Active)
            {
                TempData["StatusMessage"] = "This company is suspended or unsubscribed. Reactivate it before opening support access.";
                return RedirectToAction("Index", "Companies", new { area = "SuperAdmin" });
            }

            var operatorUser = await _userManager.GetUserAsync(User);

            _db.ImpersonationLogs.Add(new ImpersonationLog
            {
                // The column name predates the PlatformAdmin role. It records
                // whichever platform user opened the session, so every support
                // visit is attributed to a person.
                SuperAdminUserId = operatorUser!.Id,
                CompanyId = companyId
            });
            await _db.SaveChangesAsync();

            HttpContext.Session.SetInt32(CurrentCompanyContext.SessionKey, companyId);

            return RedirectToAction("Index", "Overview", new { area = "Dashboard" });
        }

        // Ending a session needs no extra grant; any platform user may do it.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ReturnToOperator()
        {
            var companyId = HttpContext.Session.GetInt32(CurrentCompanyContext.SessionKey);
            HttpContext.Session.Remove(CurrentCompanyContext.SessionKey);

            if (companyId != null)
            {
                var operatorUser = await _userManager.GetUserAsync(User);
                var openLog = await _db.ImpersonationLogs
                    .Where(l => l.SuperAdminUserId == operatorUser!.Id && l.CompanyId == companyId && l.EndedAtUtc == null)
                    .OrderByDescending(l => l.StartedAtUtc)
                    .FirstOrDefaultAsync();

                if (openLog != null)
                {
                    openLog.EndedAtUtc = DateTime.UtcNow;
                    await _db.SaveChangesAsync();
                }
            }

            return RedirectToAction("Index", "Overview", new { area = "SuperAdmin" });
        }
    }
}
