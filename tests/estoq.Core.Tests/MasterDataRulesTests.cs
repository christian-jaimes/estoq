using Estoq.Core.MasterData;
using Estoq.Core.Roles;
using Xunit;

namespace Estoq.Core.Tests;

public class MasterDataRulesTests
{
    private static MasterDraft Draft(MasterKind kind, string name = "Cotton", string code = "", string text1 = "", int? parent = null) =>
        MasterDraft.Blank(kind) with { Name = name, Code = code, Text1 = text1, ParentId = parent };

    [Theory]
    [InlineData("#aabbcc", "#AABBCC")]
    [InlineData("aabbcc", "#AABBCC")]
    [InlineData("  #0A0b0C ", "#0A0B0C")]
    public void HexIsNormalised(string text, string expected) => Assert.Equal(expected, MasterDataRules.NormalizeHex(text));

    [Theory]
    [InlineData("")]
    [InlineData("#abc")]
    [InlineData("#gggggg")]
    [InlineData("red")]
    public void BadHexIsRejected(string text) => Assert.Null(MasterDataRules.NormalizeHex(text));

    [Fact]
    public void NameIsRequiredAndLimited()
    {
        Assert.Equal(MasterError.NameRequired, MasterDataRules.Validate(Draft(MasterKind.Brands, "   ")));
        Assert.Equal(MasterError.NameTooLong, MasterDataRules.Validate(Draft(MasterKind.Brands, new string('a', 61))));
        Assert.Equal(MasterError.None, MasterDataRules.Validate(Draft(MasterKind.Brands, "  Hugo   Boss ")));
    }

    [Fact]
    public void ACodeTypedInTheDraftIsIgnoredBecauseCodesAreGenerated()
    {
        Assert.Equal(MasterError.None, MasterDataRules.Validate(Draft(MasterKind.Brands, code: "A B")));
        Assert.Equal(MasterError.None, MasterDataRules.Validate(Draft(MasterKind.Brands, code: "HB2")));
    }

    [Fact]
    public void ColorNeedsAColourAndSizeNeedsAProductType()
    {
        Assert.Equal(MasterError.HexInvalid, MasterDataRules.Validate(Draft(MasterKind.Colors, text1: "")));
        Assert.Equal(MasterError.None, MasterDataRules.Validate(Draft(MasterKind.Colors, text1: "#112233")));
        Assert.Equal(MasterError.ParentRequired, MasterDataRules.Validate(Draft(MasterKind.Sizes, "M")));
        Assert.Equal(MasterError.None, MasterDataRules.Validate(Draft(MasterKind.Sizes, "M", parent: 3)));
        Assert.Equal(MasterError.None, MasterDataRules.Validate(Draft(MasterKind.ProductTypes, "Shirt")));
    }

    [Fact]
    public void WebsiteIsOptionalButMustLookLikeOne()
    {
        var brand = Draft(MasterKind.Brands, "Acme") with { Text4 = "not a site" };
        Assert.Equal(MasterError.WebsiteInvalid, MasterDataRules.Validate(brand));
        Assert.Equal(MasterError.None, MasterDataRules.Validate(brand with { Text4 = "https://acme.example" }));
        Assert.Equal(MasterError.None, MasterDataRules.Validate(brand with { Text4 = "" }));
    }

    [Fact]
    public void GeneratedCodesAreInitialsOrLettersAndStayUnique()
    {
        Assert.Equal("HB", MasterDataRules.GenerateCode("Hugo Boss", []));
        Assert.Equal("NIK", MasterDataRules.GenerateCode("Nike", []));
        Assert.Equal("NIKE", MasterDataRules.GenerateCode("Nike", ["NIK"]));
        Assert.Equal("NIK2", MasterDataRules.GenerateCode("nike", ["nik", "NIKE"]));
        Assert.Equal("NIK3", MasterDataRules.GenerateCode("nike", ["nik", "NIKE", "NIK2"]));
    }

    [Theory]
    [InlineData("Pull and Bear Polo Shirt Deluxe Edition", "PABPS")]
    [InlineData("Extra Long Name Of A Thing", "ELNOA")]
    [InlineData("Muy Largo", "ML")]
    [InlineData("Camiseta", "CAM")]
    public void GeneratedCodesNeverPassFiveCharacters(string name, string expected)
    {
        var code = MasterDataRules.GenerateCode(name, []);
        Assert.Equal(expected, code);
        Assert.True(code.Length <= MasterDataRules.MaxCodeLength);
    }

