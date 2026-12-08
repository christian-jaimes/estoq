using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Estoq.App.Services;
using Estoq.Core.Roles;

namespace Estoq.App.ViewModels;

public sealed partial class ShellViewModel : ObservableObject, IScreenReset
{
    public const double ExpandedWidth = 240;
    public const double CollapsedWidth = 64;

    /// <summary>How far the floating collapse button overhangs the sidebar panel.</summary>
    public const double SidebarButtonOverhang = 12;

    private readonly INavigationService _navigation;
    private readonly IThemeService _theme;
    private readonly IPopupService _popups;
    private readonly ILocalizer _localizer;
    private readonly ISessionService _session;
    private readonly ISettingsService _settings;
    private readonly ILogoPickerService _picker;
    private readonly IGlobalSearchService _search;

    public ShellViewModel(INavigationService navigation, IThemeService theme, IPopupService popups, ILocalizer localizer, ISessionService session,
        ISettingsService settings, ILogoPickerService picker, IGlobalSearchService search)
    {
        _settings = settings;
        _picker = picker;
        _search = search;
        _navigation = navigation;
        _theme = theme;
        _popups = popups;
        _localizer = localizer;
        _session = session;

        NavItems =
        [
            new NavItemViewModel(AppRoute.Dashboard, "Nav_Dashboard", "", OnNavSelected, localizer),
            new NavItemViewModel(AppRoute.Inventory, "Nav_Inventory", "", OnNavSelected, localizer),
            new NavItemViewModel(AppRoute.Sales, "Nav_Sales", "", OnNavSelected, localizer),
            new NavItemViewModel(AppRoute.Movements, "Nav_Movements", "", OnNavSelected, localizer),
            new NavItemViewModel(AppRoute.MasterData, "Nav_MasterData", "", OnNavSelected, localizer),
        ];
        RefreshNavAccess();
        _session.SignedIn += (_, _) => RefreshNavAccess();
        _session.SignedOut += (_, _) => RefreshNavAccess();

        _navigation.Navigated += (_, route) => SyncSelection(route);
        _theme.Changed += (_, _) => RefreshThemeState();
        _localizer.LanguageChanged += (_, _) => RefreshStrings();

        // The profile photo chosen in Account settings replaces the initials in the sidebar once it is saved.
        _settings.Changed += (_, _) => _ = RefreshPhotoAsync();
        _session.SignedIn += (_, _) => _ = RefreshPhotoAsync();
        _ = RefreshPhotoAsync();
        RefreshThemeState();
    }

    public ObservableCollection<NavItemViewModel> NavItems { get; }

    /// <summary>Master data is listed only for roles allowed to manage it.</summary>
    private void RefreshNavAccess()
    {
        foreach (var item in NavItems.Where(i => i.Route == AppRoute.MasterData))
        {
            item.IsVisible = RolePermissions.IsAllowed(_session.Role, Permission.ManageMasterData);
        }
    }

    /// <summary>What is typed in the top bar search, the one search that reaches every page (receipts and products).</summary>
    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    /// <summary>The top bar search results: receipts, then products, the first of each kind carrying its section title.</summary>
    public ObservableCollection<SearchHit> SearchResults { get; } = [];

    // Filter chips above the results: All results, Receipts, Products. null = all.
    private SearchHitKind? _searchFilter;

    [ObservableProperty]
    public partial string SearchAllChipText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SearchReceiptsChipText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SearchProductsChipText { get; set; } = string.Empty;

    /// <summary>A type chip is shown only when the search has matches of that type.</summary>
    [ObservableProperty]
    public partial bool HasSearchReceipts { get; set; }

    [ObservableProperty]
    public partial bool HasSearchProducts { get; set; }

    public bool IsSearchFilterAll => _searchFilter is null;

    public bool IsSearchFilterReceipts => _searchFilter == SearchHitKind.Receipt;

    public bool IsSearchFilterProducts => _searchFilter == SearchHitKind.Product;

    /// <summary>Chooses what the results show: receipts, products, or everything (null). Call <see cref="UpdateSearchResults"/> afterwards.</summary>
    public void SetSearchFilter(SearchHitKind? kind)
    {
        _searchFilter = kind;
        OnPropertyChanged(nameof(IsSearchFilterAll));
        OnPropertyChanged(nameof(IsSearchFilterReceipts));
        OnPropertyChanged(nameof(IsSearchFilterProducts));
    }

