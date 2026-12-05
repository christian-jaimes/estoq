namespace Estoq.Core.MasterData;

/// <summary>
/// One master data record as the Master data page shows it. <see cref="Text1"/> to <see cref="Text4"/> follow <see cref="MasterFields.For"/>;
/// <see cref="LinkedCount"/> is how many products (types, brands, categories) or articles (colors, sizes) use it, and
/// <see cref="SecondaryCount"/> how many other master records do (sizes of a product type, product types defaulting to a category).
/// </summary>
public sealed record MasterRecord(
    MasterKind Kind,
    int Id,
    string Name,
    string Code,
    string Text1,
    string Text2,
    string Text3,
    string Text4,
    int? ParentId,
    string ParentName,
    bool Flag,
    bool IsActive,
    int SortOrder,
    int LinkedCount,
    int SecondaryCount)
{
    /// <summary>True when nothing uses the record, so it may be removed.</summary>
    public bool CanRemove => LinkedCount == 0 && SecondaryCount == 0;
}

public enum MasterStatus
{
    All,
    Active,
    Inactive,
}

public enum MasterSort
{
    Name,
    Linked,
    Status,

    /// <summary>Sizes only: by product type, then the order the user arranged.</summary>
    Order,
}

/// <summary>What the table shows: the kind, a text search, the status, the sort and, for sizes, the product types ticked in the filter.</summary>
public sealed record MasterQuery(
    MasterKind Kind,
    string Search = "",
    MasterStatus Status = MasterStatus.All,
    MasterSort Sort = MasterSort.Name,
    bool Descending = false,
    IReadOnlyList<int>? ParentIds = null);

/// <summary>How many products and articles (variants) show a record's name, counted from the database when a rename is about to be saved.</summary>
public sealed record MasterRenameImpact(int Products, int Articles)
{
    public bool IsEmpty => Products == 0 && Articles == 0;
}

/// <summary>A choice in the parent list of the edit pop-up and the filter (a product type for a size, a category for a product type).</summary>
public sealed record MasterChoice(int Id, string Name);

/// <summary>The outcome of a save: the error (or none) and the record's identifier.</summary>
public sealed record MasterSaveResult(MasterError Error, int Id)
{
    public bool IsOk => Error == MasterError.None;
}
