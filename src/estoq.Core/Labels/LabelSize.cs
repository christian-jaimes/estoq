using System.Globalization;

namespace Estoq.Core.Labels;

/// <summary>The size of one sticker in millimetres. A few common thermal label sizes are offered; the layout adapts to each.</summary>
public sealed record LabelSize(int WidthMm, int HeightMm)
{
    /// <summary>The default: the most common small label, 50 by 25 mm.</summary>
    public static LabelSize Default { get; } = new(50, 25);

    /// <summary>The sizes offered in Settings > Store, the default first.</summary>
    public static IReadOnlyList<LabelSize> Presets { get; } =
    [
        new(50, 25),
        new(40, 30),
        new(60, 40),
        new(40, 20),
    ];

    /// <summary>"50x25", the form stored in the settings.</summary>
    public string Key => string.Create(CultureInfo.InvariantCulture, $"{WidthMm}x{HeightMm}");

    /// <summary>"50 × 25 mm" for display.</summary>
    public string Display => string.Create(CultureInfo.InvariantCulture, $"{WidthMm} × {HeightMm} mm");

    /// <summary>Reads a stored key; anything unknown falls back to the default.</summary>
    public static LabelSize FromKey(string? key) =>
        Presets.FirstOrDefault(size => string.Equals(size.Key, key?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? Default;
}
