using System.Security.Cryptography;
using Estoq.Infrastructure.Persistence;
using Estoq.Infrastructure.Persistence.Entities;
using Microsoft.Data.Sqlite;

namespace Estoq.Infrastructure.Tests;

/// <summary>A migrated, encrypted database in %TEMP% with a throwaway key. Never committed, deleted on dispose.</summary>
public sealed class TestDatabase : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "estoq-tests-" + Guid.NewGuid().ToString("N")[..10]);

    public TestDatabase()
    {
        Key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        Path_ = Path.Combine(_folder, "estoq.db");
        Database = EstoqDatabase.Open(Path_, Key, pooling: false);
    }

    public string Key { get; }

    public string Path_ { get; }

    public EstoqDatabase Database { get; }

    public EstoqDbContext Context() => Database.CreateContext();

    /// <summary>One user, one product with two variants (on hand 10 and 0), a currency, a location and the default payment methods.</summary>
    public Fixture Seed()
    {
        using var context = Context();
        var now = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);
        var user = new User { FullName = "Test Owner", Email = "owner@test.example", UserCode = "123456", Role = "Owner", CreatedAt = now, UpdatedAt = now };
        var brand = new Brand { BrandName = "Test Brand" };
        var type = new ProductType { TypeName = "Shirt" };
        var currency = new Currency { CurrencyCode = "USD" };
        var location = new Location { LocationCode = "STORE", LocationName = "Store", IsDefault = true };
        context.AddRange(user, brand, type, currency, location);
        context.SaveChanges();

        var product = new Product
        {
            ProductName = "Test Brand Shirt Basic",
            BrandId = brand.BrandId,
            ProductTypeId = type.ProductTypeId,
            CostPrice = Scaled.From(10m),
            SellingPrice = Scaled.From(25m),
            CreatedAt = now,
            UpdatedAt = now,
        };
        context.Products.Add(product);
        context.SaveChanges();

        var first = new ProductVariant { ProductId = product.ProductId, Sku = "TST-1", OnHandQuantity = 10, CreatedAt = now, UpdatedAt = now };
        var second = new ProductVariant { ProductId = product.ProductId, Sku = "TST-2", OnHandQuantity = 0, CreatedAt = now, UpdatedAt = now };
        context.AddRange(first, second);
        context.SaveChanges();
        return new Fixture(user.UserId, currency.CurrencyId, location.LocationId, first.VariantId, second.VariantId, now);
    }

    public long Scalar(string sql)
    {
        SqliteConnection.ClearAllPools();
        using var connection = new SqliteConnection(EstoqDatabase.ConnectionString(Path_, Key, pooling: false));
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    public void Dispose()
    {
        EstoqDatabase.ReleaseConnections();
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // A locked temp file is not a test failure.
        }
    }
}

public sealed record Fixture(int UserId, int CurrencyId, int LocationId, int VariantA, int VariantB, DateTime Now);
