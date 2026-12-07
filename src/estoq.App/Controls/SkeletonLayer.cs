using System.Diagnostics;
using System.Numerics;
using Estoq.App.Services;
using Estoq.Core.Feedback;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace Estoq.App.Controls;

/// <summary>Which placeholder layout a <see cref="SkeletonLayer"/> draws.</summary>
public enum SkeletonKind
{
    /// <summary>Header, KPI cards, filter bar and table (Inventory, Sales, Movements).</summary>
    List,

    /// <summary>Title, KPI cards, trend and brands cards, stock by type card.</summary>
    Dashboard,

    /// <summary>Sidebar, top bar and the Dashboard skeleton: the window between sign-in and the first screen.</summary>
    Shell,
}

/// <summary>
/// The shared skeleton (docs/technical/ui-implementation.md, "Skeleton screens"). Put one over a page's content, in the same cell, and run the page's
/// data load through <see cref="Load"/>: the content is hidden, the placeholder fades in and shimmers left to right, the load runs, and the content is shown again
/// once the placeholder has been up for at least <see cref="SkeletonPolicy.MinimumVisible"/>. <see cref="SkeletonPolicy"/> decides whether to show it at
/// all (first open after sign-in, or a slow last load); a quick load shows nothing. The visuals are built only while it is shown.
/// </summary>
public sealed class SkeletonLayer : Grid
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(SkeletonKind), typeof(SkeletonLayer), new PropertyMetadata(SkeletonKind.List));

    public static readonly DependencyProperty KpiCountProperty = DependencyProperty.Register(
        nameof(KpiCount), typeof(int), typeof(SkeletonLayer), new PropertyMetadata(4));

    public static readonly DependencyProperty ColumnCountProperty = DependencyProperty.Register(
        nameof(ColumnCount), typeof(int), typeof(SkeletonLayer), new PropertyMetadata(6));

    public static readonly DependencyProperty SidebarWidthProperty = DependencyProperty.Register(
        nameof(SidebarWidth), typeof(double), typeof(SkeletonLayer), new PropertyMetadata(240d));

    /// <summary>Length of the fade in and out, the design system's cap for UI motion.</summary>
    private const int FadeMilliseconds = 100;

    /// <summary>
    /// Length of the fade from the skeleton to the real screen. Longer than the fade in: the content is already drawn underneath, so this is a cross-fade, and a slow one is what
    /// makes the hand-over feel smooth instead of a cut. (CJ asked for a smooth sign-in to dashboard transition; this is the one place above the 100 ms motion cap.)
    /// </summary>
    private const int HideFadeMilliseconds = 260;

    /// <summary>One pass of the shimmer across the screen; it then travels back, so a full loop is twice this; slow enough to stay calm.</summary>
    private const int SweepMilliseconds = 600;

    /// <summary>Width of the shimmer band, and how strong its centre is over a block and over a card (alpha out of 255).</summary>
    private const double SweepBandWidth = 520;

    private const byte BlockPeakAlpha = 0x52;

    private const byte CardPeakAlpha = 0x16;

    private CompositionPropertySet? _sweepPosition;
    private readonly Dictionary<Border, (float Left, Vector2 Size)> _shimmered = [];

    private Storyboard? _fade;
    private Storyboard? _pulse;
    private int _version;

    public SkeletonLayer()
    {
        Visibility = Visibility.Collapsed;
        Opacity = 0;
        // Transparent but present, so the content underneath cannot be clicked while it is hidden.
        Background = new SolidColorBrush(Colors.Transparent);

        // The shimmer starts off-screen and must not paint over neighbours, so the layer clips to its own size.
        SizeChanged += (_, e) => Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
    }

    public SkeletonKind Kind
    {
        get => (SkeletonKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    /// <summary>How many KPI cards the placeholder shows (match the page).</summary>
    public int KpiCount
    {
        get => (int)GetValue(KpiCountProperty);
        set => SetValue(KpiCountProperty, value);
    }

    /// <summary>How many table columns the <see cref="SkeletonKind.List"/> placeholder shows.</summary>
    public int ColumnCount
    {
        get => (int)GetValue(ColumnCountProperty);
        set => SetValue(ColumnCountProperty, value);
    }

    /// <summary>Width of the sidebar panel in the <see cref="SkeletonKind.Shell"/> placeholder (expanded or rail).</summary>
    public double SidebarWidth
    {
        get => (double)GetValue(SidebarWidthProperty);
        set => SetValue(SidebarWidthProperty, value);
    }

    private static ISkeletonService Service => App.Current.Services.GetRequiredService<ISkeletonService>();

    /// <summary>
    /// Loads a screen behind the skeleton and forgets about it. <paramref name="load"/> runs on the UI thread (the data is read synchronously), after
    /// the skeleton has been painted. <paramref name="content"/> is what the skeleton stands in for; it is hidden meanwhile.
    /// </summary>
    public async void Load(string screen, Action load, params FrameworkElement[] content) => await LoadAsync(screen, load, content);

    public async Task LoadAsync(string screen, Action load, params FrameworkElement[] content)
    {
        var skeletons = Service;
        var token = ++_version;
        if (skeletons.IsCovered || !skeletons.ShouldShow(screen))
        {
            Measure(skeletons, screen, load);
            return;
        }

        // A skeleton that was already up (the shell's, put up by Cover, or sign-in's) carries on: no second fade-in and no second minimum.
        var shownAt = Stopwatch.StartNew();
        var carried = TimeSpan.Zero;
        if (Visibility == Visibility.Visible)
        {
            shownAt = _coverWatch;
            carried = _coverCarried;
        }
        else
        {
            carried = skeletons.TakeChain();
            Show(content, instant: carried > TimeSpan.Zero);
        }
        try
        {
            // Two frames, so the skeleton is on screen before the (blocking) read starts.
            await ScreenSnapshot.NextFrameAsync();
            await ScreenSnapshot.NextFrameAsync();
            if (token != _version || !IsLoaded)
            {
                return;
            }

            Measure(skeletons, screen, load);
            // A skeleton that follows sign-in has no minimum: it was asked for by the person's own click and ends the moment the data is ready.
            var remaining = carried > TimeSpan.Zero ? TimeSpan.Zero : SkeletonPolicy.RemainingVisible(shownAt.Elapsed);
            if (remaining > TimeSpan.Zero)
            {
                await Task.Delay(remaining);
            }
        }
        finally
        {
            if (token == _version)
            {
                Hide(content);
            }
        }
    }

    /// <summary>
    /// Shows the skeleton at once, without a load to wait for, and returns after it has been painted. For work that starts from a click (sign-in): the
    /// skeleton is on screen before the work blocks the window. End it with <see cref="Dismiss"/> if the work fails; if it succeeds the next screen takes over.
    /// </summary>
    public async Task ShowNowAsync(params FrameworkElement[] content)
    {
        _version++;
        Service.BeginChain();
        Show(content);
        await ScreenSnapshot.NextFrameAsync();
        await ScreenSnapshot.NextFrameAsync();
    }

    /// <summary>Takes down a skeleton shown by <see cref="ShowNowAsync"/> and brings the content back.</summary>
    public void Dismiss(params FrameworkElement[] content)
    {
        _version++;
        Service.TakeChain();
        Hide(content);
    }

    /// <summary>
    /// Puts the skeleton up straight away, for a page that builds its own content in its constructor: the real content is never drawn, so nothing
    /// flashes before the skeleton. Call <see cref="Load"/> afterwards to read the data; it carries on from this skeleton. Returns false (and does
    /// nothing) when the screen is quick or already covered.
    /// </summary>
    public bool Cover(string screen, params FrameworkElement[] content)
    {
        var skeletons = Service;
        if (skeletons.IsCovered || !skeletons.ShouldShow(screen))
        {
            return false;
        }

        _coverCarried = skeletons.TakeChain();
        _coverWatch = Stopwatch.StartNew();
        Show(content, instant: true);
        return true;
    }

    private Stopwatch _coverWatch = new();
    private TimeSpan _coverCarried;

    private static void Measure(ISkeletonService skeletons, string screen, Action load)
    {
        var watch = Stopwatch.StartNew();
        load();
        skeletons.Record(screen, watch.Elapsed);
        Debug.WriteLine($"[skeleton] {screen} loaded in {watch.ElapsedMilliseconds} ms");
    }

    private void Show(FrameworkElement[] content, bool instant = false)
    {
        Build();
        AutomationProperties.SetName(this, Loc.Get("Skeleton_Loading"));
        foreach (var item in content)
        {
            item.Opacity = 0;
            item.IsHitTestVisible = false;
        }

        StopMotion();
        Visibility = Visibility.Visible;
        if (!PopMotion.AnimationsEnabled)
        {
            Opacity = 1;
            return;
        }

        if (instant)
        {
            Opacity = 1;
            StartSweep();
            return;
        }

        // The shimmer starts now, not when the fade ends: on the first open the UI thread is about to be blocked for a long time, and the fade (a
        // regular animation) would not finish until it is over, so the shimmer would never start. The compositor keeps it moving through the block.
        Opacity = 0;
        StartSweep();
        _fade = Fade(0, 1, () =>
        {
            Opacity = 1;
            _fade?.Stop();
            _fade = null;
        });
        _fade.Begin();
    }

    private void Hide(FrameworkElement[] content)
    {
        foreach (var item in content)
        {
            item.Opacity = 1;
            item.IsHitTestVisible = true;
        }

        var from = Opacity;
        StopMotion();
        if (!PopMotion.AnimationsEnabled || Visibility == Visibility.Collapsed)
        {
            Finish();
            return;
        }

        Opacity = from;
        _fade = Fade(from, 0, Finish, HideFadeMilliseconds);

        // The real screen fades in while the skeleton fades out: a true cross-fade, not the screen switching on under a fading skeleton.
        foreach (var item in content)
        {
            var reveal = new DoubleAnimation
            {
                From = 0,
                To = 1,
                Duration = TimeSpan.FromMilliseconds(HideFadeMilliseconds),
                EasingFunction = Motion.EaseOut(),
                FillBehavior = FillBehavior.Stop,
            };
            Storyboard.SetTarget(reveal, item);
            Storyboard.SetTargetProperty(reveal, "Opacity");
            _fade.Children.Add(reveal);
        }

        _fade.Begin();
    }

    private void Finish()
    {
        StopMotion();
        Opacity = 0;
        Visibility = Visibility.Collapsed;
        Children.Clear();
    }

    private void StopMotion()
    {
        _fade?.Stop();
        _pulse?.Stop();
        LayoutUpdated -= OnLayoutUpdated;
        _sweepPosition?.StopAnimation("X");
        _sweepPosition = null;
        _fade = null;
        _pulse = null;
    }

    private Storyboard Fade(double from, double to, Action completed, int milliseconds = FadeMilliseconds)
    {
        var animation = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = TimeSpan.FromMilliseconds(milliseconds),
            EasingFunction = Motion.EaseOut(),
        };
        Storyboard.SetTarget(animation, this);
        Storyboard.SetTargetProperty(animation, "Opacity");
        var storyboard = new Storyboard();
        storyboard.Children.Add(animation);
        storyboard.Completed += (_, _) => completed();
        return storyboard;
    }

    /// <summary>
    /// Starts the shimmer once the layer has a size. One position runs from the left edge to the right edge on the compositor (so it keeps moving while a
    /// synchronous read blocks the UI thread); every skeleton block and card draws the part of the band that falls over it, so it reads as one sweep
    /// while the background between the components stays untouched.
    /// </summary>
    private void StartSweep()
    {
        if (!PopMotion.AnimationsEnabled || Visibility != Visibility.Visible)
        {
            return;
        }

        if (ActualWidth <= 0)
        {
            SizeChangedEventHandler? start = null;
            start = (_, _) =>
            {
                SizeChanged -= start;
                StartSweep();
            };
            SizeChanged += start;
            return;
        }

        var compositor = ElementCompositionPreview.GetElementVisual(this).Compositor;
        var position = compositor.CreatePropertySet();
        position.InsertScalar("X", (float)-SweepBandWidth);
        var animation = compositor.CreateScalarKeyFrameAnimation();
        animation.InsertKeyFrame(0f, (float)-SweepBandWidth);
        animation.InsertKeyFrame(1f, (float)ActualWidth, compositor.CreateCubicBezierEasingFunction(new Vector2(0.42f, 0f), new Vector2(0.58f, 1f)));
        animation.Duration = TimeSpan.FromMilliseconds(SweepMilliseconds);
        animation.IterationBehavior = AnimationIterationBehavior.Forever;
        animation.Direction = AnimationDirection.Alternate;
        position.StartAnimation("X", animation);
        _sweepPosition = position;

        LayoutUpdated += OnLayoutUpdated;
        AttachShimmers();
    }

    private void OnLayoutUpdated(object? sender, object e) => AttachShimmers();

    /// <summary>
    /// Gives every skeleton block and card its own slice of the band: a gradient sprite over the element, clipped to its rounded shape, whose offset follows the
    /// shared position minus the element's left edge. Rows are built after the first layout, so this runs again on every layout until the skeleton hides.
    /// </summary>
    private void AttachShimmers()
    {
        if (_sweepPosition is not { } position)
        {
            return;
        }

        var compositor = position.Compositor;
        var gold = (ThemeBrushes.Get(this, "EqGoldBrush") as SolidColorBrush)?.Color ?? Colors.White;
        foreach (var element in ShimmerTargets(this))
        {
            var size = new Vector2((float)element.ActualWidth, (float)element.ActualHeight);
            if (size.X <= 0 || size.Y <= 0)
            {
                continue;
            }

            var left = (float)element.TransformToVisual(this).TransformPoint(new Windows.Foundation.Point(0, 0)).X;
            var state = (left, size);
            if (_shimmered.TryGetValue(element, out var known) && known == state)
            {
                continue;
            }

            _shimmered[element] = state;
            var isBlock = !ReferenceEquals(element.Style, CardStyle);
            var peak = isBlock ? BlockPeakAlpha : CardPeakAlpha;
            var brush = compositor.CreateLinearGradientBrush();
            brush.MappingMode = CompositionMappingMode.Absolute;
            brush.StartPoint = Vector2.Zero;
            brush.EndPoint = new Vector2((float)SweepBandWidth, 0);
            brush.ColorStops.Add(compositor.CreateColorGradientStop(0f, Windows.UI.Color.FromArgb(0, gold.R, gold.G, gold.B)));
            brush.ColorStops.Add(compositor.CreateColorGradientStop(0.5f, Windows.UI.Color.FromArgb(peak, gold.R, gold.G, gold.B)));
            brush.ColorStops.Add(compositor.CreateColorGradientStop(1f, Windows.UI.Color.FromArgb(0, gold.R, gold.G, gold.B)));

            var follow = compositor.CreateExpressionAnimation("Vector2(position.X - left, 0)");
            follow.SetReferenceParameter("position", position);
            follow.SetScalarParameter("left", left);
            brush.StartAnimation("Offset", follow);

            var radius = new Vector2((float)element.CornerRadius.TopLeft);
            var sprite = compositor.CreateSpriteVisual();
            sprite.Size = size;
            sprite.Brush = brush;
            sprite.Clip = compositor.CreateRectangleClip(0, 0, size.X, size.Y, radius, radius, radius, radius);
            ElementCompositionPreview.SetElementChildVisual(element, sprite);
        }
    }

    /// <summary>The placeholder blocks, pills, circles and cards under <paramref name="root"/>, found by their skeleton styles.</summary>
    private static IEnumerable<Border> ShimmerTargets(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Border border && (ReferenceEquals(border.Style, BlockStyle) || ReferenceEquals(border.Style, PillStyle) || ReferenceEquals(border.Style, CardStyle)))
            {
                yield return border;
            }

            foreach (var inner in ShimmerTargets(child))
            {
                yield return inner;
            }
        }
    }

    private static Style BlockStyle => (Style)Application.Current.Resources["EqSkeletonBlockStyle"];

    private static Style PillStyle => (Style)Application.Current.Resources["EqSkeletonPillStyle"];

    private static Style CardStyle => (Style)Application.Current.Resources["EqCardStyle"];

    private void Build()
    {
        Children.Clear();
        Children.Add(Kind switch
        {
            SkeletonKind.Dashboard => SkeletonParts.DashboardPage(KpiCount),
            SkeletonKind.Shell => SkeletonParts.Shell(SidebarWidth, KpiCount),
            _ => SkeletonParts.ListPage(KpiCount, ColumnCount),
        });
        _shimmered.Clear();
    }
}
