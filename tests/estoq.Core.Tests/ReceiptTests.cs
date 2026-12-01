using System.Text;
using Estoq.Core.Receipts;
using Xunit;

namespace Estoq.Core.Tests;

public class ReceiptTests
{
    public static TheoryData<ReceiptWidth> Widths => new() { ReceiptWidth.Mm58, ReceiptWidth.Mm80 };

    [Fact]
    public void ColumnsPerPaper()
    {
        Assert.Equal(32, ReceiptWidth.Mm58.Columns());
        Assert.Equal(48, ReceiptWidth.Mm80.Columns());
        Assert.Equal(384, ReceiptWidth.Mm58.Dots());
        Assert.Equal(576, ReceiptWidth.Mm80.Dots());
    }

    [Theory]
    [MemberData(nameof(Widths))]
    public void NoLineIsWiderThanThePaper(ReceiptWidth width)
    {
        var columns = width.Columns();
        foreach (var sale in new[] { ReceiptSamples.Sale(), ReceiptSamples.Sale(storeName: "The Extraordinarily Long Store Name Of Many Words Inc") })
        {
            foreach (var line in ReceiptLayout.Build(sale, ReceiptSamples.Spanish, ReceiptSamples.Options(width)))
            {
                var cells = line.Style == ReceiptStyle.Large ? columns / 2 : columns;
                Assert.True(line.Text.Length <= cells, $"'{line.Text}' is {line.Text.Length} wide, limit {cells}");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Widths))]
    public void LeftLinesFillTheWholeWidthOrAreShort(ReceiptWidth width)
    {
        var text = ReceiptLayout.RenderText(ReceiptSamples.Sale(), ReceiptSamples.English, ReceiptSamples.Options(width));
        Assert.All(text.Split('\n'), line => Assert.True(line.Length <= width.Columns()));
    }

    [Fact]
    public void ContainsTheStoreSaleAndMoney()
    {
        var text = ReceiptLayout.RenderText(ReceiptSamples.Sale(), ReceiptSamples.English, ReceiptSamples.Options(ReceiptWidth.Mm80));
        var name = ReceiptLayout.Build(ReceiptSamples.Sale(), ReceiptSamples.English, ReceiptSamples.Options(ReceiptWidth.Mm80))[0];
        Assert.Equal("MAISON VERA", name.Text);
        Assert.Equal(ReceiptStyle.Large, name.Style);
        Assert.Contains("Tax ID J-12345678-9", text);
        Assert.Contains("01-12-2026 22:12:41", text);
        Assert.Contains("Camila R.", text);
        Assert.Contains("#000123", text);
        Assert.Contains("2 x $29.99", text);
        Assert.Contains("$59.98", text);
        Assert.Contains("Discount (10%)", text);
        Assert.Contains("-$12.35", text);
        Assert.Contains("Tax (16%)", text);
        Assert.Contains("$128.91", text);
        Assert.Contains("€63.40", text);
        Assert.Contains("1 USD = 0.92 EUR", text);
        Assert.Contains("€118.60", text);
    }

    [Fact]
    public void IncludedTaxIsLabelledAsIncluded()
    {
        var text = ReceiptLayout.RenderText(ReceiptSamples.Sale(taxIncluded: true), ReceiptSamples.English, ReceiptSamples.Options(ReceiptWidth.Mm80));
        Assert.Contains("Tax (16%) included", text);
    }

    [Fact]
    public void SpanishUsesTheSpanishLabels()
    {
        var text = ReceiptLayout.RenderText(ReceiptSamples.Sale(), ReceiptSamples.Spanish, ReceiptSamples.Options(ReceiptWidth.Mm58));
        Assert.Contains("Recibo", text);
        Assert.Contains("Gracias por su visita", text);
        Assert.DoesNotContain("Thank you", text);
    }

    [Fact]
    public void OneItemIsSingular()
    {
        var sale = ReceiptSamples.Sale() with { Lines = [new ReceiptItem("Silk tie", string.Empty, "S", 1, 18.5m)] };
        Assert.Contains("1 item", ReceiptLayout.RenderText(sale, ReceiptSamples.English, ReceiptSamples.Options(ReceiptWidth.Mm58)).Split('\n'));
    }

