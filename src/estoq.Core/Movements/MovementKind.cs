namespace Estoq.Core.Movements;

/// <summary>What happened to the stock (docs/features/movements.md). The stock movements table stores these as the codes of <see cref="MovementKinds.Code"/>.</summary>
public enum MovementKind
{
    /// <summary>Stock received or a product added (code "add").</summary>
    Added,

    /// <summary>Items sold (code "sale"). Exchanges log their new items the same way.</summary>
    Sale,

    /// <summary>Items given back by a customer (code "return").</summary>
    Return,

    /// <summary>The count on the shelf differed from the system (code "recount").</summary>
    Recount,

    /// <summary>Correction after a sale made without stock (code "correction").</summary>
    Correction,

    /// <summary>Damaged, unsellable stock (code "defect").</summary>
    Damaged,

    /// <summary>Lost or stolen stock (code "lost").</summary>
    Lost,

    /// <summary>Stock that turned up again (code "found").</summary>
    Found,
}

/// <summary>Maps the movement type codes of the stock movements table to <see cref="MovementKind"/> and groups them for the page.</summary>
public static class MovementKinds
{
    public static string Code(MovementKind kind) => kind switch
    {
        MovementKind.Added => "add",
        MovementKind.Sale => "sale",
        MovementKind.Return => "return",
        MovementKind.Recount => "recount",
        MovementKind.Correction => "correction",
        MovementKind.Damaged => "defect",
        MovementKind.Lost => "lost",
        MovementKind.Found => "found",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>The kind of a stored code, or false for a code this version does not know (such a row is not listed).</summary>
    public static bool TryParse(string? code, out MovementKind kind)
    {
        var text = code?.Trim();
        foreach (var candidate in Enum.GetValues<MovementKind>())
        {
            if (string.Equals(Code(candidate), text, StringComparison.OrdinalIgnoreCase))
            {
                kind = candidate;
                return true;
            }
        }

        kind = default;
        return false;
    }

    /// <summary>True for the kinds that come from a stock adjustment (F3).</summary>
    public static bool IsAdjustment(MovementKind kind) =>
        kind is MovementKind.Recount or MovementKind.Correction or MovementKind.Damaged or MovementKind.Lost or MovementKind.Found;

    /// <summary>True for the kinds tied to a receipt: a sale, or a return of a sale.</summary>
    public static bool HasReceipt(MovementKind kind) => kind is MovementKind.Sale or MovementKind.Return;
}
