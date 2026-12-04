using Estoq.UseCases.Security;
using Estoq.Core.Roles;
using Estoq.Core.Dashboard;
using Microsoft.EntityFrameworkCore;

namespace Estoq.App.Services;

internal sealed class DbDashboardService(IAppDatabase database, IActorProvider actors) : IDashboardService
{
    public IReadOnlyList<DashboardLine> LoadLines()
    {
        using var context = database.Open();
        var actor = actors.Current;
        var scope = ActionGuard.ReadScope(actor, Permission.DashboardFigures);
        var showCosts = ActionGuard.CanSeeCosts(actor);
        var actorId = actor.UserId;
        var rows = (from m in context.StockMovements.AsNoTracking()
                    where m.MovementType == "sale" || m.MovementType == "return"
                    join v in context.ProductVariants.AsNoTracking() on m.VariantId equals v.VariantId
                    join p in context.Products.AsNoTracking() on v.ProductId equals p.ProductId
                    join b in context.Brands.AsNoTracking() on p.BrandId equals b.BrandId
                    join t in context.ProductTypes.AsNoTracking() on p.ProductTypeId equals t.ProductTypeId
                    join sale in context.Sales.AsNoTracking() on m.SaleId equals sale.SaleId into sales
                    from sale in sales.DefaultIfEmpty()
                    join u in context.Users.AsNoTracking() on m.UserId equals u.UserId
                    where scope == Access.Yes || (scope == Access.Own && u.UserId == actorId)
                    orderby m.CreatedAt, m.MovementId
                    select new
                    {
                        m.MovementId,
                        m.MovementType,
                        m.CreatedAt,
                        m.ChangeQuantity,
                        m.SellingPrice,
                        m.CostPrice,
                        Brand = b.BrandName,
                        Type = t.TypeName,
                        Receipt = sale == null ? null : sale.ReceiptNumber,
                        Staff = u.FullName,
                    }).ToList();
        return [.. rows.Select(row => new DashboardLine(
            row.Receipt is { Length: > 0 } receipt ? receipt : CatalogQueries.Text((int)row.MovementId),
            AppDatabase.Local(row.CreatedAt),
            row.Brand,
            row.Type,
            row.Staff,
            Math.Abs(row.ChangeQuantity),
            CatalogQueries.Money(row.SellingPrice),
            showCosts ? CatalogQueries.Money(row.CostPrice) : 0m,
            row.MovementType == "return"))];
    }

    public IReadOnlyList<StockOnHand> LoadStock()
    {
        using var context = database.Open();
        return [.. CatalogQueries.Variants(context)
            .Where(row => row.Variant.IsActive)
            .Select(row => new { row.Variant.VariantId, row.Product.ProductName, row.Variant.Sku, row.Variant.OnHandQuantity })
            .AsEnumerable()
            .Select(row => new StockOnHand(CatalogQueries.Text(row.VariantId), row.ProductName, row.Sku, Math.Max(0, row.OnHandQuantity)))];
    }
}
