using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace Estoq.App.Controls;

/// <summary>
/// Reusable pop-up frame: header (icon, title, subtitle, close), content area and footer actions.
/// Escape and the close button raise <see cref="CloseRequested"/>; the gold button raises <see cref="PrimaryInvoked"/>.
/// The host decides what to do with both, so the shell holds no flow logic.
/// </summary>
[ContentProperty(Name = nameof(Body))]
public sealed partial class PopupShell : UserControl
{
    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(PopupShell), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SubtitleProperty =
        DependencyProperty.Register(nameof(Subtitle), typeof(string), typeof(PopupShell), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty PrimaryTextProperty =
        DependencyProperty.Register(nameof(PrimaryText), typeof(string), typeof(PopupShell), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty IsPrimaryEnabledProperty =
        DependencyProperty.Register(nameof(IsPrimaryEnabled), typeof(bool), typeof(PopupShell), new PropertyMetadata(false));

    public static readonly DependencyProperty IsPrimarySavedProperty =
        DependencyProperty.Register(nameof(IsPrimarySaved), typeof(bool), typeof(PopupShell), new PropertyMetadata(false));

    public static readonly DependencyProperty IsPrimaryBusyProperty =
        DependencyProperty.Register(nameof(IsPrimaryBusy), typeof(bool), typeof(PopupShell), new PropertyMetadata(false));

    public static readonly DependencyProperty HeaderContentProperty =
        DependencyProperty.Register(nameof(HeaderContent), typeof(object), typeof(PopupShell), new PropertyMetadata(null));

    public static readonly DependencyProperty BodyProperty =
        DependencyProperty.Register(nameof(Body), typeof(object), typeof(PopupShell), new PropertyMetadata(null));

    public PopupShell()
    {
        InitializeComponent();
    }

    public event EventHandler? CloseRequested;

    public event EventHandler? PrimaryInvoked;

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Subtitle
    {
        get => (string)GetValue(SubtitleProperty);
        set => SetValue(SubtitleProperty, value);
    }

    public string PrimaryText
    {
        get => (string)GetValue(PrimaryTextProperty);
        set => SetValue(PrimaryTextProperty, value);
    }

    public bool IsPrimaryEnabled
    {
        get => (bool)GetValue(IsPrimaryEnabledProperty);
        set => SetValue(IsPrimaryEnabledProperty, value);
    }

    /// <summary>True right after a save that keeps the pop-up open: the primary button shows a check and "Saved" instead of its label.</summary>
    public bool IsPrimarySaved
    {
        get => (bool)GetValue(IsPrimarySavedProperty);
        set => SetValue(IsPrimarySavedProperty, value);
    }

    /// <summary>True while the primary action runs longer than the loading delay: the button shows a spinner and "Saving..." instead of its label.</summary>
    public bool IsPrimaryBusy
    {
        get => (bool)GetValue(IsPrimaryBusyProperty);
        set => SetValue(IsPrimaryBusyProperty, value);
    }

    /// <summary>The button stays enabled in its Saved and Saving states so it keeps full strength; the pointer is ignored meanwhile.</summary>
    public static bool PrimaryActive(bool isEnabled, bool isSaved, bool isBusy) => isEnabled || isSaved || isBusy;

    /// <summary>The pointer works only when the button is idle: not while it shows Saved or Saving.</summary>
    public static bool PrimaryClickable(bool isSaved, bool isBusy) => !isSaved && !isBusy;

    public static string PrimaryLabel(string primaryText, bool isSaved, bool isBusy) =>
        isBusy ? Services.Loc.Get("Popup_Saving") : isSaved ? Services.Loc.Get("Popup_Saved") : primaryText;

    /// <summary>The flow content shown in the scrolling area.</summary>
    /// <summary>Optional controls in the header, between the title and the close button (the Returns currency chips).</summary>
    public object? HeaderContent
    {
        get => GetValue(HeaderContentProperty);
        set => SetValue(HeaderContentProperty, value);
    }

    public object? Body
    {
        get => GetValue(BodyProperty);
        set => SetValue(BodyProperty, value);
    }

    /// <summary>Moves keyboard focus into the pop-up so Esc and Tab act on it.</summary>
    public bool FocusFirst() => CloseButton.Focus(FocusState.Programmatic);

    private void OnCloseClick(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);

    private void OnPrimaryClick(object sender, RoutedEventArgs e) => PrimaryInvoked?.Invoke(this, EventArgs.Empty);
}
