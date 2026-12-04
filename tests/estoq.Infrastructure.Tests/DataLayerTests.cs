using Xunit;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using Estoq.Core.Stock;
using Estoq.Infrastructure.Persistence;
using Estoq.Infrastructure.Persistence.Entities;
using Estoq.Infrastructure.Sales;
using Estoq.Infrastructure.Security;
using Estoq.Infrastructure.Stock;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Estoq.Infrastructure.Tests;

public sealed class DataLayerTests : IDisposable
{
    private readonly TestDatabase _db = new();

    public void Dispose() => _db.Dispose();

    private static NewSale Sale(Fixture f, int variant, int quantity, DateTime? at = null) => new(
        at ?? f.Now, f.UserId, f.CurrencyId, f.LocationId, 0, 0, "Excluded",
        Scaled.From(25m) * quantity, 0, 0, Scaled.From(25m) * quantity,
        [new NewSaleLine(variant, quantity, Scaled.From(25m), Scaled.From(10m))],
        [new NewPayment(1, f.CurrencyId, Scaled.From(25m) * quantity, Scaled.Factor, Scaled.From(25m) * quantity)]);

    [Fact]
    public void Database_is_encrypted_and_needs_the_key()
    {
        EstoqDatabase.ReleaseConnections();
        using var stream = new FileStream(_db.Path_, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var head = new byte[16];
        stream.ReadExactly(head);
        Assert.NotEqual("SQLite format 3\0", System.Text.Encoding.ASCII.GetString(head));

        foreach (var key in new[] { "", Convert.ToHexString(RandomNumberGenerator.GetBytes(32)) })
        {
            using var connection = new SqliteConnection(EstoqDatabase.ConnectionString(_db.Path_, key, pooling: false));
            var error = Assert.Throws<SqliteException>(() =>
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT count(*) FROM sqlite_master";
                command.ExecuteScalar();
            });
            Assert.Equal(26, error.SqliteErrorCode);
        }
    }

    [Fact]
    public void Connection_pragmas_are_applied()
    {
        using var context = _db.Context();
        context.Database.OpenConnection();
        using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = "PRAGMA foreign_keys";
        Assert.Equal(1L, command.ExecuteScalar());
        command.CommandText = "PRAGMA journal_mode";
        Assert.Equal("wal", command.ExecuteScalar());
    }

    [Fact]
    public void Every_table_key_is_an_integer_id()
    {
        using var context = _db.Context();
        context.Database.OpenConnection();
        var connection = context.Database.GetDbConnection();
        using var tables = connection.CreateCommand();
        tables.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' AND substr(name, 1, 4) <> '__EF'";
        var names = new List<string>();
        using (var reader = tables.ExecuteReader())
        {
            while (reader.Read())
            {
                names.Add(reader.GetString(0));
            }
        }

        var naturalKeys = new Dictionary<string, string> { ["store_settings"] = "setting_key", ["number_counters"] = "counter_name", ["user_preferences"] = "user_id" };
        Assert.NotEmpty(names);
        foreach (var table in names)
        {
            using var info = connection.CreateCommand();
            info.CommandText = $"SELECT name, type FROM pragma_table_info('{table}') WHERE pk > 0";
            using var reader = info.ExecuteReader();
            Assert.True(reader.Read(), table);
            var column = reader.GetString(0);
            var type = reader.GetString(1);
            if (naturalKeys.TryGetValue(table, out var natural))
            {
                Assert.Equal(natural, column);
                continue;
            }

            Assert.EndsWith("_id", column, StringComparison.Ordinal);
            Assert.Equal("INTEGER", type);
        }
    }

    [Fact]
    public void Receipt_numbers_come_from_the_counter_in_order()
    {
        var f = _db.Seed();
        using var context = _db.Context();
        var first = SaleWriter.Complete(context, Sale(f, f.VariantA, 1));
        var second = SaleWriter.Complete(context, Sale(f, f.VariantA, 1));
        Assert.Equal("000001", first.ReceiptNumber);
        Assert.Equal("000002", second.ReceiptNumber);
        Assert.True(second.SaleId > first.SaleId);
    }

