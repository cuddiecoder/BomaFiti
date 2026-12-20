using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services;

namespace BomaFiti.Areas.Dashboard.Controllers
{
    [Area("Dashboard")]
    [Authorize(Roles = AppRoles.Owner + "," + AppRoles.SuperAdmin)]
    public class SettingsController : Controller
    {
        private readonly BomaPlatformDbContext _db;
        private readonly ICurrentCompanyContext _companyContext;

        public SettingsController(BomaPlatformDbContext db, ICurrentCompanyContext companyContext)
        {
            _db = db;
            _companyContext = companyContext;
        }

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var company = await _db.Companies.FindAsync(companyId.Value);
            if (company == null) return NotFound();

            ViewBag.CompanyName = company.Name;

            var model = new EditCompanyViewModel
            {
                Name = company.Name,
                LogoUrl = company.LogoUrl,
                Slug = company.Slug
            };

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Index(EditCompanyViewModel model)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var company = await _db.Companies.FindAsync(companyId.Value);
            if (company == null) return NotFound();

            if (!ModelState.IsValid)
            {
                model.Slug = company.Slug;
                ViewBag.CompanyName = company.Name;
                return View(model);
            }

            company.Name = model.Name;
            company.LogoUrl = model.LogoUrl;
            await _db.SaveChangesAsync();

            TempData["StatusMessage"] = "Company settings updated.";
            return RedirectToAction(nameof(Index));
        }
    }
}