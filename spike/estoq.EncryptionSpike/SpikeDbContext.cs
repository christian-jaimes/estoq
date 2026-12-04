using Microsoft.EntityFrameworkCore;

namespace Estoq.EncryptionSpike;

public sealed class Variant
{
    public string VariantId { get; set; } = "";
    public string Sku { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class StockMovement
{
    public long MovementId { get; set; }
    public string VariantId { get; set; } = "";
    public string MovementDate { get; set; } = "";
    public string MovementType { get; set; } = "";
    public int MovementQuantity { get; set; }
    public string? ReferenceId { get; set; }
}

public sealed class SpikeDbContext(DbContextOptions<SpikeDbContext> options) : DbContext(options)
{
    public DbSet<Variant> Variants => Set<Variant>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Variant>(e =>
        {
            e.ToTable("variants");
            e.HasKey(x => x.VariantId);
            e.Property(x => x.VariantId).HasColumnName("variant_id");
            e.Property(x => x.Sku).HasColumnName("sku").IsRequired();
            e.Property(x => x.Name).HasColumnName("variant_name").IsRequired();
            e.HasIndex(x => x.Sku).IsUnique();
        });

        b.Entity<StockMovement>(e =>
        {
            e.ToTable("stock_movements");
            e.HasKey(x => x.MovementId);
            e.Property(x => x.MovementId).HasColumnName("movement_id");
            e.Property(x => x.VariantId).HasColumnName("variant_id").IsRequired();
            e.Property(x => x.MovementDate).HasColumnName("movement_date").IsRequired();
            e.Property(x => x.MovementType).HasColumnName("movement_type").IsRequired();
            e.Property(x => x.MovementQuantity).HasColumnName("movement_quantity");
            e.Property(x => x.ReferenceId).HasColumnName("reference_id");
            e.HasOne<Variant>().WithMany().HasForeignKey(x => x.VariantId);
            e.HasIndex(x => new { x.VariantId, x.MovementDate });
            e.HasIndex(x => x.MovementDate);
        });
    }
}

/// <summary>Design-time factory so `dotnet ef migrations add` works without a key.</summary>
public sealed class SpikeDbContextFactory : Microsoft.EntityFrameworkCore.Design.IDesignTimeDbContextFactory<SpikeDbContext>
{
    public SpikeDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<SpikeDbContext>().UseSqlite("Data Source=design-time.db").Options);
}
