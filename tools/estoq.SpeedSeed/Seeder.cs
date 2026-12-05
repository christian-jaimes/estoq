using System.Diagnostics;
using System.Globalization;
using Estoq.Core.Products;
using Microsoft.Data.Sqlite;

namespace Estoq.SpeedSeed;

/// <summary>
/// Fills an empty estoq database with a large store: master data, catalogue, staff, and years of sales, returns, voids and
/// stock movements, written in time order so every after_quantity and the cached on-hand stay consistent.
/// </summary>
internal sealed partial class Seeder(SqliteConnection c, int variantTarget, int saleTarget, int movementTarget, int years)
{
    private readonly Random _rng = new(48);
    private readonly long _scale = 100; // cents to the stored 4-decimal scale

    // Master data and catalogue
    private readonly List<(int Id, string Name)> _brands = [];
    private readonly List<(int Id, string Code, string Group, bool RequiresSize, int CategoryId, int CostMin, int CostMax, string Name)> _types = [];
    private readonly Dictionary<int, List<(int Id, string Name, string Code)>> _sizesByType = [];
    private readonly List<(int Id, string Name, string Code)> _colors = [];

    private int[] _variantProduct = [];
    private long[] _variantPrice = [];   // cents
    private long[] _variantCost = [];    // cents
    private int[] _onHand = [];
    private DateTime[] _lastAt = [];
    private bool[] _needsFix = [];
    private int[] _variantCreateDay = [];
    private int _variants;

    private int _locationId = 1;
    private int _baseCurrency, _vesCurrency, _copCurrency, _eurCurrency;
    private readonly List<int> _cashiers = [], _managers = [];
    private int _ownerId = 1;

    // Counters
    private long _movementId, _saleItemId, _paymentId, _adjustmentId, _auditId;
    private int _saleId, _returnId;
    private long _movementCount;

    private Stmt _insMovement = null!, _insSale = null!, _insItem = null!, _insPayment = null!, _insReturn = null!, _insReturnItem = null!,
        _insAdjustment = null!, _insAudit = null!, _updItemReturned = null!, _updSaleReturn = null!, _updSaleVoid = null!;

    private DateTime _start;
    private SqliteTransaction? _tx;

    private static readonly string[] Alpha = ["XS", "S", "M", "L", "XL", "XXL"];
    private static readonly string[] Waist = ["28", "30", "32", "34", "36", "38", "40"];
    private static readonly string[] Shoe = ["36", "37", "38", "39", "40", "41", "42", "43", "44", "45"];

    public void Run()
    {
        var watch = Stopwatch.StartNew();
        EnsureEmpty();
        Db.Exec(c, "PRAGMA synchronous=OFF; PRAGMA cache_size=-400000; PRAGMA temp_store=MEMORY; PRAGMA wal_autocheckpoint=20000;");
        _tx = c.BeginTransaction();
        Reference();
        Staff();
        MasterData();
        _tx.Commit();
        Console.WriteLine($"catalogue + master data: {watch.Elapsed.TotalSeconds:F0}s");

        _auditId = Id("SELECT coalesce(max(audit_log_id),0) FROM audit_logs");
        _tx = c.BeginTransaction();
        Prepare();
        Simulate(watch);
        _tx.Commit();
        Finish();
        Console.WriteLine($"done in {watch.Elapsed.TotalMinutes:F1} min");
    }

    private void EnsureEmpty()
    {
        foreach (var table in new[] { "products", "product_variants", "sales", "stock_movements", "brands", "locations" })
        {
            var n = Convert.ToInt64(Db.Scalar(c, $"SELECT count(*) FROM {table}"), CultureInfo.InvariantCulture);
            if (n != 0)
            {
                throw new InvalidOperationException($"{table} already holds {n} rows. Restore the pre-speed backup before seeding again.");
            }
        }
    }

    private long Id(string sql) => Convert.ToInt64(Db.Scalar(c, sql), CultureInfo.InvariantCulture);

