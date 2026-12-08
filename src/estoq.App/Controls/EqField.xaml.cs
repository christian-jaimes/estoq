using Estoq.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace Estoq.App.Controls;

/// <summary>A labelled text or password input with required or optional mark, suffix and error text.</summary>
public sealed partial class EqField : UserControl
{
    public static readonly DependencyProperty LabelProperty =
        DependencyProperty.Register(nameof(Label), typeof(string), typeof(EqField), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty TextProperty =
        DependencyProperty.Register(nameof(Text), typeof(string), typeof(EqField), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty PlaceholderTextProperty =
        DependencyProperty.Register(nameof(PlaceholderText), typeof(string), typeof(EqField), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty ErrorTextProperty =
        DependencyProperty.Register(nameof(ErrorText), typeof(string), typeof(EqField), new PropertyMetadata(string.Empty, OnErrorChanged));

    public static readonly DependencyProperty SuffixProperty =
        DependencyProperty.Register(nameof(Suffix), typeof(string), typeof(EqField), new PropertyMetadata(string.Empty, OnDecorationChanged));

    public static readonly DependencyProperty InfoProperty =
        DependencyProperty.Register(nameof(Info), typeof(string), typeof(EqField), new PropertyMetadata(string.Empty, OnDecorationChanged));

    public static readonly DependencyProperty IsRequiredProperty =
        DependencyProperty.Register(nameof(IsRequired), typeof(bool), typeof(EqField), new PropertyMetadata(false, OnDecorationChanged));

    public static readonly DependencyProperty IsOptionalProperty =
        DependencyProperty.Register(nameof(IsOptional), typeof(bool), typeof(EqField), new PropertyMetadata(false, OnDecorationChanged));

    /// <summary>Bump this number to shake the field once if it currently shows an error (for example when Next is pressed on an invalid step).</summary>
    public static readonly DependencyProperty ShakeTriggerProperty =
        DependencyProperty.Register(nameof(ShakeTrigger), typeof(int), typeof(EqField), new PropertyMetadata(0, OnShakeTriggerChanged));

    public static readonly DependencyProperty IsPasswordProperty =
        DependencyProperty.Register(nameof(IsPassword), typeof(bool), typeof(EqField), new PropertyMetadata(false, OnDecorationChanged));

    public static readonly DependencyProperty IsNumericProperty =
        DependencyProperty.Register(nameof(IsNumeric), typeof(bool), typeof(EqField), new PropertyMetadata(false));

    public static readonly DependencyProperty NumericErrorTextProperty =
        DependencyProperty.Register(nameof(NumericErrorText), typeof(string), typeof(EqField), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty ShowErrorTextProperty =
        DependencyProperty.Register(nameof(ShowErrorText), typeof(bool), typeof(EqField), new PropertyMetadata(true, OnErrorTextVisibilityChanged));

    public static readonly DependencyProperty ShowLabelProperty =
        DependencyProperty.Register(nameof(ShowLabel), typeof(bool), typeof(EqField), new PropertyMetadata(true, OnDecorationChanged));

    public static readonly DependencyProperty IsReadOnlyProperty =
        DependencyProperty.Register(nameof(IsReadOnly), typeof(bool), typeof(EqField), new PropertyMetadata(false, OnReadOnlyChanged));

    private bool _updatingNumericText;
    private bool _focused;
    private bool _hovered;
    private Storyboard? _invalidInputStoryboard;

    public EqField()
    {
        InitializeComponent();
        Box.PointerEntered += (_, _) => { _hovered = true; UpdateStateBorder(); };
        Box.PointerExited += (_, _) => { _hovered = false; UpdateStateBorder(); };
        Box.PointerPressed += (_, _) => HideErrorTip();
        Unloaded += (_, _) => HideErrorTip(immediate: true);
        Loaded += (_, _) => ApplyDecoration();
        VisualStateManager.GoToState(this, "Unfocused", false);
        VisualStateManager.GoToState(this, "Valid", false);
    }

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string PlaceholderText
    {
        get => (string)GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    public string ErrorText
    {
        get => (string)GetValue(ErrorTextProperty);
        set => SetValue(ErrorTextProperty, value);
    }

    public string Suffix
    {
        get => (string)GetValue(SuffixProperty);
        set => SetValue(SuffixProperty, value);
    }

    /// <summary>An explanation of the field, shown as a tooltip on an information icon (i) beside the label instead of a hint line.</summary>
    public string Info
    {
        get => (string)GetValue(InfoProperty);
        set => SetValue(InfoProperty, value);
    }

    public bool IsRequired
    {
        get => (bool)GetValue(IsRequiredProperty);
        set => SetValue(IsRequiredProperty, value);
    }

    public bool IsOptional
    {
        get => (bool)GetValue(IsOptionalProperty);
        set => SetValue(IsOptionalProperty, value);
    }

    /// <summary>A value that is shown but not typed (a generated code): no caret, no gold hover or focus, secondary text.</summary>
    public bool IsReadOnly
    {
        get => (bool)GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    public bool IsPassword
    {
        get => (bool)GetValue(IsPasswordProperty);
        set => SetValue(IsPasswordProperty, value);
    }

    public bool IsNumeric
    {
        get => (bool)GetValue(IsNumericProperty);
        set => SetValue(IsNumericProperty, value);
    }

    public string NumericErrorText
    {
        get => (string)GetValue(NumericErrorTextProperty);
        set => SetValue(NumericErrorTextProperty, value);
    }

    public int ShakeTrigger
    {
        get => (int)GetValue(ShakeTriggerProperty);
        set => SetValue(ShakeTriggerProperty, value);
    }

    private static void OnShakeTriggerChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var field = (EqField)d;
        if (!string.IsNullOrEmpty(field.ErrorText))
        {
            field.ShakeFieldContainer();
        }
    }

    public bool ShowErrorText
    {
        get => (bool)GetValue(ShowErrorTextProperty);
        set => SetValue(ShowErrorTextProperty, value);
    }

    public bool ShowLabel
    {
        get => (bool)GetValue(ShowLabelProperty);
        set => SetValue(ShowLabelProperty, value);
    }

    public event EventHandler? ErrorTextChanged;

    private static void OnErrorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var field = (EqField)d;
        var hasError = !string.IsNullOrEmpty((string)e.NewValue);
        if (hasError) field.ShowErrorTip(); else field.HideErrorTip();
        VisualStateManager.GoToState(field, hasError ? "Invalid" : "Valid", true);
        field.Box.BorderBrush = hasError
            ? ThemeBrushes.Get(field, "EqDangerBrush")
            : field.Input.FocusState == FocusState.Unfocused
                ? ThemeBrushes.Get(field, "EqBorderBrush")
                : ThemeBrushes.Get(field, "EqGoldBrush");
        field.UpdateStateBorder();
        if (hasError && string.IsNullOrEmpty((string?)e.OldValue))
        {
            field.ShakeFieldContainer();
        }

        field.ErrorTextChanged?.Invoke(field, EventArgs.Empty);
    }

    /// <summary>The 2 px overlay: red while the field has an error, gold on hover or focus, hidden otherwise.</summary>
    private void UpdateStateBorder()
    {
        var hasError = !string.IsNullOrEmpty(ErrorText);
        StateBorder.BorderBrush = ThemeBrushes.Get(this, hasError ? "EqDangerBrush" : "EqGoldBrush");
        StateBorder.Opacity = hasError || (IsEnabled && !IsReadOnly && (_focused || _hovered)) ? 1 : 0;
    }

    private static void OnReadOnlyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var field = (EqField)d;
        var readOnly = (bool)e.NewValue;
        field.Input.IsReadOnly = readOnly;
        field.Input.IsTabStop = !readOnly;
        field.Input.Foreground = readOnly ? ThemeBrushes.Get(field, "EqTextSecondaryBrush") : ThemeBrushes.Get(field, "EqTextBrush");
        field.UpdateStateBorder();
    }

    private static void OnErrorTextVisibilityChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var field = (EqField)d;
        if (!field.ShowErrorText) field.HideErrorTip(immediate: true);
    }

    private static void OnDecorationChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((EqField)d).ApplyDecoration();

    private void ApplyDecoration()
    {
        LabelContainer.Visibility = ShowLabel ? Visibility.Visible : Visibility.Collapsed;
        InfoIcon.Text = Info;
        InfoIcon.Visibility = string.IsNullOrEmpty(Info) ? Visibility.Collapsed : Visibility.Visible;
        RequiredMark.Visibility = IsRequired ? Visibility.Visible : Visibility.Collapsed;
        OptionalMark.Visibility = IsOptional && !IsRequired ? Visibility.Visible : Visibility.Collapsed;
        Input.Visibility = IsPassword ? Visibility.Collapsed : Visibility.Visible;
        SecretInput.Visibility = IsPassword ? Visibility.Visible : Visibility.Collapsed;
        SuffixText.Text = Suffix;
        SuffixText.Visibility = string.IsNullOrEmpty(Suffix) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnInputGotFocus(object sender, RoutedEventArgs e)
    {
        _focused = true;
        UpdateStateBorder();
        VisualStateManager.GoToState(this, "Focused", true);
        if (string.IsNullOrEmpty(ErrorText)) Box.BorderBrush = ThemeBrushes.Get(this, "EqGoldBrush");
    }

    private void OnInputLostFocus(object sender, RoutedEventArgs e)
    {
        _focused = false;
        UpdateStateBorder();
        VisualStateManager.GoToState(this, "Unfocused", true);
        if (string.IsNullOrEmpty(ErrorText)) Box.BorderBrush = ThemeBrushes.Get(this, "EqBorderBrush");
    }

    private void OnInputTextChanging(TextBox sender, TextBoxTextChangingEventArgs e)
    {
        if (!IsNumeric || _updatingNumericText) return;
        var separator = System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
        var decimalSeparator = separator.Length == 0 ? '.' : separator[0];
        var raw = sender.Text;
        var caret = Math.Clamp(sender.SelectionStart, 0, raw.Length);
        var filtered = FilterNumericText(raw, decimalSeparator);
        if (raw == filtered)
        {
            if (ErrorText == NumericErrorText) ErrorText = string.Empty;
            return;
        }

        var caretText = FilterNumericText(raw[..caret], decimalSeparator);
        _updatingNumericText = true;
        try
        {
            sender.Text = filtered;
            sender.SelectionStart = Math.Min(caretText.Length, filtered.Length);
        }
        finally
        {
            _updatingNumericText = false;
        }

        ErrorText = NumericErrorText;
        ShakeFieldContainer();
    }

    private static string FilterNumericText(string value, char decimalSeparator)
    {
        var result = new System.Text.StringBuilder(value.Length);
        var hasSeparator = false;
        foreach (var character in value)
        {
            if (char.IsDigit(character)) result.Append(character);
            else if (character == decimalSeparator && !hasSeparator)
            {
                result.Append(character);
                hasSeparator = true;
            }
        }
        return result.ToString();
    }

    private DispatcherTimer? _tipTimer;

    /// <summary>Shows the error text as a tip under the field; it fades out after 3 seconds.</summary>
    private void ShowErrorTip()
    {
        if (!ShowErrorText || string.IsNullOrEmpty(ErrorText) || XamlRoot is null)
        {
            return;
        }

        ErrorPopup.XamlRoot = XamlRoot;
        ErrorPopup.HorizontalOffset = -13;
        ErrorPopup.VerticalOffset = Box.ActualHeight + 3;
        ErrorPopup.IsOpen = true;
        ErrorTip.Opacity = 1;
        _tipTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _tipTimer.Tick -= OnTipTimerTick;
        _tipTimer.Tick += OnTipTimerTick;
        _tipTimer.Stop();
        _tipTimer.Start();
    }

    private void OnTipTimerTick(object? sender, object e) => HideErrorTip();

    private void OnErrorTipTapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e) => HideErrorTip();

    /// <summary>Fades the tip out (100 ms) and closes it; the red border stays while the error lasts.</summary>
    private void HideErrorTip(bool immediate = false)
    {
        _tipTimer?.Stop();
        if (!ErrorPopup.IsOpen)
        {
            return;
        }

        if (immediate)
        {
            ErrorTip.Opacity = 0;
            ErrorPopup.IsOpen = false;
            return;
        }

        ErrorTip.Opacity = 0;
        var close = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
        close.Tick += (_, _) =>
        {
            close.Stop();
            if (ErrorTip.Opacity == 0)
            {
                ErrorPopup.IsOpen = false;
            }
        };
        close.Start();
    }

    private void ShakeFieldContainer()
    {
        _invalidInputStoryboard?.Stop();
        var transform = ShakeMotion.Prepare(Box);
        var storyboard = new Storyboard();
        ShakeMotion.Add(storyboard, transform, 35, -4, 4, -2, 0);
        storyboard.Completed += (_, _) => transform.TranslateX = 0;
        _invalidInputStoryboard = storyboard;
        storyboard.Begin();
    }
}
