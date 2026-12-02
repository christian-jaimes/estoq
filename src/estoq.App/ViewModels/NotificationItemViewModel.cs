using Estoq.App.Services;
using Estoq.Core.Feedback;
using Microsoft.UI.Xaml;

namespace Estoq.App.ViewModels;

/// <summary>One row of the notifications panel.</summary>
public sealed class NotificationItemViewModel
{
    private readonly ILocalizer _localizer;

    public NotificationItemViewModel(AppNotification notification, ILocalizer localizer)
    {
        Notification = notification;
        _localizer = localizer;
    }

    public AppNotification Notification { get; }

    public string NotificationId => Notification.NotificationId;

    public string Title => Notification.Kind == NotificationKind.Activity ? ActivityTitle() : Text("Title", Notification.TitleArguments);

    public string Detail => Notification.Kind == NotificationKind.Activity
        ? (Notification.DetailArguments.Count > 0 ? Notification.DetailArguments[0] : string.Empty)
        : Text("Detail", Notification.DetailArguments);

    /// <summary>The record this notification opens, if any.</summary>
    public NotificationTarget? Target => Notification.Target;

    // A logged toast follows its tone (check, info, warning, error); alerts keep the warning icon.
    public bool IsSuccessIcon => Notification.Kind == NotificationKind.Activity && Notification.Tone == ToastKind.Success;

    public bool IsInfoIcon => Notification.Kind == NotificationKind.Activity && Notification.Tone == ToastKind.Info;

    public bool IsErrorIcon => Notification.Kind == NotificationKind.Activity && Notification.Tone == ToastKind.Error;

    public bool IsWarningIcon => !IsSuccessIcon && !IsInfoIcon && !IsErrorIcon;

    /// <summary>Visible chevron cue: only items that open something look clickable.</summary>
    public Visibility TargetVisibility => Notification.Target is null ? Visibility.Collapsed : Visibility.Visible;

    // Title arguments of a logged toast: the text key (follows the language), then a built text that replaces it.
    private string ActivityTitle()
    {
        var args = Notification.TitleArguments;
        if (args.Count > 1 && args[1].Length > 0)
        {
            return args[1];
        }

        return args.Count > 0 && args[0].Length > 0 ? _localizer[args[0]] : string.Empty;
    }

    public bool IsRead => Notification.IsRead;

    public Visibility UnreadVisibility => IsRead ? Visibility.Collapsed : Visibility.Visible;

    public Visibility ReadVisibility => IsRead ? Visibility.Visible : Visibility.Collapsed;

    public double ContentOpacity => IsRead ? 0.65 : 1;

    /// <summary>Material glyph (warning, error, info). The text carries the meaning; icon is a cue.</summary>
    public string Glyph => Notification.Kind switch
    {
        NotificationKind.LowStock or NotificationKind.LowStockItem => "",
        NotificationKind.SoldWithoutStock => "",
        _ => "",
    };

    public string TimeText
    {
        get
        {
            var age = DateTimeOffset.Now - Notification.CreatedAt;
            if (Notification.CreatedAt.Date == DateTimeOffset.Now.Date)
            {
                return age.TotalMinutes < 60
                    ? _localizer.Format("Notif_Minutes", Math.Max(1, (int)age.TotalMinutes))
                    : _localizer.Format("Notif_Hours", (int)age.TotalHours);
            }

            return Notification.CreatedAt.Date == DateTimeOffset.Now.Date.AddDays(-1)
                ? _localizer["Notif_Yesterday"]
                : Notification.CreatedAt.ToString(_localizer["Notif_DateFormat"], _localizer.Culture);
        }
    }

    private string Text(string part, IReadOnlyList<string> arguments) =>
        _localizer.Format($"Notif_{Notification.Kind}_{part}", [.. arguments]);
}
