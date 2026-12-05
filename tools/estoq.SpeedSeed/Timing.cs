using System.Diagnostics;
using System.Globalization;
using Estoq.App.Services;
using Estoq.Core.MasterData;
using Estoq.Core.Movements;
using Estoq.Core.Products;
using Estoq.Core.Roles;
using Estoq.Core.Sales;
using Estoq.Infrastructure.Persistence;
using Estoq.UseCases.Security;
using Microsoft.EntityFrameworkCore;

namespace Estoq.SpeedSeed;

/// <summary>Runs the queries each screen runs, against the real database, and prints a timing table.</summary>
internal static class Timing
{
    private static readonly List<(string Name, double Cold, double Warm, string Note)> Results = [];

    public static void Run(string path, string key, string? only)
    {
        var db = new ToolDatabase(path, key);
        var owner = new ToolActor(new Actor(1, "Owner", UserRole.Owner));
        var inventory = new DbInventoryService(db, owner);
        var dashboard = new DbDashboardService(db, owner);
        var today = DateOnly.FromDateTime(DateTime.Now);
        var anyStore = new StoreStub();

        bool On(string name) => only is null || name.Contains(only, StringComparison.OrdinalIgnoreCase);

        // Warm the connection and the schema first so "cold" is the query, not the process start.
        using (var warm = db.Open()) { warm.Users.Count(); }

        if (On("search"))
        {
            Measure("Top-bar search: receipts", () => { using var c = db.Open(); return SalesQueries.FindReceipts(c, null, "4999", 5).Total; });
            Measure("Top-bar search: products (loads Inventory)", () => inventory.GetProducts().Where(p => Matches(p, ProductNaming.Key("polo"))).Count());
        }

        if (On("inventory"))
        {
            Measure("Inventory page load (GetProducts)", () => inventory.GetProducts().Count, 2);
            Measure("Inventory: one product's movements", () => inventory.GetMovements("100").Count);
        }

        if (On("sales"))
        {
            var all = new SalesQuery(new SalesFilter());
            Measure("Sales: first page (100)", () => { using var c = db.Open(); return SalesQueries.Page(c, all, null, 0, 100).Rows.Count; });
            Measure("Sales: KPI figures + count", () => { using var c = db.Open(); return (SalesQueries.Summary(c, all).TotalSales, SalesQueries.Count(c, all)); });
            Measure("Sales: deep page (keyset, mid history)", () => { using var c = db.Open(); return SalesQueries.Page(c, all, new PageCursor(DateTime.UtcNow.AddYears(-2), 250_000), 0, 100).Rows.Count; });
            var month = new SalesQuery(new SalesFilter(Dates: new DateRange(today.AddDays(-60), today.AddDays(-30))));
            Measure("Sales: date filter 30 days, page + figures", () => { using var c = db.Open(); return (SalesQueries.Page(c, month, null, 0, 100).Rows.Count, SalesQueries.Summary(c, month).TotalSales, SalesQueries.Count(c, month)); });
            var method = new SalesQuery(new SalesFilter(Methods: [PaymentMethod.Zelle]));
            Measure("Sales: payment method filter, page + figures", () => { using var c = db.Open(); return (SalesQueries.Page(c, method, null, 0, 100).Rows.Count, SalesQueries.Count(c, method)); });
            var staff = new SalesQuery(new SalesFilter(StaffNames: ["ari"]));
            Measure("Sales: staff filter, page + figures", () => { using var c = db.Open(); return (SalesQueries.Page(c, staff, null, 0, 100).Rows.Count, SalesQueries.Count(c, staff)); });
            var textReceipt = new SalesQuery(new SalesFilter(Text: "S-25"));
            Measure("Sales: text search receipt, page + count", () => { using var c = db.Open(); return (SalesQueries.Page(c, textReceipt, null, 0, 100).Rows.Count, SalesQueries.Count(c, textReceipt)); });
            var textProduct = new SalesQuery(new SalesFilter(Text: "polo"));
            Measure("Sales: text search product name, page + count", () => { using var c = db.Open(); return (SalesQueries.Page(c, textProduct, null, 0, 100).Rows.Count, SalesQueries.Count(c, textProduct)); });
            Measure("Sales: sort by total (offset 0)", () => { using var c = db.Open(); return SalesQueries.Page(c, new SalesQuery(new SalesFilter(), SalesSort.Total), null, 0, 100).Rows.Count; });
            Measure("Sales: sort by total (offset 100k)", () => { using var c = db.Open(); return SalesQueries.Page(c, new SalesQuery(new SalesFilter(), SalesSort.Total), null, 100_000, 100).Rows.Count; });
            Measure("Sales: sort by items (offset 0)", () => { using var c = db.Open(); return SalesQueries.Page(c, new SalesQuery(new SalesFilter(), SalesSort.Items), null, 0, 100).Rows.Count; });
            Measure("Sales: sort by staff (offset 0)", () => { using var c = db.Open(); return SalesQueries.Page(c, new SalesQuery(new SalesFilter(), SalesSort.Staff), null, 0, 100).Rows.Count; });
            Measure("Sales: staff names list", () => { using var c = db.Open(); return SalesQueries.StaffNames(c, null).Count; });
        }

        if (On("movements"))
        {
            var all = new MovementQuery(new MovementFilter());
            Measure("Movements: first page (100)", () => { using var c = db.Open(); return MovementQueries.Page(c, all, null, 0, 100).Rows.Count; });
            Measure("Movements: KPI figures + count", () => { using var c = db.Open(); return (MovementQueries.Summary(c, all.Filter).Movements, MovementQueries.Count(c, all.Filter)); });
            Measure("Movements: deep page (keyset, mid history)", () => { using var c = db.Open(); return MovementQueries.Page(c, all, new PageCursor(DateTime.UtcNow.AddYears(-2), 1_000_000), 0, 100).Rows.Count; });
            var range = new MovementFilter(Dates: new DateRange(today.AddDays(-60), today.AddDays(-30)));
            Measure("Movements: date filter 30 days, page + figures", () => { using var c = db.Open(); return (MovementQueries.Page(c, new MovementQuery(range), null, 0, 100).Rows.Count, MovementQueries.Summary(c, range).Movements); });
            var kinds = new MovementFilter(Kinds: [MovementKind.Lost]);
            Measure("Movements: type filter (Lost), page + figures", () => { using var c = db.Open(); return (MovementQueries.Page(c, new MovementQuery(kinds), null, 0, 100).Rows.Count, MovementQueries.Summary(c, kinds).Movements); });
            var staff = new MovementFilter(StaffNames: ["ari"]);
            Measure("Movements: staff filter, page + figures", () => { using var c = db.Open(); return (MovementQueries.Page(c, new MovementQuery(staff), null, 0, 100).Rows.Count, MovementQueries.Summary(c, staff).Movements); });
            var text = new MovementFilter(Text: "polo");
            Measure("Movements: text search 'polo', page + figures", () => { using var c = db.Open(); return (MovementQueries.Page(c, new MovementQuery(text), null, 0, 100).Rows.Count, MovementQueries.Summary(c, text).Movements); });
            var textSku = new MovementFilter(Text: "TS-BLA-M");
            Measure("Movements: text search SKU, page + figures", () => { using var c = db.Open(); return (MovementQueries.Page(c, new MovementQuery(textSku), null, 0, 100).Rows.Count, MovementQueries.Summary(c, textSku).Movements); });
            Measure("Movements: sort by quantity (offset 0)", () => { using var c = db.Open(); return MovementQueries.Page(c, new MovementQuery(new MovementFilter(), MovementSort.Quantity), null, 0, 100).Rows.Count; });
            Measure("Movements: sort by product (offset 0)", () => { using var c = db.Open(); return MovementQueries.Page(c, new MovementQuery(new MovementFilter(), MovementSort.Product), null, 0, 100).Rows.Count; });
            Measure("Movements: staff names list", () => { using var c = db.Open(); return MovementQueries.StaffNames(c).Count; });
        }

        if (On("dashboard"))
        {
            var monthStart = new DateOnly(today.Year, today.Month, 1);
            var thisMonth = new Estoq.Core.Dashboard.DatePeriod(monthStart, today);
            var thisMonthAndBefore = new Estoq.Core.Dashboard.DatePeriod(thisMonth.Previous().Start, today);
            var thisYear = new Estoq.Core.Dashboard.DatePeriod(new DateOnly(today.Year - 1, today.Month, 1), today);
            Measure("Dashboard: sign-in load, This month + previous (LoadLines)", () => dashboard.LoadLines(thisMonthAndBefore).Count, 2);
            Measure("Dashboard: next filter click, same period (cached)", () => dashboard.LoadLines(thisMonthAndBefore).Count, 2);
            Measure("Dashboard: 12 months + previous 12", () => dashboard.LoadLines(thisYear).Count, 1);
            Measure("Dashboard: ALL dates (every line)", () => dashboard.LoadLines(null).Count, 1);
            Measure("Dashboard: low stock count", () => dashboard.CountLowStock(5), 2);
        }

        if (On("catalog"))
        {
            foreach (var kind in Enum.GetValues<MasterKind>())
            {
                Measure($"Catalog setup: {kind} first page + count", () => { using var c = db.Open(); var q = new MasterQuery(kind); return (Estoq.Infrastructure.MasterData.MasterDataStore.Page(c, q, 0, 50).Rows.Count, Estoq.Infrastructure.MasterData.MasterDataStore.Count(c, q)); });
            }

            Measure("Catalog setup: active counts (bands)", () => { using var c = db.Open(); return Estoq.Infrastructure.MasterData.MasterDataStore.ActiveCounts(c).Count; });
            Measure("Catalog setup: Colors sorted by linked count", () => { using var c = db.Open(); return Estoq.Infrastructure.MasterData.MasterDataStore.Page(c, new MasterQuery(MasterKind.Colors, Sort: MasterSort.Linked), 0, 50).Rows.Count; });
            Measure("Catalog setup: Brands search 'atl'", () => { using var c = db.Open(); return Estoq.Infrastructure.MasterData.MasterDataStore.Page(c, new MasterQuery(MasterKind.Brands, "atl"), 0, 50).Rows.Count; });
        }

        if (On("pos"))
        {
            string barcode, sku;
            using (var c = db.Open())
            {
                var v = c.ProductVariants.AsNoTracking().OrderBy(x => x.VariantId).Skip(30_000).First();
                barcode = v.InternalBarcode!; sku = v.Sku;
            }

            Measure("POS lookup: scan internal barcode", () => FindByCode(db, barcode) is not null);
            Measure("POS lookup: type exact SKU", () => FindByCode(db, sku) is not null);
            Measure("POS lookup: search 'polo' (name contains)", () => PosSearch(db, "polo").Count);
            Measure("POS lookup: search 'blue' (rare in name)", () => PosSearch(db, "zzzz").Count);
            Measure("POS: payment method usage", () =>
            {
                using var c = db.Open();
                return (from payment in c.Payments.AsNoTracking()
                        where payment.SaleId != null
                        join method in c.PaymentMethods.AsNoTracking() on payment.PaymentMethodId equals method.PaymentMethodId
                        group payment by method.MethodCode into g
                        select new { Code = g.Key, Count = g.Count() }).ToList().Count;
            });
        }

        if (On("export"))
        {
            var oneMonth = new SalesQuery(new SalesFilter(Dates: new DateRange(today.AddDays(-60), today.AddDays(-30))));
            var oneYear = new SalesQuery(new SalesFilter(Dates: new DateRange(today.AddDays(-365), today)));
            Measure("Export sales: 30 days", () => { using var c = db.Open(); return SalesQueries.Batches(c, oneMonth, 500).Count(); }, 1);
            Measure("Export sales: 1 year", () => { using var c = db.Open(); return SalesQueries.Batches(c, oneYear, 500).Count(); }, 1);
            var mMonth = new MovementQuery(new MovementFilter(Dates: new DateRange(today.AddDays(-60), today.AddDays(-30))));
            Measure("Export movements: 30 days", () => { using var c = db.Open(); return MovementQueries.Batches(c, mMonth, 500).Count(); }, 1);
            if (only is not null && only.Contains("exportall", StringComparison.OrdinalIgnoreCase))
            {
                Measure("Export movements: ALL (2M rows)", () => { using var c = db.Open(); return MovementQueries.Batches(c, new MovementQuery(new MovementFilter()), 500).Count(); }, 1);
                Measure("Export sales: ALL (500k rows)", () => { using var c = db.Open(); return SalesQueries.Batches(c, new SalesQuery(new SalesFilter()), 500).Count(); }, 1);
            }
        }

        Print();
    }