    [Fact]
    public void Sale_updates_cached_stock_and_appends_a_movement_in_one_transaction()
    {
        var f = _db.Seed();
        using var context = _db.Context();
        var receipt = SaleWriter.Complete(context, Sale(f, f.VariantA, 3));

        Assert.Equal(7, _db.Scalar($"SELECT on_hand_quantity FROM product_variants WHERE variant_id = {f.VariantA}"));
        Assert.Equal(-3, _db.Scalar($"SELECT change_quantity FROM stock_movements WHERE sale_id = {receipt.SaleId}"));
        Assert.Equal(7, _db.Scalar($"SELECT after_quantity FROM stock_movements WHERE sale_id = {receipt.SaleId}"));
        Assert.Equal(1, _db.Scalar("SELECT count(*) FROM payments"));
    }

    [Fact]
    public void Failed_sale_rolls_back_everything_and_releases_the_number()
    {
        var f = _db.Seed();
        using (var context = _db.Context())
        {
            var broken = Sale(f, f.VariantA, 1) with { Lines = [new NewSaleLine(f.VariantA, 1, 1, 1), new NewSaleLine(99999, 1, 1, 1)] };
            Assert.ThrowsAny<Exception>(() => SaleWriter.Complete(context, broken));
        }

        Assert.Equal(0, _db.Scalar("SELECT count(*) FROM sales"));
        Assert.Equal(0, _db.Scalar("SELECT count(*) FROM stock_movements"));
        Assert.Equal(10, _db.Scalar($"SELECT on_hand_quantity FROM product_variants WHERE variant_id = {f.VariantA}"));
        Assert.Equal(0, _db.Scalar("SELECT last_value FROM number_counters WHERE counter_name = 'receipt'"));
    }

    [Fact]
    public void Selling_more_than_on_hand_goes_negative_and_flags_the_variant()
    {
        var f = _db.Seed();
        using var context = _db.Context();
        SaleWriter.Complete(context, Sale(f, f.VariantB, 2));
        Assert.Equal(-2, _db.Scalar($"SELECT on_hand_quantity FROM product_variants WHERE variant_id = {f.VariantB}"));
        Assert.Equal(1, _db.Scalar($"SELECT needs_stock_correction FROM product_variants WHERE variant_id = {f.VariantB}"));

        AdjustmentWriter.Record(context, AdjustmentType.SoldWithoutStock, "Late delivery", null, f.UserId, f.Now, f.LocationId, [new AdjustmentEntry(f.VariantB, 5)]);
        Assert.Equal(3, _db.Scalar($"SELECT on_hand_quantity FROM product_variants WHERE variant_id = {f.VariantB}"));
        Assert.Equal(0, _db.Scalar($"SELECT needs_stock_correction FROM product_variants WHERE variant_id = {f.VariantB}"));
    }

    private static NewReturn Return(Fixture f, int? saleId, int variant, int quantity, long refund = 0, IReadOnlyList<NewSaleLine>? exchange = null) => new(
        saleId, f.UserId, f.Now, "refund", "Wrong size", null, refund, f.LocationId,
        [new NewReturnLine(variant, quantity, Scaled.From(25m), Scaled.From(10m))],
        exchange ?? [], 0, 0, 0, []);

    [Fact]
    public void Return_restocks_marks_the_sale_and_numbers_itself()
    {
        var f = _db.Seed();
        using var context = _db.Context();
        var sale = SaleWriter.Complete(context, Sale(f, f.VariantA, 2));

        var partial = SaleWriter.Return(context, Return(f, sale.SaleId, f.VariantA, 1, Scaled.From(25m)));
        Assert.Equal("R-000001", partial.ReturnNumber);
        Assert.True(partial.FirstMovementId > 0);
        Assert.Equal("Completed", Status(sale.SaleId));
        Assert.Equal(9, _db.Scalar($"SELECT on_hand_quantity FROM product_variants WHERE variant_id = {f.VariantA}"));
        Assert.Equal(1, _db.Scalar($"SELECT returned_quantity FROM sale_items WHERE sale_id = {sale.SaleId}"));

        SaleWriter.Return(context, Return(f, sale.SaleId, f.VariantA, 1, Scaled.From(25m)));
        Assert.Equal("Returned", Status(sale.SaleId));
        Assert.Equal(10, _db.Scalar($"SELECT on_hand_quantity FROM product_variants WHERE variant_id = {f.VariantA}"));
        Assert.Equal(Scaled.From(50m), _db.Scalar($"SELECT refunded_amount FROM sales WHERE sale_id = {sale.SaleId}"));
    }

