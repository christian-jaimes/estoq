using Estoq.Core.Movements;
using Estoq.Core.Sales;
using Xunit;

namespace Estoq.Core.Tests;

public class MovementsHistoryTests
{
    private static MovementRecord Move(
        string id,
        DateTime at,
        MovementKind kind = MovementKind.Sale,
        int quantity = -1,
        string product = "Dress Shirt",
        string receipt = "",
        string staff = "",
        string description = "") =>
        new(id, at, kind, "ART-1", product, "SKU-1", "M", "Olive", "#808000", quantity, 10m, 6m, receipt, description, staff, "STORE");

    private static MovementRecord[] Sample() =>
    [
        Move("MOV-1", new DateTime(2026, 11, 20, 9, 0, 0), MovementKind.Added, 20),
        Move("MOV-2", new DateTime(2026, 11, 25, 10, 0, 0), MovementKind.Sale, -2, receipt: "000125", staff: "Maria P."),
        Move("MOV-3", new DateTime(2026, 11, 25, 11, 0, 0), MovementKind.Return, 1, product: "Hoodie", receipt: "000125", description: "Wrong size - customer"),
        Move("MOV-4", new DateTime(2026, 11, 27, 8, 0, 0), MovementKind.Damaged, -3, description: "Torn seam"),
    ];

    private static string Ids(IEnumerable<MovementRecord> movements) => string.Join(",", movements.Select(movement => movement.Id));

    [Fact]
    public void CodesRoundTripAndUnknownCodesAreRejected()
    {
        foreach (var kind in Enum.GetValues<MovementKind>())
        {
            Assert.True(MovementKinds.TryParse(MovementKinds.Code(kind), out var parsed));
            Assert.Equal(kind, parsed);
        }

        Assert.True(MovementKinds.TryParse(" SALE ", out var sale));
        Assert.Equal(MovementKind.Sale, sale);
        Assert.False(MovementKinds.TryParse("teleport", out _));
        Assert.False(MovementKinds.TryParse(null, out _));
    }

    [Fact]
    public void DefaultsToNewestFirst()
    {
        Assert.Equal("MOV-4,MOV-3,MOV-2,MOV-1", Ids(MovementsHistory.Apply(Sample(), new MovementFilter())));
    }

    [Fact]
    public void KindsMatchAnyTickedValue()
    {
        var filter = new MovementFilter(Kinds: [MovementKind.Added, MovementKind.Damaged]);
        Assert.Equal("MOV-4,MOV-1", Ids(MovementsHistory.Apply(Sample(), filter)));
    }

    [Fact]
    public void DateRangeIncludesBothEnds()
    {
        var range = DateRange.Create(new DateOnly(2026, 11, 25), new DateOnly(2026, 11, 27));
        Assert.Equal("MOV-4,MOV-3,MOV-2", Ids(MovementsHistory.Apply(Sample(), new MovementFilter(Dates: range))));
    }

    [Fact]
    public void StaffFilterIgnoresCase()
    {
        Assert.Equal("MOV-2", Ids(MovementsHistory.Apply(Sample(), new MovementFilter(StaffNames: ["maria p."]))));
    }

    [Fact]
    public void TextFindsProductReceiptAndDescription()
    {
        Assert.Equal("MOV-3", Ids(MovementsHistory.Apply(Sample(), new MovementFilter(Text: "hoodie"))));
        Assert.Equal("MOV-3,MOV-2", Ids(MovementsHistory.Apply(Sample(), new MovementFilter(Text: "000125"))));
        Assert.Equal("MOV-4", Ids(MovementsHistory.Apply(Sample(), new MovementFilter(Text: " seam "))));
    }

    [Fact]
    public void FiltersCombine()
    {
        var filter = new MovementFilter(Text: "000125", Kinds: [MovementKind.Return]);
        Assert.Equal("MOV-3", Ids(MovementsHistory.Apply(Sample(), filter)));
    }

    [Fact]
    public void SummaryCountsUnitsInAndOut()
    {
        var summary = MovementSummary.Of(Sample());
        Assert.Equal(4, summary.Movements);
        Assert.Equal(21, summary.UnitsIn);
        Assert.Equal(5, summary.UnitsOut);
        Assert.Equal(16, summary.Net);
        Assert.Equal(new MovementSummary(0, 0, 0, 0), MovementSummary.Of([]));
    }

    [Fact]
    public void SortByQuantityBreaksTiesNewestFirst()
    {
        var list = new[]
        {
            Move("MOV-1", new DateTime(2026, 11, 1), quantity: -2),
            Move("MOV-2", new DateTime(2026, 11, 2), quantity: -2),
            Move("MOV-3", new DateTime(2026, 11, 3), quantity: 5),
        };
        Assert.Equal("MOV-2,MOV-1,MOV-3", Ids(MovementsHistory.Sort(list, MovementSort.Quantity, descending: false)));
        Assert.Equal("MOV-3,MOV-2,MOV-1", Ids(MovementsHistory.Sort(list, MovementSort.Quantity, descending: true)));
    }

    [Fact]
    public void SortByDateAscendingOldestFirst()
    {
        Assert.Equal("MOV-1,MOV-2,MOV-3,MOV-4", Ids(MovementsHistory.Sort(Sample(), MovementSort.Date, descending: false)));
    }

    [Fact]
    public void SortByTypeUsesTheShownWords()
    {
        var words = (Func<MovementKind, string>)(kind => kind == MovementKind.Sale ? "A" : "B");
        var sorted = MovementsHistory.Sort(Sample(), MovementSort.Type, descending: false, words);
        Assert.Equal("MOV-2", sorted[0].Id);
    }

    [Fact]
    public void ValueAndCostAreSignedLikeQuantity()
    {
        var outgoing = Move("MOV-9", DateTime.Today, quantity: -3);
        Assert.Equal(-30m, outgoing.Value);
        Assert.Equal(-18m, outgoing.Cost);
    }

    [Theory]
    [InlineData(3, 25, 25)]
    [InlineData(25, 25, 50)]
    [InlineData(74, 25, 75)]
    [InlineData(75, 25, 100)]
    public void RowsToRevealGrowsInWholeBatches(int index, int shown, int expected)
    {
        Assert.Equal(expected, MovementsHistory.RowsToReveal(index, shown, 25));
    }
}
