namespace Estoq.App.ViewModels;

/// <summary>One KPI card. <paramref name="Trend"/> is the arrow (1 up, -1 down, 0 none); <paramref name="Tone"/> its colour (1 good, -1 bad, 0 neutral): more refunds point up and are bad.</summary>
public sealed record DashboardKpi(string Glyph, string Label, string Value, string Change, string ChangeGlyph, int Tone, string ChangeTip);

/// <summary>A row of the payment legend. <paramref name="ColorIndex"/> is the chart colour slot shared with the donut.</summary>
/// <summary>An entry of the product types legend. <paramref name="ColorIndex"/> is the chart colour slot shared with the stacked bar.</summary>
public sealed record LegendRow(string Label, string Units, int ColorIndex);

public sealed record BrandRow(string Brand, string Units, string Sales, double Fraction);
