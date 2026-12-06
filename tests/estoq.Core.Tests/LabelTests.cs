using Estoq.Core.Labels;
using Estoq.Core.Products;
using Xunit;

namespace Estoq.Core.Tests;

public class LabelTests
{
    private const string Ean = "4006381333931";

    private static string Bits(BarcodeModules modules) => new(modules.Bars.Select(bar => bar ? '1' : '0').ToArray());

    [Fact]
    public void Ean13HasGuardBarsAnd95Modules()
    {
        var bits = Bits(BarcodeEncoder.Ean13(Ean));
        Assert.Equal(95, bits.Length);
        Assert.StartsWith("101", bits, StringComparison.Ordinal);
        Assert.EndsWith("101", bits, StringComparison.Ordinal);
        Assert.Equal("01010", bits.Substring(45, 5));
    }

    [Fact]
    public void Ean13LeftDigitsFollowTheParityOfTheFirstDigit()
    {
        // 4 selects L G L L G G: left digits use an odd number of bars for L and an even number for G.
        var bits = Bits(BarcodeEncoder.Ean13(Ean));
        var expected = "LGLLGG";
        for (var i = 0; i < 6; i++)
        {
            var ones = bits.Substring(3 + (i * 7), 7).Count(c => c == '1');
            Assert.Equal(expected[i] == 'L', ones % 2 == 1);
        }

        for (var i = 0; i < 6; i++)
        {
            Assert.Equal(0, bits.Substring(50 + (i * 7), 7).Count(c => c == '1') % 2);
        }
    }

    [Fact]
    public void Ean13KnownLeftAndRightDigitPatterns()
    {
        // 4006381333931: second digit 0 in the L set is 0001101, last digit 1 in the R set is 1100110.
        var bits = Bits(BarcodeEncoder.Ean13(Ean));
        Assert.Equal("0001101", bits.Substring(3, 7));
        Assert.Equal("1100110", bits.Substring(50 + (5 * 7), 7));
    }

    [Fact]
    public void Ean13RejectsABadCheckDigit() => Assert.Throws<ArgumentException>(() => BarcodeEncoder.Ean13("4006381333932"));

    [Fact]
    public void InternalBarcodesAreDrawnAsEan13()
    {
        var barcode = InternalBarcode.FromSequence(42);
        Assert.Equal(95, BarcodeEncoder.For(barcode)!.Count);
    }

    [Fact]
    public void Code128TablesAreComplete()
    {
        var widths = BarcodeEncoder.Code128Patterns;
        Assert.Equal(107, widths.Count);
        Assert.Equal(107, widths.Distinct().Count());
        Assert.All(widths.Take(106), w => Assert.Equal(11, w.Sum(c => c - '0')));
        Assert.Equal(13, widths[106].Sum(c => c - '0'));
    }

    [Fact]
    public void Code128LengthIsStartCharactersCheckAndStop()
    {
        var modules = BarcodeEncoder.Code128("ABC-123");
        Assert.Equal((11 * (1 + 7 + 1)) + 13, modules.Count);
        Assert.True(modules.Bars[0]);
        Assert.True(modules.Bars[^1]);
    }

    [Fact]
    public void Code128KnownCheckSymbol()
    {
        // "ABC" in subset B: start 104 + 33*1 + 34*2 + 35*3 = 310, 310 % 103 = 1 -> pattern of value 1.
        var modules = BarcodeEncoder.Code128("ABC");
        var check = modules.Bars.Skip(11 * 4).Take(11).Select(b => b ? '1' : '0').ToArray();
        var expected = string.Concat("222122".Select((c, i) => new string(i % 2 == 0 ? '1' : '0', c - '0')));
        Assert.Equal(expected, new string(check));
    }

