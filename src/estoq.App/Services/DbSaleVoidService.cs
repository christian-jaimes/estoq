using Estoq.UseCases.Security;
using Estoq.Infrastructure.Sales;

namespace Estoq.App.Services;

/// <summary>Voids a sale on the signed-in person's behalf. Cashiers need a manager's or owner's six-digit code (docs/features/returns-and-voids.md).</summary>
public interface ISaleVoidService
{
    VoidError Void(string receiptNumber, string reason, string? approvalCode);

    /// <summary>How long the signed-in person must wait before typing another approval code, or null when entry is open.</summary>
    TimeSpan? LockoutRemaining();
}

public sealed class DbSaleVoidService(
    IAppDatabase database, ActionGuard guard, IActorProvider actors, IStoreSettingsTable store) : ISaleVoidService
{
    public TimeSpan? LockoutRemaining() => guard.LockoutRemaining(actors.Current);

    public VoidError Void(string receiptNumber, string reason, string? approvalCode)
    {
        using var context = database.Open();
        return SaleVoider.Void(
            context, guard, actors.Current, ISaleLedger.Normalize(receiptNumber), reason, approvalCode, DateTime.Now,
            CatalogQueries.DefaultLocationId(context, store));
    }
}