    [Fact]
    public void ChangeAppearsOnlyWhenDue()
    {
        var sale = ReceiptSamples.Sale();
        var without = ReceiptLayout.RenderText(sale, ReceiptSamples.English, ReceiptSamples.Options(ReceiptWidth.Mm80));
        var with = ReceiptLayout.RenderText(sale with { Change = 4.50m }, ReceiptSamples.English, ReceiptSamples.Options(ReceiptWidth.Mm80));
        Assert.DoesNotContain("Change", without);
        Assert.Contains("Change", with);
        Assert.Contains("$4.50", with);
    }

    [Fact]
    public void NoDiscountNoRatesNoPolicyLeavesThoseSectionsOut()
    {
        var sale = ReceiptSamples.Sale() with { Discount = 0m, DiscountPercent = 0m, OtherCurrencies = [], PolicyText = string.Empty };
        var text = ReceiptLayout.RenderText(sale, ReceiptSamples.English, ReceiptSamples.Options(ReceiptWidth.Mm80));
        Assert.DoesNotContain("Discount", text);
        Assert.DoesNotContain("other currencies", text);
        Assert.DoesNotContain("Returns & exchanges", text);
    }

    [Fact]
    public void ZeroTaxPrintsNoTaxLine()
    {
        var sale = ReceiptSamples.Sale() with { TaxPercent = 0m, Tax = 0m };
        Assert.DoesNotContain("Tax (", ReceiptLayout.RenderText(sale, ReceiptSamples.English, ReceiptSamples.Options(ReceiptWidth.Mm80)));
    }

    [Fact]
    public void ReprintIsMarked()
    {
        var text = ReceiptLayout.RenderText(ReceiptSamples.Sale(reprint: true), ReceiptSamples.English, ReceiptSamples.Options(ReceiptWidth.Mm58));
        Assert.Contains("* REPRINT *", text);
        Assert.DoesNotContain("REPRINT", ReceiptLayout.RenderText(ReceiptSamples.Sale(), ReceiptSamples.English, ReceiptSamples.Options(ReceiptWidth.Mm58)));
    }

    [Fact]
    public void UnknownCurrencyShowsItsCode()
    {
        var options = ReceiptSamples.Options(ReceiptWidth.Mm80);
        Assert.Equal("COP 1,000.50", options.Amount(1000.5m, "COP"));
        Assert.Equal("-$2.00", options.Amount(-2m, "USD"));
    }

    [Fact]
    public void LongNamesWrapInsteadOfCutting()
    {
        var sale = ReceiptSamples.Sale() with { Lines = [new ReceiptItem("Hand-stitched merino wool cardigan with horn buttons", "Ivory / L", "MER-1", 1, 10m)] };
        var text = ReceiptLayout.RenderText(sale, ReceiptSamples.English, ReceiptSamples.Options(ReceiptWidth.Mm58));
        Assert.Contains("Hand-stitched merino wool", text);
        Assert.Contains("cardigan with horn buttons", text);
    }

    [Fact]
    public void ColumnsSplitWhenTheyDoNotFit()
    {
        var lines = ReceiptText.Columns("A very long label that cannot share a line", "$1.00", 20);
        Assert.All(lines, line => Assert.True(line.Length <= 20));
        Assert.EndsWith("$1.00", lines[^1]);
        Assert.Equal(20, ReceiptText.Columns("Total", "$1.00", 20)[0].Length);
    }

    [Fact]
    public void WrapCutsWordsLongerThanALine()
    {
        Assert.Equal(["abcde", "fghij", "k"], ReceiptText.Wrap("abcdefghijk", 5));
        Assert.Empty(ReceiptText.Wrap("  ", 5));
    }

    [Fact]
    public void LetterSpaceSeparatesWordsWiderThanLetters() =>
        Assert.Equal("M A I S O N   V E R A", ReceiptText.LetterSpace("MAISON VERA"));

    [Fact]
    public void TimestampFollowsTheStoreTimeFormat()
    {
        var twelve = ReceiptSamples.Options(ReceiptWidth.Mm80) with
        {
            Display = new Estoq.Core.Settings.DisplayPreferences(Estoq.Core.Settings.DateFormatChoice.YearMonthDayDash, Estoq.Core.Settings.TimeFormatChoice.Hours12, Estoq.Core.Settings.WeekStart.Monday),
        };
        Assert.Equal("2026-12-01 10:12:41 PM", twelve.Timestamp(new DateTime(2026, 12, 1, 22, 12, 41)));
    }