    private void Reference()
    {
        var now = Db.Utc(DateTime.UtcNow);
        var currency = Stmt.Insert(c, "currencies", "currency_id", "currency_code", "is_active").Transaction(_tx);
        string[] codes = ["USD", "VES", "COP", "EUR"];
        for (var i = 0; i < codes.Length; i++)
        {
            currency.Run(i + 1, codes[i], 1);
        }

        _baseCurrency = 1; _vesCurrency = 2; _copCurrency = 3; _eurCurrency = 4;
        Stmt.Insert(c, "locations", "location_id", "location_code", "location_name", "location_type", "is_default", "is_active").Transaction(_tx)
            .Run(1, "MAIN", "Main store", "Store", 1, 1);
        var discount = Stmt.Insert(c, "discounts", "discount_percent", "is_active", "is_cashier_enabled", "is_manager_enabled", "is_owner_enabled", "updated_at").Transaction(_tx);
        foreach (var pct in new[] { 5, 10, 15, 20, 30 })
        {
            discount.Run(pct * 10_000L, 1, pct <= 10 ? 1 : 0, pct <= 20 ? 1 : 0, 1, now);
        }
    }

    private void Staff()
    {
        var owner = Db.Rows(c, "SELECT user_id, role FROM users");
        var existingCodes = Db.Rows(c, "SELECT user_code FROM users").Select(r => (string)r[0]!).ToHashSet();
        foreach (var row in owner)
        {
            var id = Convert.ToInt32(row[0], CultureInfo.InvariantCulture);
            switch ((string)row[1]!)
            {
                case "Owner": _ownerId = id; break;
                case "Manager": _managers.Add(id); break;
                default: _cashiers.Add(id); break;
            }
        }

        var insert = Stmt.Insert(c, "users", "user_id", "full_name", "email", "user_code", "password_hash", "role", "is_active", "created_at", "updated_at").Transaction(_tx);
        var next = (int)Id("SELECT max(user_id) FROM users") + 1;
        string[] names = ["Marta Quintero", "Luis Herrera", "Sofia Duarte", "Andres Pardo", "Camila Rojas", "Diego Salazar", "Valeria Mendez", "Tomas Blanco"];
        for (var i = 0; i < names.Length; i++)
        {
            string code;
            do { code = _rng.Next(100000, 999999).ToString(CultureInfo.InvariantCulture); } while (!existingCodes.Add(code));
            var role = i < 2 ? "Manager" : "Cashier";
            var id = next++;
            var created = Db.Utc(DateTime.UtcNow.AddYears(-years));
            insert.Run(id, names[i], role == "Manager" ? $"{names[i].Split(' ')[0].ToLowerInvariant()}.speed@estoq.test" : null, code, null, role, 1, created, created);
            (role == "Manager" ? _managers : _cashiers).Add(id);
        }
    }

