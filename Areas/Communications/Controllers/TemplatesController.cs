using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services;
using BomaFiti.Services.Sms;

namespace BomaFiti.Areas.Communications.Controllers
{
    /// <summary>
    /// Saved message bodies a company can reuse.
    ///
    /// Any member of the company can create and use templates - they are a
    /// convenience rather than a permission boundary, and restricting them to
    /// admins would mean the people actually sending messages cannot save the
    /// wording they use every month.
    /// </summary>
    [Area("Communications")]
    [Authorize(Policy = "ModuleAccess:communications")]
    [Authorize(Policy = "AreaAccess:communications:templates")]
    public class TemplatesController : Controller
    {
        private readonly BomaPlatformDbContext _db;
        private readonly ICurrentCompanyContext _companyContext;
        private readonly UserManager<ApplicationUser> _userManager;

        public TemplatesController(
            BomaPlatformDbContext db,
            ICurrentCompanyContext companyContext,
            UserManager<ApplicationUser> userManager)
        {
            _db = db;
            _companyContext = companyContext;
            _userManager = userManager;
        }

        private async Task SetCompanyNameAsync(int companyId)
        {
            var company = await _db.Companies.FindAsync(companyId);
            ViewBag.CompanyName = company?.Name;
        }

        public async Task<IActionResult> Index()
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            await SetCompanyNameAsync(companyId.Value);

            // Most-used first, then most recent. Ordering by usage surfaces
            // what the company actually relies on, rather than burying a
            // monthly bill reminder below one-off drafts.
            var templates = await _db.SmsTemplates
                .Where(t => t.CompanyId == companyId)
                .OrderByDescending(t => t.TimesUsed)
                .ThenByDescending(t => t.CreatedAtUtc)
                .ToListAsync();

            return View(templates);
        }

        [HttpGet]
        public async Task<IActionResult> Create()
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            await SetCompanyNameAsync(companyId.Value);
            return View(new SmsTemplateViewModel());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(SmsTemplateViewModel model)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            await SetCompanyNameAsync(companyId.Value);

            if (!ModelState.IsValid) return View(model);

            var name = model.Name.Trim();

            var exists = await _db.SmsTemplates
                .AnyAsync(t => t.CompanyId == companyId && t.Name == name);

            if (exists)
            {
                ModelState.AddModelError(nameof(model.Name),
                    "A template with that name already exists.");
                return View(model);
            }

            var user = await _userManager.GetUserAsync(User);

            _db.SmsTemplates.Add(new SmsTemplate
            {
                CompanyId = companyId.Value,
                Name = name,
                Body = model.Body.Trim(),
                CreatedByUserId = user?.Id
            });

            await _db.SaveChangesAsync();

            TempData["StatusMessage"] = $"Saved template '{name}'.";
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            await SetCompanyNameAsync(companyId.Value);

            var template = await _db.SmsTemplates
                .FirstOrDefaultAsync(t => t.Id == id && t.CompanyId == companyId);

            if (template == null) return NotFound();

            return View(new SmsTemplateViewModel
            {
                Id = template.Id,
                Name = template.Name,
                Body = template.Body,
                TimesUsed = template.TimesUsed,
                LastUsedAtUtc = template.LastUsedAtUtc
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(SmsTemplateViewModel model)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            await SetCompanyNameAsync(companyId.Value);

            var template = await _db.SmsTemplates
                .FirstOrDefaultAsync(t => t.Id == model.Id && t.CompanyId == companyId);

            if (template == null) return NotFound();

            // Repopulated so a validation failure redisplays the real usage
            // figures rather than zeroes from the posted form.
            model.TimesUsed = template.TimesUsed;
            model.LastUsedAtUtc = template.LastUsedAtUtc;

            if (!ModelState.IsValid) return View(model);

            var name = model.Name.Trim();

            var clash = await _db.SmsTemplates
                .AnyAsync(t => t.CompanyId == companyId && t.Name == name && t.Id != template.Id);

            if (clash)
            {
                ModelState.AddModelError(nameof(model.Name),
                    "Another template already uses that name.");
                return View(model);
            }

            template.Name = name;
            template.Body = model.Body.Trim();

            await _db.SaveChangesAsync();

            TempData["StatusMessage"] = $"Updated template '{name}'.";
            return RedirectToAction(nameof(Index));
        }
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var template = await _db.SmsTemplates
                .FirstOrDefaultAsync(t => t.Id == id && t.CompanyId == companyId);

            if (template == null) return NotFound();

            // Hard delete rather than soft: a template is a convenience with
            // no historical significance. Campaigns store their own message
            // body, so removing a template cannot orphan anything.
            var name = template.Name;
            _db.SmsTemplates.Remove(template);
            await _db.SaveChangesAsync();

            TempData["StatusMessage"] = $"Deleted template '{name}'.";
            return RedirectToAction(nameof(Index));
        }

        /// <summary>
        /// Returns a company's templates as JSON, for the picker on the send
        /// pages.
        ///
        /// Usage is NOT counted here - this fires whenever a send page loads,
        /// so counting would record intent rather than use. The increment
        /// happens in Use() instead, when a template is actually chosen.
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> List()
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var templates = await _db.SmsTemplates
                .Where(t => t.CompanyId == companyId)
                .OrderByDescending(t => t.TimesUsed)
                .ThenBy(t => t.Name)
                .Select(t => new { t.Id, t.Name, t.Body })
                .ToListAsync();

            return Json(templates);
        }

        /// <summary>
        /// Records that a template was used, and returns its body.
        ///
        /// Separate from List() so the usage count reflects deliberate
        /// selection rather than a page load.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Use(int id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var template = await _db.SmsTemplates
                .FirstOrDefaultAsync(t => t.Id == id && t.CompanyId == companyId);

            if (template == null) return NotFound();

            template.TimesUsed++;
            template.LastUsedAtUtc = DateTime.UtcNow;
            await _db.SaveChangesAsync();

            return Json(new { body = template.Body });
        }
    }
}