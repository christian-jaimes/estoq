using Estoq.Core.Catalog;
using Xunit;

namespace Estoq.Core.Tests;

public sealed class CatalogTests
{
    private static CatalogProduct Product(int id, string name, int typeId = 1, string typeName = "Shoes", int images = 1, decimal price = 50m, string? description = null, int brandId = 1, string brand = "Zara", bool blackInStock = true) => new(
        id, name, brand, typeId, typeName, brandId, description,
        [new CatalogVariant("Black", "42", price, blackInStock), new CatalogVariant("Brown", "43", price + 5)],
        [.. Enumerable.Range(1, images).Select(n => new CatalogImage((id * 100) + n, $"{name} {n}", $"{id}/tok{n}.webp"))]);

    private static CatalogSnapshot Snapshot(params CatalogProduct[] products) => new(
        "My Store", ["USD", "VES"], new Dictionary<string, decimal> { ["VES"] = 40m }, "USD", CatalogLabels.English, products);

    private static IReadOnlyList<CatalogRemote> AsRemote(IReadOnlyList<CatalogEntry> entries)
    {
        var ids = entries.ToDictionary(e => e.Node.Key, e => "id-" + e.Node.Key);
        return [.. entries.Select(e => new CatalogRemote(ids[e.Node.Key], e.Node.Key, e.Node.ParentKey is null ? null : ids[e.Node.ParentKey], e.Node.Name, e.Node.Fingerprint))];
    }

    [Fact]
    public void Layout_has_store_type_product_folders_with_pictures_and_a_sheet()
    {
        var entries = CatalogLayout.Build(Snapshot(Product(1, "Chelsea boots", images: 2)));

        Assert.Equal(["root", "f:t1", "p1", "p1.pdf", "i101", "i102"], entries.Select(e => e.Node.Key));
        Assert.Equal("My Store", entries[0].Node.Name);
        Assert.Equal("Shoes", entries[1].Node.Name);
        Assert.Equal("Chelsea boots", entries[2].Node.Name);
        Assert.Equal("Chelsea boots.pdf", entries[3].Node.Name);
        Assert.Equal("Chelsea boots 1.jpg", entries[4].Node.Name);
        Assert.All(entries.Skip(1), e => Assert.NotNull(e.Node.ParentKey));
    }

    [Fact]
    public void Products_without_pictures_are_left_out_and_so_are_empty_types()
    {
        var entries = CatalogLayout.Build(Snapshot(Product(1, "Boots", images: 0), Product(2, "Tee", typeId: 2, typeName: "Shirts")));

        Assert.DoesNotContain(entries, e => e.Node.Key is "p1" or "f:t1");
        Assert.Contains(entries, e => e.Node.Key == "p2");
    }

    [Fact]
    public void Same_names_among_siblings_get_a_number()
    {
        var entries = CatalogLayout.Build(Snapshot(Product(1, "Boots"), Product(2, "boots")));

        Assert.Equal(["Boots", "boots (2)"], entries.Where(e => e.Node.Kind == CatalogEntryKind.ProductFolder).Select(e => e.Node.Name));
    }

    [Fact]
    public void Names_drop_characters_files_cannot_hold()
    {
        Assert.Equal("ZaraShoes Chelsea boots", CatalogNaming.SafeName("Zara/Shoes: Chelsea  boots?", "x"));
        Assert.Equal("fallback", CatalogNaming.SafeName("???", "fallback"));
        Assert.Equal("name", CatalogNaming.SafeName("name. ", "x"));
        Assert.True(CatalogNaming.SafeName(new string('a', 300), "x").Length <= CatalogNaming.MaxNameLength);
    }

    [Fact]
    public void Prices_show_base_and_every_currency_with_a_rate()
    {
        var lines = CatalogPrices.Lines(12.5m, "USD", ["USD", "VES", "EUR"], new Dictionary<string, decimal> { ["VES"] = 40m });

        Assert.Equal(["USD 12.50", "VES 500.00"], lines);
    }

    [Fact]
    public void Sheet_fingerprint_changes_with_price_rate_details_and_language_but_not_with_stock()
    {
        var product = Product(1, "Boots");
        var baseline = CatalogLayout.SheetFingerprint(Snapshot(product), product);

        Assert.Equal(baseline, CatalogLayout.SheetFingerprint(Snapshot(product), product));
        Assert.NotEqual(baseline, CatalogLayout.SheetFingerprint(Snapshot(Product(1, "Boots", price: 60m)), Product(1, "Boots", price: 60m)));
        Assert.NotEqual(baseline, CatalogLayout.SheetFingerprint(Snapshot(product) with { RatesPerBase = new Dictionary<string, decimal> { ["VES"] = 41m } }, product));
        Assert.NotEqual(baseline, CatalogLayout.SheetFingerprint(Snapshot(product) with { Labels = CatalogLabels.English with { Price = "Precio" } }, product));
        Assert.NotEqual(baseline, CatalogLayout.SheetFingerprint(Snapshot(product), product with { Description = "New" }));
    }