    [Fact]
    public void Returning_more_than_sold_is_rejected_and_changes_nothing()
    {
        var f = _db.Seed();
        using var context = _db.Context();
        var sale = SaleWriter.Complete(context, Sale(f, f.VariantA, 1));

        Assert.Throws<InvalidOperationException>(() => SaleWriter.Return(context, Return(f, sale.SaleId, f.VariantA, 2)));
        Assert.Equal(0, _db.Scalar("SELECT count(*) FROM returns"));
        Assert.Equal(0, _db.Scalar("SELECT last_value FROM number_counters WHERE counter_name = 'return'"));
        Assert.Equal(0, _db.Scalar("SELECT returned_quantity FROM sale_items"));
    }

    [Fact]
    public void Return_without_a_receipt_restocks_and_is_flagged()
    {
        var f = _db.Seed();
        using var context = _db.Context();
        var saved = SaleWriter.Return(context, Return(f, null, f.VariantB, 3));

        Assert.Equal("R-000001", saved.ReturnNumber);
        Assert.Equal(1, _db.Scalar($"SELECT is_no_receipt FROM returns WHERE return_id = {saved.ReturnId}"));
        Assert.Equal(3, _db.Scalar($"SELECT on_hand_quantity FROM product_variants WHERE variant_id = {f.VariantB}"));
    }

    [Fact]
    public void Exchange_items_join_the_original_sale()
    {
        var f = _db.Seed();
        using var context = _db.Context();
        var sale = SaleWriter.Complete(context, Sale(f, f.VariantA, 1));
        SaleWriter.Return(context, new NewReturn(
            sale.SaleId, f.UserId, f.Now, "exchange", null, null, 0, f.LocationId,
            [new NewReturnLine(f.VariantA, 1, Scaled.From(25m), Scaled.From(10m))],
            [new NewSaleLine(f.VariantB, 1, Scaled.From(30m), Scaled.From(12m))],
            Scaled.From(30m), 0, Scaled.From(30m), []));

        Assert.Equal(2, _db.Scalar($"SELECT count(*) FROM sale_items WHERE sale_id = {sale.SaleId}"));
        Assert.Equal(Scaled.From(55m), _db.Scalar($"SELECT total_amount FROM sales WHERE sale_id = {sale.SaleId}"));
        Assert.Equal("Completed", Status(sale.SaleId));
        Assert.Equal(-1, _db.Scalar($"SELECT on_hand_quantity FROM product_variants WHERE variant_id = {f.VariantB}"));
    }

    [Fact]
    public void Void_puts_stock_back_and_writes_an_audit_entry()
    {
        var f = _db.Seed();
        using var context = _db.Context();
        var sale = SaleWriter.Complete(context, Sale(f, f.VariantA, 4));
        SaleWriter.Void(context, sale.SaleId, f.UserId, f.UserId, "Mistake", f.Now, f.LocationId);

        Assert.Equal("Voided", Status(sale.SaleId));
        Assert.Equal(10, _db.Scalar($"SELECT on_hand_quantity FROM product_variants WHERE variant_id = {f.VariantA}"));
        Assert.Equal(1, _db.Scalar("SELECT count(*) FROM audit_logs WHERE event_type = 'sale_voided'"));
    }

