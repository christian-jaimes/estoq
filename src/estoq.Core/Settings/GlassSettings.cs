namespace Estoq.Core.Settings;

/// <summary>
/// Maps the two Preferences sliders (Frosted and Transparency, 0 to 100 %) to the values of the frosted glass brush.
/// Transparency lowers the tint opacity (more of the background shows through); frost raises the blur radius
/// (a more strongly blurred backdrop). Tint is kept between 0.1 and 0.9 so text on glass always stays readable.
/// </summary>
public static class GlassSettings
{
    public const int DefaultFrostPercent = 100;

    public const int DefaultTransparencyPercent = 50;

    public static int Clamp(int percent) => Math.Clamp(percent, 0, 100);

    /// <summary>Tint opacity of the glass: 0.9 at 0 % transparency down to 0.1 at 100 %.</summary>
    public static double TintOpacity(int transparencyPercent) => 0.9 - (0.8 * Clamp(transparencyPercent) / 100d);

    /// <summary>Tint opacity of pop-ups, dialogs and detail cards: the glass tint plus 0.25 (at most 0.95), so forms and tables stay readable.</summary>
    public static double PopupTintOpacity(int transparencyPercent) => Math.Min(0.95, TintOpacity(transparencyPercent) + 0.25);

    /// <summary>Opacity of the translucent surface (<c>EqSurfaceBrush</c>, cards inside pop-ups and small controls): 0.95 at 0 % transparency down to 0.75 at 100 %.</summary>
    public static double SurfaceOpacity(int transparencyPercent) => 0.95 - (0.2 * Clamp(transparencyPercent) / 100d);

    /// <summary>Blur radius of the glass in device-independent pixels: none at 0 % frost, 30 at 100 %.</summary>
    public static double BlurRadius(int frostPercent) => 30d * Clamp(frostPercent) / 100d;
}
