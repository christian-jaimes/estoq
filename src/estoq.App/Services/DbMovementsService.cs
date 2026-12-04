using Estoq.UseCases.Security;
using Estoq.Core.Movements;
using Estoq.Core.Products;
using Microsoft.EntityFrameworkCore;

namespace Estoq.App.Services;

public sealed class DbMovementsService(ISettingsService settings, IAppDatabase database, IActorProvider actors) : IMovementsService
{
    public string BaseCurrency => settings.GetStore().BaseCurrency;

    public IReadOnlyList<MovementRecord> GetMovements()
    {
        using var context = database.Open();
        var showCosts = ActionGuard.CanSeeCosts(actors.Current);
        var rows = (from m in context.StockMovements.AsNoTracking()
                    join v in context.ProductVariants.AsNoTracking() on m.VariantId equals v.VariantId
                    join p in context.Products.AsNoTracking() on v.ProductId equals p.ProductId
                    join b in context.Brands.AsNoTracking() on p.BrandId equals b.BrandId
                    join t in context.ProductTypes.AsNoTracking() on p.ProductTypeId equals t.ProductTypeId
                    join s in context.Sizes.AsNoTracking() on v.SizeId equals s.SizeId into sizes
                    from s in sizes.DefaultIfEmpty()
                    join k in context.Colors.AsNoTracking() on v.ColorId equals k.ColorId into colours
                    from k in colours.DefaultIfEmpty()
                    join sale in context.Sales.AsNoTracking() on m.SaleId equals sale.SaleId into sales
                    from sale in sales.DefaultIfEmpty()
                    join u in context.Users.AsNoTracking() on m.UserId equals u.UserId
                    join l in context.Locations.AsNoTracking() on m.LocationId equals l.LocationId into locations
                    from l in locations.DefaultIfEmpty()
                    orderby m.CreatedAt, m.MovementId
                    select new
                    {
                        m,
                        v.Sku,
                        p.ProductName,
                        p.ModelLabel,
                        Brand = b.BrandName,
                        Type = t.TypeName,
                        Size = s == null ? null : s.SizeName,
                        Colour = k == null ? null : k.ColorName,
                        Hex = k == null ? null : k.HexCode,
                        Receipt = sale == null ? null : sale.ReceiptNumber,
                        Staff = u.FullName,
                        Location = l == null ? null : l.LocationCode,
                    }).ToList();

        var result = new List<MovementRecord>(rows.Count);
        foreach (var row in rows)
        {
            if (!MovementKinds.TryParse(row.m.MovementType, out var kind))
            {
                continue;
            }

            var name = ProductNaming.GenerateName(row.Brand, row.Type, row.ModelLabel);
            result.Add(new MovementRecord(
                CatalogQueries.Text((int)row.m.MovementId),
                AppDatabase.Local(row.m.CreatedAt),
                kind,
                CatalogQueries.Text(row.m.VariantId),
                name.Length > 0 ? name : row.ProductName,
                row.Sku,
                row.Size,
                row.Colour,
                row.Hex ?? string.Empty,
                row.m.ChangeQuantity,
                CatalogQueries.Money(row.m.SellingPrice),
                showCosts ? CatalogQueries.Money(row.m.CostPrice) : 0m,
                row.Receipt ?? string.Empty,
                row.m.MovementDescription ?? string.Empty,
                row.Staff,
                row.Location ?? string.Empty));
        }

        return result;
    }

    public IReadOnlyList<string> GetStaffNames()
    {
        using var context = database.Open();
        return [.. context.Users.AsNoTracking()
            .Where(user => context.StockMovements.Any(m => m.UserId == user.UserId))
            .Select(user => user.FullName)
            .AsEnumerable()
            .Order(StringComparer.CurrentCultureIgnoreCase)];
    }
}
