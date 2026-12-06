using Estoq.Core.Products;

namespace Estoq.Core.Labels;

/// <summary>A barcode as a row of modules: true is a bar, false is a space. The quiet zones are not included.</summary>
public sealed record BarcodeModules(bool[] Bars)
{
    public int Count => Bars.Length;
}

/// <summary>Barcode encoders for the sticker: EAN-13 for internal barcodes, Code 128 for SKUs. Both are read by every scanner.</summary>
public static class BarcodeEncoder
{
    // EAN-13: left half uses the L (odd) and G (even) sets chosen by the first digit, right half uses R.
    private static readonly string[] L = ["0001101", "0011001", "0010011", "0111101", "0100011", "0110001", "0101111", "0111011", "0110111", "0001011"];
    private static readonly string[] G = ["0100111", "0110011", "0011011", "0100001", "0011101", "0111001", "0000101", "0010001", "0001001", "0010111"];
    private static readonly string[] R = ["1110010", "1100110", "1101100", "1000010", "1011100", "1001110", "1010000", "1000100", "1001000", "1110100"];
    private static readonly string[] Parity = ["LLLLLL", "LLGLGG", "LLGGLG", "LLGGGL", "LGLLGG", "LGGLLG", "LGGGLL", "LGLGLG", "LGLGGL", "LGGLGL"];

    // Code 128: bar and space widths per symbol, value 0 to 105, then the stop symbol (value 106, 13 modules).
    private static readonly string[] Code128Widths =
    [
        "212222", "222122", "222221", "121223", "121322", "131222", "122213", "122312", "132212", "221213",
        "221312", "231212", "112232", "122132", "122231", "113222", "123122", "123221", "223211", "221132",
        "221231", "213212", "223112", "312131", "311222", "321122", "321221", "312212", "322112", "322211",
        "212123", "212321", "232121", "111323", "131123", "131321", "112313", "132113", "132311", "211313",
        "231113", "231311", "112133", "112331", "132131", "113123", "113321", "133121", "313121", "211331",
        "231131", "213113", "213311", "213131", "311123", "311321", "331121", "312113", "312311", "332111",
        "314111", "221411", "431111", "111224", "111422", "121124", "121421", "141122", "141221", "112214",
        "112412", "122114", "122411", "142112", "142211", "241211", "221114", "413111", "241112", "134111",
        "111242", "121142", "121241", "114212", "124112", "124211", "411212", "421112", "421211", "212141",
        "214121", "412121", "111143", "111341", "131141", "114113", "114311", "411113", "411311", "113141",
        "114131", "311141", "411131", "211412", "211214", "211232", "2331112",
    ];

    /// <summary>The 107 Code 128 symbol patterns (bar and space widths), exposed so tests can check the table.</summary>
    public static IReadOnlyList<string> Code128Patterns => Code128Widths;

    private const int StartB = 104;
    private const int StartC = 105;
    private const int Stop = 106;

    /// <summary>True for exactly thirteen digits whose check digit is right, so the value can be drawn as EAN-13.</summary>
    public static bool IsEan13(string? value) => InternalBarcode.IsValidEan13(value);

    /// <summary>True when every character can be drawn in Code 128 subset B (printable ASCII, 1 to 40 characters).</summary>
    public static bool CanEncodeCode128(string? value) =>
        value is { Length: > 0 and <= 40 } && value.All(c => c is >= ' ' and <= '~');

    /// <summary>The modules of an EAN-13 barcode: 95 modules, guard bars included.</summary>
    public static BarcodeModules Ean13(string value)
    {
        if (!IsEan13(value))
        {
            throw new ArgumentException("A valid EAN-13 is required.", nameof(value));
        }

        var parity = Parity[value[0] - '0'];
        var bits = new System.Text.StringBuilder("101");
        for (var i = 0; i < 6; i++)
        {
            var digit = value[i + 1] - '0';
            bits.Append(parity[i] == 'L' ? L[digit] : G[digit]);
        }

        bits.Append("01010");
        for (var i = 7; i < 13; i++)
        {
            bits.Append(R[value[i] - '0']);
        }

        bits.Append("101");
        return new BarcodeModules([.. bits.ToString().Select(c => c == '1')]);
    }

    /// <summary>The modules of a Code 128 barcode: subset C for an even run of digits, else subset B. Start, characters, check symbol, stop.</summary>
    public static BarcodeModules Code128(string value)
    {
        if (!CanEncodeCode128(value))
        {
            throw new ArgumentException("Only printable ASCII, up to 40 characters.", nameof(value));
        }

        // Digits only, an even count: subset C packs two digits in one symbol, which halves the width.
        var useC = value.Length >= 4 && value.Length % 2 == 0 && value.All(char.IsAsciiDigit);
        var start = useC ? StartC : StartB;
        var codes = new List<int> { start };
        if (useC)
        {
            for (var i = 0; i < value.Length; i += 2)
            {
                codes.Add(((value[i] - '0') * 10) + (value[i + 1] - '0'));
            }
        }
        else
        {
            codes.AddRange(value.Select(c => c - ' '));
        }

        var sum = start;
        for (var i = 1; i < codes.Count; i++)
        {
            sum += codes[i] * i;
        }

        codes.Add(sum % 103);
        codes.Add(Stop);

        var bars = new List<bool>();
        foreach (var code in codes)
        {
            var isBar = true;
            foreach (var width in Code128Widths[code])
            {
                for (var n = 0; n < width - '0'; n++)
                {
                    bars.Add(isBar);
                }

                isBar = !isBar;
            }
        }

        return new BarcodeModules([.. bars]);
    }

    /// <summary>The barcode for a value: EAN-13 when it is one, else Code 128, else null (nothing to draw).</summary>
    public static BarcodeModules? For(string? value)
    {
        if (IsEan13(value))
        {
            return Ean13(value!);
        }

        return CanEncodeCode128(value) ? Code128(value!) : null;
    }
}
