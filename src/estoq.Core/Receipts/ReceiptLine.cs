namespace Estoq.Core.Receipts;

public enum ReceiptAlign
{
    Left,
    Center,
}

public enum ReceiptStyle
{
    Normal,
    Bold,

    /// <summary>Double width and height, bold. Holds half as many characters per line.</summary>
    Large,
}

public enum ReceiptLineKind
{
    Text,

    /// <summary>A Code 128 barcode of <see cref="ReceiptLine.Text"/>; the text preview leaves it out.</summary>
    Barcode,
}

/// <summary>
/// One printed line. Left lines are already padded to the width (two columns, rules); centered lines are not, so a printer
/// can use its own centering. <see cref="ReceiptStyle.Large"/> lines are composed for half the columns.
/// </summary>
public sealed record ReceiptLine(string Text, ReceiptAlign Align = ReceiptAlign.Left, ReceiptStyle Style = ReceiptStyle.Normal, ReceiptLineKind Kind = ReceiptLineKind.Text)
{
    public static ReceiptLine Blank { get; } = new(string.Empty);
}
