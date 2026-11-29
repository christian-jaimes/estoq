namespace Estoq.App.ViewModels;

/// <summary>One KPI card. <paramref name="Trend"/> is the arrow (1 up, -1 down, 0 none); <paramref name="Tone"/> its colour (1 good, -1 bad, 0 neutral): more refunds point up and are bad.</summary>
public sealed record DashboardKpi(string Glyph, string Label, string Value, string Change, string ChangeGlyph, int Tone, string ChangeTip);

/// <summary>A row of the payment legend. <paramref name="ColorIndex"/> is the chart colour slot shared with the donut.</summary>
/// <summary>An entry of the product types legend. <paramref name="ColorIndex"/> is the chart colour slot shared with the stacked bar, <paramref name="Key"/> identifies the type (it is what a click selects) and <paramref name="Opacity"/> dims the entry while another type is selected.</summary>
public sealed record LegendRow(string Label, string Units, int ColorIndex, string Key, double Opacity);

/// <summary>A row of the top brands. <paramref name="Opacity"/> dims it while another brand is selected; <paramref name="IsSelected"/> marks the selected one.</summary>
public sealed record BrandRow(string Brand, string Units, string Sales, double Fraction, double Opacity, bool IsSelected);

/// <summary>An active filter shown as a removable chip; <paramref name="Dimension"/> is "time", "brand" or "type".</summary>
public sealed record FilterChipRow(string Label, string Dimension);
