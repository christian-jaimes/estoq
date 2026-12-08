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
    public void Code128PacksDigitPairsInSubsetC()
    {
        // Start C, 12 34 56, check, stop: 11 * 5 + 13 modules, and the check is (105 + 12 + 68 + 168 = 353) % 103 = 44.
        var modules = BarcodeEncoder.Code128("123456");
        Assert.Equal((11 * 5) + 13, modules.Count);
        var check = string.Concat(modules.Bars.Skip(11 * 4).Take(11).Select(b => b ? '1' : '0'));
        var expected = string.Concat(BarcodeEncoder.Code128Patterns[44].Select((c, i) => new string(i % 2 == 0 ? '1' : '0', c - '0')));
        Assert.Equal(expected, check);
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

    private static LabelData Sample(string barcode, string size = "L", string colour = "White") =>
        new("Hugo Boss T-shirt, Red graphic", size, colour, "TS001-W-L", barcode, "$24.00");

    [Theory]
    [InlineData(50, 25)]
    [InlineData(40, 30)]
    [InlineData(60, 40)]
    [InlineData(40, 20)]
    public void EverythingFitsInsideEachSizeWithoutOverlap(int width, int height)
    {
        var layout = LabelLayout.Build(new LabelSize(width, height), Sample(InternalBarcode.FromSequence(7)));
        var boxes = layout.Texts.Select(t => t.Box).Append(layout.BarcodeBox!).OrderBy(b => b.Y).ToList();
        Assert.All(boxes, box =>
        {
            Assert.True(box.X >= LabelLayout.Margin - 0.001);
            Assert.True(box.Y >= LabelLayout.Margin - 0.001);
            Assert.True(box.Right <= width - LabelLayout.Margin + 0.001);
            Assert.True(box.Bottom <= height - LabelLayout.Margin + 0.001);
        });
        // Boxes that share horizontal space never overlap vertically (the two columns sit side by side).
        for (var i = 0; i < boxes.Count; i++)
        {
            for (var j = i + 1; j < boxes.Count; j++)
            {
                var sideBySide = boxes[i].Right <= boxes[j].X + 0.001 || boxes[j].Right <= boxes[i].X + 0.001;
                Assert.True(sideBySide || boxes[j].Y >= boxes[i].Bottom - 0.001);
            }
        }

        Assert.True(layout.BarcodeBox!.Height >= LabelLayout.MinBarcodeHeight - 0.001);
    }

    [Fact]
    public void TallLabelShowsEveryLineInTwoColumnsUnderACenteredName()
    {
        var layout = LabelLayout.Build(new LabelSize(60, 40), Sample(InternalBarcode.FromSequence(7)));
        Assert.Equal(
            ["Hugo Boss T-shirt, Red graphic", "Size: L", "SKU: TS001-W-L", "Color: White", "Price: $24.00", InternalBarcode.FromSequence(7)],
            layout.Texts.Select(t => t.Text).ToArray());
        Assert.True(layout.Texts[0].Bold);
        Assert.Equal(LabelAlign.Center, layout.Texts[0].Align);
        Assert.Equal(LabelAlign.Center, layout.Texts[^1].Align);

        // Size and Color on the left, SKU and Price on the right, barcode below.
        var size = layout.Texts.Single(t => t.Text == "Size: L").Box;
        var colour = layout.Texts.Single(t => t.Text == "Color: White").Box;
        var sku = layout.Texts.Single(t => t.Text.StartsWith("SKU:", StringComparison.Ordinal)).Box;
        var price = layout.Texts.Single(t => t.Text.StartsWith("Price:", StringComparison.Ordinal)).Box;
        Assert.Equal(size.X, colour.X);
        Assert.Equal(sku.X, price.X);
        Assert.True(sku.X >= size.Right);
        Assert.Equal(size.Y, sku.Y);
        Assert.Equal(colour.Y, price.Y);
        Assert.True(layout.BarcodeBox!.Y >= colour.Bottom - 0.001);
    }

    [Fact]
    public void SmallLabelsDropSkuThenColorThenSizeButKeepThePrice()
    {
        // Two columns fit two rows on 50 x 25 mm: everything stays.
        var small = LabelLayout.Build(new LabelSize(50, 25), Sample(InternalBarcode.FromSequence(7)));
        Assert.Contains(small.Texts, t => t.Text.StartsWith("SKU:", StringComparison.Ordinal));
        Assert.Contains(small.Texts, t => t.Text.StartsWith("Price:", StringComparison.Ordinal));

        // Only one row fits on 40 x 20 mm: SKU and Color go, Size and Price stay.
        var tiny = LabelLayout.Build(new LabelSize(40, 20), Sample(InternalBarcode.FromSequence(7)));
        Assert.Contains(tiny.Texts, t => t.Text.StartsWith("Price:", StringComparison.Ordinal));
        Assert.Contains(tiny.Texts, t => t.Text.StartsWith("Size:", StringComparison.Ordinal));
        Assert.DoesNotContain(tiny.Texts, t => t.Text.StartsWith("SKU:", StringComparison.Ordinal));
        Assert.DoesNotContain(tiny.Texts, t => t.Text.StartsWith("Color:", StringComparison.Ordinal));
    }

    [Fact]
    public void CaptionsFollowTheStoreLanguage()
    {
        var data = Sample(InternalBarcode.FromSequence(7)) with { Captions = new LabelCaptions("Talla:", "Color:", "SKU:", "Precio:") };
        var layout = LabelLayout.Build(new LabelSize(60, 40), data);
        Assert.Contains(layout.Texts, t => t.Text == "Talla: L");
        Assert.Contains(layout.Texts, t => t.Text == "Precio: $24.00");
    }

    [Fact]
    public void OneSizeItemsLeaveOutTheEmptyLines()
    {
        var layout = LabelLayout.Build(new LabelSize(60, 40), Sample(InternalBarcode.FromSequence(7), size: string.Empty, colour: string.Empty));
        Assert.DoesNotContain(layout.Texts, t => t.Text.StartsWith("Size:", StringComparison.Ordinal) || t.Text.StartsWith("Color:", StringComparison.Ordinal));
    }

    [Fact]
    public void BarcodeWithQuietZonesFitsItsBoxOnA203DpiPrinter()
    {
        var layout = LabelLayout.Build(LabelSize.Default, Sample(InternalBarcode.FromSequence(1)));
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
        var layout = LabelLayout.Build(LabelSize.Default, Sample(string.Empty));
        Assert.NotNull(layout.Barcode);
        Assert.Contains(layout.Texts, t => t.Text == "TS001-W-L" && t.Align == LabelAlign.Center);
    }

    [Fact]
    public void NoBarcodeBoxWhenThereIsNothingToEncode()
    {
        var layout = LabelLayout.Build(LabelSize.Default, new LabelData("Shirt", "L", "White", string.Empty, string.Empty, "$24.00"));
        Assert.Null(layout.BarcodeBox);
        Assert.Null(layout.Barcode);
    }

    private static readonly LabelCaptions Words = LabelCaptions.English;

    private static LabelSource Source(string supplier = "") =>
        new("Shirt", "L", "White", "TS001-W-L", InternalBarcode.FromSequence(5), supplier, "$24.00");

    [Fact]
    public void ContentKeysRoundTripAndEmptyMeansEverything()
    {
        var some = new LabelContent(true, false, true, false, true, false);
        Assert.Equal(some, LabelContent.FromKey(some.ToKey()));
        Assert.Equal(LabelContent.Default, LabelContent.FromKey(string.Empty));
        Assert.False(LabelContent.Default.Sku);
        Assert.True(LabelContent.Default.Price);
        Assert.Equal(new LabelContent(false, false, false, false, false, false), LabelContent.FromKey("-"));
    }

    [Fact]
    public void SettingsAuditTheNewOptions()
    {
        var fields = new LabelPrinterSettings("P", LabelSize.Default, true, LabelBarcodeSource.Sku, new LabelContent(true, false, false, true, true, true)).ToFields();
        Assert.Equal("Sku", fields[LabelPrinterSettings.BarcodeKey]);
        Assert.Equal("name,sku,price,digits", fields[LabelPrinterSettings.FieldsKey]);
    }

    [Fact]
    public void InternalBarcodeIsTheDefaultSource()
    {
        var data = Source("5412345678900").ToData(LabelPrinterSettings.Default, Words);
        Assert.Equal(InternalBarcode.FromSequence(5), data.BarcodeValue);
    }

    [Fact]
    public void SupplierSourceFallsBackToTheInternalBarcode()
    {
        var settings = LabelPrinterSettings.Default with { BarcodeSource = LabelBarcodeSource.Supplier };
        Assert.Equal("4006381333931", Source("4006381333931").ToData(settings, Words).BarcodeValue);
        Assert.Equal(InternalBarcode.FromSequence(5), Source().ToData(settings, Words).BarcodeValue);
    }

    [Fact]
    public void SkuSourceEncodesTheSkuEvenWhenTheSkuLineIsHidden()
    {
        var settings = LabelPrinterSettings.Default with { BarcodeSource = LabelBarcodeSource.Sku, Content = LabelContent.All with { Sku = false } };
        var data = Source().ToData(settings, Words);
        Assert.Equal("TS001-W-L", data.BarcodeValue);
        var layout = LabelLayout.Build(new LabelSize(60, 40), data);
        Assert.DoesNotContain(layout.Texts, t => t.Text.StartsWith("SKU:", StringComparison.Ordinal));
        Assert.NotNull(layout.Barcode);
    }

    [Fact]
    public void HiddenLinesAreLeftOffTheLabel()
    {
        var settings = LabelPrinterSettings.Default with { Content = new LabelContent(false, false, false, false, true, false) };
        var layout = LabelLayout.Build(new LabelSize(60, 40), Source().ToData(settings, Words));
        Assert.Equal(["Price: $24.00"], layout.Texts.Select(t => t.Text).ToArray());
        Assert.NotNull(layout.BarcodeBox);
        Assert.True(layout.BarcodeBox!.Height >= LabelLayout.MinBarcodeHeight);
    }
}
