using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Estoq.App.Services;

namespace Estoq.App.Controls;

/// <summary>
/// The chart colours of the design system (<c>EqChart1Brush</c> to <c>EqChart10Brush</c>, then the muted one), resolved for the theme an element shows.
/// The first four are the series colours of the design system; the next six extend them for charts with many categories (every colour distinct).
/// </summary>
internal static class ChartPalette
{
    /// <summary>Slots 0 to 9 are the ten chart colours; slot <c>Colors - 1</c> (and any higher) is the muted colour, kept for "other".</summary>
    public const int Colors = 11;

    public static Brush Brush(FrameworkElement owner, int index) =>
        ThemeBrushes.Get(owner, index is >= 0 and < Colors - 1 ? $"EqChart{index + 1}Brush" : "EqChartMutedBrush");
}
