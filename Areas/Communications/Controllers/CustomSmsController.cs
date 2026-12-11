using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services;
using BomaFiti.Services.Sms;

namespace BomaFiti.Areas.Communications.Controllers
{
    /// <summary>
    /// Custom SMS: a personalised message per recipient, built from an
    /// uploaded spreadsheet.
    ///
    /// Its own controller rather than more actions on SmsController because
    /// the flow is genuinely different - upload, then compose against the
    /// uploaded columns - and it carries session state the other send paths
    /// have no use for.
    /// </summary>
    [Area("Communications")]
    [Authorize(Policy = "ModuleAccess:communications")]
    [Authorize(Policy = "AreaAccess:communications:send-custom")]
    public class CustomSmsController : Controller
    {
        private readonly BomaPlatformDbContext _db;
        private readonly ISmsSendService _smsService;
        private readonly ICurrentCompanyContext _companyContext;
        private readonly UserManager<ApplicationUser> _userManager;

        /// <summary>Session key for the parsed upload.</summary>
        private const string UploadSessionKey = "CustomSmsUpload";

        /// <summary>
        /// Cap on rows held in session. Advanta accepts 1000 per request, so
        /// anything beyond that cannot be sent in one go anyway - and holding
        /// an unbounded spreadsheet in server memory per user is how a large
        /// upload turns into a memory problem.
        /// </summary>
        private const int MaxRows = 1000;

        public CustomSmsController(
            BomaPlatformDbContext db,
            ISmsSendService smsService,
            ICurrentCompanyContext companyContext,
            UserManager<ApplicationUser> userManager)
        {
            _db = db;
            _smsService = smsService;
            _companyContext = companyContext;
            _userManager = userManager;
        }

        private async Task<SmsAccount?> LoadAccountAsync(int companyId)
        {
            var company = await _db.Companies.FindAsync(companyId);
            ViewBag.CompanyName = company?.Name;

            var account = await _db.SmsAccounts
                .FirstOrDefaultAsync(a => a.CompanyId == companyId);

            ViewBag.UnitBalance = account?.AdvantaReportedBalance ?? 0m;
            ViewBag.SenderId = account?.SenderId;

            return account;
        }

        private CustomSmsUpload? GetUpload()
        {
            var json = HttpContext.Session.GetString(UploadSessionKey);
            return string.IsNullOrEmpty(json)
                ? null
                : JsonSerializer.Deserialize<CustomSmsUpload>(json);
        }

        private void SaveUpload(CustomSmsUpload upload)
        {
            HttpContext.Session.SetString(UploadSessionKey, JsonSerializer.Serialize(upload));
        }

        // ==================== UPLOAD ====================

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            await LoadAccountAsync(companyId.Value);

            // An existing upload sends straight to compose, so a refresh does
            // not silently discard work already done.
            if (GetUpload() != null)
            {
                return RedirectToAction(nameof(Compose));
            }

            return View();
        }

        /// <summary>
        /// Sample spreadsheet.
        ///
        /// Columns are deliberately arbitrary - Name, Location, Order Number,
        /// Amount, Mobile - to demonstrate that any columns work. The parser
        /// reads whatever headers it finds; nothing here is fixed except that
        /// one column must hold phone numbers, and the user picks which.
        ///
        /// Numbers are tab-prefixed for the same Excel reason as the contacts
        /// template: without it, Excel converts them to scientific notation
        /// and destroys them before upload.
        /// </summary>
        public IActionResult Template()
        {
            var csv = new StringBuilder();
            csv.AppendLine("Name,Location,Order Number,Amount,Mobile");
            csv.AppendLine("Nixon,Westlands,4353784,6000,\"\t0719133270\"");
            csv.AppendLine("Faith,Thika Road,233940,4344,\"\t0712345678\"");

            var bytes = Encoding.UTF8.GetPreamble()
                .Concat(Encoding.UTF8.GetBytes(csv.ToString()))
                .ToArray();

            return File(bytes, "text/csv", "trustline-custom-sms-template.csv");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(5 * 1024 * 1024)]
        public async Task<IActionResult> Upload(IFormFile? file)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            await LoadAccountAsync(companyId.Value);

            if (file == null || file.Length == 0)
            {
                ModelState.AddModelError(string.Empty, "Choose a CSV file to upload.");
                return View(nameof(Index));
            }

            var upload = new CustomSmsUpload { FileName = file.FileName };

