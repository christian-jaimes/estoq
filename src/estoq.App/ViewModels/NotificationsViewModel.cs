using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Estoq.App.Services;
using Microsoft.UI.Xaml;

namespace Estoq.App.ViewModels;

/// <summary>State of the notifications pop-up opened from the top bar bell.</summary>
public sealed partial class NotificationsViewModel : ObservableObject
{
    private readonly INotificationService _service;
    private readonly ILocalizer _localizer;
    private readonly IDisplayFormat _display;
    private readonly IGlobalSearchService _search;
    private readonly IInventoryService _inventory;
    private readonly IMovementNavigator _movements;

    public NotificationsViewModel(INotificationService service, ILocalizer localizer, IGlobalSearchService search, IInventoryService inventory, IMovementNavigator movements, IDisplayFormat display)
    {
        _display = display;
        _service = service;
        _localizer = localizer;
        _search = search;
        _inventory = inventory;
        _movements = movements;
        _service.Changed += (_, _) => Refresh();
        _localizer.LanguageChanged += (_, _) => Refresh();
        _display.Changed += (_, _) => Refresh();
        Refresh();
    }

    public ObservableCollection<NotificationItemViewModel> Items { get; } = [];

    public int UnreadCount { get; private set; }

    public bool HasItems => Items.Count > 0;

    public bool HasUnread => UnreadCount > 0;

    public bool HasRead => Items.Any(i => i.IsRead);

    public Visibility EmptyVisibility => HasItems ? Visibility.Collapsed : Visibility.Visible;

    public Visibility UnreadDotVisibility => HasUnread ? Visibility.Visible : Visibility.Collapsed;

    public string Summary => HasUnread ? _localizer.Format("Notif_Unread", UnreadCount) : _localizer["Notif_AllCaughtUp"];

    public string BellLabel => HasUnread ? _localizer.Format("Notif_BellUnread", UnreadCount) : _localizer["Notif_Title"];

    [RelayCommand]
    private void MarkRead(string? notificationId)
    {
        if (notificationId is not null)
        {
            _service.MarkRead(notificationId);
        }
    }

    /// <summary>
    /// Clicking a notification marks it read and, when it points at a record, opens that record's page with its detail card:
    /// Sales for a receipt, Inventory for an article's product. Returns true when something was opened (the panel then closes).
    /// A stock adjustment or a return opens the Movements page with its movement selected.
    /// </summary>
    public bool Open(string? notificationId)
    {
        if (notificationId is null || _service.GetAll().FirstOrDefault(n => n.NotificationId == notificationId) is not { } notification)
        {
            return false;
        }

        _service.MarkRead(notificationId);
        switch (notification.Target)
        {
            case { Kind: NotificationTargetKind.Receipt } target:
                _search.Open(new SearchHit(SearchHitKind.Receipt, target.Id, string.Empty, string.Empty, string.Empty, false));
                return true;
            case { Kind: NotificationTargetKind.Movement } target:
                _movements.Open(target.Id);
                return true;
            case { Kind: NotificationTargetKind.Article } target when _inventory.FindProductId(target.Id) is { } productId:
                _search.Open(new SearchHit(SearchHitKind.Product, productId, string.Empty, string.Empty, string.Empty, false));
                return true;
            default:
                return false;
        }
    }

    [RelayCommand]
    private void Clear(string? notificationId)
    {
        if (notificationId is not null)
        {
            _service.Clear(notificationId);
        }
    }

    [RelayCommand]
    private void MarkAllRead() => _service.MarkAllRead();

    [RelayCommand]
    private void ClearRead() => _service.ClearRead();

    private void Refresh()
    {
        Items.Clear();
        foreach (var n in _service.GetAll())
        {
            Items.Add(new NotificationItemViewModel(n, _localizer, _display));
        }

        UnreadCount = Items.Count(i => !i.IsRead);
        OnPropertyChanged(nameof(UnreadCount));
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(HasUnread));
        OnPropertyChanged(nameof(HasRead));
        OnPropertyChanged(nameof(EmptyVisibility));
        OnPropertyChanged(nameof(UnreadDotVisibility));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(BellLabel));
    }
}
