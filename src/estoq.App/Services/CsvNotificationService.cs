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
        _items = SampleCsv.Read(FileName).Select(Parse).OfType<AppNotification>().ToList();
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
            SampleCsv.Write(FileName, Header, _items.OrderBy(n => n.CreatedAt).Select(Format));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The log is a convenience: a file that cannot be written must never break the save that raised the toast.
        }
    }

    private static string Format(AppNotification n) => string.Join(',',
        SampleCsv.Escape(n.NotificationId),
        n.Kind,
        n.Tone,
        SampleCsv.Escape(Join(n.TitleArguments)),
        SampleCsv.Escape(Join(n.DetailArguments)),
        n.Target?.Kind.ToString() ?? string.Empty,
        SampleCsv.Escape(n.Target?.Id ?? string.Empty),
        n.IsRead ? "true" : "false",
        n.CreatedAt.LocalDateTime.ToString(DateFormat, CultureInfo.InvariantCulture));

    private static string Join(IReadOnlyList<string> arguments) => string.Join(Separator, arguments.Select(a => a.Replace(Separator, '/')));

    private static string[] Split(string text) => text.Length == 0 ? [] : text.Split(Separator);

    private static AppNotification? Parse(Dictionary<string, string> row)
    {
        if (!Enum.TryParse<NotificationKind>(SampleCsv.Get(row, "notification_kind"), out var kind)
            || !DateTime.TryParseExact(SampleCsv.Get(row, "created_at"), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var created))
        {
            return null;
        }

        _ = Enum.TryParse<ToastKind>(SampleCsv.Get(row, "tone"), out var tone);
        NotificationTarget? target = Enum.TryParse<NotificationTargetKind>(SampleCsv.Get(row, "target_kind"), out var targetKind) && SampleCsv.Get(row, "target_id").Length > 0
            ? new NotificationTarget(targetKind, SampleCsv.Get(row, "target_id"))
            : null;
        return new AppNotification(
            SampleCsv.Get(row, "notification_id"),
            kind,
            Split(SampleCsv.Get(row, "title_arguments")),
            Split(SampleCsv.Get(row, "detail_arguments")),
            new DateTimeOffset(created),
            string.Equals(SampleCsv.Get(row, "is_read"), "true", StringComparison.OrdinalIgnoreCase),
            target,
            tone);
    }
}
