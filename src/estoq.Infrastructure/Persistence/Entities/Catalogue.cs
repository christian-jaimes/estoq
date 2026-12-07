namespace Estoq.Infrastructure.Persistence.Entities;

public sealed class Brand
{
    public int BrandId { get; set; }
    public string BrandName { get; set; } = "";
    public string? SkuCode { get; set; }
    public string? CountryOfOrigin { get; set; }
    public string? PriceTier { get; set; }
    public string? DefaultSupplier { get; set; }
    public string? Website { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class Category
{
    public int CategoryId { get; set; }
    public string CategoryName { get; set; } = "";
    public string? Slug { get; set; }
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class ProductType
{
    public int ProductTypeId { get; set; }
    public string TypeName { get; set; } = "";
    public int? DefaultCategoryId { get; set; }
    public string? SkuCode { get; set; }
    public string? Description { get; set; }
    public string? Department { get; set; }
    public bool RequiresSize { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class Size
{
    public int SizeId { get; set; }
    public string SizeName { get; set; } = "";
    public int? ProductTypeId { get; set; }
    public string? SkuCode { get; set; }
    public string? Description { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class Color
{
    public int ColorId { get; set; }
    public string ColorName { get; set; } = "";
    public string? SkuCode { get; set; }
    public string? HexCode { get; set; }
    public string? ColorFamily { get; set; }
    public string? Finish { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class Product
{
    public int ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public string? ModelLabel { get; set; }
    public int ProductTypeId { get; set; }
    public int? CategoryId { get; set; }
    public int BrandId { get; set; }
    public string? Description { get; set; }
    /// <summary>Default cost price scaled by 10,000.</summary>
    public long CostPrice { get; set; }
    /// <summary>Default selling price scaled by 10,000.</summary>
    public long SellingPrice { get; set; }
    public int? LowStockThresholdQuantity { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>One picture of a product. Paths are relative to the ProductImages folder and use forward slashes.</summary>
public sealed class ProductImage
{
    public int ProductImageId { get; set; }
    public int ProductId { get; set; }
    /// <summary>The full-size WebP copy (about 1200 px long edge).</summary>
    public string ImagePath { get; set; } = "";
    /// <summary>The list WebP copy (about 300 px long edge).</summary>
    public string ThumbnailPath { get; set; } = "";
    public int SortOrder { get; set; }
    public bool IsMain { get; set; }
    /// <summary>The variant this picture shows (for example the black one); null means it shows the product as a whole.</summary>
    public int? VariantId { get; set; }
    /// <summary>The descriptive name (product name, number, colour of the linked variant), without extension; kept in step on every save. Disk files keep random names so a changed picture never hits a cached one.</summary>
    public string? ImageName { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class ProductVariant
{
    public int VariantId { get; set; }
    public int ProductId { get; set; }
    public int? SizeId { get; set; }
    public int? ColorId { get; set; }
    public string Sku { get; set; } = "";
    public string? InternalBarcode { get; set; }
    public string? SupplierBarcode { get; set; }
    /// <summary>Overrides the product cost price when set (scaled by 10,000).</summary>
    public long? CostPrice { get; set; }
    /// <summary>Overrides the product selling price when set (scaled by 10,000).</summary>
    public long? SellingPrice { get; set; }
    /// <summary>Cached sum of the variant's movements; updated in the same transaction as every movement.</summary>
    public int OnHandQuantity { get; set; }
    public bool NeedsStockCorrection { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
