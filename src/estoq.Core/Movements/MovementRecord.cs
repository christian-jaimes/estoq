namespace Estoq.Core.Movements;

/// <summary>
/// One line of the stock movements table with the article it moved. <see cref="Quantity"/> is signed: units in are positive, units out negative.
/// Prices are the ones at the time of the movement. <see cref="Staff"/> is empty when the movement does not say who made it.
/// </summary>
public sealed record MovementRecord(
    string Id,
    DateTime At,
    MovementKind Kind,
    string ArticleId,
    string ProductName,
    string Sku,
    string? Size,
    string? Colour,
    string ColourHex,
    int Quantity,
    decimal UnitPrice,
    decimal UnitCost,
    string ReceiptNumber,
    string Description,
    string Staff,
    string Location)
{
    /// <summary>Selling value of the units moved, signed like <see cref="Quantity"/>.</summary>
    public decimal Value => Quantity * UnitPrice;

    /// <summary>Cost of the units moved, signed like <see cref="Quantity"/>.</summary>
    public decimal Cost => Quantity * UnitCost;
}
