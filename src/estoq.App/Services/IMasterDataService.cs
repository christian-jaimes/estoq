using Estoq.Core.MasterData;

namespace Estoq.App.Services;

/// <summary>One page of master data rows: whether another page follows.</summary>
public sealed record MasterPage(IReadOnlyList<MasterRecord> Rows, bool HasMore);

/// <summary>
/// Product types, brands, categories, colors and sizes for the Master data page (docs/features/master-data.md), read and written in SQL.
/// Managers and owners only: every call checks <c>ManageMasterData</c>, and every write is audited. A change refreshes the lists the
/// Add product form uses.
/// </summary>
public interface IMasterDataService
{
    /// <summary>Raised after a record was added, changed, removed or moved.</summary>
    event EventHandler? Changed;

    /// <summary>One page of the table the query describes.</summary>
    MasterPage GetPage(MasterQuery query, int skip, int size);

    /// <summary>How many records the query matches.</summary>
    int Count(MasterQuery query);

    /// <summary>The number of active records of each kind, for the bands.</summary>
    IReadOnlyDictionary<MasterKind, int> ActiveCounts();

    /// <summary>The parents a record can pick (product types for sizes, categories for product types); <paramref name="includeId"/> keeps a switched-off parent in the list.</summary>
    IReadOnlyList<MasterChoice> Parents(MasterKind kind, int? includeId = null);

    /// <summary>Every product type, for the sizes table's product type filter.</summary>
    IReadOnlyList<MasterChoice> ProductTypeChoices();

    /// <summary>One record with its counts, or null when it no longer exists.</summary>
    MasterRecord? Get(MasterKind kind, int id);

    /// <summary>How many products and articles show the record's name, read from the database (for the rename confirmation).</summary>
    MasterRenameImpact RenameImpact(MasterKind kind, int id);

    /// <summary>Adds or updates a record. Returns the error (name or code taken, invalid value) instead of throwing for what the person typed.</summary>
    MasterSaveResult Save(MasterDraft draft);

    /// <summary>Removes a record nothing uses; <see cref="MasterError.InUse"/> when something does.</summary>
    MasterError Remove(MasterKind kind, int id);

    /// <summary>Moves a size one place up (-1) or down (+1) within its product type.</summary>
    bool MoveSize(int sizeId, int direction);
}
