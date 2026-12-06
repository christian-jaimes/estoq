using Estoq.Core.Products;
using Xunit;

namespace Estoq.Core.Tests;

public sealed class ProductImageRulesTests
{
    [Theory]
    [InlineData(4000, 3000, 1200, 1200, 900)]
    [InlineData(3000, 4000, 1200, 900, 1200)]
    [InlineData(800, 600, 1200, 800, 600)]
    [InlineData(1200, 1200, 1200, 1200, 1200)]
    [InlineData(10000, 1, 300, 300, 1)]
    public void Fit_keeps_the_ratio_and_never_enlarges(int w, int h, int edge, int expectedW, int expectedH) =>
        Assert.Equal((expectedW, expectedH), ProductImageRules.Fit(w, h, edge));

    [Fact]
    public void Paths_are_relative_with_forward_slashes()
    {
        Assert.Equal("12/abc.webp", ProductImageRules.MasterPath(12, "abc"));
        Assert.Equal("12/abc_t.webp", ProductImageRules.ThumbnailPath(12, "abc"));
        Assert.True(ProductImageRules.IsSafeRelative(ProductImageRules.MasterPath(12, "abc")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("../x.webp")]
    [InlineData("12/../../x.webp")]
    [InlineData("C:/x.webp")]
    [InlineData("/x.webp")]
    [InlineData("12\\x.webp")]
    [InlineData("12//x.webp")]
    public void Unsafe_paths_are_rejected(string? path) => Assert.False(ProductImageRules.IsSafeRelative(path));

    [Theory]
    [InlineData("a.PNG", true)]
    [InlineData("a.jpeg", true)]
    [InlineData("a.webp", true)]
    [InlineData("a.gif", false)]
    public void Only_the_picker_formats_are_accepted(string path, bool expected) =>
        Assert.Equal(expected, ProductImageRules.IsSupportedInput(path));
}
