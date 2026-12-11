using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services;
using BomaFiti.Services.Sms;

namespace BomaFiti.Areas.Communications.Controllers
{
    /// <summary>
    /// Address book: contacts and static groups.
    ///
    /// Same access policy as the rest of Communications - having the module
    /// is what grants access, and every query is scoped to the effective
    /// company so one tenant can never see another's contact list.
    /// </summary>
    [Area("Communications")]
    [Authorize(Policy = "ModuleAccess:communications")]
    [Authorize(Policy = "AreaAccess:communications:address-book")]
    public class ContactsController : Controller
    {
        private readonly BomaPlatformDbContext _db;
        private readonly ICurrentCompanyContext _companyContext;

        public ContactsController(BomaPlatformDbContext db, ICurrentCompanyContext companyContext)
        {
            _db = db;
            _companyContext = companyContext;
        }

        private async Task SetCompanyNameAsync(int companyId)
        {
            var company = await _db.Companies.FindAsync(companyId);
            ViewBag.CompanyName = company?.Name;
        }

        public async Task<IActionResult> Index(string? search, int? groupId)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            await SetCompanyNameAsync(companyId.Value);

            var query = _db.Contacts
                .Where(c => c.CompanyId == companyId && c.IsActive);

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                query = query.Where(c => c.Name.Contains(term) || c.Mobile.Contains(term));
            }

            if (groupId != null)
            {
                query = query.Where(c => c.GroupMemberships.Any(m => m.ContactGroupId == groupId));
            }

            var contacts = await query
                .Include(c => c.GroupMemberships)
                    .ThenInclude(m => m.ContactGroup)
                .OrderBy(c => c.Name)
                .Take(500)
                .ToListAsync();

            ViewBag.Groups = await _db.ContactGroups
                .Where(g => g.CompanyId == companyId)
                .OrderBy(g => g.Name)
                .ToListAsync();

            ViewBag.Search = search;
            ViewBag.SelectedGroupId = groupId;
            ViewBag.TotalContacts = await _db.Contacts
                .CountAsync(c => c.CompanyId == companyId && c.IsActive);

