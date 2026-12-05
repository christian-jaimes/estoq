namespace Estoq.Core.MasterData;

/// <summary>
/// What the edit pop-up hands over on Save: one master data record, new (<see cref="Id"/> 0) or existing.
/// The meaning of <see cref="Text1"/> to <see cref="Text4"/> depends on <see cref="Kind"/> (see <see cref="MasterFields.For"/>).
/// </summary>
public sealed record MasterDraft(
    MasterKind Kind,
    int Id,
    string Name,
    string Code,
    string Text1,
    string Text2,
    string Text3,
    string Text4,
    int? ParentId,
    bool Flag,
    bool IsActive)
{
    public static MasterDraft Blank(MasterKind kind) => new(kind, 0, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, null, false, true);

    /// <summary>The draft that saves <paramref name="record"/> as it is (the edit pop-up starts from it, and switching a record on or off changes only <see cref="IsActive"/>).</summary>
    public static MasterDraft From(MasterRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return new MasterDraft(record.Kind, record.Id, record.Name, record.Code, record.Text1, record.Text2, record.Text3, record.Text4, record.ParentId, record.Flag, record.IsActive);
    }
}

/// <summary>Why a draft cannot be saved or a record cannot be removed.</summary>
public enum MasterError
{
    None,
    NameRequired,
    NameTooLong,
    CodeInvalid,
    HexInvalid,
    ParentRequired,
    WebsiteInvalid,
    NameTaken,
    CodeTaken,
    NotFound,

    /// <summary>Removal refused: products, variants, sizes or product types still use the record.</summary>
    InUse,
}