    private static object? FindByCode(ToolDatabase db, string code)
    {
        using var context = db.Open();
        return CatalogQueries.Variants(context).FirstOrDefault(r => r.Variant.IsActive
            && (r.Variant.SupplierBarcode == code || r.Variant.InternalBarcode == code || r.Variant.Sku == code));
    }

    private static List<VariantRow> PosSearch(ToolDatabase db, string query)
    {
        using var context = db.Open();
        return [.. CatalogQueries.Variants(context)
            .Where(r => r.Variant.IsActive
                && (EF.Functions.Like(r.Product.ProductName, "%" + query + "%")
                    || EF.Functions.Like(r.Variant.Sku, "%" + query + "%")
                    || (r.Variant.SupplierBarcode != null && EF.Functions.Like(r.Variant.SupplierBarcode, "%" + query + "%"))
                    || (r.Variant.InternalBarcode != null && EF.Functions.Like(r.Variant.InternalBarcode, "%" + query + "%"))))
            .Take(200)];
    }

    private static bool Matches(InventoryProduct product, string key) =>
        ProductNaming.Key(product.Name).Contains(key, StringComparison.Ordinal)
        || ProductNaming.Key(product.Brand).Contains(key, StringComparison.Ordinal)
        || ProductNaming.Key(product.Code).Contains(key, StringComparison.Ordinal)
        || product.Variants.Any(v => ProductNaming.Key(v.Sku).Contains(key, StringComparison.Ordinal)
            || ProductNaming.Key(v.Barcode).Contains(key, StringComparison.Ordinal));

