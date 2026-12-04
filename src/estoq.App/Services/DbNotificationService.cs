using System.Globalization;
using Estoq.Core.Feedback;
using Estoq.Infrastructure.Persistence.Entities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Estoq.App.Services;

/// <summary>
/// The notification bell: a notification is a row in <c>notifications</c>. The list is kept in memory and mirrored to the
/// database; a failed write must never break the save that raised the toast.
/// </summary>
public sealed class DbNotificationService : INotificationService
{
    private const char Separator = '|';
    private readonly IAppDatabase _database;
    private List<AppNotification> _items = [];

    public DbNotificationService(IAppDatabase database)
    {
        _database = database;
        try
        {
            using var context = database.Open();
            _items = [.. context.Notifications.AsNoTracking().AsEnumerable().Select(Map).OfType<AppNotification>()];
        }
        catch (Exception ex) when (ex is SqliteException or DbUpdateException)
        {
            _items = [];
        }
    }

    public event EventHandler? Changed;

    public IReadOnlyList<AppNotification> GetAll() => [.. _items.OrderByDescending(n => n.CreatedAt)];

    public void Add(AppNotification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);
        var saved = notification;
        try
        {
            using var context = _database.Open();
            var row = new Notification
            {
                NotificationKind = notification.Kind.ToString(),
                Tone = notification.Tone.ToString(),
                TitleArguments = Join(notification.TitleArguments),
                DetailArguments = Join(notification.DetailArguments),
                TargetKind = notification.Target?.Kind.ToString(),
                TargetKey = notification.Target?.Id,
                IsRead = notification.IsRead,
                CreatedAt = notification.CreatedAt.UtcDateTime,
            };
            context.Notifications.Add(row);
            context.SaveChanges();
            saved = notification with { NotificationId = row.NotificationId.ToString(CultureInfo.InvariantCulture) };
        }
        catch (Exception ex) when (ex is SqliteException or DbUpdateException)
        {
            // Kept in memory for this session only.
        }

        _items.Add(saved);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void MarkRead(string notificationId)
    {
        _items = [.. _items.Select(n => n.NotificationId == notificationId ? n with { IsRead = true } : n)];
        if (int.TryParse(notificationId, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        {
            Write(context => context.Notifications.Where(n => n.NotificationId == id).ExecuteUpdate(s => s.SetProperty(n => n.IsRead, true)));
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void MarkAllRead()
    {
        _items = [.. _items.Select(n => n with { IsRead = true })];
        Write(context => context.Notifications.ExecuteUpdate(s => s.SetProperty(n => n.IsRead, true)));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear(string notificationId)
    {
        _items = [.. _items.Where(n => !(n.NotificationId == notificationId && n.IsRead))];
        if (int.TryParse(notificationId, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        {
            Write(context => context.Notifications.Where(n => n.NotificationId == id && n.IsRead).ExecuteDelete());
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void ClearRead()
    {
        _items = [.. _items.Where(n => !n.IsRead)];
        Write(context => context.Notifications.Where(n => n.IsRead).ExecuteDelete());
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Write(Func<Estoq.Infrastructure.Persistence.EstoqDbContext, int> change)
    {
        try
        {
            using var context = _database.Open();
            change(context);
        }
        catch (Exception ex) when (ex is SqliteException or DbUpdateException)
        {
            // The log is a convenience: a failed write must never break the save that raised the toast.
        }
    }

    private static string Join(IReadOnlyList<string> arguments) => string.Join(Separator, arguments.Select(a => a.Replace(Separator, '/')));

    private static string[] Split(string? text) => string.IsNullOrEmpty(text) ? [] : text.Split(Separator);

    private static AppNotification? Map(Notification row)
    {
        if (!Enum.TryParse<NotificationKind>(row.NotificationKind, out var kind))
        {
            return null;
        }

        _ = Enum.TryParse<ToastKind>(row.Tone, out var tone);
        NotificationTarget? target = Enum.TryParse<NotificationTargetKind>(row.TargetKind, out var targetKind) && !string.IsNullOrEmpty(row.TargetKey)
            ? new NotificationTarget(targetKind, row.TargetKey)
            : null;
        return new AppNotification(
            row.NotificationId.ToString(CultureInfo.InvariantCulture),
            kind,
            Split(row.TitleArguments),
            Split(row.DetailArguments),
            new DateTimeOffset(AppDatabase.Local(row.CreatedAt)),
            row.IsRead,
            target,
            tone);
    }
}