    [Theory]
    [InlineData("UPDATE stock_movements SET change_quantity = 0")]
    [InlineData("DELETE FROM stock_movements")]
    [InlineData("UPDATE exchange_rates SET rate_to_base = 1")]
    [InlineData("DELETE FROM exchange_rates")]
    [InlineData("UPDATE audit_logs SET new_value = 'x'")]
    [InlineData("DELETE FROM audit_logs")]
    public void Append_only_tables_reject_changes(string statement)
    {
        var f = _db.Seed();
        using var context = _db.Context();
        SaleWriter.Complete(context, Sale(f, f.VariantA, 1));
        SaleWriter.Void(context, 1, f.UserId, f.UserId, "x", f.Now, f.LocationId);
        context.ExchangeRates.Add(new ExchangeRate { CurrencyId = f.CurrencyId, RateToBase = Scaled.Factor, EffectiveAt = f.Now, UserId = f.UserId, CreatedAt = f.Now });
        context.SaveChanges();

        var error = Assert.ThrowsAny<Exception>(() => context.Database.ExecuteSqlRaw(statement));
        Assert.Contains("append-only", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Sku_and_receipt_numbers_are_unique_and_foreign_keys_restrict()
    {
        var f = _db.Seed();
        using var context = _db.Context();
        var productId = context.ProductVariants.First().ProductId;
        context.ProductVariants.Add(new ProductVariant { ProductId = productId, Sku = "tst-1", CreatedAt = f.Now, UpdatedAt = f.Now });
        Assert.Throws<DbUpdateException>(() => context.SaveChanges());
        context.ChangeTracker.Clear();

        SaleWriter.Complete(context, Sale(f, f.VariantA, 1));
        Assert.ThrowsAny<Exception>(() => context.Database.ExecuteSqlRaw("DELETE FROM users"));
        Assert.ThrowsAny<Exception>(() => context.Database.ExecuteSqlRaw("UPDATE sales SET receipt_number = '000002' WHERE sale_id = 1; INSERT INTO sales (receipt_number, sold_at, user_id, status, currency_id, discount_percent, tax_percent, tax_mode, subtotal_amount, discount_amount, tax_amount, total_amount, refunded_amount) SELECT '000002', sold_at, user_id, status, currency_id, 0, 0, tax_mode, 0, 0, 0, 0, 0 FROM sales"));
    }

    [Fact]
    public void Keyset_paging_walks_every_sale_once_newest_first()
    {
        var f = _db.Seed();
        using var context = _db.Context();
        for (var i = 0; i < 25; i++)
        {
            // Several sales share a timestamp so the id tiebreak is exercised.
            SaleWriter.Complete(context, Sale(f, f.VariantA, 1, f.Now.AddMinutes(i / 3)));
        }

        var seen = new List<int>();
        PageCursor? cursor = null;
        while (true)
        {
            var page = KeysetPage.Sales(context, cursor, 7);
            if (page.Count == 0)
            {
                break;
            }

            seen.AddRange(page.Select(s => s.SaleId));
            var last = page[^1];
            cursor = new PageCursor(last.SoldAt, last.SaleId);
        }

        Assert.Equal(25, seen.Count);
        Assert.Equal(25, seen.Distinct().Count());
        var expected = context.Sales.AsNoTracking().OrderByDescending(s => s.SoldAt).ThenByDescending(s => s.SaleId).Select(s => s.SaleId).ToList();
        Assert.Equal(expected, seen);
    }

    private string Status(int saleId)
    {
        using var context = _db.Context();
        return context.Sales.AsNoTracking().Single(s => s.SaleId == saleId).Status;
    }
}

[SupportedOSPlatform("windows")]
public sealed class KeyStoreTests
{
    [Fact]
    public void Key_store_round_trips_and_keeps_the_same_key()
    {
        var folder = Path.Combine(Path.GetTempPath(), "estoq-key-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var store = new DatabaseKeyStore(folder, DataProtectionScope.CurrentUser);
            Assert.False(store.Exists);
            var created = store.GetOrCreate();
            Assert.Equal(64, created.Length);
            Assert.Equal(created, store.GetOrCreate());
            Assert.Equal(created, new DatabaseKeyStore(folder, DataProtectionScope.CurrentUser).Read());
            Assert.DoesNotContain(created, File.ReadAllText(Path.Combine(folder, DatabaseKeyStore.FileName), System.Text.Encoding.Latin1), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
