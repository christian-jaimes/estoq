namespace Estoq.Core.MasterData;

/// <summary>The colour family of a colour, worked out from its hex value so it never has to be typed (docs/features/master-data.md).</summary>
public static class ColorFamilies
{
    /// <summary>The family names, in the order of a colour wheel after the neutrals.</summary>
    public static readonly IReadOnlyList<string> All = ["Black", "White", "Grey", "Neutral", "Brown", "Red", "Orange", "Yellow", "Green", "Blue", "Purple", "Pink"];

    /// <summary>The family of a valid hex value ("#RRGGBB"), or an empty string when the text is not a colour.</summary>
    public static string FromHex(string? hex)
    {
        if (MasterDataRules.NormalizeHex(hex) is not { } value)
        {
            return string.Empty;
        }

        var r = Convert.ToInt32(value.Substring(1, 2), 16) / 255.0;
        var g = Convert.ToInt32(value.Substring(3, 2), 16) / 255.0;
        var b = Convert.ToInt32(value.Substring(5, 2), 16) / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var lightness = (max + min) / 2;
        var delta = max - min;
        var saturation = delta == 0 ? 0 : delta / (1 - Math.Abs(2 * lightness - 1));

        if (lightness < 0.12)
        {
            return "Black";
        }

        if (lightness > 0.94 && saturation < 0.4)
        {
            return "White";
        }

        if (saturation < 0.10)
        {
            return "Grey";
        }

        double hue;
        if (max == r)
        {
            hue = 60 * (((g - b) / delta % 6 + 6) % 6);
        }
        else if (max == g)
        {
            hue = 60 * ((b - r) / delta + 2);
        }
        else
        {
            hue = 60 * ((r - g) / delta + 4);
        }

        // Warm, soft or dark tones are the neutrals and browns of a wardrobe, not "orange" or "yellow".
        if (hue is >= 15 and < 50)
        {
            if (saturation < 0.45 && lightness > 0.55)
            {
                return "Neutral";
            }

            if (lightness < 0.45)
            {
                return "Brown";
            }
        }

        // A pale red is pink.
        if ((hue < 15 || hue >= 330) && lightness > 0.72)
        {
            return "Pink";
        }

        return hue switch
        {
            < 15 or >= 345 => "Red",
            < 40 => "Orange",
            < 70 => "Yellow",
            < 170 => "Green",
            < 260 => "Blue",
            < 310 => "Purple",
            _ => "Pink",
        };
    }
}