    /// <summary>
    /// Refreshes <see cref="SearchResults"/> and the chip counts for the typed text; returns true when anything matches at all
    /// (so the list, with its chips, stays open even when the chosen type has no match).
    /// </summary>
    public bool UpdateSearchResults(string text)
    {
        var (found, resetFilter) = Find(text, _searchFilter);
        if (resetFilter)
        {
            SetSearchFilter(null);
        }

        return ApplyResults(found);
    }

    /// <summary>The same as <see cref="UpdateSearchResults"/>, with the lookup running on a background thread (a scan), so the window stays free while it works.</summary>
    public async Task<bool> UpdateSearchResultsAsync(string text)
    {
        var filter = _searchFilter;
        var (found, resetFilter) = await Task.Run(() => Find(text, filter));
        if (resetFilter)
        {
            SetSearchFilter(null);
        }

        return ApplyResults(found);
    }

    private (SearchResultSet Found, bool ResetFilter) Find(string text, SearchHitKind? filter)
    {
        var found = _search.Search(text, filter);
        if (filter is { } chosen && (chosen == SearchHitKind.Receipt ? found.ReceiptCount : found.ProductCount) == 0)
        {
            // The chosen type has nothing for this text: its chip disappears, so go back to all results.
            return (_search.Search(text, null), true);
        }

        return (found, false);
    }

    private bool ApplyResults(SearchResultSet found)
    {
        SearchResults.SyncWith(found.Hits);

        var culture = _localizer.Culture;
        SearchAllChipText = _localizer.Format("Search_ChipAll", found.Total.ToString("N0", culture));
        SearchReceiptsChipText = _localizer.Format("Search_ChipReceipts", found.ReceiptCount.ToString("N0", culture));
        SearchProductsChipText = _localizer.Format("Search_ChipProducts", found.ProductCount.ToString("N0", culture));
        HasSearchReceipts = found.ReceiptCount > 0;
        HasSearchProducts = found.ProductCount > 0;
        return found.Total > 0;
    }

    /// <summary>
    /// Runs one search in the background so the first real one (often a barcode scan right after the app opens) does not pay for loading the catalogue
    /// and compiling its queries on the UI thread. The results are thrown away.
    /// </summary>
    public void WarmSearch() => _ = Task.Run(() =>
    {
        try
        {
            _search.Search("0");
        }
        catch
        {
            // Warming is best effort; a real search reports its own problems.
        }
    });

    /// <summary>Sign-out: the top bar search is emptied, its results and type chip cleared, and any result waiting for a page dropped.</summary>
    public void ResetForSignOut()
    {
        SearchResults.Clear();
        SearchText = string.Empty;
        SetSearchFilter(null);
        HasSearchReceipts = false;
        HasSearchProducts = false;
        _search.ClearPending();
    }

    /// <summary>Opens the page of the chosen result with that receipt or product selected, and empties the search.</summary>
    public void OpenSearchResult(SearchHit hit)
    {
        SearchResults.Clear();
        SearchText = string.Empty;
        SetSearchFilter(null);
        _search.Open(hit);
    }

    [ObservableProperty]
    public partial bool IsSidebarExpanded { get; set; } = true;

    public bool IsSidebarCollapsed => !IsSidebarExpanded;

    /// <summary>The sidebar plus the 12 px the floating collapse button overhangs the content column.</summary>
    public double SidebarColumnWidth => SidebarWidth + SidebarButtonOverhang;

    /// <summary>8 px side padding in the 64 px rail so the 24 px icons fit; 12 px when expanded.</summary>
    public Microsoft.UI.Xaml.Thickness SidebarPadding => IsSidebarExpanded ? new Microsoft.UI.Xaml.Thickness(12, 16, 12, 16) : new Microsoft.UI.Xaml.Thickness(8, 16, 8, 16);

    [ObservableProperty]
    public partial double SidebarWidth { get; set; } = ExpandedWidth;

    /// <summary>Material glyph for the sidebar toggle.</summary>
    [ObservableProperty]
    public partial string SidebarToggleGlyph { get; set; } = "";

    public string SidebarToggleToolTip => _localizer[IsSidebarExpanded ? "Shell_CollapseSidebar" : "Shell_ExpandSidebar"];

    [ObservableProperty]
    public partial string ThemeGlyph { get; set; } = "";

    public string ThemeToolTip => _localizer[_theme.IsDark ? "Shell_ToLightTheme" : "Shell_ToDarkTheme"];

    /// <summary>Role of the signed-in user, in the app language.</summary>
    public string UserRole => _localizer[$"Role_{_session.Role}"];

