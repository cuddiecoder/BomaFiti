using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using Trustline.Audit;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services;
using BomaFiti.Services.Boma;

namespace BomaFiti.Areas.Dashboard.Controllers;

[Area("Dashboard")]
[Authorize(Roles = AppRoles.Owner)]
public sealed class AuditLogController : Controller
{
    private const int PageSize = 50;
    private readonly BomaPlatformDbContext _db;
    private readonly ICurrentCompanyContext _companyContext;

    public AuditLogController(BomaPlatformDbContext db, ICurrentCompanyContext companyContext)
    {
        _db = db;
        _companyContext = companyContext;
    }

    public async Task<IActionResult> Index(string? entityType, string? eventAction, DateTime? from, DateTime? to, int page = 1)
    {
        var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
        if (companyId == null) return Forbid();

        var query = Filter(companyId.Value, entityType, eventAction, from, to);
        var total = await query.CountAsync();
        page = Math.Max(1, page);
        var rows = await query.OrderByDescending(log => log.OccurredAtUtc).ThenByDescending(log => log.Id)
            .Skip((page - 1) * PageSize).Take(PageSize).ToListAsync();
        ViewBag.ChangeSummaries = rows.ToDictionary(log => log.Id, log => FormatChanges(log.ChangesJson));
        ViewBag.EntityTypes = await _db.CompanyAuditLogs.AsNoTracking()
            .Where(log => log.CompanyId == companyId)
            .Select(log => log.EntityType).Distinct().OrderBy(type => type).ToListAsync();

        ViewBag.EntityType = entityType;
        ViewBag.Action = eventAction;
        ViewBag.From = from?.ToString("yyyy-MM-dd");
        ViewBag.To = to?.ToString("yyyy-MM-dd");
        ViewBag.Page = page;
        ViewBag.PageSize = PageSize;
        ViewBag.Total = total;
        return View(rows);
    }

    [HttpGet]
    public async Task<IActionResult> ExportCsv(string? entityType, string? eventAction, DateTime? from, DateTime? to, CancellationToken ct)
    {
        var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
        if (companyId == null) return Forbid();

        var rows = await Filter(companyId.Value, entityType, eventAction, from, to)
            .OrderByDescending(log => log.OccurredAtUtc).ThenByDescending(log => log.Id)
            .Take(50000).ToListAsync(ct);
        var bytes = BomaExcelCsv.Create(
            new[] { "Date (UTC)", "Added by", "Action", "Record type", "Record", "Record ID", "Changes" },
            rows.Select(log => new object?[]
            {
                log.OccurredAtUtc, log.ActorName, log.Action, log.EntityType,
                log.RecordLabel, log.RecordId, FormatChanges(log.ChangesJson)
            }));
        return File(bytes, "text/csv; charset=utf-8", $"company-audit-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    private IQueryable<CompanyAuditLog> Filter(int companyId, string? entityType, string? action, DateTime? from, DateTime? to)
    {
        var query = _db.CompanyAuditLogs.AsNoTracking().Where(log => log.CompanyId == companyId);
        if (!string.IsNullOrWhiteSpace(entityType)) query = query.Where(log => log.EntityType == entityType);
        if (!string.IsNullOrWhiteSpace(action)) query = query.Where(log => log.Action == action);
        if (from.HasValue)
        {
            var start = DateTime.SpecifyKind(from.Value.Date, DateTimeKind.Utc);
            query = query.Where(log => log.OccurredAtUtc >= start);
        }
        if (to.HasValue)
        {
            var end = DateTime.SpecifyKind(to.Value.Date.AddDays(1), DateTimeKind.Utc);
            query = query.Where(log => log.OccurredAtUtc < end);
        }
        return query;
    }

    private static string FormatChanges(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return "No field details";
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return "Details unavailable";

            var summaries = new List<string>();
            foreach (var item in document.RootElement.EnumerateArray())
            {
                var field = ReadProperty(item, "field", "Field");
                if (string.IsNullOrWhiteSpace(field)) continue;
                if (field is "CompanyId" or "CreatedAtUtc" or "CreatedByUserId" or "CreatedByName" or "UpdatedAtUtc" or "UpdatedByUserId") continue;

                var note = ReadProperty(item, "note", "Note");
                var oldValue = ReadProperty(item, "old", "Old");
                var value = ReadProperty(item, "value", "Value");
                var changed = string.Equals(ReadProperty(item, "changed", "Changed"), "true", StringComparison.OrdinalIgnoreCase);

                summaries.Add(!string.IsNullOrWhiteSpace(note) ? $"{field}: {note}"
                    : changed && oldValue == null && value == null ? $"{field}: value hidden"
                    : oldValue == null ? $"{field}: {value ?? "changed"}"
                    : value == null ? $"{field}: removed (was {oldValue})"
                    : $"{field}: {oldValue} → {value}");
            }

            return summaries.Count == 0 ? "No business fields changed" : string.Join("; ", summaries);
        }
        catch (JsonException)
        {
            return "Legacy details hidden";
        }
    }

    private static string? ReadProperty(JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        foreach (var property in element.EnumerateObject())
        {
            if (names.Contains(property.Name, StringComparer.OrdinalIgnoreCase))
            {
                return property.Value.ValueKind switch
                {
                    JsonValueKind.Null => null,
                    JsonValueKind.String => property.Value.GetString(),
                    _ => property.Value.ToString()
                };
            }
        }
        return null;
    }
}