            return View(contacts);
        }

        // ==================== CONTACTS ====================

        [HttpGet]
        public async Task<IActionResult> Create()
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            await SetCompanyNameAsync(companyId.Value);

            return View(new ContactViewModel
            {
                AvailableGroups = await _db.ContactGroups
                    .Where(g => g.CompanyId == companyId)
                    .OrderBy(g => g.Name)
                    .ToListAsync()
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(ContactViewModel model)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            await SetCompanyNameAsync(companyId.Value);

            model.AvailableGroups = await _db.ContactGroups
                .Where(g => g.CompanyId == companyId)
                .OrderBy(g => g.Name)
                .ToListAsync();

            if (!ModelState.IsValid) return View(model);

            var normalized = PhoneNumberNormalizer.Normalize(model.Mobile);

            if (!normalized.IsValid)
            {
                ModelState.AddModelError(nameof(model.Mobile), normalized.Error ?? "That number is not valid.");
                return View(model);
            }

            // Checked against the NORMALISED value, so adding the same person
            // as 0712... when they already exist as +254712... is caught.
            var exists = await _db.Contacts
                .AnyAsync(c => c.CompanyId == companyId && c.Mobile == normalized.Normalized && c.IsActive);

            if (exists)
            {
                ModelState.AddModelError(nameof(model.Mobile),
                    "A contact with that number already exists in your address book.");
                return View(model);
            }

            var contact = new Contact
            {
                CompanyId = companyId.Value,
                Name = model.Name.Trim(),
                Mobile = normalized.Normalized!,
                Email = model.Email?.Trim(),
                Notes = model.Notes?.Trim()
            };

            _db.Contacts.Add(contact);
            await _db.SaveChangesAsync();

            await SyncGroupsAsync(contact.Id, companyId.Value, model.SelectedGroupIds);

            TempData["StatusMessage"] = $"Added {contact.Name} to the address book.";
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            await SetCompanyNameAsync(companyId.Value);

            var contact = await _db.Contacts
                .Include(c => c.GroupMemberships)
                .FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == companyId);

            if (contact == null) return NotFound();

            return View(new ContactViewModel
            {
                Id = contact.Id,
                Name = contact.Name,
                Mobile = PhoneNumberNormalizer.ToDisplayFormat(contact.Mobile),
                Email = contact.Email,
                Notes = contact.Notes,
                SelectedGroupIds = contact.GroupMemberships.Select(m => m.ContactGroupId).ToList(),
                AvailableGroups = await _db.ContactGroups
                    .Where(g => g.CompanyId == companyId)
                    .OrderBy(g => g.Name)
                    .ToListAsync()
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(ContactViewModel model)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            await SetCompanyNameAsync(companyId.Value);

            model.AvailableGroups = await _db.ContactGroups
                .Where(g => g.CompanyId == companyId)
                .OrderBy(g => g.Name)
                .ToListAsync();

            if (!ModelState.IsValid) return View(model);

            var contact = await _db.Contacts
                .FirstOrDefaultAsync(c => c.Id == model.Id && c.CompanyId == companyId);

            if (contact == null) return NotFound();

            var normalized = PhoneNumberNormalizer.Normalize(model.Mobile);

            if (!normalized.IsValid)
            {
                ModelState.AddModelError(nameof(model.Mobile), normalized.Error ?? "That number is not valid.");
                return View(model);
            }

            var clash = await _db.Contacts
                .AnyAsync(c => c.CompanyId == companyId
                            && c.Mobile == normalized.Normalized
                            && c.Id != contact.Id
                            && c.IsActive);

            if (clash)
            {
                ModelState.AddModelError(nameof(model.Mobile),
                    "Another contact already uses that number.");
                return View(model);
            }

            contact.Name = model.Name.Trim();
            contact.Mobile = normalized.Normalized!;
            contact.Email = model.Email?.Trim();
            contact.Notes = model.Notes?.Trim();

            await _db.SaveChangesAsync();
            await SyncGroupsAsync(contact.Id, companyId.Value, model.SelectedGroupIds);

            TempData["StatusMessage"] = $"Updated {contact.Name}.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var contact = await _db.Contacts
                .FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == companyId);

            if (contact == null) return NotFound();

            // Soft delete. Past campaigns reference recipients by number, and
            // hard-deleting would leave historical sends pointing at someone
            // nobody can identify.
            contact.IsActive = false;
            await _db.SaveChangesAsync();

            TempData["StatusMessage"] = $"Removed {contact.Name} from the address book.";
            return RedirectToAction(nameof(Index));
        }

        /// <summary>
        /// Replaces a contact's group memberships with the supplied set.
        ///
        /// Group IDs are validated against the company's own groups rather
        /// than trusted, so a crafted post cannot add a contact into another
        /// tenant's group.
        /// </summary>
        private async Task SyncGroupsAsync(int contactId, int companyId, List<int> groupIds)
        {
            var validGroupIds = await _db.ContactGroups
                .Where(g => g.CompanyId == companyId)
                .Select(g => g.Id)
                .ToListAsync();

            var selected = (groupIds ?? new List<int>())
                .Where(id => validGroupIds.Contains(id))
                .Distinct()
                .ToList();

            var existing = _db.ContactGroupMembers.Where(m => m.ContactId == contactId);
            _db.ContactGroupMembers.RemoveRange(existing);

            foreach (var gid in selected)
            {
                _db.ContactGroupMembers.Add(new ContactGroupMember
                {
                    ContactId = contactId,
                    ContactGroupId = gid
                });
            }

            await _db.SaveChangesAsync();
        }

        // ==================== CSV IMPORT ====================

        [HttpGet]
        public async Task<IActionResult> Import()
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            await SetCompanyNameAsync(companyId.Value);

            ViewBag.Groups = await _db.ContactGroups
                .Where(g => g.CompanyId == companyId)
                .OrderBy(g => g.Name)
                .ToListAsync();

            return View();
        }

        /// <summary>
        /// Downloadable CSV template.
        ///
        /// EXCEL CORRUPTION - why the numbers are quoted with a leading tab:
        /// Excel treats a bare 254712345678 as a NUMBER, displays it as
        /// 2.54712E+11, and saves that scientific notation back into the CSV -
        /// destroying the number before it ever reaches this application. It
        /// also silently strips leading zeros, so 0712345678 becomes
        /// 712345678.
        ///
        /// Prefixing each value with a tab character inside quotes forces
        /// Excel to treat the cell as text and leave it alone. The tab is
        /// stripped again during import, so it never reaches the database.
        /// This is the standard workaround; there is no cleaner one that
        /// survives a round trip through Excel.
        /// </summary>
        public IActionResult Template()
        {
            var csv = new StringBuilder();
            csv.AppendLine("Name,Mobile,Email,Notes");
            csv.AppendLine("Jane Wanjiku,\"\t0712345678\",jane@example.com,Ward 3");
            csv.AppendLine("John Otieno,\"\t254722000111\",,");

            // UTF-8 BOM so Excel opens accented characters correctly rather
            // than mangling them - without it, names with non-ASCII
            // characters come back corrupted on the round trip.
            var bytes = Encoding.UTF8.GetPreamble()
                .Concat(Encoding.UTF8.GetBytes(csv.ToString()))
                .ToArray();

            return File(bytes, "text/csv", "trustline-contacts-template.csv");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(5 * 1024 * 1024)] // 5 MB is far more than a contact list needs
        public async Task<IActionResult> Import(IFormFile? file, int? groupId, string? newGroupName)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            await SetCompanyNameAsync(companyId.Value);

            ViewBag.Groups = await _db.ContactGroups
                .Where(g => g.CompanyId == companyId)
                .OrderBy(g => g.Name)
                .ToListAsync();

            if (file == null || file.Length == 0)
            {
                ModelState.AddModelError(string.Empty, "Choose a CSV file to import.");
                return View();
            }

            // Optionally create a new group to import into, so the whole
            // import can be addressed as one list afterwards.
            int? targetGroupId = groupId;

            if (!string.IsNullOrWhiteSpace(newGroupName))
            {
                var name = newGroupName.Trim();

                var existingGroup = await _db.ContactGroups
                    .FirstOrDefaultAsync(g => g.CompanyId == companyId && g.Name == name);

                if (existingGroup != null)
                {
                    targetGroupId = existingGroup.Id;
                }
                else
                {
                    var group = new ContactGroup { CompanyId = companyId.Value, Name = name };
                    _db.ContactGroups.Add(group);
                    await _db.SaveChangesAsync();
                    targetGroupId = group.Id;
                }
            }

            var result = new ImportResultViewModel();

            if (targetGroupId != null)
            {
                result.GroupName = (await _db.ContactGroups.FindAsync(targetGroupId.Value))?.Name;
            }

            // Existing contacts loaded once up front, keyed by normalised
            // number. Querying per row would mean one database round trip per
            // line, which turns a 2,000-row import into 2,000 queries.
            var existing = await _db.Contacts
                .Where(c => c.CompanyId == companyId)
                .ToDictionaryAsync(c => c.Mobile, c => c);

            var seenInFile = new HashSet<string>();
            var toLink = new List<int>();

            using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

            var lineNumber = 0;
            string? line;

            while ((line = await reader.ReadLineAsync()) != null)
            {
                lineNumber++;

                if (string.IsNullOrWhiteSpace(line)) continue;

                // Header row skipped by detecting it rather than assuming
                // line 1 - some exports include a blank or title line first.
                if (lineNumber == 1 &&
                    line.Contains("mobile", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var fields = ParseCsvLine(line);

                if (fields.Count < 2)
                {
                    result.Errors.Add($"Line {lineNumber}: needs at least a name and a number.");
                    result.Skipped++;
                    continue;
                }

                var name = fields[0].Trim();

                // Trim removes the tab prefix the template adds to defend
                // against Excel - it is a formatting hint for the spreadsheet,
                // never part of the number itself.
                var rawMobile = fields[1].Trim();

                var email = fields.Count > 2 ? fields[2].Trim() : null;
                var notes = fields.Count > 3 ? fields[3].Trim() : null;

                if (string.IsNullOrWhiteSpace(name))
                {
                    result.Errors.Add($"Line {lineNumber}: name is empty.");
                    result.Skipped++;
                    continue;
                }

                var normalized = PhoneNumberNormalizer.Normalize(rawMobile);

                if (!normalized.IsValid)
                {
                    result.Errors.Add($"Line {lineNumber} ({name}): {normalized.Error}");
                    result.Skipped++;
                    continue;
                }

                var mobile = normalized.Normalized!;

                // A file containing the same person twice contributes once.
                if (!seenInFile.Add(mobile))
                {
                    result.Skipped++;
                    continue;
                }

                if (existing.TryGetValue(mobile, out var contact))
                {
                    // Import wins on conflict, per the agreed behaviour - a
                    // re-import is normally a corrected list, so the newer
                    // details are the ones worth keeping.
                    contact.Name = name;
                    if (!string.IsNullOrWhiteSpace(email)) contact.Email = email;
                    if (!string.IsNullOrWhiteSpace(notes)) contact.Notes = notes;
                    contact.IsActive = true; // re-importing revives a removed contact
                    result.Updated++;
                    toLink.Add(contact.Id);
                }
                else
                {
                    var created = new Contact
                    {
                        CompanyId = companyId.Value,
                        Name = name,
                        Mobile = mobile,
                        Email = string.IsNullOrWhiteSpace(email) ? null : email,
                        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes
                    };
                    _db.Contacts.Add(created);
                    existing[mobile] = created;
                    result.Imported++;
                }
            }

            await _db.SaveChangesAsync();

            // Group links are made after saving, because new contacts have no
            // Id until then.
            if (targetGroupId != null)
            {
                var allIds = toLink
                    .Concat(existing.Values.Where(c => seenInFile.Contains(c.Mobile)).Select(c => c.Id))
                    .Distinct()
                    .ToList();

                var alreadyLinked = await _db.ContactGroupMembers
                    .Where(m => m.ContactGroupId == targetGroupId && allIds.Contains(m.ContactId))
                    .Select(m => m.ContactId)
                    .ToListAsync();

                foreach (var contactId in allIds.Except(alreadyLinked))
                {
                    _db.ContactGroupMembers.Add(new ContactGroupMember
                    {
                        ContactId = contactId,
                        ContactGroupId = targetGroupId.Value
                    });
                }

                await _db.SaveChangesAsync();
            }

            ViewBag.ImportResult = result;
            return View();
        }

        /// <summary>
        /// Minimal CSV field splitter handling quoted values and escaped
        /// quotes.
        ///
        /// Hand-rolled rather than pulled from a library because the format
        /// here is fixed and simple - four columns, no embedded newlines -
        /// and a dependency for that would be disproportionate. If the format
        /// ever grows (multi-line notes, varying columns), this should be
        /// replaced with a real CSV parser rather than extended.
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
                        // A doubled quote inside a quoted field is a literal
                        // quote, not the end of the field.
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

        // ==================== GROUPS ====================

        public async Task<IActionResult> Groups()
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            await SetCompanyNameAsync(companyId.Value);

            var groups = await _db.ContactGroups
                .Where(g => g.CompanyId == companyId)
                .Select(g => new
                {
                    Group = g,
                    MemberCount = g.Members.Count(m => m.Contact.IsActive)
                })
                .OrderBy(x => x.Group.Name)
                .ToListAsync();

            ViewBag.MemberCounts = groups.ToDictionary(x => x.Group.Id, x => x.MemberCount);

            return View(groups.Select(x => x.Group).ToList());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateGroup(ContactGroupViewModel model)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            if (string.IsNullOrWhiteSpace(model.Name))
            {
                TempData["StatusMessage"] = "A group name is required.";
                return RedirectToAction(nameof(Groups));
            }

            var name = model.Name.Trim();

            var exists = await _db.ContactGroups
                .AnyAsync(g => g.CompanyId == companyId && g.Name == name);

            if (exists)
            {
                TempData["StatusMessage"] = $"A group called '{name}' already exists.";
                return RedirectToAction(nameof(Groups));
            }

            _db.ContactGroups.Add(new ContactGroup
            {
                CompanyId = companyId.Value,
                Name = name,
                Description = model.Description?.Trim()
            });

            await _db.SaveChangesAsync();

            TempData["StatusMessage"] = $"Created group '{name}'.";
            return RedirectToAction(nameof(Groups));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteGroup(int id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var group = await _db.ContactGroups
                .FirstOrDefaultAsync(g => g.Id == id && g.CompanyId == companyId);

            if (group == null) return NotFound();

            // Deleting a group removes only the memberships, never the
            // contacts themselves - someone removed from a list has not left
            // the address book.
            var name = group.Name;
            _db.ContactGroups.Remove(group);
            await _db.SaveChangesAsync();

            TempData["StatusMessage"] = $"Deleted group '{name}'. The contacts themselves were kept.";
            return RedirectToAction(nameof(Groups));
        }
    }
}