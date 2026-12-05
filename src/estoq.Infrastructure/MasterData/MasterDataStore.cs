using System.Globalization;
using Estoq.Core.MasterData;
using Estoq.Core.Products;
using Estoq.Infrastructure.Auditing;
using Estoq.Infrastructure.Persistence;
using Estoq.Infrastructure.Persistence.Entities;
using Estoq.UseCases.Auditing;
using Microsoft.EntityFrameworkCore;

namespace Estoq.Infrastructure.MasterData;

/// <summary>
/// Reads and writes the five master data tables for the Master data page (docs/features/master-data.md): paged lists with
/// linked counts, saves with duplicate checks, removal of unused records and re-ordering of sizes. Every write is one transaction
/// with its audit rows. Callers check permissions first.
/// </summary>
public static class MasterDataStore
{
    /// <summary>The columns every kind is read into. EF cannot filter or sort on a positional record, so queries compose on this and map afterwards.</summary>
    private sealed class Row
    {
        public MasterKind Kind { get; set; }
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string Code { get; set; } = "";
        public string Text1 { get; set; } = "";
        public string Text2 { get; set; } = "";
        public string Text3 { get; set; } = "";
        public string Text4 { get; set; } = "";
        public int? ParentId { get; set; }
        public string ParentName { get; set; } = "";
        public bool Flag { get; set; }
        public bool IsActive { get; set; }
        public int SortOrder { get; set; }
        public int LinkedCount { get; set; }
        public int SecondaryCount { get; set; }

        public MasterRecord ToRecord() => new(Kind, Id, Name, Code, Text1, Text2, Text3, Text4, ParentId, ParentName, Flag, IsActive, SortOrder, LinkedCount, SecondaryCount);
    }

    /// <summary>The table name written to <c>audit_logs.entity_name</c>.</summary>
    public static string TableName(MasterKind kind) => kind switch
    {
        MasterKind.ProductTypes => "product_types",
        MasterKind.Brands => "brands",
        MasterKind.Categories => "categories",
        MasterKind.Colors => "colors",
        MasterKind.Sizes => "sizes",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    // Reads

    /// <summary>One page of the table: <paramref name="skip"/> rows are skipped and up to <paramref name="size"/> read; one more tells whether a page follows.</summary>
    public static (IReadOnlyList<MasterRecord> Rows, bool HasMore) Page(EstoqDbContext context, MasterQuery query, int skip, int size)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(query);
        var rows = Ordered(Filtered(Records(context, query.Kind), query), query).Skip(skip).Take(size + 1).AsEnumerable().Select(r => r.ToRecord()).ToList();
        var hasMore = rows.Count > size;
        if (hasMore)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        return (rows, hasMore);
    }

