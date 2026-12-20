using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Threading.Tasks;
using Trustline.Boma.Data;
using Trustline.Boma.Models;
using Trustline.Boma.Services;
using BomaFiti.Services;
using BomaFiti.Services.Boma;
using System;
using System.Linq;
using System.Security.Claims;
using System.Threading;

namespace BomaFiti.Areas.Boma.Controllers
{
    [Area("Boma")]
    [Authorize(Policy = "ModuleAccess:boma")]
    [Authorize(Policy = "AreaAccess:boma:properties")]
    public class PropertiesController : Controller
    {
        private readonly BomaDbContext _boma;
        private readonly ICurrentCompanyContext _companyContext;
        private readonly IInvoiceGenerator _invoiceGenerator;
        private readonly IWebHostEnvironment _environment;

        public PropertiesController(BomaDbContext boma, ICurrentCompanyContext companyContext, IInvoiceGenerator invoiceGenerator, IWebHostEnvironment environment)
        {
            _boma = boma;
            _companyContext = companyContext;
            _invoiceGenerator = invoiceGenerator;
            _environment = environment;
        }

        [HttpGet]
        public async Task<IActionResult> IssueInvoices(int id, DateTime? month, DateTime? waterMonth, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var property = await _boma.Properties.Include(p => p.Units)
                .FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == companyId, ct);
            if (property == null) return NotFound();
            var period = InvoiceGenerator.FirstOfMonth(month ?? DateTime.UtcNow);
            var leases = await _boma.Leases.Include(l => l.Tenant).Include(l => l.Unit)
                .Where(l => l.IsActive && l.Unit.PropertyId == id).OrderBy(l => l.Unit.UnitNumber).ToListAsync(ct);
            var invoiceUnitIds = await _boma.Invoices.Where(i => i.CompanyId == companyId && i.PeriodStart == period && i.Status != InvoiceStatus.Void)
                .Select(i => i.Lease.UnitId).ToListAsync(ct);
            var readingMonth = InvoiceGenerator.FirstOfMonth(waterMonth ?? period.AddMonths(-1));
            var readingUnitIds = await _boma.WaterMeterReadings.Where(r => r.Unit.PropertyId == id &&
                    (r.MonthStart == readingMonth || (r.MonthStart == null && r.ReadingDate >= readingMonth && r.ReadingDate < readingMonth.AddMonths(1))))
                .Select(r => r.UnitId).ToListAsync(ct);
            var historyUnitIds = await _boma.WaterMeterReadings.Where(r => r.Unit.PropertyId == id && r.UnitsConsumed > 0 &&
                    (r.MonthStart == null ? r.ReadingDate < readingMonth : r.MonthStart < readingMonth))
                .Select(r => r.UnitId).Distinct().ToListAsync(ct);
            ViewBag.EstimatedUnitIds = leases.Where(l => !invoiceUnitIds.Contains(l.UnitId) && !readingUnitIds.Contains(l.UnitId) && historyUnitIds.Contains(l.UnitId)).Select(l => l.UnitId).ToHashSet();
            ViewBag.Property = property;
            ViewBag.Month = period;
            ViewBag.WaterMonth = readingMonth;
            ViewBag.Ready = leases.Count(l => !invoiceUnitIds.Contains(l.UnitId) && readingUnitIds.Contains(l.UnitId));
            ViewBag.Estimated = leases.Count(l => !invoiceUnitIds.Contains(l.UnitId) && !readingUnitIds.Contains(l.UnitId) && historyUnitIds.Contains(l.UnitId));
            ViewBag.Already = invoiceUnitIds.Count;
            ViewBag.Blocked = leases.Count(l => !invoiceUnitIds.Contains(l.UnitId) && !readingUnitIds.Contains(l.UnitId) && !historyUnitIds.Contains(l.UnitId));
            ViewBag.Vacant = property.Units.Count(u => u.Status == UnitStatus.Vacant);
            ViewBag.Leases = leases;
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> IssueAll(int id, DateTime month, DateTime? waterMonth, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var owned = await _boma.Properties.AnyAsync(p => p.Id == id && p.CompanyId == companyId, ct);
            if (!owned) return NotFound();
            var period = InvoiceGenerator.FirstOfMonth(month);
            var selectedWaterMonth = InvoiceGenerator.FirstOfMonth(waterMonth ?? period.AddMonths(-1));
            var leaseIds = await _boma.Leases.Where(l => l.IsActive && l.Unit.PropertyId == id && l.Unit.Property.CompanyId == companyId)
                .Select(l => l.Id).ToListAsync(ct);
            var created = 0;
            foreach (var leaseId in leaseIds)
            {
                var result = await _invoiceGenerator.GenerateForLeaseAsync(companyId.Value, leaseId, period,
                    User.FindFirstValue(ClaimTypes.NameIdentifier), ct, selectedWaterMonth);
                if (result.Status == InvoiceBuildStatus.Created) created++;
            }
            TempData["StatusMessage"] = $"Issued {created} invoice(s) for {period:MMMM yyyy}.";
            return RedirectToAction(nameof(IssueInvoices), new { id, month = period, waterMonth = selectedWaterMonth });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> IssueUnitInvoice(int id, int leaseId, DateTime month, DateTime? waterMonth, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var leaseOwned = await _boma.Leases.AnyAsync(l => l.Id == leaseId && l.IsActive && l.Unit.PropertyId == id && l.Unit.Property.CompanyId == companyId, ct);
            if (!leaseOwned) return NotFound();
            var period = InvoiceGenerator.FirstOfMonth(month);
            var selectedWaterMonth = InvoiceGenerator.FirstOfMonth(waterMonth ?? period.AddMonths(-1));
            var result = await _invoiceGenerator.GenerateForLeaseAsync(companyId.Value, leaseId, period,
                User.FindFirstValue(ClaimTypes.NameIdentifier), ct, selectedWaterMonth);
            TempData["StatusMessage"] = result.Message;
            return RedirectToAction(nameof(IssueInvoices), new { id, month = period, waterMonth = selectedWaterMonth });
        }

        public async Task<IActionResult> Index()
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var properties = await _boma.Properties
                .Where(p => p.CompanyId == companyId)
                .Include(p => p.Units)
                .OrderBy(p => p.Name)
                .ToListAsync();

            return View(properties);
        }

