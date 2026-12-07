using Estoq.Core.Products;
using Xunit;

namespace Estoq.Core.Tests;

public class ProductBarcodeTests
{
    [Fact]
    public void GeneratedBarcodeStartsWith295AndIsAValidEan13()
    {
        var barcode = ProductBarcode.Generate(1);
        Assert.Equal(13, barcode.Length);
        Assert.StartsWith("295", barcode);
        Assert.True(InternalBarcode.IsValidEan13(barcode));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(42)]
    [InlineData(999_999_999)]
    public void GeneratedBarcodesAreValidAndDifferPerProduct(long number)
    {
        Assert.True(InternalBarcode.IsValidEan13(ProductBarcode.Generate(number)));
        Assert.NotEqual(ProductBarcode.Generate(number), ProductBarcode.Generate(number == 1 ? 2 : number - 1));
    }

    [Fact]
    public void ProductNumberMustFitInNineDigits() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ProductBarcode.Generate(1_000_000_000));

    [Fact]
    public void SupplierBarcodeBecomesTheMainBarcode() =>
        Assert.Equal("5032227011632", ProductBarcode.MainFor(" 5032227011632 ", 7));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("123456789012345")]
    [InlineData("ABC1234567890")]
    public void AnUnusableSupplierBarcodeFallsBackToTheGeneratedOne(string? supplier) =>
        Assert.Equal(ProductBarcode.Generate(7), ProductBarcode.MainFor(supplier, 7));

    [Fact]
    public void VariantsAreTheMainBarcodePlusTheirNumber()
    {
        Assert.Equal("5032227011632001", ProductBarcode.ForVariant("5032227011632", 1));
        Assert.Equal("5032227011632002", ProductBarcode.ForVariant("5032227011632", 2));
        Assert.Equal("5032227011632003", ProductBarcode.ForVariant("5032227011632", 3));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    public void VariantNumberIsOneToNineHundredNinetyNine(int number) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ProductBarcode.ForVariant("5032227011632", number));

    [Fact]
    public void TheMainBarcodeIsTheVariantBarcodeWithoutItsNumber()
    {
        Assert.Equal("5032227011632", ProductBarcode.MainOf("5032227011632002"));
        Assert.Equal(2, ProductBarcode.NumberOf("5032227011632002"));
    }

    [Fact]
    public void OldInternalBarcodesHaveNoMainBarcode()
    {
        var legacy = InternalBarcode.FromSequence(12);
        Assert.True(ProductBarcode.IsLegacy(legacy, 12));
        Assert.False(ProductBarcode.IsLegacy(legacy, 13));
    }

    [Fact]
    public void AGeneratedMainBarcodeIsNotLegacy() => Assert.False(ProductBarcode.IsLegacy(ProductBarcode.Generate(5), 5));

    [Fact]
    public void TheNextVariantNumberFollowsTheHighestOne()
    {
        Assert.Equal(1, ProductBarcode.NextNumber([]));
        Assert.Equal(4, ProductBarcode.NextNumber(["5032227011632001", "5032227011632003", null]));
    }
}
