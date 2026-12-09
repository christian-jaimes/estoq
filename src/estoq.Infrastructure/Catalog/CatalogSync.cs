using Estoq.Core.Catalog;
using Estoq.Infrastructure.Backup;

namespace Estoq.Infrastructure.Catalog;

public static class CatalogErrors
{
    /// <summary>The catalog permission is missing or was refused; the owner must allow it again.</summary>
    public const string Access = "access";

    public const string Offline = "offline";

    public const string Failed = "failed";
}

/// <summary>What one catalog sync did.</summary>
public sealed record CatalogResult(int Created, int Updated, int Deleted, int Products, string Error)
{
    public bool Succeeded => Error.Length == 0;
}

/// <summary>
/// Brings the catalog folder on Google Drive in line with the products (docs/features/catalog.md): adds what is new, updates what changed and
/// removes what is gone, by stable key, so folder ids and any shared link survive. It never throws for Drive problems; they come back as an error code.
/// </summary>
public sealed class CatalogSync(ICatalogSource source, ICatalogDriveStorage drive, ICatalogRenderer renderer, Func<CatalogOptions> options)
{
    public async Task<CatalogResult> SyncAsync(CancellationToken cancellationToken, IProgress<double>? progress = null)
    {
        if (!drive.IsConnected || !drive.HasCatalogAccess)
        {
            return new CatalogResult(0, 0, 0, 0, CatalogErrors.Access);
        }

        try
        {
            var chosen = options();
            progress?.Report(0);
            var snapshot = await Task.Run(() => source.Load() with { Options = chosen }, cancellationToken);
            var wanted = CatalogLayout.Build(snapshot);
            progress?.Report(0.1);
            var remote = await drive.ListCatalogAsync(cancellationToken);
            var plan = CatalogPlanner.Plan(wanted, remote);

            // Key to Drive id, first item per key (the same one the planner keeps).
            var ids = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var item in remote.OrderBy(r => r.Id, StringComparer.Ordinal))
            {
                ids.TryAdd(item.Key, item.Id);
            }

            // Reading the products and listing Drive take the first fifth of the bar; the work itself fills the rest.
            progress?.Report(0.2);
            var done = 0;
            foreach (var action in plan.Actions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await ApplyAsync(action, snapshot, ids, cancellationToken);
                progress?.Report(0.2 + (0.8 * ++done / plan.Actions.Count));
            }

            progress?.Report(1);
            return new CatalogResult(plan.Created, plan.Updated, plan.Deleted, CatalogLayout.Visible(snapshot).Count, string.Empty);
        }
        catch (DriveAuthException)
        {
            return new CatalogResult(0, 0, 0, 0, CatalogErrors.Access);
        }
        catch (DriveUnavailableException)
        {
            return new CatalogResult(0, 0, 0, 0, CatalogErrors.Offline);
        }
        catch (Exception error) when (error is not OperationCanceledException and not OutOfMemoryException)
        {
            return new CatalogResult(0, 0, 0, 0, CatalogErrors.Failed);
        }
    }

    private async Task ApplyAsync(CatalogAction action, CatalogSnapshot snapshot, Dictionary<string, string> ids, CancellationToken cancellationToken)
    {
        if (action.Kind == CatalogActionKind.Delete)
        {
            await drive.DeleteCatalogItemAsync(action.Remote!.Id, cancellationToken);
            return;
        }

        var node = action.Entry!.Node;
        var parentId = node.ParentKey is null ? null : ids[node.ParentKey];
        if (action.Kind == CatalogActionKind.Create)
        {
            if (node.IsFolder)
            {
                ids[node.Key] = await drive.CreateCatalogFolderAsync(node.Name, parentId, node.Key, cancellationToken);
                return;
            }

            if (Render(action.Entry, snapshot) is { } content)
            {
                ids[node.Key] = await drive.CreateCatalogFileAsync(node.Name, parentId!, node.Key, content, cancellationToken);
            }

            return;
        }

        CatalogContent? update = null;
        if (action.Content && (update = Render(action.Entry, snapshot)) is null)
        {
            // The picture could not be read this time; the old file stays and the next sync tries again.
            return;
        }

        await drive.UpdateCatalogItemAsync(
            action.Remote!.Id,
            action.Rename ? node.Name : null,
            action.Move ? parentId : null,
            action.Move ? action.Remote.ParentId : null,
            update,
            cancellationToken);
    }

    // A damaged or missing picture is skipped (null) instead of failing the whole catalog.
    private CatalogContent? Render(CatalogEntry entry, CatalogSnapshot snapshot)
    {
        try
        {
            if (entry.Image is { } image)
            {
                var path = source.ResolveImage(image.RelativePath);
                return path is null ? null : new CatalogContent(renderer.RenderJpeg(path), "image/jpeg", entry.Node.Fingerprint);
            }

            var product = entry.Product!;
            var main = product.Images.Count > 0 ? source.ResolveImage(product.Images[0].RelativePath) : null;
            return new CatalogContent(renderer.RenderSheet(snapshot, product, main), "application/pdf", entry.Node.Fingerprint);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
