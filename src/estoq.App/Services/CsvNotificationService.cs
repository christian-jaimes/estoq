using System.Globalization;
using Estoq.Core.Feedback;

namespace Estoq.App.Services;

/// <summary>
/// The notification log, kept in <c>data/dummy_notifications.csv</c> until the back end exists: every toast and every alert is written
/// there, so the bell shows what happened even after the toast is gone. Arguments are joined with "|" (a "|" inside one becomes "/").
/// </summary>
public sealed class CsvNotificationService : INotificationService
{
    private const string FileName = "dummy_notifications.csv";
    private const string Header = "notification_id,notification_kind,tone,title_arguments,detail_arguments,target_kind,target_id,is_read,created_at";
    private const string DateFormat = "dd-MM-yyyy HH:mm:ss";
    private const char Separator = '|';

    private List<AppNotification> _items;

    public CsvNotificationService()
    {
        _items = CsvFile.Read(FileName).Select(Parse).OfType<AppNotification>().ToList();
    }

    public event EventHandler? Changed;

    public IReadOnlyList<AppNotification> GetAll() => _items.OrderByDescending(n => n.CreatedAt).ToList();

    public void Add(AppNotification notification) => Update(_items.Append(notification));

    public void MarkRead(string notificationId) =>
        Update(_items.Select(n => n.NotificationId == notificationId ? n with { IsRead = true } : n));

    public void MarkAllRead() => Update(_items.Select(n => n with { IsRead = true }));

    public void Clear(string notificationId) =>
        Update(_items.Where(n => !(n.NotificationId == notificationId && n.IsRead)));

    public void ClearRead() => Update(_items.Where(n => !n.IsRead));

    private void Update(IEnumerable<AppNotification> items)
    {
        _items = items.ToList();
        Save();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Save()
    {
        try
        {
            CsvFile.Write(FileName, Header, _items.OrderBy(n => n.CreatedAt).Select(Format));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The log is a convenience: a file that cannot be written must never break the save that raised the toast.
        }
    }

    private static string Format(AppNotification n) => string.Join(',',
        CsvFile.Escape(n.NotificationId),
        n.Kind,
        n.Tone,
        CsvFile.Escape(Join(n.TitleArguments)),
        CsvFile.Escape(Join(n.DetailArguments)),
        n.Target?.Kind.ToString() ?? string.Empty,
        CsvFile.Escape(n.Target?.Id ?? string.Empty),
        n.IsRead ? "true" : "false",
        n.CreatedAt.LocalDateTime.ToString(DateFormat, CultureInfo.InvariantCulture));

    private static string Join(IReadOnlyList<string> arguments) => string.Join(Separator, arguments.Select(a => a.Replace(Separator, '/')));

    private static string[] Split(string text) => text.Length == 0 ? [] : text.Split(Separator);

    private static AppNotification? Parse(Dictionary<string, string> row)
    {
        if (!Enum.TryParse<NotificationKind>(CsvFile.Get(row, "notification_kind"), out var kind)
            || !DateTime.TryParseExact(CsvFile.Get(row, "created_at"), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var created))
        {
            return null;
        }

        _ = Enum.TryParse<ToastKind>(CsvFile.Get(row, "tone"), out var tone);
        NotificationTarget? target = Enum.TryParse<NotificationTargetKind>(CsvFile.Get(row, "target_kind"), out var targetKind) && CsvFile.Get(row, "target_id").Length > 0
            ? new NotificationTarget(targetKind, CsvFile.Get(row, "target_id"))
            : null;
        return new AppNotification(
            CsvFile.Get(row, "notification_id"),
            kind,
            Split(CsvFile.Get(row, "title_arguments")),
            Split(CsvFile.Get(row, "detail_arguments")),
            new DateTimeOffset(created),
            string.Equals(CsvFile.Get(row, "is_read"), "true", StringComparison.OrdinalIgnoreCase),
            target,
            tone);
    }
}