        [HttpGet]
        public async Task<IActionResult> ExportCsv(CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var rows = await _boma.Properties.AsNoTracking()
                .Where(p => p.CompanyId == companyId && p.IsActive)
                .Include(p => p.Units)
                .OrderBy(p => p.Name)
                .ToListAsync(ct);
            var bytes = BomaExcelCsv.Create(
                new[] { "Property", "Address", "County", "Town", "Help phone", "Payment instructions", "Units", "Occupied", "Vacant", "Added by" },
                rows.Select(p => new object?[] { p.Name, p.Address, p.County, p.Town, p.HelpPhone, p.PaymentInstructions,
                    p.Units.Count, p.Units.Count(u => u.Status == UnitStatus.Occupied), p.Units.Count(u => u.Status == UnitStatus.Vacant), p.CreatedByName ?? "Historical record" }));
            return File(bytes, "text/csv; charset=utf-8", $"properties-{DateTime.UtcNow:yyyyMMdd}.csv");
        }

        [HttpGet]
        public IActionResult Create()
        {
            return View(new Property());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(Property model)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            if (!string.IsNullOrWhiteSpace(model.County))
            {
                var county = KenyaCounties.Canonical(model.County);
                if (county == null) ModelState.AddModelError(nameof(model.County), "Choose a county from the list.");
                else model.County = county;
            }

            if (model.Latitude is < -90 or > 90) ModelState.AddModelError(nameof(model.Latitude), "Latitude must be between -90 and 90.");
            if (model.Longitude is < -180 or > 180) ModelState.AddModelError(nameof(model.Longitude), "Longitude must be between -180 and 180.");

            if (!ModelState.IsValid) return View(model);

            model.CompanyId = companyId.Value;
            model.IsActive = model.LifecycleStatus == PropertyLifecycleStatus.Active;
            model.CreatedAtUtc = DateTime.UtcNow;
            model.CreatedByUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            model.CreatedByName = User.FindFirstValue(ClaimTypes.GivenName) ?? User.Identity?.Name;
            model.MpesaPaybill = string.IsNullOrWhiteSpace(model.MpesaPaybill)
                ? null
                : new string(model.MpesaPaybill.Where(char.IsAsciiDigit).ToArray());
            _boma.Properties.Add(model);
            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = $"Created '{model.Name}'.";
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var property = await _boma.Properties
                .FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == companyId);