    [Fact]
    public void GeneratedCodesStayWithinFiveCharactersEvenWhenEveryOneIsTaken()
    {
        var taken = new List<string> { "ABC", "ABCD", "ABCDE" };
        for (var n = 2; n < 20; n++)
        {
            taken.Add("ABC" + n);
        }

        var code = MasterDataRules.GenerateCode("Abcdefgh", taken);
        Assert.True(code.Length <= MasterDataRules.MaxCodeLength);
        Assert.DoesNotContain(code, taken);
    }

    [Theory]
    [InlineData("#000000", "Black")]
    [InlineData("#FFFFFF", "White")]
    [InlineData("#808080", "Grey")]
    [InlineData("#FF0000", "Red")]
    [InlineData("#0000FF", "Blue")]
    [InlineData("#008000", "Green")]
    [InlineData("#FFFF00", "Yellow")]
    [InlineData("#FFA500", "Orange")]
    [InlineData("#800080", "Purple")]
    [InlineData("#FFC0CB", "Pink")]
    [InlineData("#5C4033", "Brown")]
    [InlineData("#D2B48C", "Neutral")]
    [InlineData("not a colour", "")]
    public void AColourFamilyFollowsItsHexValue(string hex, string expected) => Assert.Equal(expected, ColorFamilies.FromHex(hex));

    [Fact]
    public void EveryFamilyTheRuleReturnsIsInTheFamilyList()
    {
        foreach (var hex in new[] { "#000000", "#FFFFFF", "#808080", "#FF0000", "#0000FF", "#008000", "#FFFF00", "#FFA500", "#800080", "#FFC0CB", "#5C4033", "#D2B48C" })
        {
            Assert.Contains(ColorFamilies.FromHex(hex), ColorFamilies.All);
        }
    }

    [Fact]
    public void SlugsDropAccentsAndPunctuation() => Assert.Equal("camisas-blusas", MasterDataRules.Slugify("  Cámisas & Blusas "));

    [Fact]
    public void MovingAnIdSwapsItWithItsNeighbourAndStopsAtTheEnds()
    {
        int[] ids = [10, 20, 30];
        Assert.Equal([20, 10, 30], MasterDataRules.Move(ids, 10, 1));
        Assert.Equal([10, 30, 20], MasterDataRules.Move(ids, 30, -1));
        Assert.Equal([10, 20, 30], MasterDataRules.Move(ids, 10, -1));
        Assert.Equal([10, 20, 30], MasterDataRules.Move(ids, 30, 1));
        Assert.Equal([10, 20, 30], MasterDataRules.Move(ids, 99, 1));
    }

    [Fact]
    public void OnlyManagersAndOwnersManageMasterData()
    {
        Assert.False(RolePermissions.IsAllowed(UserRole.Cashier, Permission.ManageMasterData));
        Assert.True(RolePermissions.IsAllowed(UserRole.Manager, Permission.ManageMasterData));
        Assert.True(RolePermissions.IsAllowed(UserRole.Owner, Permission.ManageMasterData));
    }

    [Fact]
    public void AnythingLinkedCannotBeRemoved()
    {
        MasterRecord Record(int linked, int secondary) =>
            new(MasterKind.Brands, 1, "Acme", "ACM", "", "", "", "", null, "", false, true, 0, linked, secondary);

        Assert.True(Record(0, 0).CanRemove);
        Assert.False(Record(3, 0).CanRemove);
        Assert.False(Record(0, 1).CanRemove);
    }

    [Theory]
    [InlineData("Nike", "Nike", false)]
    [InlineData("Nike", "  Nike  ", false)]
    [InlineData("Nike", "Nike  Air", true)]
    [InlineData("Nike", "NIKE", true)]
    [InlineData("Dark  Blue", "Dark Blue", false)]
    public void OnlyAChangedNameCountsAsARename(string original, string draft, bool expected) =>
        Assert.Equal(expected, MasterDataRules.IsRename(original, draft));
}