            using var reader = new StreamReader(
                file.OpenReadStream(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

            var lineNumber = 0;
            string? line;

            while ((line = await reader.ReadLineAsync()) != null)
            {
                lineNumber++;

                if (string.IsNullOrWhiteSpace(line)) continue;

                var fields = ParseCsvLine(line);

                if (lineNumber == 1)
                {
                    // Headers become the placeholder names, so blank ones are
                    // given a positional label rather than producing an
                    // unusable "____" placeholder.
                    upload.Headers = fields
                        .Select((f, i) => string.IsNullOrWhiteSpace(f) ? $"Column {i + 1}" : f.Trim())
                        .ToList();
                    continue;
                }

                if (upload.Rows.Count >= MaxRows)
                {
                    ModelState.AddModelError(string.Empty,
                        $"Only the first {MaxRows} rows were read - that is the most the gateway accepts in one send.");
                    break;
                }

                // Padded to the header count so every row can be indexed
                // safely, rather than each substitution needing a bounds check.
                while (fields.Count < upload.Headers.Count) fields.Add(string.Empty);

                upload.Rows.Add(fields.Select(f => f.Trim()).ToList());
            }

            if (upload.Headers.Count == 0)
            {
                ModelState.AddModelError(string.Empty, "That file has no header row.");
                return View(nameof(Index));
            }

            if (upload.Rows.Count == 0)
            {
                ModelState.AddModelError(string.Empty, "That file has headers but no data rows.");
                return View(nameof(Index));
            }

            SaveUpload(upload);

            return RedirectToAction(nameof(Compose));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Discard()
        {
            HttpContext.Session.Remove(UploadSessionKey);
            return RedirectToAction(nameof(Index));
        }

        // ==================== COMPOSE ====================

        [HttpGet]
        public async Task<IActionResult> Compose()
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var upload = GetUpload();
            if (upload == null) return RedirectToAction(nameof(Index));

            var account = await LoadAccountAsync(companyId.Value);

            return View(BuildComposeModel(upload, account));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Compose(CustomSmsComposeViewModel model, CancellationToken cancellationToken)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var upload = GetUpload();
            if (upload == null) return RedirectToAction(nameof(Index));

            var account = await LoadAccountAsync(companyId.Value);

            var rebuilt = BuildComposeModel(upload, account);
            rebuilt.MobileColumn = model.MobileColumn;
            rebuilt.Message = model.Message;
            rebuilt.CampaignName = model.CampaignName;

            if (!ModelState.IsValid) return View(rebuilt);

            var built = CustomMessageBuilder.Build(
                model.Message,
                upload.Headers,
                upload.Rows.Select(r => (IReadOnlyList<string>)r).ToList(),
                model.MobileColumn!);

            if (built.Messages.Count == 0)
            {
                ModelState.AddModelError(string.Empty,
                    "No valid messages could be built from this file.");

                foreach (var err in built.Errors.Take(10))
                {
                    ModelState.AddModelError(string.Empty, err);
                }

                return View(rebuilt);
            }

            var user = await _userManager.GetUserAsync(User);

            var result = await _smsService.SendCustomAsync(
                companyId.Value, user?.Id, built.Messages, model.CampaignName, cancellationToken);

            if (!result.Success)
            {
                ModelState.AddModelError(string.Empty, result.Error ?? "The messages could not be sent.");
                return View(rebuilt);
            }

            // The upload is cleared on success so a refresh cannot re-send the
            // same file, and so the next visit starts clean.
            HttpContext.Session.Remove(UploadSessionKey);

            var message = $"Sent {result.AcceptedCount} personalised message(s). {result.UnitsCharged:N0} units used.";

            if (built.Errors.Any())
            {
                message += $" {built.Errors.Count} row(s) were skipped.";
            }

            if (result.RejectedCount > 0)
            {
                message += $" {result.RejectedCount} were rejected by the network.";
            }

            TempData["StatusMessage"] = message;

            return RedirectToAction("Campaign", "Sms", new { id = result.Campaign!.Id });
        }

        /// <summary>
        /// Live preview and cost, called as the user types.
        ///
        /// Builds every message server-side rather than previewing only row 1
        /// in the browser, because the cost depends on every row's length -
        /// personalised messages vary, so an estimate from one sample row
        /// would be wrong for the rest.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Preview([FromForm] string? message, [FromForm] string? mobileColumn)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var upload = GetUpload();
            if (upload == null) return Json(new { error = "No upload found. Please upload a file again." });

            var account = await _db.SmsAccounts
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.CompanyId == companyId);

            var balance = account?.AdvantaReportedBalance ?? 0m;

            var samplePreview = upload.Rows.Count > 0
                ? CustomMessageBuilder.Substitute(message ?? string.Empty, upload.Headers, upload.Rows[0])
                : string.Empty;

            if (string.IsNullOrWhiteSpace(mobileColumn))
            {
                return Json(new
                {
                    preview = samplePreview,
                    validRows = 0,
                    skippedRows = 0,
                    errors = Array.Empty<string>(),
                    totalUnits = 0,
                    balance,
                    sufficient = false,
                    needsMobileColumn = true
                });
            }

            var built = CustomMessageBuilder.Build(
                message ?? string.Empty,
                upload.Headers,
                upload.Rows.Select(r => (IReadOnlyList<string>)r).ToList(),
                mobileColumn);

            return Json(new
            {
                preview = samplePreview,
                validRows = built.Messages.Count,
                skippedRows = built.Errors.Count,
                errors = built.Errors.Take(8),
                totalUnits = built.TotalSegments,
                balance,
                sufficient = balance >= built.TotalSegments,
                needsMobileColumn = false
            });
        }

        private CustomSmsComposeViewModel BuildComposeModel(CustomSmsUpload upload, SmsAccount? account)
        {
            return new CustomSmsComposeViewModel
            {
                FileName = upload.FileName,
                Headers = upload.Headers,
                PreviewRows = upload.Rows.Take(3).ToList(),
                TotalRows = upload.Rows.Count,
                CurrentBalance = account?.AdvantaReportedBalance ?? 0m,
                SenderId = account?.SenderId
            };
        }

        /// <summary>
        /// Splits a CSV line, honouring quoted fields and escaped quotes.
        /// Matters here because spreadsheet values legitimately contain commas
        /// - Excel writes amounts as "4,344" - and a naive split would tear
        /// those into two columns and misalign the whole row.
        /// </summary>
        private static List<string> ParseCsvLine(string line)
        {
            var fields = new List<string>();
            var current = new StringBuilder();
            var inQuotes = false;

            for (var i = 0; i < line.Length; i++)
            {
                var ch = line[i];

                if (inQuotes)
                {
                    if (ch == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"')
                        {
                            current.Append('"');
                            i++;
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        current.Append(ch);
                    }
                }
                else if (ch == '"')
                {
                    inQuotes = true;
                }
                else if (ch == ',')
                {
                    fields.Add(current.ToString());
                    current.Clear();
                }
                else
                {
                    current.Append(ch);
                }
            }

            fields.Add(current.ToString());
            return fields;
        }
    }
}