            if (property == null) return NotFound();

            return View(property);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(Property model)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var property = await _boma.Properties
                .FirstOrDefaultAsync(p => p.Id == model.Id && p.CompanyId == companyId);

            if (property == null) return NotFound();
            if (!string.IsNullOrWhiteSpace(model.County))
            {
                var county = KenyaCounties.Canonical(model.County);
                if (county == null) ModelState.AddModelError(nameof(model.County), "Choose a county from the list.");
                else model.County = county;
            }
            if (model.Latitude is < -90 or > 90) ModelState.AddModelError(nameof(model.Latitude), "Latitude must be between -90 and 90.");
            if (model.Longitude is < -180 or > 180) ModelState.AddModelError(nameof(model.Longitude), "Longitude must be between -180 and 180.");

            if (!ModelState.IsValid) return View(model);

            property.Name = model.Name;
            property.Address = model.Address;
            property.County = model.County;
            property.Town = model.Town;
            property.PropertyType = model.PropertyType;
            property.Purpose = model.Purpose;
            property.LifecycleStatus = model.LifecycleStatus;
            property.IsActive = model.LifecycleStatus == PropertyLifecycleStatus.Active;
            property.Latitude = model.Latitude;
            property.Longitude = model.Longitude;
            property.HelpPhone = model.HelpPhone;
            property.PaymentInstructions = model.PaymentInstructions;
            property.MpesaPaybill = string.IsNullOrWhiteSpace(model.MpesaPaybill)
                ? null
                : new string(model.MpesaPaybill.Where(char.IsAsciiDigit).ToArray());

            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = $"Updated '{property.Name}'.";
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public async Task<IActionResult> Blocks(int id, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var property = await _boma.Properties.FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == companyId, ct);
            if (property == null) return NotFound();
            ViewBag.Property = property;
            var blocks = await _boma.PropertyBlocks.AsNoTracking().Where(b => b.PropertyId == id)
                .OrderBy(b => b.Name).Select(b => new PropertyBlockRow(b.Id, b.Name, b.Description, b.IsActive, b.Units.Count)).ToListAsync(ct);
            return View(blocks);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateBlock(int id, string name, string? description, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var owned = await _boma.Properties.AnyAsync(p => p.Id == id && p.CompanyId == companyId, ct);
            if (!owned) return NotFound();
            name = (name ?? string.Empty).Trim();
            if (name.Length is < 1 or > 100)
            {
                TempData["StatusMessage"] = "Block name is required and must be no more than 100 characters.";
                return RedirectToAction(nameof(Blocks), new { id });
            }
            var duplicate = await _boma.PropertyBlocks.AnyAsync(b => b.PropertyId == id && b.Name.ToLower() == name.ToLower(), ct);
            if (duplicate)
            {
                TempData["StatusMessage"] = "A block with that name already exists in this property.";
                return RedirectToAction(nameof(Blocks), new { id });
            }
            _boma.PropertyBlocks.Add(new PropertyBlock { PropertyId = id, Name = name,
                Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim() });
            await _boma.SaveChangesAsync(ct);
            TempData["StatusMessage"] = $"Added block '{name}'.";
            return RedirectToAction(nameof(Blocks), new { id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleBlock(int id, int propertyId, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var block = await _boma.PropertyBlocks.FirstOrDefaultAsync(b => b.Id == id && b.PropertyId == propertyId && b.Property.CompanyId == companyId, ct);
            if (block == null) return NotFound();
            block.IsActive = !block.IsActive;
            await _boma.SaveChangesAsync(ct);
            TempData["StatusMessage"] = block.IsActive ? "Block reactivated." : "Block archived. Existing units keep their block history.";
            return RedirectToAction(nameof(Blocks), new { id = propertyId });
        }

        [HttpGet]
        public async Task<IActionResult> Images(int id, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var property = await _boma.Properties.FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == companyId, ct);
            if (property == null) return NotFound();
            ViewBag.Property = property;
            return View(await _boma.PropertyImages.AsNoTracking().Where(x => x.PropertyId == id)
                .OrderByDescending(x => x.CreatedAtUtc).ToListAsync(ct));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(4 * 1024 * 1024)]
        public async Task<IActionResult> UploadImage(int id, IFormFile? image, string? caption, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var property = await _boma.Properties.FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == companyId, ct);
            if (property == null) return NotFound();
            if (image == null || image.Length == 0 || image.Length > 3 * 1024 * 1024)
            {
                TempData["StatusMessage"] = "Choose an image no larger than 3 MB.";
                return RedirectToAction(nameof(Images), new { id });
            }
            var header = new byte[12];
            await using (var read = image.OpenReadStream())
                await read.ReadExactlyAsync(header.AsMemory(0, (int)Math.Min(header.Length, image.Length)), ct);
            var (contentType, extension) = DetectImage(header);
            if (contentType == null)
            {
                TempData["StatusMessage"] = "Use a valid JPEG, PNG, or WebP image.";
                return RedirectToAction(nameof(Images), new { id });
            }
            var key = $"{companyId}/{id}/{Guid.NewGuid():N}{extension}";
            var root = Path.Combine(_environment.ContentRootPath, "App_Data", "property-images");
            var path = Path.GetFullPath(Path.Combine(root, key.Replace('/', Path.DirectorySeparatorChar)));
            if (!path.StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return BadRequest();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await using (var output = System.IO.File.Create(path)) await image.CopyToAsync(output, ct);
            var record = new PropertyImage
            {
                PropertyId = id, StorageKey = key, ContentType = contentType, Length = image.Length,
                Caption = string.IsNullOrWhiteSpace(caption) ? null : caption.Trim()[..Math.Min(caption.Trim().Length, 160)],
                CreatedByUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)
            };
            _boma.PropertyImages.Add(record);
            try { await _boma.SaveChangesAsync(ct); }
            catch { System.IO.File.Delete(path); throw; }
            TempData["StatusMessage"] = "Property image uploaded.";
            return RedirectToAction(nameof(Images), new { id });
        }

        [HttpGet]
        public async Task<IActionResult> Image(int imageId, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var image = await _boma.PropertyImages.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == imageId && x.Property.CompanyId == companyId, ct);
            if (image == null) return NotFound();
            var root = Path.GetFullPath(Path.Combine(_environment.ContentRootPath, "App_Data", "property-images"));
            var path = Path.GetFullPath(Path.Combine(root, image.StorageKey.Replace('/', Path.DirectorySeparatorChar)));
            if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !System.IO.File.Exists(path)) return NotFound();
            return PhysicalFile(path, image.ContentType);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteImage(int imageId, int propertyId, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var image = await _boma.PropertyImages.FirstOrDefaultAsync(x => x.Id == imageId && x.PropertyId == propertyId && x.Property.CompanyId == companyId, ct);
            if (image == null) return NotFound();
            var root = Path.GetFullPath(Path.Combine(_environment.ContentRootPath, "App_Data", "property-images"));
            var path = Path.GetFullPath(Path.Combine(root, image.StorageKey.Replace('/', Path.DirectorySeparatorChar)));
            _boma.PropertyImages.Remove(image);
            await _boma.SaveChangesAsync(ct);
            if (path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(path)) System.IO.File.Delete(path);
            return RedirectToAction(nameof(Images), new { id = propertyId });
        }

        private static (string? ContentType, string Extension) DetectImage(byte[] bytes)
        {
            if (bytes.Length >= 8 && bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return ("image/png", ".png");
            if (bytes.Length >= 3 && bytes[0] == 0xff && bytes[1] == 0xd8 && bytes[2] == 0xff) return ("image/jpeg", ".jpg");
            if (bytes.Length >= 12 && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F' && bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B' && bytes[11] == 'P') return ("image/webp", ".webp");
            return (null, string.Empty);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var property = await _boma.Properties
                .FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == companyId);

            if (property == null) return NotFound();

            // Soft delete — properties with historical units/leases shouldn't
            // vanish from the database, only stop appearing in the active list.
            property.IsActive = false;
            property.LifecycleStatus = PropertyLifecycleStatus.Dormant;
            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = $"Removed '{property.Name}'.";
            return RedirectToAction(nameof(Index));
        }
    }

    public sealed record PropertyBlockRow(int Id, string Name, string? Description, bool IsActive, int UnitCount);
}
