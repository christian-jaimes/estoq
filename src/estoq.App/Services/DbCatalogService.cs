using Estoq.UseCases.Auditing;
using Estoq.UseCases.Security;
using Estoq.Core.Roles;
using Estoq.Infrastructure.Auditing;
using Estoq.Core.Products;
using Estoq.Infrastructure.Persistence;
using Estoq.Infrastructure.Persistence.Entities;
using Estoq.Infrastructure.Stock;
using Microsoft.EntityFrameworkCore;

namespace Estoq.App.Services;

/// <summary>
/// The Add product pop-up's catalogue on the database: brands, categories, product types, sizes and colours, the products
/// already there for the duplicate check, and saving or editing a product. A save is one transaction: product, variants and
/// their opening-stock movements commit together. Variants are never deleted, only switched off.
/// </summary>
public sealed class DbCatalogService : ICatalogService
{
    private List<ProductTypeInfo> _types = [];
    private List<string> _categories = [];
    private List<BrandInfo> _brandDetails = [];
    private List<SizeInfo> _sizes = [];
    private List<ColourInfo> _colours = [];
    private readonly List<ExistingProduct> _products = [];
    private readonly HashSet<string> _skus = new(StringComparer.OrdinalIgnoreCase);
    private readonly ISettingsService _settings;
    private readonly ISessionService _session;
    private readonly IStoreSettingsTable _store;
    private readonly IAppDatabase _database;
    private readonly ActionGuard _guard;
    private readonly IActorProvider _actors;

    private readonly IProductImageStore _images;
    private readonly IProductImages _imageLookup;

    public DbCatalogService(
        ISettingsService settings, ISessionService session, IStoreSettingsTable store, IAppDatabase database, ActionGuard guard, IActorProvider actors,
        IProductImageStore images, IProductImages imageLookup)
    {
        _images = images;
        _imageLookup = imageLookup;
        _settings = settings;
        _session = session;
        _store = store;
        _database = database;
        _guard = guard;
        _actors = actors;
        Refresh();
    }

