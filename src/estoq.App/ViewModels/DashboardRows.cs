using CommunityToolkit.Mvvm.ComponentModel;

namespace Estoq.App.ViewModels;

/// <summary>
/// One KPI card. It lives as long as the page, and its values are replaced in place when the figures change, so the card can animate from the old value
/// to the new one instead of being rebuilt. <see cref="Number"/> with <see cref="Formatter"/> is the figure (the text <see cref="Value"/> is what it ends as);
/// <see cref="Tone"/> is the colour of the change (1 good, -1 bad, 0 neutral): more refunds point up and are bad.
/// </summary>
public sealed partial class KpiCard(string glyph) : ObservableObject
{
    public string Glyph { get; } = glyph;

    [ObservableProperty]
    public partial string Label { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Value { get; set; } = string.Empty;

    [ObservableProperty]
    public partial Func<double, string>? Formatter { get; set; }

    [ObservableProperty]
    public partial double Number { get; set; }

    [ObservableProperty]
    public partial string Change { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ChangeGlyph { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int Tone { get; set; }

    [ObservableProperty]
    public partial string ChangeTip { get; set; } = string.Empty;

    /// <summary>Sets every value; the formatter first, so the figure counts with the right format.</summary>
    public void Set(string label, string value, Func<double, string> formatter, double number, string change, string changeGlyph, int tone, string changeTip)
    {
        Label = label;
        Formatter = formatter;
        Value = value;
        Change = change;
        ChangeGlyph = changeGlyph;
        Tone = tone;
        ChangeTip = changeTip;
        Number = number;
    }
}

/// <summary>An entry of the product types legend. <paramref name="ColorIndex"/> is the chart colour slot shared with the stacked bar, <paramref name="Key"/> identifies the type (it is what a click selects) and <paramref name="Opacity"/> dims the entry while another type is selected.</summary>
public sealed partial class LegendRow(string label, int colorIndex, string key, double opacity) : ObservableObject
{
    [ObservableProperty]
    public partial string Label { get; set; } = label;

    [ObservableProperty]
    public partial int ColorIndex { get; set; } = colorIndex;

    [ObservableProperty]
    public partial string Key { get; set; } = key;

    [ObservableProperty]
    public partial double Opacity { get; set; } = opacity;

    /// <summary>Takes another entry's values, so the legend can be updated in place (its opacity change then fades).</summary>
    public void CopyFrom(LegendRow other)
    {
        Label = other.Label;
        ColorIndex = other.ColorIndex;
        Key = other.Key;
        Opacity = other.Opacity;
    }
}

/// <summary>A row of the top brands. <paramref name="Opacity"/> dims it while another brand is selected; <paramref name="IsSelected"/> marks the selected one.</summary>
public sealed record BrandRow(string Brand, string Units, double UnitsNumber, Func<double, string> UnitsFormat, string Sales, double Fraction, double Opacity, bool IsSelected);

/// <summary>An active filter shown as a removable chip; <paramref name="Dimension"/> is "time", "brand" or "type".</summary>
public sealed record FilterChipRow(string Label, string Dimension);
