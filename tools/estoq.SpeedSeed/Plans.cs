using System.Data.Common;
using Estoq.App.Services;
using Estoq.Core.Movements;
using Estoq.Core.Sales;
using Estoq.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Estoq.SpeedSeed;

/// <summary>Prints EXPLAIN QUERY PLAN for the SQL a query really sends.</summary>
internal static class Plans
{
    private sealed class Explain : DbCommandInterceptor
    {
        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            using var plan = command.Connection!.CreateCommand();
            plan.CommandText = "EXPLAIN QUERY PLAN " + command.CommandText;
            foreach (DbParameter p in command.Parameters)
            {
                var copy = plan.CreateParameter();
                copy.ParameterName = p.ParameterName;
                copy.Value = p.Value;
                plan.Parameters.Add(copy);
            }

            using var reader = plan.ExecuteReader();
            Console.WriteLine("   SQL: " + command.CommandText.Replace("\n", " ").Replace("\r", "")[..Math.Min(command.CommandText.Length, 400)] + "...");
            while (reader.Read())
            {
                Console.WriteLine("   | " + reader.GetString(3));
            }

            return result;
        }
    }

    public static void Run(string path, string key, string which)
    {
        SQLitePCL.Batteries_V2.Init();
        var options = new DbContextOptionsBuilder<EstoqDbContext>()
            .UseSqlite(EstoqDatabase.ConnectionString(path, key, pooling: false))
            .AddInterceptors(new Explain())
            .Options;
        using var c = new EstoqDbContext(options);
        void Show(string name, Func<object?> run) { Console.WriteLine("== " + name); run(); }
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (which.Contains("inv"))
        {
            Show("inventory variants", () => CatalogQueries.Variants(c).Where(row => row.Variant.IsActive && c.StockMovements.Any(m => m.VariantId == row.Variant.VariantId)).OrderBy(row => row.Product.ProductId).ThenBy(row => row.Variant.VariantId).ToList().Count);
        }

        if (which.Contains("mov"))
        {
            Show("movements first page", () => MovementQueries.Page(c, new MovementQuery(new MovementFilter()), null, 0, 100).Rows.Count);
            Show("movements summary", () => MovementQueries.Summary(c, new MovementFilter()));
            Show("movements count", () => MovementQueries.Count(c, new MovementFilter()));
            Show("movements type filter", () => MovementQueries.Page(c, new MovementQuery(new MovementFilter(Kinds: [MovementKind.Lost])), null, 0, 100).Rows.Count);
        }

        if (which.Contains("sales"))
        {
            var all = new SalesQuery(new SalesFilter());
            Show("sales summary", () => SalesQueries.Summary(c, all));
            Show("sales count", () => SalesQueries.Count(c, all));
            Show("sales text receipt", () => SalesQueries.Page(c, new SalesQuery(new SalesFilter(Text: "S-25")), null, 0, 100).Rows.Count);
            Show("sales sort items", () => SalesQueries.Page(c, new SalesQuery(new SalesFilter(), SalesSort.Items), null, 0, 100).Rows.Count);
            Show("sales method", () => SalesQueries.Count(c, new SalesQuery(new SalesFilter(Methods: [PaymentMethod.Zelle]))));
        }
    }
}