    private void MasterData()
    {
        var now = Db.Utc(DateTime.UtcNow);
        // Categories
        string[] categories = ["Menswear", "Womenswear", "Kidswear", "Unisex", "Footwear", "Accessories", "Sportswear", "Outerwear", "Denim", "Formalwear", "Swimwear", "Underwear"];
        var cat = Stmt.Insert(c, "categories", "category_id", "category_name", "slug", "description", "is_active").Transaction(_tx);
        for (var i = 0; i < categories.Length; i++)
        {
            cat.Run(i + 1, categories[i], categories[i].ToLowerInvariant(), categories[i] + " for the speed check", 1);
        }

        // Colours
        (string Name, string Hex)[] colours =
        [("Black", "#000000"), ("White", "#FFFFFF"), ("Navy", "#1F2A44"), ("Grey", "#808080"), ("Charcoal", "#36454F"), ("Beige", "#D9C8A9"), ("Olive", "#708238"), ("Khaki", "#C3B091"),
         ("Red", "#C0262C"), ("Burgundy", "#800020"), ("Pink", "#E8A0B5"), ("Coral", "#F08080"), ("Orange", "#E8832A"), ("Mustard", "#D4A017"), ("Yellow", "#F2D43D"), ("Lime", "#A4C639"),
         ("Green", "#2E8B57"), ("Forest", "#228B22"), ("Teal", "#008080"), ("Turquoise", "#40B5AD"), ("Sky Blue", "#87CEEB"), ("Royal Blue", "#2A52BE"), ("Indigo", "#4B0082"), ("Lavender", "#B497BD"),
         ("Purple", "#6A0DAD"), ("Brown", "#7B4B2A"), ("Tan", "#C19A6B"), ("Cream", "#F5F0DC"), ("Silver", "#C0C0C0"), ("Gold", "#CFB53B"), ("Denim Blue", "#3B5B92"), ("Stone", "#B2AC9F"),
         ("Mint", "#98D8C0"), ("Rust", "#B7410E"), ("Plum", "#8E4585"), ("Sand", "#E1C699")];
        var col = Stmt.Insert(c, "colors", "color_id", "color_name", "sku_code", "hex_code", "color_family", "finish", "is_active").Transaction(_tx);
        var usedCodes = new HashSet<string>();
        for (var i = 0; i < colours.Length; i++)
        {
            var code = UniqueCode(colours[i].Name, usedCodes);
            col.Run(i + 1, colours[i].Name, code, colours[i].Hex, colours[i].Name, "Solid", 1);
            _colors.Add((i + 1, colours[i].Name, code));
        }

        // Product types and their sizes
        (string Name, string Dept, string Group, int Cat, int Min, int Max)[] types =
        [("T-Shirt", "Tops", "A", 4, 4, 14), ("Polo Shirt", "Tops", "A", 1, 8, 24), ("Dress Shirt", "Tops", "A", 10, 12, 40), ("Blouse", "Tops", "A", 2, 10, 32), ("Sweater", "Tops", "A", 4, 14, 50),
         ("Hoodie", "Tops", "A", 7, 16, 48), ("Tank Top", "Tops", "A", 7, 3, 12), ("Cardigan", "Tops", "A", 2, 14, 44), ("Jeans", "Bottoms", "W", 9, 14, 55), ("Chinos", "Bottoms", "W", 1, 12, 38),
         ("Shorts", "Bottoms", "A", 4, 6, 22), ("Skirt", "Bottoms", "A", 2, 8, 30), ("Leggings", "Bottoms", "A", 7, 6, 24), ("Joggers", "Bottoms", "A", 7, 10, 32), ("Dress Pants", "Bottoms", "W", 10, 16, 48),
         ("Jacket", "Outerwear", "A", 8, 24, 90), ("Coat", "Outerwear", "A", 8, 40, 150), ("Blazer", "Outerwear", "A", 10, 30, 110), ("Vest", "Outerwear", "A", 8, 14, 50), ("Raincoat", "Outerwear", "A", 8, 20, 70),
         ("Dress", "Dresses", "A", 2, 14, 70), ("Jumpsuit", "Dresses", "A", 2, 18, 60), ("Sneakers", "Footwear", "S", 5, 20, 90), ("Boots", "Footwear", "S", 5, 30, 120), ("Sandals", "Footwear", "S", 5, 8, 36),
         ("Loafers", "Footwear", "S", 5, 24, 90), ("Heels", "Footwear", "S", 5, 20, 80), ("Belt", "Accessories", "O", 6, 5, 25), ("Cap", "Accessories", "O", 6, 4, 18), ("Scarf", "Accessories", "O", 6, 5, 28),
         ("Socks", "Accessories", "A", 6, 1, 6), ("Underwear", "Underwear", "A", 12, 2, 10), ("Swim Trunks", "Swimwear", "A", 11, 7, 28), ("Bikini", "Swimwear", "A", 11, 8, 32), ("Handbag", "Accessories", "O", 6, 20, 120),
         ("Wallet", "Accessories", "O", 6, 8, 45), ("Tie", "Accessories", "O", 10, 6, 26), ("Gloves", "Accessories", "A", 6, 6, 30), ("Sunglasses", "Accessories", "O", 6, 10, 70), ("Pajamas", "Underwear", "A", 12, 10, 36)];
        var typeInsert = Stmt.Insert(c, "product_types", "product_type_id", "type_name", "default_category_id", "sku_code", "description", "department", "requires_size", "is_active").Transaction(_tx);
        var sizeInsert = Stmt.Insert(c, "sizes", "size_id", "size_name", "product_type_id", "sku_code", "description", "sort_order", "is_active").Transaction(_tx);
        var typeCodes = new HashSet<string>();
        var sizeId = 1;
        for (var i = 0; i < types.Length; i++)
        {
            var t = types[i];
            var requires = t.Group != "O";
            var code = UniqueCode(t.Name, typeCodes);
            typeInsert.Run(i + 1, t.Name, t.Cat, code, t.Name + " (speed check)", t.Dept, requires ? 1 : 0, 1);
            _types.Add((i + 1, code, t.Group, requires, t.Cat, t.Min, t.Max, t.Name));
            var list = new List<(int, string, string)>();
            if (requires)
            {
                var names = t.Group switch { "W" => Waist, "S" => Shoe, _ => Alpha };
                for (var s = 0; s < names.Length; s++)
                {
                    sizeInsert.Run(sizeId, names[s], i + 1, names[s], null, s + 1, 1);
                    list.Add((sizeId++, names[s], names[s]));
                }
            }

            _sizesByType[i + 1] = list;
        }

        // Brands
        string[] first = ["Atlas", "Nova", "Harbor", "Summit", "Ember", "Cedar", "Lumen", "Onyx", "Willow", "Falcon", "Granite", "Juniper", "Kestrel", "Marlow", "Orchid", "Pioneer", "Quill", "Raven", "Sable", "Tundra"];
        string[] second = ["Co", "Works", "Studio", "Label", "House", "Supply", "Apparel", "Goods"];
        var brand = Stmt.Insert(c, "brands", "brand_id", "brand_name", "sku_code", "country_of_origin", "price_tier", "default_supplier", "website", "is_active").Transaction(_tx);
        var brandCodes = new HashSet<string>();
        string[] tiers = ["Budget", "Mid-Market", "Premium", "Luxury"];
        var b = 0;
        foreach (var f in first)
        {
            foreach (var s in second.Take(4))
            {
                var name = $"{f} {s}";
                brand.Run(++b, name, UniqueCode(name, brandCodes), "Various", tiers[_rng.Next(tiers.Length)], name + " Wholesale", null, 1);
                _brands.Add((b, name));
            }
        }
    }