    private static CatalogSnapshot WithOptions(CatalogOptions options, params CatalogProduct[] products) => Snapshot(products) with { Options = options };

    [Fact]
    public void Folder_levels_follow_the_order_the_owner_chose()
    {
        var boots = Product(1, "Boots", typeId: 1, typeName: "Shoes", brandId: 7, brand: "Zara");
        var tee = Product(2, "Tee", typeId: 2, typeName: "Shirts", brandId: 7, brand: "Zara");

        var typeFirst = CatalogLayout.Build(WithOptions(new CatalogOptions([CatalogLevel.ProductType, CatalogLevel.Brand]), boots, tee));
        var brandFirst = CatalogLayout.Build(WithOptions(new CatalogOptions([CatalogLevel.Brand, CatalogLevel.ProductType]), boots, tee));

        Assert.Equal(["root", "f:t2", "f:t2/b7", "p2", "p2.pdf", "i201", "f:t1", "f:t1/b7", "p1", "p1.pdf", "i101"], typeFirst.Select(e => e.Node.Key));
        Assert.Equal(["Zara", "Shirts", "Tee"], brandFirst.Where(e => e.Node.Key is "f:b7" or "f:b7/t2" or "p2").Select(e => e.Node.Name));
        Assert.Equal("f:b7/t1", brandFirst.Single(e => e.Node.Key == "p1").Node.ParentKey);
    }

    [Fact]
    public void Brand_level_alone_and_no_levels_work()
    {
        var boots = Product(1, "Boots", brand: "Zara");

        Assert.Equal("f:b1", CatalogLayout.Build(WithOptions(new CatalogOptions([CatalogLevel.Brand]), boots)).Single(e => e.Node.Key == "p1").Node.ParentKey);
        Assert.Equal("root", CatalogLayout.Build(WithOptions(new CatalogOptions([]), boots)).Single(e => e.Node.Key == "p1").Node.ParentKey);
    }

    [Fact]
    public void In_stock_only_drops_variants_without_stock_and_products_with_none()
    {
        var mixed = Product(1, "Boots", blackInStock: false);
        var none = Product(2, "Tee") with { Variants = [new CatalogVariant("Red", "S", 10m, InStock: false)] };
        var options = new CatalogOptions([CatalogLevel.ProductType], InStockOnly: true);

        var visible = CatalogLayout.Visible(WithOptions(options, mixed, none));

        var shown = Assert.Single(visible);
        Assert.Equal("Brown", Assert.Single(shown.Variants).Colour);
        Assert.Equal(2, CatalogLayout.Visible(WithOptions(options with { InStockOnly = false }, mixed, none)).Count);
    }

    [Fact]
    public void Changing_the_order_moves_products_and_replaces_only_the_level_folders()
    {
        var boots = Product(1, "Boots", brandId: 7, brand: "Zara");
        var before = CatalogLayout.Build(WithOptions(new CatalogOptions([CatalogLevel.ProductType, CatalogLevel.Brand]), boots));
        var after = CatalogLayout.Build(WithOptions(new CatalogOptions([CatalogLevel.Brand, CatalogLevel.ProductType]), boots));

        var plan = CatalogPlanner.Plan(after, AsRemote(before));

        Assert.True(plan.Actions.Single(a => a.Entry?.Node.Key == "p1").Move);
        Assert.DoesNotContain(plan.Actions, a => a.Entry?.Node.Key is "p1.pdf" or "i101");
        Assert.Equal(["f:t1"], plan.Actions.Where(a => a.Kind == CatalogActionKind.Delete).Select(a => a.Remote!.Key));
        Assert.Equal(2, plan.Created);
    }

    [Fact]
    public void First_sync_creates_everything_parents_first()
    {
        var wanted = CatalogLayout.Build(Snapshot(Product(1, "Boots", images: 2)));

        var plan = CatalogPlanner.Plan(wanted, []);

        Assert.Equal(wanted.Count, plan.Created);
        Assert.Equal(wanted.Select(e => e.Node.Key), plan.Actions.Select(a => a.Entry!.Node.Key));
    }

    [Fact]
    public void Unchanged_catalog_needs_no_work()
    {
        var wanted = CatalogLayout.Build(Snapshot(Product(1, "Boots")));

        Assert.True(CatalogPlanner.Plan(wanted, AsRemote(wanted)).IsEmpty);
    }

