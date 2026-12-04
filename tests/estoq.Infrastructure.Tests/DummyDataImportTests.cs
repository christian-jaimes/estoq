using Xunit;
using Estoq.Infrastructure.Persistence;
using Estoq.Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;

namespace Estoq.Infrastructure.Tests;

public sealed class DummyDataImportTests : IDisposable
{
    private readonly TestDatabase _db = new();

    public void Dispose() => _db.Dispose();

    private static string DataFolder()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "data", "dummy_sales.csv")))
        {
            directory = directory.Parent;
        }

        return directory is null ? throw new DirectoryNotFoundException("data/dummy_sales.csv not found above the test folder.") : Path.Combine(directory.FullName, "data");
    }

    private ImportSummary Import()
    {
        using var context = _db.Context();
        return new DummyDataImporter(context, DataFolder(), TimeZoneInfo.Utc).Import();
    }

    [Fact]
    public void Import_replaces_every_legacy_id_with_an_integer_and_keeps_the_numbers_people_see()
    {
        var summary = Import();
        Assert.Equal(4, summary.Users);
        Assert.Equal(135, summary.Sales);
        Assert.Equal(summary.Sales, _db.Scalar("SELECT count(*) FROM sales"));
        Assert.Equal(summary.Variants, _db.Scalar("SELECT count(*) FROM product_variants"));
        Assert.Equal(summary.Movements, _db.Scalar("SELECT count(*) FROM stock_movements"));
        Assert.Equal(1, _db.Scalar("SELECT count(*) FROM sales WHERE receipt_number = '000048'"));
        Assert.Equal(1, _db.Scalar("SELECT count(*) FROM returns WHERE return_number = 'R-000001'"));
        Assert.Equal(summary.Variants, _db.Scalar("SELECT count(DISTINCT internal_barcode) FROM product_variants"));
        Assert.Equal(summary.Variants, _db.Scalar("SELECT count(DISTINCT sku) FROM product_variants"));
    }

    [Fact]
    public void Imported_data_is_consistent()
    {
        Import();
        Assert.Equal(0, _db.Scalar("SELECT count(*) FROM pragma_foreign_key_check"));
        Assert.Equal(0, _db.Scalar(
            "SELECT count(*) FROM product_variants v WHERE on_hand_quantity <> COALESCE((SELECT sum(change_quantity) FROM stock_movements m WHERE m.variant_id = v.variant_id), 0)"));
        Assert.Equal(0, _db.Scalar(
            "SELECT count(*) FROM product_variants v WHERE on_hand_quantity <> COALESCE((SELECT after_quantity FROM stock_movements m WHERE m.variant_id = v.variant_id ORDER BY created_at DESC, movement_id DESC LIMIT 1), 0)"));
        Assert.Equal(0, _db.Scalar("SELECT count(*) FROM sales s WHERE NOT EXISTS (SELECT 1 FROM sale_items i WHERE i.sale_id = s.sale_id) OR NOT EXISTS (SELECT 1 FROM payments p WHERE p.sale_id = s.sale_id)"));
        Assert.Equal(135, _db.Scalar("SELECT last_value FROM number_counters WHERE counter_name = 'receipt'"));
    }

    [Fact]
    public void Next_sale_after_import_continues_the_receipt_numbers()
    {
        Import();
        using var context = _db.Context();
        var variant = context.ProductVariants.AsNoTracking().First();
        var user = context.Users.AsNoTracking().First();
        var currency = context.Currencies.AsNoTracking().First(c => c.CurrencyCode == "USD");
        var receipt = Sales.SaleWriter.Complete(context, new Sales.NewSale(
            new DateTime(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc), user.UserId, currency.CurrencyId, null, 0, 0, "Excluded",
            Scaled.From(10m), 0, 0, Scaled.From(10m),
            [new Sales.NewSaleLine(variant.VariantId, 1, Scaled.From(10m), Scaled.From(4m))],
            [new Sales.NewPayment(1, currency.CurrencyId, Scaled.From(10m), Scaled.Factor, Scaled.From(10m))]));
        Assert.Equal("000136", receipt.ReceiptNumber);
    }
}
