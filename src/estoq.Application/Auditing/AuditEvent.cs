namespace Estoq.UseCases.Auditing;

/// <summary>Event types written to <c>audit_logs.event_type</c>.</summary>
public static class AuditEvents
{
    public const string SettingChanged = "setting_changed";
    public const string StaffChanged = "staff_changed";
    public const string ExchangeRateSet = "exchange_rate_set";
    public const string ProductAdded = "product_added";
    public const string ProductUpdated = "product_updated";
    public const string MasterDataAdded = "master_data_added";
    public const string MasterDataUpdated = "master_data_updated";
    public const string MasterDataDeleted = "master_data_deleted";
    public const string MasterDataReordered = "master_data_reordered";
    public const string SaleVoided = "sale_voided";
    public const string SaleReturned = "sale_returned";
    public const string SaleExchanged = "sale_exchanged";
    public const string StockAdjusted = "stock_adjusted";
    public const string DataExported = "data_exported";
    public const string ApprovalDenied = "approval_denied";
    public const string ApprovalLocked = "approval_locked";
    public const string PermissionDenied = "permission_denied";
    public const string DatabaseKeyRotated = "database_key_rotated";
    public const string BackupKeyCreated = "backup_key_created";
    public const string BackupScheduleChanged = "backup_schedule_changed";
    public const string BackupEnabledChanged = "backup_enabled_changed";
    public const string BackupRetentionChanged = "backup_retention_changed";
    public const string CatalogEnabledChanged = "catalog_enabled_changed";
    public const string CatalogScheduleChanged = "catalog_schedule_changed";
    public const string CatalogOptionsChanged = "catalog_options_changed";
    public const string DriveConnected = "drive_connected";
    public const string DriveDisconnected = "drive_disconnected";
    public const string BackupRestored = "backup_restored";
    public const string BackupDeleted = "backup_deleted";
    public const string BackupRestoreDenied = "backup_restore_denied";
}

/// <summary>
/// One row of the append-only audit log: what changed, from what to what, who, who approved and when. History is kept but not shown in the app.
/// </summary>
public sealed record AuditEvent(
    string EventType,
    string? EntityName,
    string? EntityKey,
    string? FieldName,
    string? OldValue,
    string? NewValue,
    int? UserId,
    int? ApproverUserId,
    DateTime CreatedAtUtc);

/// <summary>Writes audit events. Implemented over the database; the same rows can also be written inside a business transaction.</summary>
public interface IAuditWriter
{
    void Write(IEnumerable<AuditEvent> events);
}

/// <summary>Builds one audit event per changed field, the rule for product edits and settings.</summary>
public static class FieldChanges
{
    /// <summary>One event per field whose value differs (null and empty count as equal), in the order of <paramref name="after"/>.</summary>
    public static IReadOnlyList<AuditEvent> Compare(
        string eventType,
        string entityName,
        string entityKey,
        IReadOnlyDictionary<string, string?> before,
        IReadOnlyDictionary<string, string?> after,
        int? userId,
        DateTime atUtc)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var events = new List<AuditEvent>();
        foreach (var (field, newValue) in after)
        {
            before.TryGetValue(field, out var oldValue);
            if (!string.Equals(oldValue ?? string.Empty, newValue ?? string.Empty, StringComparison.Ordinal))
            {
                events.Add(new AuditEvent(eventType, entityName, entityKey, field, oldValue, newValue, userId, null, atUtc));
            }
        }

        return events;
    }
}
