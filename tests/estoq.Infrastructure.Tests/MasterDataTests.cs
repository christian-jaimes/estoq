using Estoq.Core.MasterData;
using Estoq.Infrastructure.MasterData;
using Estoq.Infrastructure.Persistence.Entities;
using Xunit;

namespace Estoq.Infrastructure.Tests;

/// <summary>The Master data page's SQL: lists with linked counts, duplicate checks, removal rules, re-ordering and the audit rows (docs/features/master-data.md).</summary>
public sealed class MasterDataTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);
    private readonly TestDatabase _db = new();
    private readonly Fixture _f;

    public MasterDataTests() => _f = _db.Seed();

    public void Dispose() => _db.Dispose();

    private MasterSaveResult Save(MasterDraft draft)
    {
        using var context = _db.Context();
        return MasterDataStore.Save(context, draft, _f.UserId, Now);
    }

    private static MasterQuery All(MasterKind kind, string search = "", MasterStatus status = MasterStatus.All, MasterSort sort = MasterSort.Name) =>
        new(kind, search, status, sort);

    private string Names(MasterQuery query) => string.Join(",", Rows(query).Select(r => r.Name));

    private IReadOnlyList<MasterRecord> Rows(MasterQuery query)
    {
        using var context = _db.Context();
        return MasterDataStore.Page(context, query, 0, 100).Rows;
    }

    [Fact]
    public void ListsShowHowManyProductsAndArticlesUseEachRecord()
    {
        var brand = Assert.Single(Rows(All(MasterKind.Brands)));
        Assert.Equal("Test Brand", brand.Name);
        Assert.Equal(1, brand.LinkedCount);
        Assert.False(brand.CanRemove);

        var type = Assert.Single(Rows(All(MasterKind.ProductTypes)));
        Assert.Equal(1, type.LinkedCount);
    }

    [Fact]
    public void ANewBrandGetsAGeneratedCodeAndIsAudited()
    {
        var result = Save(MasterDraft.Blank(MasterKind.Brands) with { Name = "  Hugo   Boss ", Text1 = "Germany" });
        Assert.True(result.IsOk);

        using var context = _db.Context();
        var brand = MasterDataStore.Get(context, MasterKind.Brands, result.Id)!;
        Assert.Equal("Hugo Boss", brand.Name);
        Assert.Equal("HB", brand.Code);
        Assert.Equal("Germany", brand.Text1);
        Assert.True(brand.IsActive);
        Assert.Equal(0, brand.LinkedCount);

        var log = context.AuditLogs.Single(a => a.EventType == "master_data_added");
        Assert.Equal("brands", log.EntityName);
        Assert.Equal(result.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), log.EntityKey);
        Assert.Equal(_f.UserId, log.UserId);
    }

    [Fact]
    public void DuplicateNamesAndCodesAreRefusedWithoutWriting()
    {
        Assert.Equal(MasterError.NameTaken, Save(MasterDraft.Blank(MasterKind.Brands) with { Name = " test  brand " }).Error);
        var first = Save(MasterDraft.Blank(MasterKind.Brands) with { Name = "Nike", Code = "NK" });
        Assert.True(first.IsOk);
        Assert.Equal(2, Rows(All(MasterKind.Brands)).Count);
    }

    [Fact]
    public void CodesAreGeneratedFromTheNameUniqueAndNeverTyped()
    {
        var nike = Save(MasterDraft.Blank(MasterKind.Brands) with { Name = "Nike", Code = "TYPED" });
        var nikon = Save(MasterDraft.Blank(MasterKind.Brands) with { Name = "Nikon" });
        Assert.True(nike.IsOk && nikon.IsOk);

        using var context = _db.Context();
        var first = MasterDataStore.Get(context, MasterKind.Brands, nike.Id)!;
        var second = MasterDataStore.Get(context, MasterKind.Brands, nikon.Id)!;
        Assert.Equal("NIK", first.Code);
        Assert.NotEqual(first.Code, second.Code);
        Assert.All(new[] { first.Code, second.Code }, code => Assert.InRange(code.Length, 1, 5));
    }

    [Fact]
    public void ACodeStaysWhenTheRecordIsRenamed()
    {
        var created = Save(MasterDraft.Blank(MasterKind.Brands) with { Name = "Nike" });
        using var context = _db.Context();
        var before = MasterDataStore.Get(context, MasterKind.Brands, created.Id)!;
        Assert.True(MasterDataStore.Save(context, MasterDraft.From(before) with { Name = "Adidas", Code = "ZZZ" }, _f.UserId, Now).IsOk);
        Assert.Equal(before.Code, MasterDataStore.Get(context, MasterKind.Brands, created.Id)!.Code);
    }

    [Fact]
    public void AColourFamilyIsWorkedOutFromItsHexAndSavedWithIt()
    {
        var created = Save(MasterDraft.Blank(MasterKind.Colors) with { Name = "Navy", Text1 = "#0000FF", Text2 = "Typed", Text3 = "Matte" });
        Assert.True(created.IsOk);
        using var context = _db.Context();
        Assert.Equal("Blue", MasterDataStore.Get(context, MasterKind.Colors, created.Id)!.Text2);
    }

    [Fact]
    public void EditingWritesOneAuditRowPerChangedField()
    {
        var created = Save(MasterDraft.Blank(MasterKind.Brands) with { Name = "Nike", Text1 = "USA" });
        using var context = _db.Context();
        var current = MasterDataStore.Get(context, MasterKind.Brands, created.Id)!;

        var draft = MasterDraft.Blank(MasterKind.Brands) with
        {
            Id = created.Id, Name = "Nike Inc", Code = current.Code, Text1 = "USA", Text2 = "Premium", IsActive = false,
        };
        Assert.True(MasterDataStore.Save(context, draft, _f.UserId, Now).IsOk);

        var changes = context.AuditLogs.Where(a => a.EventType == "master_data_updated").OrderBy(a => a.FieldName).ToList();
        Assert.Equal("is_active,name,price_tier", string.Join(",", changes.Select(a => a.FieldName)));
        var name = changes.Single(a => a.FieldName == "name");
        Assert.Equal("Nike", name.OldValue);
        Assert.Equal("Nike Inc", name.NewValue);
    }

    [Fact]
    public void RecordsInUseCannotBeRemovedButUnusedOnesCan()
    {
        using var context = _db.Context();
        var used = MasterDataStore.Page(context, All(MasterKind.Brands), 0, 10).Rows.Single();
        Assert.Equal(MasterError.InUse, MasterDataStore.Remove(context, MasterKind.Brands, used.Id, _f.UserId, Now));

        var spare = Save(MasterDraft.Blank(MasterKind.Brands) with { Name = "Spare" });
        Assert.Equal(MasterError.None, MasterDataStore.Remove(context, MasterKind.Brands, spare.Id, _f.UserId, Now));
        Assert.Null(MasterDataStore.Get(context, MasterKind.Brands, spare.Id));
        Assert.Equal(MasterError.NotFound, MasterDataStore.Remove(context, MasterKind.Brands, spare.Id, _f.UserId, Now));
        Assert.Single(context.AuditLogs.Where(a => a.EventType == "master_data_deleted").ToList());
    }

    [Fact]
    public void AProductTypeWithSizesCannotBeRemoved()
    {
        var type = Save(MasterDraft.Blank(MasterKind.ProductTypes) with { Name = "Jacket" });
        var size = Save(MasterDraft.Blank(MasterKind.Sizes) with { Name = "M", ParentId = type.Id });
        Assert.True(size.IsOk);

        using var context = _db.Context();
        Assert.Equal(MasterError.InUse, MasterDataStore.Remove(context, MasterKind.ProductTypes, type.Id, _f.UserId, Now));
        Assert.Equal(MasterError.None, MasterDataStore.Remove(context, MasterKind.Sizes, size.Id, _f.UserId, Now));
        Assert.Equal(MasterError.None, MasterDataStore.Remove(context, MasterKind.ProductTypes, type.Id, _f.UserId, Now));
    }

    [Fact]
    public void ACategoryUsedAsADefaultCannotBeRemoved()
    {
        var category = Save(MasterDraft.Blank(MasterKind.Categories) with { Name = "Tops" });
        Save(MasterDraft.Blank(MasterKind.ProductTypes) with { Name = "Blouse", ParentId = category.Id });
        using var context = _db.Context();
        var record = MasterDataStore.Get(context, MasterKind.Categories, category.Id)!;
        Assert.Equal(1, record.SecondaryCount);
        Assert.Equal(MasterError.InUse, MasterDataStore.Remove(context, MasterKind.Categories, category.Id, _f.UserId, Now));
        Assert.Equal("tops", context.Categories.Single(c => c.CategoryId == category.Id).Slug);
    }

    [Fact]
    public void ColorsKeepTheirHexAndCountArticles()
    {
        var color = Save(MasterDraft.Blank(MasterKind.Colors) with { Name = "Olive", Text1 = "808000", Text2 = "Green" });
        Assert.True(color.IsOk);
        using (var context = _db.Context())
        {
            context.ProductVariants.First().ColorId = color.Id;
            context.SaveChanges();
        }

        var row = Rows(All(MasterKind.Colors)).Single();
        Assert.Equal("#808000", row.Text1);
        Assert.Equal(1, row.LinkedCount);
        Assert.Equal(MasterError.HexInvalid, Save(MasterDraft.Blank(MasterKind.Colors) with { Name = "Bad", Text1 = "zz" }).Error);
    }

    [Fact]
    public void SizesAreNumberedWithinTheirTypeAndCanBeMoved()
    {
        var shirt = Rows(All(MasterKind.ProductTypes)).Single().Id;
        var s = Save(MasterDraft.Blank(MasterKind.Sizes) with { Name = "S", ParentId = shirt }).Id;
        var m = Save(MasterDraft.Blank(MasterKind.Sizes) with { Name = "M", ParentId = shirt }).Id;
        var l = Save(MasterDraft.Blank(MasterKind.Sizes) with { Name = "L", ParentId = shirt }).Id;
        var other = Save(MasterDraft.Blank(MasterKind.ProductTypes) with { Name = "Shoe" }).Id;
        Save(MasterDraft.Blank(MasterKind.Sizes) with { Name = "42", ParentId = other });

        string Order()
        {
            var sizes = Rows(All(MasterKind.Sizes, sort: MasterSort.Order)).Where(r => r.ParentId == shirt);
            return string.Join(",", sizes.Select(r => r.Name));
        }

        Assert.Equal("S,M,L", Order());
        using var context = _db.Context();
        Assert.True(MasterDataStore.MoveSize(context, l, -1, _f.UserId, Now));
        Assert.Equal("S,L,M", Order());
        Assert.True(MasterDataStore.MoveSize(context, s, 1, _f.UserId, Now));
        Assert.Equal("L,S,M", Order());
        Assert.False(MasterDataStore.MoveSize(context, l, -1, _f.UserId, Now));
        Assert.False(MasterDataStore.MoveSize(context, m, 1, _f.UserId, Now));
        Assert.Equal(2, context.AuditLogs.Count(a => a.EventType == "master_data_reordered"));
        Assert.Equal("1,2,3", string.Join(",", context.Sizes.Where(x => x.ProductTypeId == shirt).Select(x => x.SortOrder).OrderBy(x => x)));
    }

    [Fact]
    public void SameSizeNameIsFineInAnotherProductTypeButNotTwiceInOne()
    {
        var shirt = Rows(All(MasterKind.ProductTypes)).Single().Id;
        var shoe = Save(MasterDraft.Blank(MasterKind.ProductTypes) with { Name = "Shoe" }).Id;
        Assert.True(Save(MasterDraft.Blank(MasterKind.Sizes) with { Name = "M", ParentId = shirt }).IsOk);
        Assert.True(Save(MasterDraft.Blank(MasterKind.Sizes) with { Name = "M", ParentId = shoe }).IsOk);
        Assert.Equal(MasterError.NameTaken, Save(MasterDraft.Blank(MasterKind.Sizes) with { Name = "m", ParentId = shirt }).Error);
    }

    [Fact]
    public void FiltersSearchAndSortRunInSql()
    {
        Save(MasterDraft.Blank(MasterKind.Brands) with { Name = "Acme" });
        Save(MasterDraft.Blank(MasterKind.Brands) with { Name = "Zeta", IsActive = false });

        Assert.Equal("Acme,Test Brand,Zeta", Names(All(MasterKind.Brands)));
        Assert.Equal("Zeta", Names(All(MasterKind.Brands, status: MasterStatus.Inactive)));
        Assert.Equal("Acme,Test Brand", Names(All(MasterKind.Brands, status: MasterStatus.Active)));
        Assert.Equal("Test Brand", Names(All(MasterKind.Brands, "est b")));
        Assert.Equal("Test Brand", Rows(All(MasterKind.Brands, sort: MasterSort.Linked) with { Descending = true })[0].Name);

        using var context = _db.Context();
        Assert.Equal(3, MasterDataStore.Count(context, All(MasterKind.Brands)));
        Assert.Equal(2, MasterDataStore.ActiveCounts(context)[MasterKind.Brands]);
    }

    [Fact]
    public void PagesReadOneRowMoreToKnowIfAnotherPageFollows()
    {
        for (var i = 0; i < 5; i++)
        {
            Save(MasterDraft.Blank(MasterKind.Categories) with { Name = $"Cat {i}" });
        }

        using var context = _db.Context();
        var first = MasterDataStore.Page(context, All(MasterKind.Categories), 0, 3);
        var second = MasterDataStore.Page(context, All(MasterKind.Categories), 3, 3);
        Assert.Equal(3, first.Rows.Count);
        Assert.True(first.HasMore);
        Assert.Equal(2, second.Rows.Count);
        Assert.False(second.HasMore);
    }

    [Fact]
    public void ADeactivatedParentStaysInTheChoicesOfARecordThatUsesIt()
    {
        var category = Save(MasterDraft.Blank(MasterKind.Categories) with { Name = "Old", IsActive = false });
        using var context = _db.Context();
        Assert.DoesNotContain(MasterDataStore.Parents(context, MasterKind.ProductTypes), c => c.Id == category.Id);
        Assert.Contains(MasterDataStore.Parents(context, MasterKind.ProductTypes, category.Id), c => c.Id == category.Id);
    }

    [Fact]
    public void ARenameCountsTheProductsAndArticlesThatShowTheName()
    {
        using var context = _db.Context();
        var brand = MasterDataStore.Page(context, All(MasterKind.Brands), 0, 10).Rows.Single();
        var impact = MasterDataStore.RenameImpact(context, MasterKind.Brands, brand.Id);
        Assert.Equal(1, impact.Products);
        Assert.True(impact.Articles >= 1);
        Assert.False(impact.IsEmpty);

        var unused = Save(MasterDraft.Blank(MasterKind.Brands) with { Name = "Unused" });
        using var again = _db.Context();
        Assert.True(MasterDataStore.RenameImpact(again, MasterKind.Brands, unused.Id).IsEmpty);
    }
}