    [Fact]
    public void NothingToDrawWithoutAUsableValue()
    {
        Assert.Null(BarcodeEncoder.For(string.Empty));
        Assert.Null(BarcodeEncoder.For("é"));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-3, 1)]
    [InlineData(12, 12)]
    [InlineData(5000, LabelCopies.Max)]
    public void CopiesFollowTheUnitsWithinLimits(int units, int copies) => Assert.Equal(copies, LabelCopies.ForUnits(units));

    [Fact]
    public void SizeKeysRoundTripAndUnknownFallsBack()
    {
        foreach (var size in LabelSize.Presets)
        {
            Assert.Equal(size, LabelSize.FromKey(size.Key));
        }

        Assert.Equal(LabelSize.Default, LabelSize.FromKey("9x9"));
        Assert.Equal(LabelSize.Default, LabelSize.FromKey(null));
    }

    [Fact]
    public void AutoPrintWaitsForAChosenPrinter()
    {
        Assert.False(LabelPrinterSettings.Default.ShouldAutoPrint);
        Assert.True(new LabelPrinterSettings("Zebra ZD220", LabelSize.Default, true).ShouldAutoPrint);
        Assert.False(new LabelPrinterSettings("Zebra ZD220", LabelSize.Default, false).ShouldAutoPrint);
    }

    [Theory]
    [InlineData(50, 25)]
    [InlineData(40, 30)]
    [InlineData(60, 40)]
    [InlineData(40, 20)]
    public void EverythingFitsInsideEachSize(int width, int height)
    {
        var size = new LabelSize(width, height);
        var layout = LabelLayout.Build(size, new LabelData("Hugo Boss T-shirt, Red graphic", "White – S", "HB-TS-RG-W-S", InternalBarcode.FromSequence(7), "$29.99"));
        var boxes = layout.Texts.Select(t => t.Box).Append(layout.BarcodeBox!).ToList();
        Assert.All(boxes, box =>
        {
            Assert.True(box.X >= LabelLayout.Margin - 0.001);
            Assert.True(box.Y >= LabelLayout.Margin - 0.001);
            Assert.True(box.Right <= width - LabelLayout.Margin + 0.001);
            Assert.True(box.Bottom <= height - LabelLayout.Margin + 0.001);
        });

        // Rows do not overlap: sorted by top edge, each starts at or below the previous one's bottom (the bottom line has two boxes side by side).
        var rows = boxes.GroupBy(b => Math.Round(b.Y, 3)).OrderBy(g => g.Key).Select(g => (Top: g.Key, Bottom: g.Max(b => b.Bottom))).ToList();
        for (var i = 1; i < rows.Count; i++)
        {
            Assert.True(rows[i].Top >= rows[i - 1].Bottom - 0.001);
        }
    }

    [Fact]
    public void BarcodeWithQuietZonesFitsItsBoxOnA203DpiPrinter()
    {
        var layout = LabelLayout.Build(LabelSize.Default, new LabelData("Shirt", string.Empty, "SKU", InternalBarcode.FromSequence(1), "$9"));
        var module = LabelLayout.ModuleWidthMm(layout.Barcode!, layout.BarcodeBox!, 203);
        var total = module * (layout.Barcode!.Count + (2 * LabelLayout.QuietModules));
        Assert.True(total <= layout.BarcodeBox!.Width + 0.001);
        // A whole number of 203 dpi dots keeps the edges sharp.
        Assert.Equal(0, (module / (25.4 / 203)) % 1, 6);
        Assert.True(module >= 25.4 / 203);
    }

    [Fact]
    public void SkuIsPrintedAsCode128WhenThereIsNoInternalBarcode()
    {
        var layout = LabelLayout.Build(LabelSize.Default, new LabelData("Shirt", string.Empty, "HB-TS-1", string.Empty, "$9"));
        Assert.NotNull(layout.Barcode);
        Assert.Contains(layout.Texts, t => t.Text == "HB-TS-1");
    }

    [Fact]
    public void EmptyVariantAndPriceAreLeftOut()
    {
        var layout = LabelLayout.Build(LabelSize.Default, new LabelData("Shirt", string.Empty, "S", Ean, string.Empty));
        Assert.DoesNotContain(layout.Texts, t => t.Text.Length == 0 && !t.Monospace);
        Assert.Equal(2, layout.Texts.Count);
    }
}
