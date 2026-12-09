namespace Estoq.Core.Catalog;

public enum CatalogActionKind
{
    Create,
    Update,
    Delete,
}

/// <summary>One step of a catalog sync. For an update, the flags say what changed so only that is sent.</summary>
public sealed record CatalogAction(CatalogActionKind Kind, CatalogEntry? Entry, CatalogRemote? Remote, bool Rename = false, bool Move = false, bool Content = false);

/// <summary>The steps that bring Drive in line with the wanted catalog: parents are created before their children, deletions come last.</summary>
public sealed record CatalogPlan(IReadOnlyList<CatalogAction> Actions)
{
    public int Created => Actions.Count(a => a.Kind == CatalogActionKind.Create);

    public int Updated => Actions.Count(a => a.Kind == CatalogActionKind.Update);

    public int Deleted => Actions.Count(a => a.Kind == CatalogActionKind.Delete);

    public bool IsEmpty => Actions.Count == 0;
}

/// <summary>
/// Compares what the catalog should hold with what is on Drive, by stable key, so the sync updates instead of rebuilding and every folder keeps
/// its id (a link the owner shared keeps working). Pure.
/// </summary>
public static class CatalogPlanner
{
    public static CatalogPlan Plan(IReadOnlyList<CatalogEntry> wanted, IReadOnlyList<CatalogRemote> remote)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        ArgumentNullException.ThrowIfNull(remote);

        // The first item with a key is the one kept; any other with the same key (left by an interrupted run) is deleted.
        var byKey = new Dictionary<string, CatalogRemote>(StringComparer.Ordinal);
        var duplicates = new List<CatalogRemote>();
        foreach (var item in remote.OrderBy(r => r.Id, StringComparer.Ordinal))
        {
            if (!byKey.TryAdd(item.Key, item))
            {
                duplicates.Add(item);
            }
        }

        var keyOfId = remote.ToDictionary(r => r.Id, r => r.Key, StringComparer.Ordinal);
        var wantedKeys = wanted.Select(e => e.Node.Key).ToHashSet(StringComparer.Ordinal);
        var actions = new List<CatalogAction>();

        foreach (var entry in wanted)
        {
            var node = entry.Node;
            if (!byKey.TryGetValue(node.Key, out var existing))
            {
                actions.Add(new CatalogAction(CatalogActionKind.Create, entry, null));
                continue;
            }

            var rename = !string.Equals(existing.Name, node.Name, StringComparison.Ordinal);
            var move = node.ParentKey is not null && !(existing.ParentId is not null && keyOfId.TryGetValue(existing.ParentId, out var parentKey) && parentKey == node.ParentKey);
            var content = !node.IsFolder && !string.Equals(existing.Fingerprint, node.Fingerprint, StringComparison.Ordinal);
            if (rename || move || content)
            {
                actions.Add(new CatalogAction(CatalogActionKind.Update, entry, existing, rename, move, content));
            }
        }

        // Delete what is no longer wanted. A folder takes its contents with it, so only the top of each removed branch is deleted.
        var doomed = remote.Where(r => !wantedKeys.Contains(r.Key) || duplicates.Contains(r)).ToList();
        var doomedIds = doomed.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var item in doomed.Where(r => r.ParentId is null || !doomedIds.Contains(r.ParentId)))
        {
            actions.Add(new CatalogAction(CatalogActionKind.Delete, null, item));
        }

        return new CatalogPlan(actions);
    }
}
