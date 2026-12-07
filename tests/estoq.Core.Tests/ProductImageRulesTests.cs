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

public sealed class ImageNameTests
{
    [Fact]
    public void A_picture_is_named_after_the_product_and_its_number()
    {
        Assert.Equal("Zara Shoes, Chelsea boots 1", ProductImageRules.ImageName("Zara Shoes, Chelsea boots", 1, null));
    }

    [Fact]
    public void A_picture_linked_to_a_variant_adds_the_colour_only()
    {
        Assert.Equal("Zara Shoes, Chelsea boots 3 Black", ProductImageRules.ImageName("Zara Shoes, Chelsea boots", 3, "Black"));
    }

    [Fact]
    public void Characters_a_file_name_cannot_hold_are_dropped_and_spaces_collapsed()
    {
        Assert.Equal("Levis 501 2 Light Blue", ProductImageRules.ImageName("Levi/s  501", 2, " Light  Blue "));
    }
}

public sealed class ImageDiffTests
{
    private static ImageSlot Stored(string id, bool main = false) => new(id, main);

    private static ImageSlot Picked(bool main = false) => new(null, main);

    [Fact]
    public void An_unchanged_list_has_no_changes() =>
        Assert.False(ImageDiff.Compare(["a", "b"], "a", [Stored("a", true), Stored("b")]).HasChanges);

    [Fact]
    public void Dragging_a_picture_to_another_place_is_an_order_change()
    {
        var diff = ImageDiff.Compare(["a", "b", "c"], "a", [Stored("a", true), Stored("c"), Stored("b")]);

        Assert.True(diff.OrderChanged);
        Assert.False(diff.MainChanged);
        Assert.True(diff.HasChanges);
    }

    [Fact]
    public void Moving_a_picture_first_changes_the_main_picture_and_the_order()
    {
        var diff = ImageDiff.Compare(["a", "b"], "a", [Stored("b", true), Stored("a")]);

        Assert.True(diff.MainChanged);
        Assert.True(diff.OrderChanged);
        Assert.Equal(1, diff.OldMainPosition);
    }

    [Fact]
    public void Adding_or_removing_alone_is_not_an_order_change()
    {
        Assert.False(ImageDiff.Compare(["a", "b"], "a", [Stored("a", true), Stored("b"), Picked()]).OrderChanged);
        Assert.False(ImageDiff.Compare(["a", "b", "c"], "a", [Stored("a", true), Stored("c")]).OrderChanged);
    }

    [Fact]
    public void Removing_one_is_a_change_and_names_the_picture()
    {
        var diff = ImageDiff.Compare(["a", "b"], "a", [Stored("a", true)]);

        Assert.True(diff.HasChanges);
        Assert.Equal(["b"], diff.RemovedIds);
        Assert.Equal(0, diff.AddedCount);
        Assert.False(diff.MainChanged);
    }

    [Fact]
    public void Adding_one_is_a_change() =>
        Assert.Equal(1, ImageDiff.Compare(["a"], "a", [Stored("a", true), Picked()]).AddedCount);

    [Fact]
    public void Removing_and_adding_in_one_session_counts_both()
    {
        var diff = ImageDiff.Compare(["a", "b"], "a", [Stored("a", true), Picked(), Picked()]);

        Assert.Equal(["b"], diff.RemovedIds);
        Assert.Equal(2, diff.AddedCount);
    }

    [Fact]
    public void Choosing_another_stored_picture_as_main_is_a_change()
    {
        var diff = ImageDiff.Compare(["a", "b"], "a", [Stored("a"), Stored("b", true)]);

        Assert.True(diff.MainChanged);
        Assert.Equal(1, diff.OldMainPosition);
        Assert.Equal(2, diff.NewMainPosition);
    }

    [Fact]
    public void Removing_the_main_picture_is_not_also_a_main_change()
    {
        var diff = ImageDiff.Compare(["a", "b"], "a", [Stored("b", true)]);

        Assert.Equal(["a"], diff.RemovedIds);
        Assert.False(diff.MainChanged);
        Assert.Equal(1, diff.NewMainPosition);
    }

    [Fact]
    public void Removing_every_picture_is_a_change_with_no_main()
    {
        var diff = ImageDiff.Compare(["a", "b"], "a", []);

        Assert.True(diff.HasChanges);
        Assert.Equal(2, diff.RemovedIds.Count);
        Assert.Equal(0, diff.NewMainPosition);
    }

    [Fact]
    public void Adding_the_first_pictures_to_a_product_without_any_is_a_change()
    {
        var diff = ImageDiff.Compare([], null, [Picked(true), Picked()]);

        Assert.Equal(2, diff.AddedCount);
        Assert.False(diff.MainChanged);
    }

    [Fact]
    public void Removing_then_picking_the_same_file_again_is_a_removal_and_an_addition()
    {
        var diff = ImageDiff.Compare(["a"], "a", [Picked(true)]);

        Assert.Equal(["a"], diff.RemovedIds);
        Assert.Equal(1, diff.AddedCount);
    }
}