    /// <summary>Reads every list again (after master data changed on the Master data page).</summary>
    public void Refresh()
    {
        _products.Clear();
        _skus.Clear();
        using var context = _database.Open();
        _brandDetails = [.. context.Brands.AsNoTracking().Where(b => b.IsActive).OrderBy(b => b.BrandId)
            .AsEnumerable().Select(b => new BrandInfo(CatalogQueries.Text(b.BrandId), b.BrandName, b.SkuCode ?? string.Empty, true))];
        _categories = [.. context.Categories.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.CategoryId).Select(c => c.CategoryName)];
        // Product types, sizes and colours keep their switched-off rows (marked inactive) so existing products still find their swatch and
        // order; the pickers of the Add product form offer only the active ones.
        _sizes = [.. context.Sizes.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.SizeId).AsEnumerable()
            .Select(s => new SizeInfo(s.SizeName, s.SortOrder, s.ProductTypeId is { } id ? CatalogQueries.Text(id) : string.Empty, s.IsActive))];
        _types = [.. context.ProductTypes.AsNoTracking().OrderBy(t => t.ProductTypeId).AsEnumerable().Select(t => new ProductTypeInfo(
            t.TypeName,
            // Whatever sizes the type has in the catalog are offered, also when its "requires size" flag is off: the flag must not hide sizes that exist.
            [.. _sizes.Where(s => s.IsActive && s.ProductTypeId == CatalogQueries.Text(t.ProductTypeId)).Select(s => s.Name)],
            CatalogQueries.Text(t.ProductTypeId),
            t.IsActive))];
        _colours = [.. context.Colors.AsNoTracking().OrderBy(c => c.ColorId).AsEnumerable()
            .Select(c => new ColourInfo(c.ColorName, c.HexCode ?? string.Empty, false, c.ColorFamily ?? string.Empty, c.IsActive))];

        // SKUs already stored stay unique for new products, and the stored products feed the duplicate check.
        foreach (var sku in context.ProductVariants.AsNoTracking().Select(v => v.Sku))
        {
            _skus.Add(sku);
        }

        var products = (from p in context.Products.AsNoTracking()
                        join b in context.Brands.AsNoTracking() on p.BrandId equals b.BrandId
                        join t in context.ProductTypes.AsNoTracking() on p.ProductTypeId equals t.ProductTypeId
                        where p.ModelLabel != null && p.ModelLabel != ""
                        orderby p.ProductId
                        select new { p.ProductId, Brand = b.BrandName, Type = t.TypeName, p.ModelLabel, p.ProductName }).ToList();
        _products.AddRange(products.Select(p => new ExistingProduct(
            CatalogQueries.Text(p.ProductId), new ProductIdentity(p.Brand, p.Type, p.ModelLabel!), p.ProductName)));
    }

    public string DefaultCurrencyCode => _settings.GetStore().BaseCurrency;

    public IReadOnlyList<ProductTypeInfo> ProductTypes => _types;

    public IReadOnlyList<string> Categories => _categories;

    public IReadOnlyList<string> Brands => [.. _brandDetails.Where(b => b.IsActive).Select(b => b.Name)];

    public IReadOnlyList<BrandInfo> BrandDetails => _brandDetails;

    public IReadOnlyList<ColourInfo> Colours => _colours;

    public IReadOnlyList<SizeInfo> Sizes => _sizes;

    public IReadOnlyList<ExistingProduct> ExistingProducts => _products;

    public IReadOnlySet<string> TakenSkus => _skus;

    public ExistingProduct? FindProductByBarcode(string barcode)
    {
        var code = barcode.Trim();
        if (code.Length == 0)
        {
            return null;
        }

        using var context = _database.Open();
        var productId = context.ProductVariants.AsNoTracking()
            .Where(v => v.IsActive && (v.SupplierBarcode == code || v.InternalBarcode == code))
            .Select(v => (int?)v.ProductId).FirstOrDefault();
        return productId is null ? null : _products.FirstOrDefault(p => p.Id == CatalogQueries.Text(productId.Value));
    }

    public async Task<IReadOnlyList<AddedArticle>> SaveAsync(NewProduct product)
    {
        ArgumentNullException.ThrowIfNull(product);
        _guard.Require(_actors.Current, Permission.AddProductOrReceiveStock);
        using var context = _database.Open();
        using var transaction = context.Database.BeginTransaction();

        // A product name is brand + type + model label, so that combination exists once.
        if (ProductDuplicateCheck.Find(_products, new ProductIdentity(product.Brand, product.ProductType, product.ModelLabel)) is { } duplicate)
        {
            throw new InvalidOperationException($"{duplicate.Name} already exists.");
        }

        var brandId = BrandId(context, product.Brand);
        var typeId = TypeId(context, product.ProductType);
        var categoryId = CategoryId(context, product.Category);
        EnsureVariantChoices(context, typeId, product.Variants);

        var entity = new Product
        {
            ProductName = ProductNaming.Clean(product.Name),
            ModelLabel = ProductNaming.Clean(product.ModelLabel) is { Length: > 0 } model ? model : null,
            ProductTypeId = typeId,
            CategoryId = categoryId,
            BrandId = brandId,
            Description = product.Description.Length > 0 ? product.Description : null,
            CostPrice = Scaled.From(product.CostPrice ?? 0m),
            SellingPrice = Scaled.From(product.SellingPrice),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };
        context.Products.Add(entity);
        context.SaveChanges();

        var added = AddVariants(context, entity, product.Variants, product.SupplierBarcode, product.CostPrice, product.SellingPrice, product.Name);
        var choices = product.ImagePaths.Select((path, index) => new ImageChoice(null, path, index == product.MainImageIndex,
            product.ImageVariantSkus is { } skus && index < skus.Count ? skus[index] : null)).ToList();
        var imageChanges = await ApplyImagesAsync(context, entity.ProductId, choices);
        ProductImageNamer.Apply(context, entity.ProductId, entity.ProductName);
        AuditWriter.Add(context,
        [
            new AuditEvent(AuditEvents.ProductAdded, "products", CatalogQueries.Text(entity.ProductId), "name", null, entity.ProductName,
                _actors.Current.UserId, null, DateTime.UtcNow),
        ]);
        try
        {
            context.SaveChanges();
            transaction.Commit();
        }
        catch
        {
            _images.DeleteProduct(entity.ProductId);
            throw;
        }

        imageChanges.Finish(_images);
        _imageLookup.Invalidate();
        _products.Add(new ExistingProduct(
            CatalogQueries.Text(entity.ProductId),
            new ProductIdentity(product.Brand, product.ProductType, product.ModelLabel),
            product.Name));
        return added;
    }

    public async Task UpdateProductAsync(ProductEdit edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        _guard.Require(_actors.Current, Permission.EditProductDetailsAndPrices);
        using var context = _database.Open();
        using var transaction = context.Database.BeginTransaction();

        var category = ProductNaming.Clean(edit.Category);
        var brand = ProductNaming.Clean(edit.Brand);
        var type = ProductNaming.Clean(edit.ProductType);
        var brandId = BrandId(context, brand);
        var typeId = TypeId(context, type);
        var categoryId = CategoryId(context, category);

        var original = new ProductIdentity(edit.OriginalBrand, edit.OriginalProductType, edit.OriginalModelLabel);
        var knownId = _products.FirstOrDefault(existing => existing.Identity == original)?.Id;
        var productId = CatalogQueries.Id(knownId);
        if (productId == 0 && edit.Variants.Count > 0)
        {
            productId = context.ProductVariants.AsNoTracking().Where(v => v.VariantId == CatalogQueries.Id(edit.Variants[0].ArticleId))
                .Select(v => v.ProductId).FirstOrDefault();
        }

        var editedIdentity = new ProductIdentity(brand, type, ProductNaming.Clean(edit.ModelLabel));
        if (editedIdentity != original
            && ProductDuplicateCheck.Find(_products.Where(existing => existing.Id != CatalogQueries.Text(productId)), editedIdentity) is { } duplicate)
        {
            throw new InvalidOperationException($"{duplicate.Name} already exists.");
        }

        var product = context.Products.Find(productId) ?? throw new InvalidOperationException("The product does not exist.");
        var now = DateTime.UtcNow;
        var userId = AppDatabase.UserKey(_session.CurrentUser?.StaffId ?? 0);
        var changes = new List<(string Field, string? Old, string? New)>();
        void Track(string field, string? before, string? after)
        {
            if (!string.Equals(before ?? string.Empty, after ?? string.Empty, StringComparison.Ordinal))
            {
                changes.Add((field, before, after));
            }
        }

        var name = ProductNaming.Clean(edit.Name);
        var model = ProductNaming.Clean(edit.ModelLabel);
        Track("Name", product.ProductName, name);
        Track("ModelLabel", product.ModelLabel, model);
        Track("Description", product.Description, edit.Description);
        Track("Brand", context.Brands.Find(product.BrandId)?.BrandName, brand);
        Track("ProductType", context.ProductTypes.Find(product.ProductTypeId)?.TypeName, type);
        Track("Category", product.CategoryId is { } oldCategory ? context.Categories.Find(oldCategory)?.CategoryName : null, category);
        product.ProductName = name;
        product.ModelLabel = model.Length > 0 ? model : null;
        product.Description = edit.Description.Length > 0 ? edit.Description : null;
        product.BrandId = brandId;
        product.ProductTypeId = typeId;
        product.CategoryId = categoryId;
        product.UpdatedAt = now;

        // Variants are updated in place: SKU and barcode never change, and nothing is deleted.
        var variants = context.ProductVariants.Where(v => v.ProductId == productId).ToList();
        var edited = edit.Variants.ToDictionary(v => CatalogQueries.Id(v.ArticleId));
        var removed = edit.RemovedArticleIds.Select(CatalogQueries.Id).ToHashSet();
        foreach (var variant in variants)
        {
            if (removed.Contains(variant.VariantId))
            {
                Track($"IsActive {variant.Sku}", variant.IsActive.ToString(), false.ToString());
                variant.IsActive = false;
                variant.UpdatedAt = now;
                continue;
            }

            if (!edited.TryGetValue(variant.VariantId, out var change))
            {
                continue;
            }

            Track($"SellingPrice {variant.Sku}", Price(variant.SellingPrice ?? product.SellingPrice), Price(Scaled.From(change.SellingPrice)));
            variant.SellingPrice = Scaled.From(change.SellingPrice);
            if (edit.UpdateCost)
            {
                Track($"CostPrice {variant.Sku}", Price(variant.CostPrice ?? product.CostPrice), Price(Scaled.From(change.CostPrice ?? 0m)));
                variant.CostPrice = Scaled.From(change.CostPrice ?? 0m);
            }

            Track($"SupplierBarcode {variant.Sku}", variant.SupplierBarcode, edit.SupplierBarcode);
            variant.SupplierBarcode = edit.SupplierBarcode.Length > 0 ? edit.SupplierBarcode : null;
            variant.UpdatedAt = now;
        }

        // Stock added to variants that already exist: one "add" movement each. Quantities never go down here (that is a stock adjustment).
        if (edit.Receipts is { Count: > 0 })
        {
            var location = CatalogQueries.DefaultLocationId(context, _store);
            foreach (var receipt in edit.Receipts.Where(r => r.Quantity > 0))
            {
                var variantId = CatalogQueries.Id(receipt.ArticleId);
                var variant = variants.FirstOrDefault(v => v.VariantId == variantId) ?? throw new InvalidOperationException("The variant does not belong to this product.");
                StockLedger.Apply(context, new MovementEntry(
                    variant.VariantId, "add", receipt.Quantity, now, _session.CurrentUser?.StaffId ?? 0, location,
                    CostPrice: variant.CostPrice ?? product.CostPrice,
                    SellingPrice: variant.SellingPrice ?? product.SellingPrice));
                Track($"Stock {variant.Sku}", null, $"+{receipt.Quantity}");
            }
        }

        // Variants added in edit mode become new rows, each with its opening stock movement.
        var newVariants = edit.NewVariants.Where(v => v.OpeningStock > 0).ToList();
        EnsureVariantChoices(context, typeId, edit.NewVariants);
        context.SaveChanges();
        AddVariants(context, product, newVariants, edit.SupplierBarcode, null, 0m, name);
        var imageChanges = edit.Images is null ? ImageChanges.None : await ApplyImagesAsync(context, productId, edit.Images);
        ProductImageNamer.Apply(context, productId, name);

        changes.AddRange(imageChanges.Audit);
        foreach (var (field, before, after) in changes)
        {
            context.AuditLogs.Add(new AuditLog
            {
                EventType = "product_updated",
                EntityName = "products",
                EntityKey = CatalogQueries.Text(productId),
                FieldName = field,
                OldValue = before,
                NewValue = after,
                UserId = userId,
                CreatedAt = now,
            });
        }

        try
        {
            context.SaveChanges();
            transaction.Commit();
        }
        catch
        {
            imageChanges.Undo(_images);
            throw;
        }

        imageChanges.Finish(_images);
        _imageLookup.Invalidate();

        // Keep the duplicate check in step with the new brand, product type and model label.
        var index = _products.FindIndex(existing => existing.Identity == original);
        if (index >= 0)
        {
            _products[index] = _products[index] with { Identity = new ProductIdentity(brand, type, model), Name = name };
        }

    }

    /// <summary>Files to delete once the save is final (<see cref="Removed"/>) or if it fails (<see cref="Added"/>).</summary>
    private sealed record ImageChanges(List<StoredImage> Added, List<StoredImage> Removed, List<(string Field, string? Old, string? New)> Audit)
    {
        public static ImageChanges None => new([], [], []);

        public void Finish(IProductImageStore store)
        {
            foreach (var image in Removed)
            {
                store.Delete(image);
            }
        }

        public void Undo(IProductImageStore store)
        {
            foreach (var image in Added)
            {
                store.Delete(image);
            }
        }
    }

    /// <summary>
    /// Makes the product's pictures match <paramref name="choices"/>: stored pictures not listed are removed, picked files are imported (an unreadable
    /// file is skipped), and order and main picture are set. Rows are written here; files of removed pictures are deleted only after the commit.
    /// </summary>
    private async Task<ImageChanges> ApplyImagesAsync(EstoqDbContext context, int productId, IReadOnlyList<ImageChoice> choices)
    {
        var changes = ImageChanges.None;
        try
        {
            var stored = context.ProductImages.Where(i => i.ProductId == productId).ToList();
            var variantLinkChanged = false;
            var byId = stored.ToDictionary(i => CatalogQueries.Text(i.ProductImageId));
            var kept = new List<(ProductImage Row, ImageChoice Choice)>();
            var variantIds = context.ProductVariants.AsNoTracking().Where(v => v.ProductId == productId).Select(v => new { v.VariantId, v.Sku }).ToList();
            var idOfSku = variantIds.ToDictionary(v => v.Sku, v => v.VariantId, StringComparer.OrdinalIgnoreCase);
            var skuOfId = variantIds.ToDictionary(v => v.VariantId, v => v.Sku);
            foreach (var choice in choices.Take(ProductImageRules.MaxImages))
            {
                if (choice.ImageId is not null && byId.TryGetValue(choice.ImageId, out var existing))
                {
                    kept.Add((existing, choice));
                }
                else if (choice.SourcePath is { Length: > 0 } source)
                {
                    try
                    {
                        var file = await _images.ImportAsync(productId, source);
                        changes.Added.Add(file);
                        var row = new ProductImage { ProductId = productId, ImagePath = file.MasterPath, ThumbnailPath = file.ThumbnailPath, CreatedAt = DateTime.UtcNow };
                        context.ProductImages.Add(row);
                        kept.Add((row, choice));
                    }
                    catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
                    {
                        // An unreadable file is skipped; the others still save.
                    }
                }
            }

            // Audit lines (file names only, never the full path on the user's disk): one per removed and added picture, and the main picture's position.
            var diff = ImageDiff.Compare(
                [.. stored.OrderByDescending(i => i.IsMain).ThenBy(i => i.SortOrder).ThenBy(i => i.ProductImageId).Select(i => CatalogQueries.Text(i.ProductImageId))],
                stored.FirstOrDefault(i => i.IsMain) is { } oldMain ? CatalogQueries.Text(oldMain.ProductImageId) : null,
                [.. choices.Take(ProductImageRules.MaxImages).Select(c => new ImageSlot(c.ImageId, c.IsMain))]);
            foreach (var id in diff.RemovedIds)
            {
                changes.Audit.Add(("image_removed", "#" + id, null));
            }

            foreach (var name in choices.Take(ProductImageRules.MaxImages).Where(c => c.ImageId is null && c.SourcePath is { Length: > 0 }).Select(c => Path.GetFileName(c.SourcePath!)))
            {
                changes.Audit.Add(("image_added", null, name));
            }

            if (diff.OrderChanged)
            {
                changes.Audit.Add(("image_order", null, string.Join(",", choices.Take(ProductImageRules.MaxImages).Where(c => c.ImageId is not null).Select(c => "#" + c.ImageId))));
            }

            if (diff.MainChanged)
            {
                changes.Audit.Add(("image_main", diff.OldMainPosition.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    diff.NewMainPosition.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }

            var keptRows = kept.Select(k => k.Row).ToHashSet();
            foreach (var row in stored.Where(row => !keptRows.Contains(row)))
            {
                changes.Removed.Add(new StoredImage(row.ImagePath, row.ThumbnailPath));
                context.ProductImages.Remove(row);
            }

            // The first picture is the main one.
            for (var index = 0; index < kept.Count; index++)
            {
                kept[index].Row.SortOrder = index;
                kept[index].Row.IsMain = index == 0;
            }

            // The variant each picture shows; a SKU that is not (or no longer) a variant of this product leaves the picture on the whole product.
            foreach (var (row, choice) in kept)
            {
                if (choice.KeepVariant)
                {
                    continue;
                }

                int? target = choice.VariantSku is { Length: > 0 } sku && idOfSku.TryGetValue(sku, out var variantId) ? variantId : null;
                if (row.VariantId != target)
                {
                    if (row.ProductImageId != 0)
                    {
                        changes.Audit.Add(("image_variant", row.VariantId is { } old && skuOfId.TryGetValue(old, out var oldSku) ? oldSku : null,
                            target is { } now && skuOfId.TryGetValue(now, out var newSku) ? newSku : null));
                        variantLinkChanged = true;
                    }

                    row.VariantId = target;
                }
            }

            if (changes.Added.Count > 0 || changes.Removed.Count > 0 || diff.OrderChanged || variantLinkChanged)
            {
                var owner = context.Products.Find(productId);
                if (owner is not null)
                {
                    owner.UpdatedAt = DateTime.UtcNow;
                }
            }

            return changes;
        }
        catch
        {
            changes.Undo(_images);
            throw;
        }
    }

    private List<AddedArticle> AddVariants(
        EstoqDbContext context, Product product, IReadOnlyList<NewVariant> variants, string supplierBarcode, decimal? cost, decimal price, string name)
    {
        var added = new List<AddedArticle>();
        var userId = _session.CurrentUser?.StaffId ?? 0;
        var location = CatalogQueries.DefaultLocationId(context, _store);
        var now = DateTime.UtcNow;

        // The product's main barcode: the one its variants already carry, else its supplier barcode, else a generated one.
        var existingBarcodes = context.ProductVariants.Where(v => v.ProductId == product.ProductId && v.InternalBarcode != null)
            .Select(v => v.InternalBarcode!).ToList();
        var mainBarcode = existingBarcodes.Count > 0
            ? ProductBarcode.MainOf(existingBarcodes[0])
            : BarcodeAssigner.ChooseMain(supplierBarcode, product.ProductId, context.ProductVariants.Select(v => v.InternalBarcode!).ToHashSet());
        var variantNumber = ProductBarcode.NextNumber(existingBarcodes);

        // Variants without opening stock are not created, so their SKUs stay free.
        foreach (var variant in variants.Where(v => v.OpeningStock > 0))
        {
            var sizeId = variant.Size is { Length: > 0 } size
                ? context.Sizes.Where(s => s.ProductTypeId == product.ProductTypeId && s.SizeName == size).Select(s => (int?)s.SizeId).FirstOrDefault()
                : null;
            var colourId = variant.Colour is { Length: > 0 } colour
                ? context.Colors.Where(c => c.ColorName == colour).Select(c => (int?)c.ColorId).FirstOrDefault()
                : null;
            var entity = new ProductVariant
            {
                ProductId = product.ProductId,
                SizeId = sizeId,
                ColorId = colourId,
                Sku = variant.Sku,
                SupplierBarcode = supplierBarcode.Length > 0 ? supplierBarcode : null,
                CostPrice = variant.CostPrice is { } own && Scaled.From(own) != product.CostPrice ? Scaled.From(own) : null,
                SellingPrice = variant.SellingPrice is { } sell && Scaled.From(sell) != product.SellingPrice ? Scaled.From(sell) : null,
                CreatedAt = now,
                UpdatedAt = now,
            };
            context.ProductVariants.Add(entity);
            context.SaveChanges();

            entity.InternalBarcode = ProductBarcode.ForVariant(mainBarcode, variantNumber++);
            StockLedger.Apply(context, new MovementEntry(
                entity.VariantId, "add", variant.OpeningStock, now, userId, location,
                CostPrice: variant.CostPrice is { } c ? Scaled.From(c) : null,
                SellingPrice: variant.SellingPrice is { } p ? Scaled.From(p) : null));
            _skus.Add(variant.Sku);
            added.Add(new AddedArticle(
                CatalogQueries.Text(entity.VariantId), name, variant.Size, variant.Colour, variant.Sku, variant.OpeningStock,
                variant.CostPrice ?? cost, variant.SellingPrice ?? price, entity.InternalBarcode));
        }

        context.SaveChanges();
        return added;
    }

    private int BrandId(EstoqDbContext context, string value)
    {
        var name = ProductNaming.Clean(value);
        var existing = _brandDetails.FirstOrDefault(b => ProductNaming.Key(b.Name) == ProductNaming.Key(name));
        if (existing is not null)
        {
            return CatalogQueries.Id(existing.Id);
        }

        // A brand switched off on the Master data page comes back when someone enters it again.
        var brand = context.Brands.FirstOrDefault(b => b.BrandName == name);
        if (brand is null)
        {
            brand = new Brand { BrandName = name, SkuCode = CreateSkuCode(name, _brandDetails.Select(b => b.SkuCode)) };
            context.Brands.Add(brand);
        }
        else
        {
            brand.IsActive = true;
        }

        context.SaveChanges();
        _brandDetails.Add(new BrandInfo(CatalogQueries.Text(brand.BrandId), name, brand.SkuCode ?? string.Empty, true));
        return brand.BrandId;
    }

    private int? CategoryId(EstoqDbContext context, string value)
    {
        var name = ProductNaming.Clean(value);
        if (name.Length == 0)
        {
            return null;
        }

        var existing = _categories.FirstOrDefault(item => ProductNaming.Key(item) == ProductNaming.Key(name));
        var found = context.Categories.FirstOrDefault(c => c.CategoryName == (existing ?? name));
        if (found is not null)
        {
            if (!found.IsActive)
            {
                found.IsActive = true;
                context.SaveChanges();
                _categories.Add(found.CategoryName);
            }

            return found.CategoryId;
        }

        var category = new Category { CategoryName = name };
        context.Categories.Add(category);
        context.SaveChanges();
        _categories.Add(name);
        return category.CategoryId;
    }

    private int TypeId(EstoqDbContext context, string value)
    {
        var name = ProductNaming.Clean(value);
        var existing = _types.FirstOrDefault(item => ProductNaming.Key(item.Name) == ProductNaming.Key(name));
        if (existing is not null)
        {
            if (!existing.IsActive)
            {
                context.ProductTypes.Single(t => t.ProductTypeId == CatalogQueries.Id(existing.Id)).IsActive = true;
                context.SaveChanges();
                _types[_types.IndexOf(existing)] = existing with { IsActive = true };
            }

            return CatalogQueries.Id(existing.Id);
        }

        var codes = context.ProductTypes.Select(t => t.SkuCode).ToList().OfType<string>();
        var type = new ProductType { TypeName = name, SkuCode = CreateSkuCode(name, codes) };
        context.ProductTypes.Add(type);
        context.SaveChanges();
        _types.Add(new ProductTypeInfo(name, [], CatalogQueries.Text(type.ProductTypeId)));
        return type.ProductTypeId;
    }

    /// <summary>Sizes and colours typed in the form that the lists do not have yet are added.</summary>
    private void EnsureVariantChoices(EstoqDbContext context, int typeId, IReadOnlyList<NewVariant> variants)
    {
        var typeText = CatalogQueries.Text(typeId);
        foreach (var sizeName in variants.Select(v => v.Size).Where(v => !string.IsNullOrWhiteSpace(v))
                     .Select(v => ProductNaming.Clean(v)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (_sizes.Any(item => item.ProductTypeId == typeText && ProductNaming.Key(item.Name) == ProductNaming.Key(sizeName)))
            {
                continue;
            }

            var codes = context.Sizes.Select(s => s.SkuCode).ToList().OfType<string>();
            context.Sizes.Add(new Size
            {
                SizeName = sizeName,
                ProductTypeId = typeId,
                SkuCode = CreateSkuCode(sizeName, codes),
                Description = "Custom size",
                SortOrder = _sizes.Count,
            });
            context.SaveChanges();
            _sizes.Add(new SizeInfo(sizeName, _sizes.Count, typeText));
            var index = _types.FindIndex(t => t.Id == typeText);
            if (index >= 0)
            {
                _types[index] = _types[index] with { Sizes = [.. _types[index].Sizes, sizeName] };
            }
        }

        foreach (var colourName in variants.Select(v => v.Colour).Where(v => !string.IsNullOrWhiteSpace(v))
                     .Select(v => ProductNaming.Clean(v)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (_colours.Any(item => ProductNaming.Key(item.Key) == ProductNaming.Key(colourName)))
            {
                continue;
            }

            const string hex = Estoq.App.ViewModels.AddProduct.Swatch.CustomColourHex;
            var codes = context.Colors.Select(c => c.SkuCode).ToList().OfType<string>();
            context.Colors.Add(new Color
            {
                ColorName = colourName,
                SkuCode = CreateSkuCode(colourName, codes),
                HexCode = hex,
                ColorFamily = "Custom",
            });
            context.SaveChanges();
            _colours.Add(new ColourInfo(colourName, hex, false, "Custom"));
        }
    }

    private static string Price(long stored) => Scaled.ToDecimal(stored).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    private static string CreateSkuCode(string name, IEnumerable<string?> existingCodes) => Estoq.Core.MasterData.MasterDataRules.GenerateCode(name, existingCodes);
}