    /// <summary>Gap between the avatar and the name. Zero in the rail, where the 32 px avatar fills the whole button.</summary>
    public double AccountColumnSpacing => IsSidebarExpanded ? 12 : 0;

    public Microsoft.UI.Xaml.HorizontalAlignment AccountAlignment =>
        IsSidebarExpanded ? Microsoft.UI.Xaml.HorizontalAlignment.Stretch : Microsoft.UI.Xaml.HorizontalAlignment.Center;

    /// <summary>The signed-in person's profile photo, or null (the sidebar then shows initials).</summary>
    [ObservableProperty]
    public partial Microsoft.UI.Xaml.Media.ImageSource? ProfilePhoto { get; set; }

    public bool HasProfilePhoto => ProfilePhoto is not null;

    public bool HasNoProfilePhoto => ProfilePhoto is null;

    partial void OnProfilePhotoChanged(Microsoft.UI.Xaml.Media.ImageSource? value)
    {
        OnPropertyChanged(nameof(HasProfilePhoto));
        OnPropertyChanged(nameof(HasNoProfilePhoto));
    }

    private async Task RefreshPhotoAsync()
    {
        var path = _session.IsSignedIn ? _settings.GetAccount().PhotoPath : null;
        ProfilePhoto = path is null ? null : await _picker.LoadPreviewAsync(path);
    }

    public string UserDisplayName => _session.UserName ?? _localizer["Shell_UserName"];

    public string UserInitials => _session.UserName is { Length: > 0 } name ? InitialsOf(name) : _localizer["Shell_UserInitials"];

    /// <summary>First letters of the first two words, upper case: "Ana Pérez Ruiz" gives "AP".</summary>
    private static string InitialsOf(string name) =>
        string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(word => char.ToUpperInvariant(word[0])));

    partial void OnIsSidebarExpandedChanged(bool value)
    {
        OnPropertyChanged(nameof(IsSidebarCollapsed));
        OnPropertyChanged(nameof(AccountColumnSpacing));
        SidebarWidth = value ? ExpandedWidth : CollapsedWidth;
        OnPropertyChanged(nameof(SidebarColumnWidth));
        OnPropertyChanged(nameof(SidebarPadding));
        OnPropertyChanged(nameof(AccountAlignment));
        SidebarToggleGlyph = value ? "" : "";
        OnPropertyChanged(nameof(SidebarToggleToolTip));
        foreach (var item in NavItems)
        {
            item.IsExpanded = value;
        }
    }

    private void OnNavSelected(AppRoute route)
    {
        if (route != _navigation.Current)
        {
            _navigation.NavigateTo(route);
        }
    }

    private void SyncSelection(AppRoute route)
    {
        foreach (var item in NavItems)
        {
            item.IsSelected = item.Route == route;
        }
    }

    /// <summary>Re-reads every localized string after a language change.</summary>
    private void RefreshStrings()
    {
        foreach (var item in NavItems)
        {
            item.RefreshStrings();
        }

        OnPropertyChanged(string.Empty);
    }

    private void RefreshThemeState()
    {
        // Dark theme shows the sun (switches to light); light theme shows the moon (design system, top bar).
        ThemeGlyph = _theme.IsDark ? "" : "";
        OnPropertyChanged(nameof(ThemeToolTip));
    }

    [RelayCommand]
    private void OpenSettings() => _popups.Show(PopupKind.Settings);

    [RelayCommand]
    private void OpenPointOfSale() => TogglePopup(PopupKind.PointOfSale);

    [RelayCommand]
    private void OpenAddItems() => TogglePopup(PopupKind.AddItems);

    [RelayCommand]
    private void OpenStockAdjustments() => TogglePopup(PopupKind.StockAdjustments);

    [RelayCommand]
    private void OpenReturns() => TogglePopup(PopupKind.Returns);

    /// <summary>The F1 to F4 standard: the shortcut opens its pop-up, and pressing it again while open closes it.</summary>
    private void TogglePopup(PopupKind kind)
    {
        if (_popups.Current == kind)
        {
            _popups.Close();
            return;
        }

        _popups.Show(kind);
    }

    /// <summary>Ends the session (F12 and the Account settings button). The window then shows sign-in.</summary>
    [RelayCommand]
    private void LogOut() => _session.SignOut(SignOutReason.UserRequested);

    [RelayCommand]
    private void ToggleTheme() => _theme.Toggle();
}
