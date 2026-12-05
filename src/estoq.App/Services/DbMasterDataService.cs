using Estoq.Core.MasterData;
using Estoq.Core.Roles;
using Estoq.Infrastructure.MasterData;
using Estoq.UseCases.Security;

namespace Estoq.App.Services;

public sealed class DbMasterDataService(IAppDatabase database, ActionGuard guard, IActorProvider actors, ICatalogService catalog) : IMasterDataService
{
    public event EventHandler? Changed;

    private Actor Actor => actors.Current;

    private void Require() => guard.Require(Actor, Permission.ManageMasterData);

    public MasterPage GetPage(MasterQuery query, int skip, int size)
    {
        Require();
        using var context = database.Open();
        var (rows, hasMore) = MasterDataStore.Page(context, query, skip, size);
        return new MasterPage(rows, hasMore);
    }

    public int Count(MasterQuery query)
    {
        Require();
        using var context = database.Open();
        return MasterDataStore.Count(context, query);
    }

    public IReadOnlyDictionary<MasterKind, int> ActiveCounts()
    {
        Require();
        using var context = database.Open();
        return MasterDataStore.ActiveCounts(context);
    }

    public IReadOnlyList<MasterChoice> Parents(MasterKind kind, int? includeId = null)
    {
        Require();
        using var context = database.Open();
        return MasterDataStore.Parents(context, kind, includeId);
    }

    public IReadOnlyList<MasterChoice> ProductTypeChoices()
    {
        Require();
        using var context = database.Open();
        return MasterDataStore.ProductTypeChoices(context);
    }

    public MasterRecord? Get(MasterKind kind, int id)
    {
        Require();
        using var context = database.Open();
        return MasterDataStore.Get(context, kind, id);
    }

    public MasterRenameImpact RenameImpact(MasterKind kind, int id)
    {
        Require();
        using var context = database.Open();
        return MasterDataStore.RenameImpact(context, kind, id);
    }

    public MasterSaveResult Save(MasterDraft draft)
    {
        Require();
        using var context = database.Open();
        var result = MasterDataStore.Save(context, draft, Actor.UserId, DateTime.UtcNow);
        if (result.IsOk)
        {
            Written();
        }

        return result;
    }

    public MasterError Remove(MasterKind kind, int id)
    {
        Require();
        using var context = database.Open();
        var error = MasterDataStore.Remove(context, kind, id, Actor.UserId, DateTime.UtcNow);
        if (error == MasterError.None)
        {
            Written();
        }

        return error;
    }

    public bool MoveSize(int sizeId, int direction)
    {
        Require();
        using var context = database.Open();
        var moved = MasterDataStore.MoveSize(context, sizeId, direction, Actor.UserId, DateTime.UtcNow);
        if (moved)
        {
            Written();
        }

        return moved;
    }

    /// <summary>The Add product form and Inventory read these lists from memory, so they are read again after every write.</summary>
    private void Written()
    {
        catalog.Refresh();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
