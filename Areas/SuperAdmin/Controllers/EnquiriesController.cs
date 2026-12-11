using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Threading.Tasks;
using Trustline.Shop;
using BomaFiti.Models;

namespace BomaFiti.Areas.SuperAdmin.Controllers
{
    /// <summary>
    /// Contact enquiries submitted through the public site.
    ///
    /// Read here rather than emailed-and-forgotten because email is the less
    /// reliable of the two: it can be filtered, missed, or sent to someone who
    /// has left. A page anyone can check, with an explicit handled flag, means
    /// an enquiry cannot quietly disappear.
    ///
    /// Not scoped by company - the contact form belongs to Boma Fiti's own
    /// marketing site, so there is only ever one set of enquiries. If tenants
    /// later get their own public sites, this would need the same CompanyId
    /// treatment as everything else.
    /// </summary>
    [Area("SuperAdmin")]
    [Authorize(Policy = "AreaAccess:console:enquiries")]
    public class EnquiriesController : Controller
    {
        private readonly ShopDbContext _shop;

        public EnquiriesController(ShopDbContext shop)
        {
            _shop = shop;
        }

        public async Task<IActionResult> Index(bool? handled, string? search)
        {
            var query = _shop.ContactSubmissions.AsQueryable();

            // Defaults to showing unhandled only. An inbox that opens on
            // everything ever received buries the thing you actually came to
            // look at under months of dealt-with enquiries.
            var showHandled = handled ?? false;

            if (!showHandled)
            {
                query = query.Where(s => !s.IsHandled);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                query = query.Where(s => s.Name.Contains(term)
                                      || s.Email.Contains(term)
                                      || (s.Organisation != null && s.Organisation.Contains(term))
                                      || s.Message.Contains(term));
            }

            var enquiries = await query
                .OrderByDescending(s => s.CreatedAtUtc)
                .Take(200)
                .ToListAsync();

            ViewBag.ShowHandled = showHandled;
            ViewBag.Search = search;

            ViewBag.UnhandledCount = await _shop.ContactSubmissions.CountAsync(s => !s.IsHandled);
            ViewBag.TotalCount = await _shop.ContactSubmissions.CountAsync();

            var since = DateTime.UtcNow.AddDays(-30);
            ViewBag.Last30Days = await _shop.ContactSubmissions
                .CountAsync(s => s.CreatedAtUtc >= since);

            return View(enquiries);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MarkHandled(int id, bool handled)
        {
            var enquiry = await _shop.ContactSubmissions.FindAsync(id);
            if (enquiry == null) return NotFound();

            enquiry.IsHandled = handled;
            await _shop.SaveChangesAsync();

            TempData["StatusMessage"] = handled
                ? $"Marked the enquiry from {enquiry.Name} as handled."
                : $"Reopened the enquiry from {enquiry.Name}.";

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var enquiry = await _shop.ContactSubmissions.FindAsync(id);
            if (enquiry == null) return NotFound();

            // A hard delete, unlike contacts and products which are
            // deactivated. An enquiry has no downstream references - nothing
            // links to it - so there is nothing for a soft delete to protect.
            var name = enquiry.Name;
            _shop.ContactSubmissions.Remove(enquiry);
            await _shop.SaveChangesAsync();

            TempData["StatusMessage"] = $"Deleted the enquiry from {name}.";
            return RedirectToAction(nameof(Index));
        }
    }
}