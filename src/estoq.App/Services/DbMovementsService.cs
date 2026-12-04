using System.Globalization;
using Estoq.UseCases.Security;
using Estoq.Core.Movements;
using Estoq.Core.Products;
using Estoq.Infrastructure.Persistence;

namespace Estoq.App.Services;

public sealed class DbMovementsService(ISettingsService settings, IAppDatabase database, IActorProvider actors) : IMovementsService
{
    private const int ExportBatch = 500;

    public string BaseCurrency => settings.GetStore().BaseCurrency;

    public PageResult<MovementRecord> GetPage(MovementQuery query, PageCursor? after, int offset, int size)
    {
        using var context = database.Open();
        var page = MovementQueries.Page(context, query, after, offset, size);
        var showCosts = ActionGuard.CanSeeCosts(actors.Current);
        return new PageResult<MovementRecord>([.. page.Rows.Select(line => Record(line, showCosts))], page.HasMore, page.Next);
    }

    public MovementFigures GetFigures(MovementFilter filter)
    {
        using var context = database.Open();
        return new MovementFigures(MovementQueries.Summary(context, filter), MovementQueries.Count(context, filter));
    }

    public IEnumerable<MovementRecord> Export(MovementQuery query)
    {
        using var context = database.Open();
        var showCosts = ActionGuard.CanSeeCosts(actors.Current);
        foreach (var line in MovementQueries.Batches(context, query, ExportBatch))
        {
            yield return Record(line, showCosts);
        }
    }

    public int? PositionOf(MovementFilter filter, string movementId)
    {
        if (!long.TryParse(movementId, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        {
            return null;
        }

        using var context = database.Open();
        return MovementQueries.PositionOf(context, filter, id);
    }

    public IReadOnlyList<string> GetStaffNames()
    {
        using var context = database.Open();
        return MovementQueries.StaffNames(context);
    }

    private static MovementRecord Record(MovementLine row, bool showCosts)
    {
        // A row of an unknown type is never read (the query leaves it out), so the parse cannot fail.
        MovementKinds.TryParse(row.Movement.MovementType, out var kind);
        var name = ProductNaming.GenerateName(row.Brand, row.Type, row.ModelLabel);
        return new MovementRecord(
            CatalogQueries.Text((int)row.Movement.MovementId),
            AppDatabase.Local(row.Movement.CreatedAt),
            kind,
            CatalogQueries.Text(row.Movement.VariantId),
            name.Length > 0 ? name : row.ProductName,
            row.Sku,
            row.Size,
            row.Colour,
            row.Hex ?? string.Empty,
            row.Movement.ChangeQuantity,
            CatalogQueries.Money(row.Movement.SellingPrice),
            showCosts ? CatalogQueries.Money(row.Movement.CostPrice) : 0m,
            row.Receipt ?? string.Empty,
            row.Movement.MovementDescription ?? string.Empty,
            row.Staff,
            row.Location ?? string.Empty);
    }
}