    private static void Measure(string name, Func<object?> action, int warmRuns = 3)
    {
        var watch = Stopwatch.StartNew();
        object? first;
        try
        {
            first = action();
        }
        catch (Exception error)
        {
            System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "speed-error.txt"), error.ToString());
            var text = error.ToString().Replace("\r", " ").Replace("\n", " ");
            Results.Add((name, -1, -1, "ERROR " + error.GetType().Name));
            Console.WriteLine($"{name}: ERROR {text[Math.Max(0, text.Length - 700)..]}");
            return;
        }

        var cold = watch.Elapsed.TotalMilliseconds;
        var runs = new List<double>();
        for (var i = 0; i < warmRuns; i++)
        {
            watch.Restart();
            action();
            runs.Add(watch.Elapsed.TotalMilliseconds);
        }

        runs.Sort();
        var warm = runs.Count == 0 ? cold : runs[runs.Count / 2];
        Results.Add((name, cold, warm, first?.ToString() ?? ""));
        Console.WriteLine($"{name}: cold {cold:F0} ms, warm {warm:F0} ms ({first})");
    }

    private static void Print()
    {
        Console.WriteLine();
        Console.WriteLine("| Screen / query | First (ms) | Repeat (ms) | Result |");
        Console.WriteLine("|---|---:|---:|---|");
        foreach (var (name, cold, warm, note) in Results)
        {
            Console.WriteLine($"| {name} | {cold.ToString("N0", CultureInfo.InvariantCulture)} | {warm.ToString("N0", CultureInfo.InvariantCulture)} | {note} |");
        }
    }

    private sealed class StoreStub;
}
