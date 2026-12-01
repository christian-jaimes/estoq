namespace Estoq.Core.Receipts;

/// <summary>The paper of a thermal receipt printer. Both are laid out in monospace columns (docs/features/receipts.md).</summary>
public enum ReceiptWidth
{
    /// <summary>58 mm paper: 32 characters per line, 384 dots.</summary>
    Mm58,

    /// <summary>80 mm paper: 48 characters per line, 576 dots.</summary>
    Mm80,
}

public static class ReceiptWidths
{
    /// <summary>Characters per line in the printer's standard font (Font A).</summary>
    public static int Columns(this ReceiptWidth width) => width == ReceiptWidth.Mm58 ? 32 : 48;

    /// <summary>Printable dots across the paper, the limit for a raster logo.</summary>
    public static int Dots(this ReceiptWidth width) => width == ReceiptWidth.Mm58 ? 384 : 576;
}