    [Fact]
    public void EscPosStartsWithInitAndCodePageAndEndsWithCut()
    {
        var bytes = EscPosEncoder.Encode(ReceiptLayout.Build(ReceiptSamples.Sale(), ReceiptSamples.Spanish, ReceiptSamples.Options(ReceiptWidth.Mm80)));
        Assert.Equal([0x1B, (byte)'@', 0x1B, (byte)'t', 19], bytes[..5]);
        Assert.Equal([0x1D, (byte)'V', 1], bytes[^3..]);
    }

    [Fact]
    public void EscPosEncodesAccentsAndEuroInCodePage858()
    {
        var bytes = EscPosEncoder.Encode([new ReceiptLine("Artículo €")]);
        Assert.Contains((byte)0xA1, bytes); // í
        Assert.Contains((byte)0xD5, bytes); // €
    }

    [Fact]
    public void EscPosDropsWhatThePageCannotPrint()
    {
        var bytes = EscPosEncoder.Encode([new ReceiptLine("Zażółć")]);
        Assert.Contains((byte)'?', bytes);
        Assert.Contains("Zaz", Encoding.ASCII.GetString(bytes));
        Assert.DoesNotContain("ó", Encoding.ASCII.GetString(bytes));
    }

    [Fact]
    public void EscPosHasLargeBoldAndBarcodeCommands()
    {
        var bytes = EscPosEncoder.Encode(ReceiptLayout.Build(ReceiptSamples.Sale(), ReceiptSamples.English, ReceiptSamples.Options(ReceiptWidth.Mm80)));
        Assert.True(Contains(bytes, [0x1D, (byte)'!', 0x11]));
        Assert.True(Contains(bytes, [0x1D, (byte)'k', 73, 8, (byte)'{', (byte)'B', (byte)'0', (byte)'0']));
    }

    [Fact]
    public void EscPosPrintsTheLogoAsRaster()
    {
        var gray = new byte[40 * 20];
        Array.Fill(gray, (byte)0);
        var logo = ReceiptLogo.FromGrayscale(40, 20, gray, ReceiptWidth.Mm58)!;
        var bytes = EscPosEncoder.Encode([new ReceiptLine("x")], logo);
        Assert.True(Contains(bytes, [0x1D, (byte)'v', (byte)'0', 0, 5, 0, 20, 0]));
    }

    [Fact]
    public void LogoIsScaledDownToThePaperAndPackedToBytes()
    {
        var gray = new byte[1000 * 500];
        Array.Fill(gray, (byte)255);
        var logo = ReceiptLogo.FromGrayscale(1000, 500, gray, ReceiptWidth.Mm58)!;
        Assert.True(logo.Width <= 384);
        Assert.Equal(0, logo.Width % 8);
        Assert.True(logo.Height <= ReceiptLogo.MaxHeight);
        Assert.Equal(logo.BytesPerRow * logo.Height, logo.Data.Length);
        Assert.All(logo.Data, value => Assert.Equal(0, value));
    }

    [Fact]
    public void LogoKeepsBlackAndWhiteAndNeverScalesUp()
    {
        var gray = new byte[16 * 8];
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 16; x++)
            {
                gray[(y * 16) + x] = x < 8 ? (byte)0 : (byte)255;
            }
        }

        var logo = ReceiptLogo.FromGrayscale(16, 8, gray, ReceiptWidth.Mm80)!;
        Assert.Equal(16, logo.Width);
        Assert.Equal(8, logo.Height);
        Assert.True(logo.IsBlack(0, 0));
        Assert.False(logo.IsBlack(12, 4));
    }

    [Fact]
    public void EmptyLogoIsNull() => Assert.Null(ReceiptLogo.FromGrayscale(0, 0, [], ReceiptWidth.Mm58));

    private static bool Contains(byte[] haystack, byte[] needle) =>
        haystack.AsSpan().IndexOf(needle) >= 0;
}

public class ReceiptPrinterSettingsTests
{
    [Fact]
    public void DefaultIsTheWindowsDefaultPrinterOn80Millimetres()
    {
        Assert.True(ReceiptPrinterSettings.Default.UsesDefaultPrinter);
        Assert.Equal(ReceiptWidth.Mm80, ReceiptPrinterSettings.Default.Paper);
    }

    [Fact]
    public void FieldsAreAuditable()
    {
        var fields = new ReceiptPrinterSettings(" EPSON TM-T20 ", ReceiptWidth.Mm58).ToFields();
        Assert.Equal("EPSON TM-T20", fields[ReceiptPrinterSettings.PrinterKey]);
        Assert.Equal("58", fields[ReceiptPrinterSettings.PaperKey]);
    }
}