    /// <summary>How many records the query matches.</summary>
    public static int Count(EstoqDbContext context, MasterQuery query)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(query);
        return Filtered(Records(context, query.Kind), query).Count();
    }

    /// <summary>The number of active records of every kind (the figure on each band).</summary>
    public static IReadOnlyDictionary<MasterKind, int> ActiveCounts(EstoqDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new Dictionary<MasterKind, int>
        {
            [MasterKind.ProductTypes] = context.ProductTypes.Count(t => t.IsActive),
            [MasterKind.Brands] = context.Brands.Count(b => b.IsActive),
            [MasterKind.Categories] = context.Categories.Count(c => c.IsActive),
            [MasterKind.Colors] = context.Colors.Count(c => c.IsActive),
            [MasterKind.Sizes] = context.Sizes.Count(s => s.IsActive),
        };
    }

    /// <summary>How many products and articles (variants) use the record, so a rename can say what it will change.</summary>
    public static MasterRenameImpact RenameImpact(EstoqDbContext context, MasterKind kind, int id)
    {
        ArgumentNullException.ThrowIfNull(context);
        var products = context.Products.AsNoTracking();
        var variants = context.ProductVariants.AsNoTracking();
        return kind switch
        {
            MasterKind.ProductTypes => Impact(products.Where(p => p.ProductTypeId == id), variants),
            MasterKind.Brands => Impact(products.Where(p => p.BrandId == id), variants),
            MasterKind.Categories => Impact(products.Where(p => p.CategoryId == id), variants),
            MasterKind.Colors => ImpactOf(variants.Where(v => v.ColorId == id)),
            MasterKind.Sizes => ImpactOf(variants.Where(v => v.SizeId == id)),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    private static MasterRenameImpact Impact(IQueryable<Product> products, IQueryable<ProductVariant> variants) =>
        new(products.Count(), variants.Count(v => products.Any(p => p.ProductId == v.ProductId)));

    private static MasterRenameImpact ImpactOf(IQueryable<ProductVariant> variants) =>
        new(variants.Select(v => v.ProductId).Distinct().Count(), variants.Count());

    /// <summary>One record with its counts, or null when it does not exist.</summary>
    public static MasterRecord? Get(EstoqDbContext context, MasterKind kind, int id)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Records(context, kind).Where(r => r.Id == id).AsEnumerable().Select(r => r.ToRecord()).FirstOrDefault();
    }

    /// <summary>
    /// The parents a record of <paramref name="kind"/> can have: product types for sizes, categories for product types (active ones, plus
    /// <paramref name="includeId"/> so a record keeps a parent that was switched off). Other kinds have none.
    /// </summary>
    public static IReadOnlyList<MasterChoice> Parents(EstoqDbContext context, MasterKind kind, int? includeId = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        return kind switch
        {
            MasterKind.Sizes => [.. context.ProductTypes.AsNoTracking().Where(t => t.IsActive || t.ProductTypeId == includeId)
                .OrderBy(t => t.TypeName).Select(t => new MasterChoice(t.ProductTypeId, t.TypeName))],
            MasterKind.ProductTypes => [.. context.Categories.AsNoTracking().Where(c => c.IsActive || c.CategoryId == includeId)
                .OrderBy(c => c.CategoryName).Select(c => new MasterChoice(c.CategoryId, c.CategoryName))],
            _ => [],
        };
    }

    /// <summary>Every product type, for the product type filter of the sizes table.</summary>
    public static IReadOnlyList<MasterChoice> ProductTypeChoices(EstoqDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return [.. context.ProductTypes.AsNoTracking().OrderBy(t => t.TypeName).Select(t => new MasterChoice(t.ProductTypeId, t.TypeName))];
    }

    private static IQueryable<Row> Records(EstoqDbContext context, MasterKind kind) => kind switch
    {
        MasterKind.ProductTypes =>
            from t in context.ProductTypes.AsNoTracking()
            select new Row
            {
                Kind = MasterKind.ProductTypes,
                Id = t.ProductTypeId,
                Name = t.TypeName,
                Code = t.SkuCode ?? "",
                Text1 = t.Department ?? "",
                Text2 = t.Description ?? "",
                Text3 = "",
                Text4 = "",
                ParentId = t.DefaultCategoryId,
                ParentName = t.DefaultCategoryId == null ? "" : context.Categories.Where(c => c.CategoryId == t.DefaultCategoryId).Select(c => c.CategoryName).FirstOrDefault() ?? "",
                Flag = t.RequiresSize,
                IsActive = t.IsActive,
                SortOrder = 0,
                LinkedCount = context.Products.Count(p => p.ProductTypeId == t.ProductTypeId),
                SecondaryCount = context.Sizes.Count(s => s.ProductTypeId == t.ProductTypeId),
            },
        MasterKind.Brands =>
            from b in context.Brands.AsNoTracking()
            select new Row
            {
                Kind = MasterKind.Brands,
                Id = b.BrandId,
                Name = b.BrandName,
                Code = b.SkuCode ?? "",
                Text1 = b.CountryOfOrigin ?? "",
                Text2 = b.PriceTier ?? "",
                Text3 = b.DefaultSupplier ?? "",
                Text4 = b.Website ?? "",
                ParentId = null,
                ParentName = "",
                Flag = false,
                IsActive = b.IsActive,
                SortOrder = 0,
                LinkedCount = context.Products.Count(p => p.BrandId == b.BrandId),
                SecondaryCount = 0,
            },
        MasterKind.Categories =>
            from c in context.Categories.AsNoTracking()
            select new Row
            {
                Kind = MasterKind.Categories,
                Id = c.CategoryId,
                Name = c.CategoryName,
                Code = "",
                Text1 = c.Slug ?? "",
                Text2 = c.Description ?? "",
                Text3 = "",
                Text4 = "",
                ParentId = null,
                ParentName = "",
                Flag = false,
                IsActive = c.IsActive,
                SortOrder = 0,
                LinkedCount = context.Products.Count(p => p.CategoryId == c.CategoryId),
                SecondaryCount = context.ProductTypes.Count(t => t.DefaultCategoryId == c.CategoryId),
            },
        MasterKind.Colors =>
            from c in context.Colors.AsNoTracking()
            select new Row
            {
                Kind = MasterKind.Colors,
                Id = c.ColorId,
                Name = c.ColorName,
                Code = c.SkuCode ?? "",
                Text1 = c.HexCode ?? "",
                Text2 = c.ColorFamily ?? "",
                Text3 = c.Finish ?? "",
                Text4 = "",
                ParentId = null,
                ParentName = "",
                Flag = false,
                IsActive = c.IsActive,
                SortOrder = 0,
                LinkedCount = context.ProductVariants.Count(v => v.ColorId == c.ColorId),
                SecondaryCount = 0,
            },
        MasterKind.Sizes =>
            from s in context.Sizes.AsNoTracking()
            select new Row
            {
                Kind = MasterKind.Sizes,
                Id = s.SizeId,
                Name = s.SizeName,
                Code = s.SkuCode ?? "",
                Text1 = s.Description ?? "",
                Text2 = "",
                Text3 = "",
                Text4 = "",
                ParentId = s.ProductTypeId,
                ParentName = s.ProductTypeId == null ? "" : context.ProductTypes.Where(t => t.ProductTypeId == s.ProductTypeId).Select(t => t.TypeName).FirstOrDefault() ?? "",
                Flag = false,
                IsActive = s.IsActive,
                SortOrder = s.SortOrder,
                LinkedCount = context.ProductVariants.Count(v => v.SizeId == s.SizeId),
                SecondaryCount = 0,
            },
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static IQueryable<Row> Filtered(IQueryable<Row> records, MasterQuery query)
    {
        if (query.Status == MasterStatus.Active)
        {
            records = records.Where(r => r.IsActive);
        }
        else if (query.Status == MasterStatus.Inactive)
        {
            records = records.Where(r => !r.IsActive);
        }

        if (query.ParentIds is { Count: > 0 } parents)
        {
            var ids = parents.Select(id => (int?)id).ToList();
            records = records.Where(r => ids.Contains(r.ParentId));
        }

        var text = ProductNaming.Clean(query.Search);
        if (text.Length > 0)
        {
            var pattern = QueryParts.Contains(text);
            records = records.Where(r =>
                EF.Functions.Like(r.Name, pattern, QueryParts.LikeEscape)
                || EF.Functions.Like(r.Code, pattern, QueryParts.LikeEscape)
                || EF.Functions.Like(r.ParentName, pattern, QueryParts.LikeEscape));
        }

        return records;
    }

    private static IQueryable<Row> Ordered(IQueryable<Row> records, MasterQuery query)
    {
        var d = query.Descending;
        return query.Sort switch
        {
            MasterSort.Linked => (d ? records.OrderByDescending(r => r.LinkedCount + r.SecondaryCount) : records.OrderBy(r => r.LinkedCount + r.SecondaryCount))
                .ThenBy(r => r.Name).ThenBy(r => r.Id),
            MasterSort.Status => (d ? records.OrderBy(r => r.IsActive) : records.OrderByDescending(r => r.IsActive))
                .ThenBy(r => r.Name).ThenBy(r => r.Id),
            MasterSort.Order => (d ? records.OrderByDescending(r => r.ParentName) : records.OrderBy(r => r.ParentName))
                .ThenBy(r => r.SortOrder).ThenBy(r => r.Id),
            _ => (d ? records.OrderByDescending(r => r.Name) : records.OrderBy(r => r.Name)).ThenBy(r => r.Id),
        };
    }

    // Writes

    /// <summary>Adds a record or updates the one with <see cref="MasterDraft.Id"/>. Checks the draft, duplicate names and codes, and audits every change.</summary>
    public static MasterSaveResult Save(EstoqDbContext context, MasterDraft draft, int userId, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(draft);
        var invalid = MasterDataRules.Validate(draft);
        if (invalid != MasterError.None)
        {
            return new MasterSaveResult(invalid, draft.Id);
        }

        var name = ProductNaming.Clean(draft.Name);
        var code = ProductNaming.Clean(draft.Code).ToUpperInvariant();
        using var transaction = context.Database.BeginTransaction();
        var taken = NameTaken(context, draft.Kind, draft.Id, name, draft.ParentId);
        if (taken)
        {
            return new MasterSaveResult(MasterError.NameTaken, draft.Id);
        }

        if (code.Length > 0 && CodeTaken(context, draft.Kind, draft.Id, code))
        {
            return new MasterSaveResult(MasterError.CodeTaken, draft.Id);
        }

        var table = TableName(draft.Kind);
        var before = draft.Id == 0 ? null : Snapshot(context, draft.Kind, draft.Id);
        if (draft.Id != 0 && before is null)
        {
            return new MasterSaveResult(MasterError.NotFound, draft.Id);
        }

        var id = Apply(context, draft, name, code);
        var after = Snapshot(context, draft.Kind, id)!;
        var key = id.ToString(CultureInfo.InvariantCulture);
        var events = before is null
            ? [new AuditEvent(AuditEvents.MasterDataAdded, table, key, "name", null, name, UserOrNull(userId), null, nowUtc)]
            : FieldChanges.Compare(AuditEvents.MasterDataUpdated, table, key, before, after, UserOrNull(userId), nowUtc);
        AuditWriter.Add(context, events);
        context.SaveChanges();
        transaction.Commit();
        return new MasterSaveResult(MasterError.None, id);
    }

    /// <summary>Removes an unused record. A record still used by products, articles, sizes or product types is refused with <see cref="MasterError.InUse"/>; deactivate it instead.</summary>
    public static MasterError Remove(EstoqDbContext context, MasterKind kind, int id, int userId, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var transaction = context.Database.BeginTransaction();
        var record = Get(context, kind, id);
        if (record is null)
        {
            return MasterError.NotFound;
        }

        if (!record.CanRemove)
        {
            return MasterError.InUse;
        }

        switch (kind)
        {
            case MasterKind.ProductTypes: context.ProductTypes.Remove(context.ProductTypes.Single(t => t.ProductTypeId == id)); break;
            case MasterKind.Brands: context.Brands.Remove(context.Brands.Single(b => b.BrandId == id)); break;
            case MasterKind.Categories: context.Categories.Remove(context.Categories.Single(c => c.CategoryId == id)); break;
            case MasterKind.Colors: context.Colors.Remove(context.Colors.Single(c => c.ColorId == id)); break;
            default: context.Sizes.Remove(context.Sizes.Single(s => s.SizeId == id)); break;
        }

        AuditWriter.Add(context,
        [
            new AuditEvent(AuditEvents.MasterDataDeleted, TableName(kind), id.ToString(CultureInfo.InvariantCulture), "name", record.Name, null, UserOrNull(userId), null, nowUtc),
        ]);
        context.SaveChanges();
        transaction.Commit();
        return MasterError.None;
    }

    /// <summary>
    /// Moves a size one place up (<paramref name="direction"/> -1) or down (+1) among the sizes of its product type, then numbers that
    /// type's sizes 1, 2, 3... again so the order stays gap-free. Returns false when the size is not found or is already at that end.
    /// </summary>
    public static bool MoveSize(EstoqDbContext context, int sizeId, int direction, int userId, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var transaction = context.Database.BeginTransaction();
        var size = context.Sizes.FirstOrDefault(s => s.SizeId == sizeId);
        if (size is null)
        {
            return false;
        }

        var siblings = context.Sizes.Where(s => s.ProductTypeId == size.ProductTypeId).OrderBy(s => s.SortOrder).ThenBy(s => s.SizeId).ToList();
        var ids = siblings.Select(s => s.SizeId).ToList();
        var moved = MasterDataRules.Move(ids, sizeId, direction);
        if (moved.SequenceEqual(ids))
        {
            return false;
        }

        var before = size.SortOrder;
        for (var i = 0; i < moved.Count; i++)
        {
            siblings.Single(s => s.SizeId == moved[i]).SortOrder = i + 1;
        }

        AuditWriter.Add(context,
        [
            new AuditEvent(AuditEvents.MasterDataReordered, "sizes", sizeId.ToString(CultureInfo.InvariantCulture), "sort_order",
                before.ToString(CultureInfo.InvariantCulture), size.SortOrder.ToString(CultureInfo.InvariantCulture), UserOrNull(userId), null, nowUtc),
        ]);
        context.SaveChanges();
        transaction.Commit();
        return true;
    }

    private static int? UserOrNull(int userId) => userId == 0 ? null : userId;

    private static bool NameTaken(EstoqDbContext context, MasterKind kind, int id, string name, int? parentId)
    {
        var key = ProductNaming.Key(name);
        IEnumerable<(int Id, string Name)> existing = kind switch
        {
            MasterKind.ProductTypes => context.ProductTypes.AsNoTracking().Select(t => new { Id = t.ProductTypeId, Name = t.TypeName }).AsEnumerable().Select(t => (t.Id, t.Name)),
            MasterKind.Brands => context.Brands.AsNoTracking().Select(b => new { Id = b.BrandId, Name = b.BrandName }).AsEnumerable().Select(b => (b.Id, b.Name)),
            MasterKind.Categories => context.Categories.AsNoTracking().Select(c => new { Id = c.CategoryId, Name = c.CategoryName }).AsEnumerable().Select(c => (c.Id, c.Name)),
            MasterKind.Colors => context.Colors.AsNoTracking().Select(c => new { Id = c.ColorId, Name = c.ColorName }).AsEnumerable().Select(c => (c.Id, c.Name)),
            _ => context.Sizes.AsNoTracking().Where(s => s.ProductTypeId == parentId).Select(s => new { Id = s.SizeId, Name = s.SizeName }).AsEnumerable().Select(s => (s.Id, s.Name)),
        };
        return existing.Any(item => item.Id != id && ProductNaming.Key(item.Name) == key);
    }

    /// <summary>Brand and product type codes are unique in the database; the others only need to be generated unique.</summary>
    private static bool CodeTaken(EstoqDbContext context, MasterKind kind, int id, string code) => kind switch
    {
        MasterKind.Brands => context.Brands.Any(b => b.BrandId != id && b.SkuCode == code),
        MasterKind.ProductTypes => context.ProductTypes.Any(t => t.ProductTypeId != id && t.SkuCode == code),
        _ => false,
    };

    private static List<string?> ExistingCodes(EstoqDbContext context, MasterKind kind) => kind switch
    {
        MasterKind.ProductTypes => context.ProductTypes.Select(t => t.SkuCode).ToList(),
        MasterKind.Brands => context.Brands.Select(b => b.SkuCode).ToList(),
        MasterKind.Colors => context.Colors.Select(c => c.SkuCode).ToList(),
        MasterKind.Sizes => context.Sizes.Select(s => s.SkuCode).ToList(),
        _ => [],
    };

    private static string? Text(string value) => value.Length == 0 ? null : value;

    /// <summary>Writes the draft to its entity (inserting when new) and returns its identifier.</summary>
    private static int Apply(EstoqDbContext context, MasterDraft draft, string name, string code)
    {
        var fields = MasterFields.For(draft.Kind);
        string Value(MasterField field)
        {
            var texts = new[] { draft.Text1, draft.Text2, draft.Text3, draft.Text4 };
            var index = fields.ToList().IndexOf(field);
            return index < 0 ? string.Empty : ProductNaming.Clean(texts[index]);
        }

        var generated = code.Length > 0 ? code : MasterDataRules.GenerateCode(name, ExistingCodes(context, draft.Kind));
        switch (draft.Kind)
        {
            case MasterKind.ProductTypes:
            {
                var row = draft.Id == 0 ? new ProductType() : context.ProductTypes.Single(t => t.ProductTypeId == draft.Id);
                row.TypeName = name;
                row.SkuCode = row.SkuCode is { Length: > 0 } && code.Length == 0 ? row.SkuCode : generated;
                row.Department = Text(Value(MasterField.Department));
                row.Description = Text(Value(MasterField.Description));
                row.DefaultCategoryId = draft.ParentId;
                row.RequiresSize = draft.Flag;
                row.IsActive = draft.IsActive;
                if (draft.Id == 0) { context.ProductTypes.Add(row); }
                context.SaveChanges();
                return row.ProductTypeId;
            }

            case MasterKind.Brands:
            {
                var row = draft.Id == 0 ? new Brand() : context.Brands.Single(b => b.BrandId == draft.Id);
                row.BrandName = name;
                row.SkuCode = row.SkuCode is { Length: > 0 } && code.Length == 0 ? row.SkuCode : generated;
                row.CountryOfOrigin = Text(Value(MasterField.CountryOfOrigin));
                row.PriceTier = Text(Value(MasterField.PriceTier));
                row.DefaultSupplier = Text(Value(MasterField.DefaultSupplier));
                row.Website = Text(Value(MasterField.Website));
                row.IsActive = draft.IsActive;
                if (draft.Id == 0) { context.Brands.Add(row); }
                context.SaveChanges();
                return row.BrandId;
            }

            case MasterKind.Categories:
            {
                var row = draft.Id == 0 ? new Category() : context.Categories.Single(c => c.CategoryId == draft.Id);
                row.CategoryName = name;
                var slug = Value(MasterField.Slug);
                row.Slug = slug.Length > 0 ? MasterDataRules.Slugify(slug) : MasterDataRules.Slugify(name);
                row.Description = Text(Value(MasterField.Description));
                row.IsActive = draft.IsActive;
                if (draft.Id == 0) { context.Categories.Add(row); }
                context.SaveChanges();
                return row.CategoryId;
            }

            case MasterKind.Colors:
            {
                var row = draft.Id == 0 ? new Color() : context.Colors.Single(c => c.ColorId == draft.Id);
                row.ColorName = name;
                row.SkuCode = row.SkuCode is { Length: > 0 } && code.Length == 0 ? row.SkuCode : generated;
                row.HexCode = MasterDataRules.NormalizeHex(Value(MasterField.Hex));
                row.ColorFamily = Text(Value(MasterField.ColorFamily));
                row.Finish = Text(Value(MasterField.Finish));
                row.IsActive = draft.IsActive;
                if (draft.Id == 0) { context.Colors.Add(row); }
                context.SaveChanges();
                return row.ColorId;
            }

            default:
            {
                var row = draft.Id == 0 ? new Size() : context.Sizes.Single(s => s.SizeId == draft.Id);
                var moved = draft.Id != 0 && row.ProductTypeId != draft.ParentId;
                row.SizeName = name;
                row.SkuCode = row.SkuCode is { Length: > 0 } && code.Length == 0 ? row.SkuCode : generated;
                row.Description = Text(Value(MasterField.Description));
                row.ProductTypeId = draft.ParentId;
                if (draft.Id == 0 || moved)
                {
                    // Sorted last in its product type; the user arranges the rest with the arrows.
                    row.SortOrder = (context.Sizes.Where(s => s.ProductTypeId == draft.ParentId && s.SizeId != row.SizeId).Max(s => (int?)s.SortOrder) ?? 0) + 1;
                }

                row.IsActive = draft.IsActive;
                if (draft.Id == 0) { context.Sizes.Add(row); }
                context.SaveChanges();
                return row.SizeId;
            }
        }
    }

    /// <summary>The stored values of a record as text by column name, so a save can write one audit row per changed field.</summary>
    private static Dictionary<string, string?>? Snapshot(EstoqDbContext context, MasterKind kind, int id)
    {
        var record = Get(context, kind, id);
        if (record is null)
        {
            return null;
        }

        var fields = MasterFields.For(kind);
        var texts = new[] { record.Text1, record.Text2, record.Text3, record.Text4 };
        var values = new Dictionary<string, string?>
        {
            ["name"] = record.Name,
        };
        if (kind != MasterKind.Categories)
        {
            values["sku_code"] = record.Code;
        }

        for (var i = 0; i < fields.Count; i++)
        {
            if (fields[i] != MasterField.None)
            {
                values[Column(fields[i])] = texts[i];
            }
        }

        if (MasterFields.HasParent(kind))
        {
            values[kind == MasterKind.Sizes ? "product_type" : "default_category"] = record.ParentName;
        }

        if (MasterFields.HasFlag(kind))
        {
            values["requires_size"] = record.Flag.ToString();
        }

        values["is_active"] = record.IsActive.ToString();
        return values;
    }

    private static string Column(MasterField field) => field switch
    {
        MasterField.Department => "department",
        MasterField.Description => "description",
        MasterField.Slug => "slug",
        MasterField.CountryOfOrigin => "country_of_origin",
        MasterField.PriceTier => "price_tier",
        MasterField.DefaultSupplier => "default_supplier",
        MasterField.Website => "website",
        MasterField.Hex => "hex_code",
        MasterField.ColorFamily => "color_family",
        MasterField.Finish => "finish",
        _ => "",
    };
}
