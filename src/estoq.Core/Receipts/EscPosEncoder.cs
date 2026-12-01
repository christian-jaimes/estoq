using System.Text;

namespace Estoq.Core.Receipts;

/// <summary>
/// Turns receipt lines into ESC/POS bytes, the command set nearly every 58 mm and 80 mm thermal printer understands:
/// initialise, code page 858 (Western European with the euro sign), alignment, bold, double size, a GS v 0 raster logo,
/// a Code 128 barcode, feed and partial cut. Actually sending the bytes to a printer is the printer service's job.
/// </summary>
public static class EscPosEncoder
{
    private const byte Esc = 0x1B;
    private const byte Gs = 0x1D;
    private const byte CodePage858Index = 19;
    private const int CodePage = 858;
    private const int LogoStripRows = 128;
    private const int FeedLines = 4;

    public static byte[] Encode(IReadOnlyList<ReceiptLine> lines, ReceiptLogo? logo = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var encoding = Encoding.GetEncoding(CodePage, EncoderFallback.ReplacementFallback, DecoderFallback.ReplacementFallback);
        var output = new List<byte> { Esc, (byte)'@', Esc, (byte)'t', CodePage858Index };

        if (logo is not null)
        {
            output.AddRange([Esc, (byte)'a', 1]);
            AddLogo(output, logo);
            output.Add(0x0A);
        }

        foreach (var line in lines)
        {
            if (line.Kind == ReceiptLineKind.Barcode)
            {
                AddBarcode(output, line.Text);
                continue;
            }

            output.AddRange([Esc, (byte)'a', line.Align == ReceiptAlign.Center ? (byte)1 : (byte)0]);
            output.AddRange(Style(line.Style));
            output.AddRange(encoding.GetBytes(Printable(line.Text, encoding)));
            output.Add(0x0A);
        }

        output.AddRange([Esc, (byte)'@', Esc, (byte)'t', CodePage858Index, Esc, (byte)'d', FeedLines, Gs, (byte)'V', 1]);
        return [.. output];
    }

    private static byte[] Style(ReceiptStyle style) => style switch
    {
        ReceiptStyle.Bold => [Esc, (byte)'E', 1, Gs, (byte)'!', 0x00],
        ReceiptStyle.Large => [Esc, (byte)'E', 1, Gs, (byte)'!', 0x11],
        _ => [Esc, (byte)'E', 0, Gs, (byte)'!', 0x00],
    };

    private static void AddLogo(List<byte> output, ReceiptLogo logo)
    {
        // Sent in strips so a printer with a small buffer never gets one huge command.
        for (var top = 0; top < logo.Height; top += LogoStripRows)
        {
            var rows = Math.Min(LogoStripRows, logo.Height - top);
            output.AddRange([Gs, (byte)'v', (byte)'0', 0, (byte)(logo.BytesPerRow & 0xFF), (byte)(logo.BytesPerRow >> 8), (byte)(rows & 0xFF), (byte)(rows >> 8)]);
            output.AddRange(logo.Data.AsSpan(top * logo.BytesPerRow, rows * logo.BytesPerRow).ToArray());
        }
    }

    private static void AddBarcode(List<byte> output, string value)
    {
        // Code 128 set B carries printable ASCII only; anything else is dropped so the command stays valid.
        var ascii = new string(value.Where(character => character is >= ' ' and <= '~').ToArray());
        if (ascii.Length == 0 || ascii.Length > 40)
        {
            return;
        }

        output.AddRange([Esc, (byte)'a', 1, Gs, (byte)'h', 60, Gs, (byte)'w', 2, Gs, (byte)'H', 0]);
        output.AddRange([Gs, (byte)'k', 73, (byte)(ascii.Length + 2), (byte)'{', (byte)'B']);
        output.AddRange(Encoding.ASCII.GetBytes(ascii));
        output.Add(0x0A);
    }

    /// <summary>Keeps what the code page can print; accents the page lacks lose the accent, anything else becomes '?'.</summary>
    private static string Printable(string text, Encoding encoding)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            var single = character.ToString();
            if (encoding.GetString(encoding.GetBytes(single)) == single)
            {
                builder.Append(character);
                continue;
            }

            var plain = single.Normalize(NormalizationForm.FormD)[0];
            builder.Append(plain < 128 ? plain : '?');
        }

        return builder.ToString();
    }
}
