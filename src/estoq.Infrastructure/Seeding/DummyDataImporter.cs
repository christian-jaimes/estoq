using System.Globalization;
using Estoq.Core.Products;
using Estoq.Infrastructure.Persistence;
using Estoq.Infrastructure.Persistence.Entities;

namespace Estoq.Infrastructure.Seeding;

public sealed record ImportSummary(
    int Users, int Products, int Variants, int Sales, int SaleItems, int Payments, int Returns, int Movements);

/// <summary>
/// Loads the development CSV files (<c>data/dummy_*.csv</c>) into an empty database, replacing every legacy
/// identifier (hex, UUID, ART-1001, MOV-10001) with a new integer id. Used to test the data layer with realistic
/// data and by the development build; never part of a release. Local times in the files become UTC.
/// </summary>
public sealed class DummyDataImporter(EstoqDbContext context, string folder, TimeZoneInfo? zone = null)
{
    private readonly TimeZoneInfo _zone = zone ?? TimeZoneInfo.Local;
    private readonly Dictionary<string, int> _users = [];
    private readonly Dictionary<string, int> _locations = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _currencies = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _brands = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _categories = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _types = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _colors = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(int Type, string Name), int> _sizes = [];
    private readonly Dictionary<string, int> _typeByCode = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _variants = [];
    private readonly Dictionary<string, int> _sales = [];
    private readonly Dictionary<(int Sale, int Line), int> _saleItems = [];

    public ImportSummary Import()
    {
        if (context.Users.Any())
        {
            throw new InvalidOperationException("The database is not empty; the importer only fills a new one.");
        }

        using var transaction = context.Database.BeginTransaction();
        Users();
        Locations();
        MasterData();
        Currencies();
        Settings();
        var (products, variants) = Catalogue();
        var (sales, items, payments) = SalesWithLines();
        var returns = Returns();
        var movements = Movements();
        Notifications();
        context.SaveChanges();
        transaction.Commit();
        return new ImportSummary(_users.Count, products, variants, sales, items, payments, returns, movements);
    }

    private CsvTable Open(string name) => CsvTable.Load(Path.Combine(folder, name));

