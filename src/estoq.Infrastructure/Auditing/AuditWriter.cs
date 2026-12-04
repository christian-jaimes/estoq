using Estoq.UseCases.Auditing;
using Estoq.Infrastructure.Persistence;
using Estoq.Infrastructure.Persistence.Entities;

namespace Estoq.Infrastructure.Auditing;

/// <summary>
/// Writes <see cref="AuditEvent"/>s to <c>audit_logs</c> (append-only by trigger). <see cref="Add"/> only stages the rows in the caller's context,
/// so a business writer commits them in the same transaction as the action they describe.
/// </summary>
public sealed class AuditWriter(Func<EstoqDbContext> openContext) : IAuditWriter
{
    public void Write(IEnumerable<AuditEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        var list = events.ToList();
        if (list.Count == 0)
        {
            return;
        }

        using var context = openContext();
        Add(context, list);
        context.SaveChanges();
    }

    /// <summary>Stages the events in <paramref name="context"/>; the caller saves and commits.</summary>
    public static void Add(EstoqDbContext context, IEnumerable<AuditEvent> events)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(events);
        foreach (var e in events)
        {
            context.AuditLogs.Add(new AuditLog
            {
                EventType = e.EventType,
                EntityName = e.EntityName,
                EntityKey = e.EntityKey,
                FieldName = e.FieldName,
                OldValue = e.OldValue,
                NewValue = e.NewValue,
                UserId = e.UserId is 0 ? null : e.UserId,
                ApproverUserId = e.ApproverUserId,
                CreatedAt = e.CreatedAtUtc,
            });
        }
    }
}
