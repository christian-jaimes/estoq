using Estoq.Core.Feedback;

namespace Estoq.App.Services;

/// <summary>The kinds of notification the app raises (see docs/features/app-shell.md). Each kind has its own localized text.</summary>
public enum NotificationKind
{
    LowStock,
    LowStockItem,
    SoldWithoutStock,
    ReturnWithoutReceipt,
    BackupStale,
    BackupFailed,

    /// <summary>A toast the app showed (a save, a sale, an adjustment, an error), kept in the log. Title arguments: the text key, then a built text that replaces it.</summary>
    Activity,
}

/// <summary>What clicking a notification opens.</summary>
public enum NotificationTargetKind
{
    /// <summary>A receipt: opens Sales with that sale's detail card.</summary>
    Receipt,

    /// <summary>An article (variant): opens Inventory with the detail card of its product.</summary>
    Article,

    /// <summary>A stock movement: opens the Movements page with that movement's detail card.</summary>
    Movement,
}

/// <summary>The record a notification points to: <see cref="Id"/> is the receipt number, the article id or the movement id.</summary>
public sealed record NotificationTarget(NotificationTargetKind Kind, string Id);

/// <summary>
/// One notification. Stored as kind plus arguments, never as text, so it reads in the current app language.
/// The arguments fill the kind's strings (Notif_{Kind}_Title and _Detail in Strings.resx).
/// </summary>
public sealed record AppNotification(
    string NotificationId,
    NotificationKind Kind,
    IReadOnlyList<string> TitleArguments,
    IReadOnlyList<string> DetailArguments,
    DateTimeOffset CreatedAt,
    bool IsRead,
    NotificationTarget? Target = null,
    ToastKind Tone = ToastKind.Warning);

/// <summary>Source of notifications and the log of toasts. Stored in data/dummy_notifications.csv until the back end exists.</summary>
public interface INotificationService
{
    /// <summary>All notifications, newest first.</summary>
    IReadOnlyList<AppNotification> GetAll();

    event EventHandler? Changed;

    /// <summary>Raises a notification (for example a sale of an item without stock).</summary>
    void Add(AppNotification notification);

    void MarkRead(string notificationId);

    void MarkAllRead();

    /// <summary>Removes one notification. Only read notifications can be cleared.</summary>
    void Clear(string notificationId);

    /// <summary>Removes every read notification.</summary>
    void ClearRead();
}
