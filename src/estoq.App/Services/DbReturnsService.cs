using Estoq.UseCases.Security;
using Estoq.Core.Roles;
using Estoq.Core.Returns;
using Estoq.Core.Sales;
using Estoq.Infrastructure.Persistence;
using Estoq.Infrastructure.Sales;
using Microsoft.EntityFrameworkCore;

namespace Estoq.App.Services;

/// <summary>Refunds and exchanges: one transaction writes the return, counts the returned units against the sale and books the stock.</summary>
public sealed class DbReturnsService(
    ISaleHistory history,
    INotificationService notifications,
    ISessionService session,
    ISettingsService settings,
    IStoreSettingsTable store,
    IAppDatabase database,
    ActionGuard guard,
    IActorProvider actors) : IReturnsService
{
    public int? ReturnWindowDays => int.TryParse(store.Value(StoreKeys.ReturnWindowDays), out var days) && days > 0 ? days : null;

    public SettledSale? FindSale(string receiptNumber) => history.Find(receiptNumber);

    public IReadOnlyList<SettledSale> SearchSales(string text, int max) => history.Search(text, max);

    public Estoq.App.Services.ReturnReceipt Save(ReturnRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        guard.Require(actors.Current, Permission.ReturnOrExchange);
        var staffId = session.CurrentUser?.StaffId ?? 0;
        var profile = settings.GetStore();

        using var context = database.Open();
        int? saleId = null;
        if (request.SaleNumber is { } receipt)
        {
            var key = ISaleLedger.Normalize(receipt);
            saleId = context.Sales.AsNoTracking().Where(s => s.ReceiptNumber == key).Select(s => (int?)s.SaleId).FirstOrDefault()
                ?? throw new InvalidOperationException($"Sale {receipt} does not exist.");
        }

        var ids = request.Returned.Select(line => CatalogQueries.Id(line.VariantId))
            .Concat(request.NewItems.Select(line => CatalogQueries.Id(line.VariantId))).Distinct().ToList();
        var costs = context.ProductVariants.AsNoTracking().Where(v => ids.Contains(v.VariantId))
            .Join(context.Products.AsNoTracking(), v => v.ProductId, p => p.ProductId, (v, p) => new { v.VariantId, Cost = v.CostPrice ?? p.CostPrice })
            .ToDictionary(item => item.VariantId, item => item.Cost);
        long CostOf(string variantId) => costs.GetValueOrDefault(CatalogQueries.Id(variantId));

        // What the exchange items add to the original sale's totals.
        var added = request.NewItems.Count == 0
            ? new SaleTotals(0m, 0m, 0m, 0m)
            : SaleTotals.Calculate(request.NewItems.Sum(item => item.LineTotal), 0m, profile.TaxRate, profile.TaxMode);

        var saved = SaleWriter.Return(context, new NewReturn(
            saleId,
            staffId,
            DateTime.Now,
            request.Type.ToString().ToLowerInvariant(),
            Describe(request.Reason),
            request.Note.Length > 0 ? request.Note : null,
            Scaled.From(request.RefundBase),
            CatalogQueries.DefaultLocationId(context, store),
            [.. request.Returned.Select(line => new NewReturnLine(CatalogQueries.Id(line.VariantId), line.Quantity, Scaled.From(line.UnitPrice), CostOf(line.VariantId)))],
            [.. request.NewItems.Select(line => new NewSaleLine(CatalogQueries.Id(line.VariantId), line.Quantity, Scaled.From(line.UnitPrice), CostOf(line.VariantId)))],
            Scaled.From(added.Subtotal),
            Scaled.From(added.Tax),
            Scaled.From(added.Total),
            []));

        if (request.SaleNumber is null)
        {
            // A return without a receipt is allowed at the current price and flagged for the owner.
            notifications.Add(new AppNotification(
                string.Empty,
                NotificationKind.ReturnWithoutReceipt,
                [saved.ReturnNumber],
                [saved.ReturnNumber],
                DateTimeOffset.Now,
                false));
        }

        return new Estoq.App.Services.ReturnReceipt(saved.ReturnNumber, saved.FirstMovementId > 0 ? CatalogQueries.Text((int)saved.FirstMovementId) : string.Empty);
    }

    internal static string Describe(ReturnReason? reason) => reason switch
    {
        ReturnReason.ChangeOfMind => "Change of mind",
        ReturnReason.WrongSize => "Wrong size",
        ReturnReason.Defective => "Defective or damaged",
        ReturnReason.WrongItem => "Wrong item",
        ReturnReason.Other => "Other",
        _ => string.Empty,
    };
}