    private DateTime Utc(string text, string format = "yyyy-MM-dd HH:mm:ss")
    {
        var local = DateTime.ParseExact(text, format, CultureInfo.InvariantCulture);
        return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), _zone);
    }

    private static decimal Number(string text) =>
        text.Length == 0 ? 0m : decimal.Parse(text, CultureInfo.InvariantCulture);

    private static bool Flag(string text) => text.Equals("true", StringComparison.OrdinalIgnoreCase);

    private static string? OrNull(string text) => text.Length == 0 ? null : text;

    private void Users()
    {
        var table = Open("dummy_staff.csv");
        var staff = new List<(string Key, User User)>();
        foreach (var row in table.Rows)
        {
            var user = new User
            {
                FullName = table.Get(row, "full_name"),
                Email = OrNull(table.Get(row, "email")),
                UserCode = table.Get(row, "user_code"),
                PasswordHash = OrNull(table.Get(row, "password_hash")),
                Role = table.Get(row, "role"),
                PhotoPath = OrNull(table.Get(row, "photo_path")),
                IsActive = table.Get(row, "status").Equals("Active", StringComparison.OrdinalIgnoreCase),
                CreatedAt = Utc(table.Get(row, "created_at")),
                UpdatedAt = Utc(table.Get(row, "updated_at")),
            };
            context.Users.Add(user);
            staff.Add((table.Get(row, "staff_id"), user));
        }

        context.SaveChanges();
        foreach (var (key, user) in staff)
        {
            _users[key] = user.UserId;
        }

        var preferences = Open("dummy_user_preferences.csv");
        foreach (var row in preferences.Rows)
        {
            context.UserPreferences.Add(new UserPreference
            {
                UserId = _users[preferences.Get(row, "staff_id")],
                AppLanguage = preferences.Get(row, "language"),
                Theme = preferences.Get(row, "theme"),
                DateFormat = preferences.Get(row, "date_format"),
                TimeFormat = preferences.Get(row, "time_format"),
                FirstDayOfWeek = preferences.Get(row, "first_day_of_week"),
                GlassFrostPercent = int.Parse(preferences.Get(row, "glass_frost_percent"), CultureInfo.InvariantCulture),
                GlassTransparencyPercent = int.Parse(preferences.Get(row, "glass_transparency_percent"), CultureInfo.InvariantCulture),
                UpdatedAt = Utc(preferences.Get(row, "updated_at")),
            });
        }

        context.SaveChanges();
    }

    private void Locations()
    {
        var table = Open("dummy_locations.csv");
        var added = new List<Location>();
        foreach (var row in table.Rows)
        {
            var location = new Location
            {
                LocationCode = table.Get(row, "location_code"),
                LocationName = table.Get(row, "location_name"),
                LocationType = table.Get(row, "location_type"),
                IsDefault = Flag(table.Get(row, "is_default")),
                IsActive = Flag(table.Get(row, "is_active")),
            };
            context.Locations.Add(location);
            added.Add(location);
        }

        context.SaveChanges();
        foreach (var location in added)
        {
            _locations[location.LocationCode] = location.LocationId;
        }
    }

    private void MasterData()
    {
        var brands = Open("dummy_brands.csv");
        var brandList = new List<Brand>();
        foreach (var row in brands.Rows)
        {
            var brand = new Brand
            {
                BrandName = brands.Get(row, "brand_name"),
                SkuCode = OrNull(brands.Get(row, "sku_code")),
                CountryOfOrigin = OrNull(brands.Get(row, "country_of_origin")),
                PriceTier = OrNull(brands.Get(row, "price_tier")),
                DefaultSupplier = OrNull(brands.Get(row, "default_supplier")),
                Website = OrNull(brands.Get(row, "website")),
                IsActive = Flag(brands.Get(row, "is_active")),
            };
            context.Brands.Add(brand);
            brandList.Add(brand);
        }

        var categories = Open("dummy_categories.csv");
        var categoryRows = new List<(string Key, Category Category)>();
        foreach (var row in categories.Rows)
        {
            var category = new Category
            {
                CategoryName = categories.Get(row, "category_name"),
                Slug = OrNull(categories.Get(row, "slug")),
                Description = OrNull(categories.Get(row, "description")),
                IsActive = Flag(categories.Get(row, "is_active")),
            };
            context.Categories.Add(category);
            categoryRows.Add((categories.Get(row, "category_id"), category));
        }

        var colors = Open("dummy_colors.csv");
        var colorList = new List<Color>();
        foreach (var row in colors.Rows)
        {
            var color = new Color
            {
                ColorName = colors.Get(row, "color_name"),
                SkuCode = OrNull(colors.Get(row, "sku_code")),
                HexCode = OrNull(colors.Get(row, "hex_code")),
                ColorFamily = OrNull(colors.Get(row, "color_family")),
                Finish = OrNull(colors.Get(row, "finish")),
                IsActive = Flag(colors.Get(row, "is_active")),
            };
            context.Colors.Add(color);
            colorList.Add(color);
        }

        context.SaveChanges();
        brandList.ForEach(b => _brands[b.BrandName] = b.BrandId);
        colorList.ForEach(c => _colors[c.ColorName] = c.ColorId);
        var categoryByLegacy = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, category) in categoryRows)
        {
            _categories[category.CategoryName] = category.CategoryId;
            categoryByLegacy[key] = category.CategoryId;
        }

        var types = Open("dummy_product_types.csv");
        var typeRows = new List<(string Key, ProductType Type)>();
        foreach (var row in types.Rows)
        {
            var type = new ProductType
            {
                TypeName = types.Get(row, "type_name"),
                DefaultCategoryId = categoryByLegacy.TryGetValue(types.Get(row, "default_category_id"), out var categoryId)
                    ? categoryId
                    : null,
                SkuCode = OrNull(types.Get(row, "sku_code")),
                Description = OrNull(types.Get(row, "description")),
                Department = OrNull(types.Get(row, "department")),
                RequiresSize = Flag(types.Get(row, "requires_size")),
            };
            context.ProductTypes.Add(type);
            typeRows.Add((types.Get(row, "type_id"), type));
        }

        context.SaveChanges();
        foreach (var (key, type) in typeRows)
        {
            _types[type.TypeName] = type.ProductTypeId;
            _typeByCode[key] = type.ProductTypeId;
        }

        // dummy_sizes.csv has unnamed spare columns: 0 id, 1 name, 2 type, 5 sku code, 6 description.
        var sizes = Open("dummy_sizes.csv");
        var order = new Dictionary<int, int>();
        foreach (var row in sizes.Rows)
        {
            if (row.Length < 3 || !_typeByCode.TryGetValue(row[2].Trim(), out var typeId))
            {
                continue;
            }

            var name = row[1].Trim();
            if (_sizes.ContainsKey((typeId, name.ToUpperInvariant())))
            {
                continue;
            }

            order[typeId] = order.GetValueOrDefault(typeId) + 1;
            var size = new Size
            {
                SizeName = name,
                ProductTypeId = typeId,
                SkuCode = row.Length > 5 ? OrNull(row[5].Trim()) : null,
                Description = row.Length > 6 ? OrNull(row[6].Trim()) : null,
                SortOrder = order[typeId],
            };
            context.Sizes.Add(size);
            _sizes[(typeId, name.ToUpperInvariant())] = 0;
        }

        context.SaveChanges();
        foreach (var size in context.Sizes.Where(s => s.ProductTypeId != null))
        {
            _sizes[(size.ProductTypeId!.Value, size.SizeName.ToUpperInvariant())] = size.SizeId;
        }
    }

    private int Currency(string code)
    {
        var key = code.Trim().ToUpperInvariant();
        if (!_currencies.TryGetValue(key, out var id))
        {
            var currency = new Currency { CurrencyCode = key };
            context.Currencies.Add(currency);
            context.SaveChanges();
            id = currency.CurrencyId;
            _currencies[key] = id;
        }

        return id;
    }

    private void Currencies()
    {
        var rates = Open("dummy_exchange_rates.csv");
        foreach (var row in rates.Rows)
        {
            context.ExchangeRates.Add(new ExchangeRate
            {
                CurrencyId = Currency(rates.Get(row, "currency")),
                RateToBase = Scaled.From(Number(rates.Get(row, "rate_to_base"))),
                EffectiveAt = Utc(rates.Get(row, "effective_at")),
                UserId = _users[rates.Get(row, "staff_id")],
                CreatedAt = Utc(rates.Get(row, "created_at")),
            });
        }

        context.SaveChanges();
    }

    private void Settings()
    {
        var settings = Open("dummy_store_settings.csv");
        foreach (var row in settings.Rows)
        {
            var key = settings.Get(row, "setting_key");
            var value = settings.Get(row, "setting_value");
            if (key == "base_currency")
            {
                Currency(value);
            }
            else if (key == "accepted_currencies")
            {
                foreach (var code in value.Split('|', StringSplitOptions.RemoveEmptyEntries))
                {
                    Currency(code);
                }
            }

            context.StoreSettings.Add(new StoreSetting
            {
                SettingKey = key,
                SettingValue = value,
                UpdatedAt = Utc(settings.Get(row, "updated_at")),
                UserId = _users.GetValueOrDefault(settings.Get(row, "staff_id")),
            });
        }

        var discounts = Open("dummy_discount.csv");
        foreach (var row in discounts.Rows)
        {
            context.Discounts.Add(new Discount
            {
                DiscountPercent = Scaled.From(Number(discounts.Get(row, "discount"))),
                IsActive = Flag(discounts.Get(row, "is_active")),
                IsCashierEnabled = Flag(discounts.Get(row, "cashier_enabled")),
                IsManagerEnabled = Flag(discounts.Get(row, "manager_enabled")),
                IsOwnerEnabled = Flag(discounts.Get(row, "owner_enabled")),
                UpdatedAt = Utc(discounts.Get(row, "update_at"), "dd-MM-yy"),
            });
        }

        context.SaveChanges();
    }

    private (int Products, int Variants) Catalogue()
    {
        var table = Open("dummy_article.csv");
        var products = new Dictionary<string, Product>(StringComparer.Ordinal);
        var variants = new List<(string Key, Product Product, ProductVariant Variant)>();
        var created = DateTime.UtcNow;
        foreach (var row in table.Rows)
        {
            var brandName = table.Get(row, "brand_name");
            var typeName = table.Get(row, "product_type");
            var model = table.Get(row, "model_label");
            var brandId = _brands.TryGetValue(brandName, out var b) ? b : AddBrand(brandName);
            var typeId = _types.TryGetValue(typeName, out var t) ? t : AddType(typeName);
            var cost = Scaled.From(Number(table.Get(row, "standard_cost_price")));
            var price = Scaled.From(Number(table.Get(row, "retail_selling_price")));

            var productKey = $"{brandId}|{typeId}|{ProductNaming.Key(model)}";
            if (!products.TryGetValue(productKey, out var product))
            {
                product = new Product
                {
                    ProductName = ProductNaming.GenerateName(brandName, typeName, model),
                    ModelLabel = OrNull(model),
                    ProductTypeId = typeId,
                    BrandId = brandId,
                    CategoryId = _categories.TryGetValue(table.Get(row, "category_name"), out var c) ? c : null,
                    Description = OrNull(table.Get(row, "article_description")),
                    CostPrice = cost,
                    SellingPrice = price,
                    IsActive = true,
                    CreatedAt = created,
                    UpdatedAt = created,
                };
                products[productKey] = product;
                context.Products.Add(product);
            }

            var sizeName = table.Get(row, "size");
            variants.Add((table.Get(row, "article_id"), product, new ProductVariant
            {
                SizeId = sizeName.Length == 0 ? null : SizeId(typeId, sizeName),
                ColorId = _colors.TryGetValue(table.Get(row, "color"), out var color) ? color : null,
                Sku = table.Get(row, "sku"),
                SupplierBarcode = OrNull(table.Get(row, "supplier_barcode")),
                CostPrice = cost == product.CostPrice ? null : cost,
                SellingPrice = price == product.SellingPrice ? null : price,
                IsActive = Flag(table.Get(row, "is_active")),
                CreatedAt = created,
                UpdatedAt = created,
            }));
        }

        context.SaveChanges();
        foreach (var (_, product, variant) in variants)
        {
            variant.ProductId = product.ProductId;
            context.ProductVariants.Add(variant);
        }

        context.SaveChanges();
        foreach (var (key, _, variant) in variants)
        {
            _variants[key] = variant.VariantId;
            variant.InternalBarcode = InternalBarcode.FromSequence(variant.VariantId);
        }

        context.SaveChanges();
        return (products.Count, variants.Count);
    }

    private int AddBrand(string name)
    {
        var brand = new Brand { BrandName = name };
        context.Brands.Add(brand);
        context.SaveChanges();
        _brands[name] = brand.BrandId;
        return brand.BrandId;
    }

    private int AddType(string name)
    {
        var type = new ProductType { TypeName = name };
        context.ProductTypes.Add(type);
        context.SaveChanges();
        _types[name] = type.ProductTypeId;
        return type.ProductTypeId;
    }

    private int SizeId(int typeId, string name)
    {
        var key = (typeId, name.ToUpperInvariant());
        if (!_sizes.TryGetValue(key, out var id))
        {
            var size = new Size { SizeName = name, ProductTypeId = typeId, SortOrder = 1000 };
            context.Sizes.Add(size);
            context.SaveChanges();
            id = size.SizeId;
            _sizes[key] = id;
        }

        return id;
    }

    private (int Sales, int Items, int Payments) SalesWithLines()
    {
        var methods = context.PaymentMethods.ToDictionary(m => m.MethodCode, m => m.PaymentMethodId, StringComparer.OrdinalIgnoreCase);
        var table = Open("dummy_sales.csv");
        var byReceipt = new Dictionary<string, Sale>(StringComparer.Ordinal);
        foreach (var row in table.Rows)
        {
            var receipt = table.Get(row, "receipt_number");
            var sale = new Sale
            {
                ReceiptNumber = receipt,
                SoldAt = Utc(table.Get(row, "sold_at")),
                UserId = _users[table.Get(row, "staff_id")],
                Status = table.Get(row, "status"),
                CurrencyId = Currency(table.Get(row, "base_currency")),
                DiscountPercent = Scaled.From(Number(table.Get(row, "discount_percent"))),
                TaxPercent = Scaled.From(Number(table.Get(row, "tax_percent"))),
                TaxMode = table.Get(row, "tax_mode"),
                SubtotalAmount = Scaled.From(Number(table.Get(row, "subtotal_amount"))),
                DiscountAmount = Scaled.From(Number(table.Get(row, "discount_amount"))),
                TaxAmount = Scaled.From(Number(table.Get(row, "tax_amount"))),
                TotalAmount = Scaled.From(Number(table.Get(row, "total_amount"))),
                RefundedAmount = Scaled.From(Number(table.Get(row, "refunded_amount"))),
            };
            byReceipt[receipt] = sale;
            context.Sales.Add(sale);
        }

        var items = 0;
        var lines = Open("dummy_sale_lines.csv");
        foreach (var row in lines.Rows)
        {
            byReceipt[lines.Get(row, "receipt_number")].Items.Add(new SaleItem
            {
                LineNumber = int.Parse(lines.Get(row, "line_number"), CultureInfo.InvariantCulture),
                VariantId = _variants[lines.Get(row, "article_id")],
                Quantity = int.Parse(lines.Get(row, "quantity"), CultureInfo.InvariantCulture),
                ReturnedQuantity = int.Parse(lines.Get(row, "returned_quantity"), CultureInfo.InvariantCulture),
                UnitPrice = Scaled.From(Number(lines.Get(row, "unit_price"))),
                UnitCost = Scaled.From(Number(lines.Get(row, "unit_cost"))),
            });
            items++;
        }

        var payments = 0;
        var paid = Open("dummy_sale_payments.csv");
        foreach (var row in paid.Rows)
        {
            var amount = Number(paid.Get(row, "amount"));
            var rate = Number(paid.Get(row, "exchange_rate"));
            byReceipt[paid.Get(row, "receipt_number")].Payments.Add(new Payment
            {
                PaymentMethodId = methods[paid.Get(row, "payment_method")],
                CurrencyId = Currency(paid.Get(row, "currency")),
                Amount = Scaled.From(amount),
                ExchangeRate = Scaled.From(rate),
                BaseAmount = rate <= 0m ? 0 : Scaled.From(amount / rate),
                Direction = "in",
            });
            payments++;
        }

        context.SaveChanges();
        foreach (var (receipt, sale) in byReceipt)
        {
            _sales[receipt] = sale.SaleId;
            foreach (var item in sale.Items)
            {
                _saleItems[(sale.SaleId, item.LineNumber)] = item.SaleItemId;
            }
        }

        NumberSequence.RaiseTo(context, EstoqDbContext.ReceiptCounter, byReceipt.Keys.Max(k => long.Parse(k, CultureInfo.InvariantCulture)));
        return (byReceipt.Count, items, payments);
    }

    private int Returns()
    {
        var table = Open("dummy_returns.csv");
        long highest = 0;
        foreach (var row in table.Rows)
        {
            var number = table.Get(row, "return_number");
            context.Returns.Add(new SaleReturn
            {
                ReturnNumber = number,
                SaleId = _sales[table.Get(row, "receipt_number")],
                UserId = _users[table.Get(row, "staff_id")],
                ReturnType = table.Get(row, "return_type").ToLowerInvariant(),
                Reason = OrNull(table.Get(row, "reason")),
                Note = OrNull(table.Get(row, "note")),
                RefundAmount = Scaled.From(Number(table.Get(row, "refund_amount"))),
                CreatedAt = Utc(table.Get(row, "created_at")),
            });
            highest = Math.Max(highest, long.Parse(number.Replace("R-", "", StringComparison.Ordinal), CultureInfo.InvariantCulture));
        }

        context.SaveChanges();
        NumberSequence.RaiseTo(context, EstoqDbContext.ReturnCounter, highest);
        return table.Rows.Count;
    }

    private int Movements()
    {
        var table = Open("dummy_stock_movements.csv");
        var ordered = table.Rows
            .Select(row => (Row: row, At: Utc(table.Get(row, "created_at"), "dd-MM-yy HH:mm"), Key: table.Get(row, "movement_id")))
            .OrderBy(m => m.At)
            .ThenBy(m => m.Key, StringComparer.Ordinal)
            .ToList();
        var onHand = new Dictionary<int, int>();
        foreach (var (row, at, _) in ordered)
        {
            var variantId = _variants[table.Get(row, "article_id")];
            var change = int.Parse(table.Get(row, "stock_quantity"), CultureInfo.InvariantCulture);
            var after = onHand.GetValueOrDefault(variantId) + change;
            onHand[variantId] = after;
            var receipt = table.Get(row, "receipt_number");
            var location = table.Get(row, "location_code");
            context.StockMovements.Add(new StockMovement
            {
                VariantId = variantId,
                MovementType = table.Get(row, "movement_type"),
                ChangeQuantity = change,
                AfterQuantity = after,
                CostPrice = Scaled.From(Number(table.Get(row, "cost_price"))),
                SellingPrice = Scaled.From(Number(table.Get(row, "selling_price"))),
                LocationId = location.Length == 0 ? null : _locations[location],
                SaleId = receipt.Length == 0 ? null : _sales[receipt],
                MovementDescription = OrNull(table.Get(row, "movement_description")),
                UserId = _users[table.Get(row, "staff_id")],
                CreatedAt = at,
            });
        }

        context.SaveChanges();
        foreach (var (variantId, quantity) in onHand)
        {
            var variant = context.ProductVariants.Find(variantId)!;
            variant.OnHandQuantity = quantity;
            variant.NeedsStockCorrection = quantity < 0;
        }

        context.SaveChanges();
        return ordered.Count;
    }

    private void Notifications()
    {
        var table = Open("dummy_notifications.csv");
        foreach (var row in table.Rows)
        {
            context.Notifications.Add(new Notification
            {
                NotificationKind = table.Get(row, "notification_kind"),
                Tone = table.Get(row, "tone"),
                TitleArguments = OrNull(table.Get(row, "title_arguments")),
                DetailArguments = OrNull(table.Get(row, "detail_arguments")),
                TargetKind = OrNull(table.Get(row, "target_kind")),
                TargetKey = OrNull(table.Get(row, "target_id")),
                IsRead = Flag(table.Get(row, "is_read")),
                CreatedAt = Utc(table.Get(row, "created_at"), "dd-MM-yyyy HH:mm:ss"),
            });
        }

        context.SaveChanges();
    }
}
