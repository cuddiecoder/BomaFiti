using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Trustline.Audit;

public static class AuditChangeRecorder
{
    private static readonly HashSet<string> HiddenValueParts = new(StringComparer.OrdinalIgnoreCase)
    {
        "password", "secret", "token", "hash", "connectionstring", "privatekey", "apikey",
        "credential", "securitystamp", "recoverycode", "authenticator", "email", "phone",
        "nationalid", "emergencycontact", "address", "message", "body", "content", "notes",
        "paymentinstructions"
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly HashSet<string> SystemFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "CompanyId", "CreatedAtUtc", "CreatedByUserId", "CreatedByName", "UpdatedAtUtc", "UpdatedByUserId"
    };

    private sealed record FieldChange(string Field, string? Old = null, string? Value = null, string? Note = null);

    public static IReadOnlyList<(CompanyAuditLog Log, EntityEntry Entry)> Capture(
        DbContext context, IAuditIdentityProvider? identityProvider)
    {
        var identity = identityProvider?.GetCurrent();
        var rows = new List<(CompanyAuditLog, EntityEntry)>();

        foreach (var entry in context.ChangeTracker.Entries().Where(e =>
                     e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToList())
        {
            if (entry.Entity is CompanyAuditLog) continue;

            var companyId = FindCompanyId(entry) ?? identity?.CompanyId;
            if (companyId == null) continue;

            if (entry.State == EntityState.Added)
            {
                SetIfEmpty(entry, "CreatedByUserId", identity?.UserId);
                SetIfEmpty(entry, "CreatedByName", identity?.DisplayName);
            }

            var action = entry.State switch
            {
                EntityState.Added => "Added",
                EntityState.Modified => "Updated",
                EntityState.Deleted => "Deleted",
                _ => "Changed"
            };
            var changes = BuildChanges(entry);
            var log = new CompanyAuditLog
            {
                CompanyId = companyId.Value,
                ActorUserId = identity?.UserId,
                ActorName = (identity?.DisplayName ?? "System")[..Math.Min(200, (identity?.DisplayName ?? "System").Length)],
                Action = action,
                EntityType = entry.Metadata.ClrType.Name[..Math.Min(120, entry.Metadata.ClrType.Name.Length)],
                RecordLabel = GetRecordLabel(entry),
                RecordId = GetRecordId(entry),
                ChangesJson = changes
            };
            rows.Add((log, entry));
            context.Set<CompanyAuditLog>().Add(log);
        }

        return rows;
    }

    public static void FillGeneratedIds(IEnumerable<(CompanyAuditLog Log, EntityEntry Entry)> rows)
    {
        foreach (var (log, entry) in rows)
            if (entry.State != EntityState.Detached)
                log.RecordId = GetRecordId(entry);
    }

    private static int? FindCompanyId(EntityEntry entry)
    {
        var companyProperty = entry.Properties.FirstOrDefault(p => p.Metadata.Name == "CompanyId");
        if (companyProperty?.CurrentValue is int companyId && companyId > 0) return companyId;

        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        return FindInNavigations(entry.Entity, visited, 0);
    }

    private static int? FindInNavigations(object entity, HashSet<object> visited, int depth)
    {
        if (depth > 3 || !visited.Add(entity)) return null;
        var type = entity.GetType();
        var direct = type.GetProperty("CompanyId")?.GetValue(entity);
        if (direct is int id && id > 0) return id;

        foreach (var property in type.GetProperties().Where(p => p.CanRead && p.GetIndexParameters().Length == 0))
        {
            if (property.Name.EndsWith("Id", StringComparison.Ordinal) || property.PropertyType == typeof(string)) continue;
            object? value;
            try { value = property.GetValue(entity); }
            catch { continue; }
            if (value == null || !value.GetType().IsClass) continue;
            var found = FindInNavigations(value, visited, depth + 1);
            if (found != null) return found;
        }
        return null;
    }

    private static string BuildChanges(EntityEntry entry)
    {
        var changes = new List<FieldChange>();
        foreach (var property in entry.Properties)
        {
            if (property.Metadata.IsShadowProperty() || property.Metadata.Name == "Id"
                || SystemFields.Contains(property.Metadata.Name)) continue;
            if (entry.State == EntityState.Modified && !property.IsModified) continue;
            var name = property.Metadata.Name;
            if (HiddenValueParts.Any(part => name.Contains(part, StringComparison.OrdinalIgnoreCase)))
            {
                changes.Add(new FieldChange(name, Note: "value hidden"));
                continue;
            }

            changes.Add(new FieldChange(
                name,
                entry.State == EntityState.Added ? null : Format(property.OriginalValue),
                entry.State == EntityState.Deleted ? null : Format(property.CurrentValue)));
        }

        var json = JsonSerializer.Serialize(changes, JsonOptions);
        if (json.Length <= 8000) return json;
        return JsonSerializer.Serialize(changes.Select(change => new FieldChange(change.Field, Note: "details hidden due to size")), JsonOptions);
    }

    private static string? GetRecordId(EntityEntry entry)
    {
        var keys = entry.Metadata.FindPrimaryKey()?.Properties;
        if (keys == null || keys.Count == 0) return null;
        return string.Join(",", keys.Select(p => entry.Property(p.Name).CurrentValue?.ToString()));
    }

    private static string? GetRecordLabel(EntityEntry entry)
    {
        foreach (var name in new[] { "Name", "Title", "InvoiceNumber", "UnitNumber", "Reference" })
        {
            var value = entry.Properties.FirstOrDefault(p => p.Metadata.Name == name)?.CurrentValue?.ToString();
            if (!string.IsNullOrWhiteSpace(value)) return value[..Math.Min(500, value.Length)];
        }
        return null;
    }

    private static string? Format(object? value) => value switch
    {
        null => null,
        DateTime date => date.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        byte[] => "[binary data]",
        _ => value.ToString() is { Length: > 500 } text ? text[..500] : value.ToString()
    };

    private static void SetIfEmpty(EntityEntry entry, string propertyName, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        var property = entry.Properties.FirstOrDefault(p => p.Metadata.Name == propertyName);
        if (property?.CurrentValue is string current && string.IsNullOrWhiteSpace(current))
            property.CurrentValue = value;
    }
}
