using System.Text;
using Estoq.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using CorePaymentMethod = Estoq.Core.Sales.PaymentMethod;

namespace Estoq.Infrastructure.Persistence;

/// <summary>
/// The estoq database. Every table has an integer <c>&lt;object&gt;_id</c> primary key (SQLite rowid) used for all
/// joins; people-facing numbers (receipt, return, SKU, barcode) are separate unique columns. See
/// docs/technical/data-layer.md.
/// </summary>
public sealed class EstoqDbContext(DbContextOptions<EstoqDbContext> options) : DbContext(options)
{
    public const string ReceiptCounter = "receipt";
    public const string ReturnCounter = "return";

    public DbSet<User> Users => Set<User>();
    public DbSet<UserPreference> UserPreferences => Set<UserPreference>();
    public DbSet<StoreSetting> StoreSettings => Set<StoreSetting>();
    public DbSet<Discount> Discounts => Set<Discount>();
    public DbSet<Location> Locations => Set<Location>();
    public DbSet<Brand> Brands => Set<Brand>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<ProductType> ProductTypes => Set<ProductType>();
    public DbSet<Size> Sizes => Set<Size>();
    public DbSet<Color> Colors => Set<Color>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductVariant> ProductVariants => Set<ProductVariant>();
    public DbSet<ProductImage> ProductImages => Set<ProductImage>();
    public DbSet<StockAdjustment> StockAdjustments => Set<StockAdjustment>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<Currency> Currencies => Set<Currency>();
    public DbSet<Entities.PaymentMethod> PaymentMethods => Set<Entities.PaymentMethod>();
    public DbSet<ExchangeRate> ExchangeRates => Set<ExchangeRate>();
    public DbSet<NumberCounter> NumberCounters => Set<NumberCounter>();
    public DbSet<Sale> Sales => Set<Sale>();
    public DbSet<SaleItem> SaleItems => Set<SaleItem>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<SaleReturn> Returns => Set<SaleReturn>();
    public DbSet<ReturnItem> ReturnItems => Set<ReturnItem>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Notification> Notifications => Set<Notification>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcTextConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<UtcTextConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        var b = modelBuilder;

        b.Entity<User>(e =>
        {
            e.ToTable("users", t =>
            {
                t.HasCheckConstraint("ck_users_role", "role IN ('Owner','Manager','Cashier')");
                t.HasCheckConstraint("ck_users_user_code", "length(user_code) = 6");
            });
            e.HasKey(x => x.UserId);
            e.Property(x => x.FullName).IsRequired().UseCollation("NOCASE");
            e.Property(x => x.Email).UseCollation("NOCASE");
            e.HasIndex(x => x.Email).IsUnique();
            e.HasIndex(x => x.UserCode).IsUnique();
        });

        b.Entity<UserPreference>(e =>
        {
            e.ToTable("user_preferences");
            e.HasKey(x => x.UserId);
            e.HasOne<User>().WithOne().HasForeignKey<UserPreference>(x => x.UserId);
        });

        b.Entity<StoreSetting>(e =>
        {
            e.ToTable("store_settings");
            e.HasKey(x => x.SettingKey);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        });

        b.Entity<Discount>(e =>
        {
            e.ToTable("discounts");
            e.HasKey(x => x.DiscountId);
        });

        b.Entity<Location>(e =>
        {
            e.ToTable("locations");
            e.HasKey(x => x.LocationId);
            e.Property(x => x.LocationCode).IsRequired().UseCollation("NOCASE");
            e.HasIndex(x => x.LocationCode).IsUnique();
        });

        b.Entity<Brand>(e =>
        {
            e.ToTable("brands");
            e.HasKey(x => x.BrandId);
            e.Property(x => x.BrandName).IsRequired().UseCollation("NOCASE");
            e.HasIndex(x => x.BrandName).IsUnique();
            e.HasIndex(x => x.SkuCode).IsUnique();
        });

        b.Entity<Category>(e =>
        {
            e.ToTable("categories");
            e.HasKey(x => x.CategoryId);
            e.Property(x => x.CategoryName).IsRequired().UseCollation("NOCASE");
            e.HasIndex(x => x.CategoryName).IsUnique();
        });

        b.Entity<ProductType>(e =>
        {
            e.ToTable("product_types");
            e.HasKey(x => x.ProductTypeId);
            e.Property(x => x.TypeName).IsRequired().UseCollation("NOCASE");
            e.HasIndex(x => x.TypeName).IsUnique();
            e.HasIndex(x => x.SkuCode).IsUnique();
            e.HasOne<Category>().WithMany().HasForeignKey(x => x.DefaultCategoryId);
        });

        b.Entity<Size>(e =>
        {
            e.ToTable("sizes");
            e.HasKey(x => x.SizeId);
            e.Property(x => x.SizeName).IsRequired().UseCollation("NOCASE");
            e.HasIndex(x => new { x.ProductTypeId, x.SizeName }).IsUnique();
            e.HasOne<ProductType>().WithMany().HasForeignKey(x => x.ProductTypeId);
        });

