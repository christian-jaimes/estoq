using Estoq.UseCases.Security;
using Estoq.Core.Roles;
using Estoq.Core.Dashboard;
using Microsoft.EntityFrameworkCore;

namespace Estoq.App.Services;

internal sealed class DbDashboardService(IAppDatabase database, IActorProvider actors) : IDashboardService
{
    private static readonly TimeSpan CacheLife = TimeSpan.FromSeconds(60);

    private readonly object _gate = new();
    private (DatePeriod? Window, int Actor, Access Scope, long Version, DateTime At, IReadOnlyList<DashboardLine> Lines)? _cache;

    public IReadOnlyList<DashboardLine> LoadLines(DatePeriod? window = null)
    {
        using var context = database.Open();
        var actor = actors.Current;
        var scope = ActionGuard.ReadScope(actor, Permission.DashboardFigures);
        var showCosts = ActionGuard.CanSeeCosts(actor);
        var actorId = actor.UserId;

        // Every filter click on the dashboard asks again for the same period; the newest movement id says whether anything was recorded since.
        var version = context.StockMovements.AsNoTracking().Max(m => (long?)m.MovementId) ?? 0;
        lock (_gate)
        {
            if (_cache is { } hit && hit.Window == window && hit.Actor == actorId && hit.Scope == scope && hit.Version == version && DateTime.UtcNow - hit.At < CacheLife)
            {
                return hit.Lines;
            }
        }

        var movements = context.StockMovements.AsNoTracking().Where(m => m.MovementType == "sale" || m.MovementType == "return");
        if (window is { } days)
        {
            // Local days to the stored UTC range, so the index on created_at narrows the read.
            var from = DateTime.SpecifyKind(days.Start.ToDateTime(TimeOnly.MinValue), DateTimeKind.Local).ToUniversalTime();
            var until = DateTime.SpecifyKind(days.End.AddDays(1).ToDateTime(TimeOnly.MinValue), DateTimeKind.Local).ToUniversalTime();
            movements = movements.Where(m => m.CreatedAt >= from && m.CreatedAt < until);
        }

        if (scope == Access.Own)
        {
            movements = movements.Where(m => m.UserId == actorId);
        }

        // The movement rows come with only their receipt joined; brand, type and staff name are looked up in memory, which reads far faster than joining five tables per row.
        var rows = (from m in movements
                    join sale in context.Sales.AsNoTracking() on m.SaleId equals sale.SaleId into sales
                    from sale in sales.DefaultIfEmpty()
                    select new
                    {
                        m.MovementId,
                        m.MovementType,
                        m.CreatedAt,
                        m.ChangeQuantity,
                        m.SellingPrice,
                        m.CostPrice,
                        m.VariantId,
                        m.UserId,
                        Receipt = sale == null ? null : sale.ReceiptNumber,
                    }).ToList();
        var names = rows.Count == 0
            ? []
            : (from v in context.ProductVariants.AsNoTracking()
               join p in context.Products.AsNoTracking() on v.ProductId equals p.ProductId
               join b in context.Brands.AsNoTracking() on p.BrandId equals b.BrandId
               join t in context.ProductTypes.AsNoTracking() on p.ProductTypeId equals t.ProductTypeId
               select new { v.VariantId, Brand = b.BrandName, Type = t.TypeName }).ToDictionary(item => item.VariantId, item => (item.Brand, item.Type));
        var staff = context.Users.AsNoTracking().ToDictionary(u => u.UserId, u => u.FullName);
        IReadOnlyList<DashboardLine> lines = [.. rows.Select(row => new DashboardLine(
            row.Receipt is { Length: > 0 } receipt ? receipt : CatalogQueries.Text((int)row.MovementId),
            AppDatabase.Local(row.CreatedAt),
            names[row.VariantId].Brand,
            names[row.VariantId].Type,
            staff[row.UserId],
            Math.Abs(row.ChangeQuantity),
            CatalogQueries.Money(row.SellingPrice),
            showCosts ? CatalogQueries.Money(row.CostPrice) : 0m,
            row.MovementType == "return"))];
        lock (_gate)
        {
            _cache = (window, actorId, scope, version, DateTime.UtcNow, lines);
        }

        return lines;
    }

    public int CountLowStock(int threshold)
    {
        using var context = database.Open();
        return context.ProductVariants.AsNoTracking().Count(v => v.IsActive && v.OnHandQuantity > 0 && v.OnHandQuantity <= threshold);
    }
}
