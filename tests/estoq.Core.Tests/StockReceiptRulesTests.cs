using Estoq.Core.Products;
using Xunit;

namespace Estoq.Core.Tests;

public class StockReceiptRulesTests
{
    [Theory]
    [InlineData(3, 3, 0)]
    [InlineData(3, 4, 1)]
    [InlineData(0, 12, 12)]
    public void TotalAtOrAboveStockIsTheUnitsReceived(int onHand, int entered, int expected) =>
        Assert.Equal(expected, StockReceiptRules.Received(onHand, entered));

    [Theory]
    [InlineData(3, 2)]
    [InlineData(1, 0)]
    public void TotalBelowStockIsNotAccepted(int onHand, int entered) =>
        Assert.Null(StockReceiptRules.Received(onHand, entered));
}