    private static string UniqueCode(string name, HashSet<string> used)
    {
        var letters = new string(name.Where(char.IsLetter).ToArray()).ToUpperInvariant();
        var baseCode = letters.Length >= 3 ? letters[..3] : letters.PadRight(3, 'X');
        var code = baseCode;
        for (var n = 2; !used.Add(code); n++)
        {
            code = baseCode + n.ToString(CultureInfo.InvariantCulture);
        }

        return code;
    }

    private sealed record ProductSpec(int CreateDay, int BrandId, string BrandName, int TypeIndex, string Model, List<(int SizeId, string SizeCode, int ColorId, string ColorCode)> Variants, long CostCents, long PriceCents);

    private List<ProductSpec> BuildSpecs(int totalDays)
    {
        var specs = new List<ProductSpec>();
        var modelCounter = new Dictionary<(int, int), int>();
        string[] styles = ["Classic", "Slim", "Relaxed", "Essential", "Heritage", "Urban", "Studio", "Weekend", "Signature", "Core", "Modern", "Vintage"];
        var variants = 0;
        while (variants < variantTarget)
        {
            var type = _types[WeightedType()];
            var brand = _brands[(int)(_brands.Count * Math.Pow(_rng.NextDouble(), 1.4))];
            var key = (brand.Id, type.Id);
            modelCounter[key] = modelCounter.GetValueOrDefault(key) + 1;
            var model = $"{styles[_rng.Next(styles.Length)]} {modelCounter[key]:D3}";
            var sizes = _sizesByType[type.Id];
            var chosenSizes = sizes.Count == 0 ? [] : sizes.Skip(_rng.Next(0, Math.Max(1, sizes.Count / 3))).Take(_rng.Next(Math.Max(3, sizes.Count / 2), sizes.Count + 1)).ToList();
            var colourCount = _rng.Next(1, 5);
            var picked = Enumerable.Range(0, _colors.Count).OrderBy(_ => _rng.Next()).Take(colourCount).ToList();
            var list = new List<(int, string, int, string)>();
            foreach (var colour in picked)
            {
                if (chosenSizes.Count == 0)
                {
                    list.Add((0, "", _colors[colour].Id, _colors[colour].Code));
                }
                else
                {
                    foreach (var size in chosenSizes)
                    {
                        list.Add((size.Id, size.Code, _colors[colour].Id, _colors[colour].Code));
                    }
                }
            }

            if (variants + list.Count > variantTarget)
            {
                list = list.Take(variantTarget - variants).ToList();
            }

            var cost = _rng.Next(type.CostMin, type.CostMax + 1) * 100L;
            var price = (long)(Math.Round(cost / 100.0 * (1.7 + _rng.NextDouble() * 1.1)) * 100) - 1; // ends in .99-ish
            specs.Add(new ProductSpec((int)(totalDays * Math.Pow(_rng.NextDouble(), 1.7)), brand.Id, brand.Name, type.Id - 1, model, list, cost, price));
            variants += list.Count;
        }

        return [.. specs.OrderBy(s => s.CreateDay)];
    }

    private int WeightedType()
    {
        // Tops, bottoms and footwear sell the most.
        var u = _rng.NextDouble();
        return (int)(_types.Count * Math.Pow(u, 1.2));
    }
}
