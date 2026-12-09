using Estoq.Core.Catalog;

namespace Estoq.Infrastructure.Catalog;

/// <summary>New file content for an update or a create: bytes, their type and the fingerprint kept with the file so the next sync can tell it changed.</summary>
public sealed record CatalogContent(byte[] Bytes, string MimeType, string Fingerprint);

/// <summary>
/// The visible catalog folder on the owner's Google Drive. Every folder and file the app creates carries private properties (a stable key and a
/// fingerprint), so the sync can find its own items again without a local database and without touching anything else on the Drive.
/// </summary>
public interface ICatalogDriveStorage
{
    bool IsConnected { get; }

    /// <summary>True when the owner approved the catalog permission (the files estoq itself creates). Without it the catalog cannot be made.</summary>
    bool HasCatalogAccess { get; }

    /// <summary>Asks Google for the catalog permission in the browser (and replaces the stored sign-in).</summary>
    Task GrantCatalogAccessAsync(Action<Uri> openBrowser, CancellationToken cancellationToken);

    /// <summary>Every catalog folder and file that is not in the trash.</summary>
    Task<IReadOnlyList<CatalogRemote>> ListCatalogAsync(CancellationToken cancellationToken);

    /// <summary>Creates a folder; <paramref name="parentId"/> null puts it in My Drive. Returns its id.</summary>
    Task<string> CreateCatalogFolderAsync(string name, string? parentId, string key, CancellationToken cancellationToken);

    Task<string> CreateCatalogFileAsync(string name, string parentId, string key, CatalogContent content, CancellationToken cancellationToken);

    /// <summary>Renames, moves and/or replaces the content of an item, keeping its id. Null arguments are left as they are.</summary>
    Task UpdateCatalogItemAsync(string id, string? newName, string? addParentId, string? removeParentId, CatalogContent? content, CancellationToken cancellationToken);

    /// <summary>Deletes an item (a folder takes its contents with it).</summary>
    Task DeleteCatalogItemAsync(string id, CancellationToken cancellationToken);
}