    [Fact]
    public void Changed_price_updates_only_the_sheet()
    {
        var before = CatalogLayout.Build(Snapshot(Product(1, "Boots")));
        var after = CatalogLayout.Build(Snapshot(Product(1, "Boots", price: 80m)));

        var plan = CatalogPlanner.Plan(after, AsRemote(before));

        var action = Assert.Single(plan.Actions);
        Assert.Equal("p1.pdf", action.Entry!.Node.Key);
        Assert.True(action.Content);
        Assert.False(action.Rename);
    }

    [Fact]
    public void Renamed_product_keeps_its_folder_id_and_renames_it_and_its_files()
    {
        var before = CatalogLayout.Build(Snapshot(Product(1, "Boots")));
        var remote = AsRemote(before);
        var after = CatalogLayout.Build(Snapshot(Product(1, "Winter boots")));

        var plan = CatalogPlanner.Plan(after, remote);

        Assert.Equal(0, plan.Created);
        Assert.Equal(0, plan.Deleted);
        var folder = plan.Actions.Single(a => a.Entry!.Node.Key == "p1");
        Assert.True(folder.Rename);
        Assert.Equal("id-p1", folder.Remote!.Id);
    }

    [Fact]
    public void Product_moved_to_another_type_is_moved_not_recreated()
    {
        var before = CatalogLayout.Build(Snapshot(Product(1, "Boots"), Product(2, "Tee", typeId: 2, typeName: "Shirts")));
        var after = CatalogLayout.Build(Snapshot(Product(1, "Boots", typeId: 2, typeName: "Shirts"), Product(2, "Tee", typeId: 2, typeName: "Shirts")));

        var plan = CatalogPlanner.Plan(after, AsRemote(before));

        var moved = plan.Actions.Single(a => a.Entry?.Node.Key == "p1");
        Assert.True(moved.Move);
        Assert.Equal(0, plan.Created);
        Assert.Contains(plan.Actions, a => a.Kind == CatalogActionKind.Delete && a.Remote!.Key == "f:t1");
    }

    [Fact]
    public void Product_that_lost_its_pictures_is_deleted_once_with_its_folder_not_file_by_file()
    {
        var before = CatalogLayout.Build(Snapshot(Product(1, "Boots", images: 2), Product(2, "Tee", typeId: 2, typeName: "Shirts")));
        var after = CatalogLayout.Build(Snapshot(Product(1, "Boots", images: 0), Product(2, "Tee", typeId: 2, typeName: "Shirts")));

        var plan = CatalogPlanner.Plan(after, AsRemote(before));

        Assert.Equal(["f:t1"], plan.Actions.Where(a => a.Kind == CatalogActionKind.Delete).Select(a => a.Remote!.Key));
    }

    [Fact]
    public void Removed_single_picture_is_deleted()
    {
        var before = CatalogLayout.Build(Snapshot(Product(1, "Boots", images: 2)));
        var after = CatalogLayout.Build(Snapshot(Product(1, "Boots", images: 1)));

        var plan = CatalogPlanner.Plan(after, AsRemote(before));

        Assert.Equal(["i102"], plan.Actions.Where(a => a.Kind == CatalogActionKind.Delete).Select(a => a.Remote!.Key));
    }

    [Fact]
    public void Duplicate_items_left_by_an_interrupted_run_are_removed()
    {
        var wanted = CatalogLayout.Build(Snapshot(Product(1, "Boots")));
        var remote = AsRemote(wanted).Append(new CatalogRemote("zzz", "p1.pdf", "id-p1", "Boots.pdf", "old")).ToList();

        var plan = CatalogPlanner.Plan(wanted, remote);

        Assert.Equal("zzz", Assert.Single(plan.Actions).Remote!.Id);
    }
}

public sealed class CatalogScheduleTests
{
    private static readonly DateTime Now = new(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(CatalogSchedule.Daily, 23, false)]
    [InlineData(CatalogSchedule.Daily, 24, true)]
    [InlineData(CatalogSchedule.Weekly, 24 * 6, false)]
    [InlineData(CatalogSchedule.Weekly, 24 * 7, true)]
    [InlineData(CatalogSchedule.Monthly, 24 * 29, false)]
    [InlineData(CatalogSchedule.Monthly, 24 * 30, true)]
    public void Due_after_one_interval(CatalogSchedule schedule, int hoursAgo, bool due) =>
        Assert.Equal(due, CatalogScheduleRules.IsDue(Now.AddHours(-hoursAgo), false, schedule, Now));

    [Fact]
    public void Never_made_or_a_waiting_problem_is_due_but_manual_never_is()
    {
        Assert.True(CatalogScheduleRules.IsDue(null, false, CatalogSchedule.Weekly, Now));
        Assert.True(CatalogScheduleRules.IsDue(Now, true, CatalogSchedule.Daily, Now));
        Assert.False(CatalogScheduleRules.IsDue(null, true, CatalogSchedule.Manual, Now));
        Assert.Null(CatalogScheduleRules.Interval(CatalogSchedule.Manual));
    }
}