        b.Entity<Color>(e =>
        {
            e.ToTable("colors");
            e.HasKey(x => x.ColorId);
            e.Property(x => x.ColorName).IsRequired().UseCollation("NOCASE");
            e.HasIndex(x => x.ColorName).IsUnique();
        });

        b.Entity<Product>(e =>
        {
            e.ToTable("products");
            e.HasKey(x => x.ProductId);
            e.Property(x => x.ProductName).IsRequired().UseCollation("NOCASE");
            e.Property(x => x.ModelLabel).UseCollation("NOCASE");
            e.HasIndex(x => new { x.BrandId, x.ProductTypeId, x.ModelLabel }).IsUnique();
            e.HasIndex(x => x.ProductName);
            e.HasOne<Brand>().WithMany().HasForeignKey(x => x.BrandId);
            e.HasOne<ProductType>().WithMany().HasForeignKey(x => x.ProductTypeId);
            e.HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId);
        });

        b.Entity<ProductVariant>(e =>
        {
            e.ToTable("product_variants");
            e.HasKey(x => x.VariantId);
            e.Property(x => x.Sku).IsRequired().UseCollation("NOCASE");
            e.HasIndex(x => x.Sku).IsUnique();
            e.HasIndex(x => x.InternalBarcode).IsUnique();
            e.HasIndex(x => x.SupplierBarcode);
            e.HasIndex(x => x.ProductId);
            e.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId);
            e.HasOne<Size>().WithMany().HasForeignKey(x => x.SizeId);
            e.HasOne<Color>().WithMany().HasForeignKey(x => x.ColorId);
        });

        b.Entity<ProductImage>(e =>
        {
            e.ToTable("product_images");
            e.HasKey(x => x.ProductImageId);
            e.Property(x => x.ImagePath).IsRequired();
            e.Property(x => x.ThumbnailPath).IsRequired();
            e.HasIndex(x => new { x.ProductId, x.SortOrder });
            e.HasIndex(x => x.VariantId);
            e.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ProductVariant>().WithMany().HasForeignKey(x => x.VariantId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<StockAdjustment>(e =>
        {
            e.ToTable("stock_adjustments", t => t.HasCheckConstraint(
                "ck_stock_adjustments_type", "adjustment_type IN ('recount','sold_without_stock','damaged','lost')"));
            e.HasKey(x => x.AdjustmentId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        });

        b.Entity<StockMovement>(e =>
        {
            e.ToTable("stock_movements", t => t.HasCheckConstraint(
                "ck_stock_movements_type",
                "movement_type IN ('add','sale','return','recount','correction','defect','lost','found')"));
            e.HasKey(x => x.MovementId);
            e.HasIndex(x => new { x.VariantId, x.CreatedAt });
            e.HasIndex(x => x.CreatedAt);
            // The Movements page filters by type or by person and pages by date: these keep those filters on an index at millions of rows.
            e.HasIndex(x => new { x.MovementType, x.CreatedAt });
            e.HasIndex(x => new { x.UserId, x.CreatedAt });
            e.HasIndex(x => x.SaleId);
            e.HasIndex(x => x.AdjustmentId);
            e.HasOne<ProductVariant>().WithMany().HasForeignKey(x => x.VariantId);
            e.HasOne<Location>().WithMany().HasForeignKey(x => x.LocationId);
            e.HasOne<Sale>().WithMany().HasForeignKey(x => x.SaleId);
            e.HasOne<SaleReturn>().WithMany().HasForeignKey(x => x.ReturnId);
            e.HasOne<StockAdjustment>().WithMany().HasForeignKey(x => x.AdjustmentId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        });

        b.Entity<Currency>(e =>
        {
            e.ToTable("currencies");
            e.HasKey(x => x.CurrencyId);
            e.Property(x => x.CurrencyCode).IsRequired().UseCollation("NOCASE");
            e.HasIndex(x => x.CurrencyCode).IsUnique();
        });

        b.Entity<Entities.PaymentMethod>(e =>
        {
            e.ToTable("payment_methods");
            e.HasKey(x => x.PaymentMethodId);
            e.Property(x => x.MethodCode).IsRequired().UseCollation("NOCASE");
            e.HasIndex(x => x.MethodCode).IsUnique();
            e.HasData(Enum.GetValues<CorePaymentMethod>().Select((method, index) => new Entities.PaymentMethod
            {
                PaymentMethodId = index + 1,
                MethodCode = method.ToString(),
                SortOrder = index + 1,
                IsActive = true,
            }));
        });

        b.Entity<ExchangeRate>(e =>
        {
            e.ToTable("exchange_rates");
            e.HasKey(x => x.RateId);
            e.HasIndex(x => new { x.CurrencyId, x.EffectiveAt });
            e.HasOne<Currency>().WithMany().HasForeignKey(x => x.CurrencyId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        });

        b.Entity<NumberCounter>(e =>
        {
            e.ToTable("number_counters");
            e.HasKey(x => x.CounterName);
            e.HasData(
                new NumberCounter { CounterName = ReceiptCounter, LastValue = 0 },
                new NumberCounter { CounterName = ReturnCounter, LastValue = 0 });
        });

        b.Entity<Sale>(e =>
        {
            e.ToTable("sales", t =>
            {
                t.HasCheckConstraint("ck_sales_status", "status IN ('Completed','Returned','Voided')");
                t.HasCheckConstraint("ck_sales_tax_mode", "tax_mode IN ('Included','Excluded')");
            });
            e.HasKey(x => x.SaleId);
            e.HasIndex(x => x.ReceiptNumber).IsUnique();
            e.HasIndex(x => x.SoldAt);
            e.HasIndex(x => new { x.UserId, x.SoldAt });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ApproverUserId);
            e.HasOne<Currency>().WithMany().HasForeignKey(x => x.CurrencyId);
            e.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.SaleId);
            e.HasMany(x => x.Payments).WithOne().HasForeignKey(x => x.SaleId);
        });

        b.Entity<SaleItem>(e =>
        {
            e.ToTable("sale_items", t => t.HasCheckConstraint("ck_sale_items_returned", "returned_quantity BETWEEN 0 AND quantity"));
            e.HasKey(x => x.SaleItemId);
            e.HasIndex(x => x.SaleId);
            e.HasIndex(x => x.VariantId);
            e.HasOne<ProductVariant>().WithMany().HasForeignKey(x => x.VariantId);
        });

        b.Entity<Payment>(e =>
        {
            e.ToTable("payments", t =>
            {
                t.HasCheckConstraint("ck_payments_direction", "direction IN ('in','refund')");
                t.HasCheckConstraint("ck_payments_owner", "(sale_id IS NOT NULL) <> (return_id IS NOT NULL)");
            });
            e.HasKey(x => x.PaymentId);
            e.HasIndex(x => x.SaleId);
            e.HasIndex(x => x.ReturnId);
            e.HasOne<Entities.PaymentMethod>().WithMany().HasForeignKey(x => x.PaymentMethodId);
            e.HasOne<Currency>().WithMany().HasForeignKey(x => x.CurrencyId);
            e.HasOne<SaleReturn>().WithMany().HasForeignKey(x => x.ReturnId);
        });

        b.Entity<SaleReturn>(e =>
        {
            e.ToTable("returns", t => t.HasCheckConstraint("ck_returns_type", "return_type IN ('refund','exchange')"));
            e.HasKey(x => x.ReturnId);
            e.HasIndex(x => x.ReturnNumber).IsUnique();
            e.HasIndex(x => x.SaleId);
            e.HasOne<Sale>().WithMany().HasForeignKey(x => x.SaleId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
            e.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.ReturnId);
        });

        b.Entity<ReturnItem>(e =>
        {
            e.ToTable("return_items");
            e.HasKey(x => x.ReturnItemId);
            e.HasIndex(x => x.ReturnId);
            e.HasOne<SaleItem>().WithMany().HasForeignKey(x => x.SaleItemId);
            e.HasOne<ProductVariant>().WithMany().HasForeignKey(x => x.VariantId);
        });

        b.Entity<AuditLog>(e =>
        {
            e.ToTable("audit_logs");
            e.HasKey(x => x.AuditLogId);
            e.HasIndex(x => x.CreatedAt);
            e.HasIndex(x => new { x.EntityName, x.EntityKey });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ApproverUserId);
        });

        b.Entity<Notification>(e =>
        {
            e.ToTable("notifications");
            e.HasKey(x => x.NotificationId);
            e.HasIndex(x => x.CreatedAt);
        });

        ApplyNamingAndRestrictDeletes(b);
    }

    private static void ApplyNamingAndRestrictDeletes(ModelBuilder b)
    {
        foreach (var entity in b.Model.GetEntityTypes())
        {
            var table = entity.GetTableName() ?? "";
            foreach (var property in entity.GetProperties())
            {
                property.SetColumnName(ToSnake(property.Name));
            }

            foreach (var key in entity.GetKeys())
            {
                key.SetName("pk_" + table);
            }

            foreach (var foreignKey in entity.GetForeignKeys())
            {
                foreignKey.DeleteBehavior = DeleteBehavior.Restrict;
                foreignKey.SetConstraintName(
                    $"fk_{table}_{string.Join('_', foreignKey.Properties.Select(p => ToSnake(p.Name)))}");
            }

            foreach (var index in entity.GetIndexes())
            {
                var prefix = index.IsUnique ? "ux_" : "ix_";
                index.SetDatabaseName(prefix + table + "_" + string.Join('_', index.Properties.Select(p => ToSnake(p.Name))));
            }
        }
    }

    private static string ToSnake(string name)
    {
        var builder = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            if (char.IsUpper(name[i]) && i > 0)
            {
                builder.Append('_');
            }

            builder.Append(char.ToLowerInvariant(name[i]));
        }

        return builder.ToString();
    }
}
