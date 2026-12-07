using Estoq.Core.Products;
using Microsoft.EntityFrameworkCore;

namespace Estoq.Infrastructure.Persistence;

/// <summary>
/// Gives variants their barcode under the product barcode scheme (<see cref="ProductBarcode"/>): the product's main barcode plus the variant number.
/// Used by the dummy data import and by the one-off upgrade of a database that still has the old per-variant barcodes.
/// </summary>
public static class BarcodeAssigner
{
    /// <summary>
    /// Assigns a barcode to every variant that has none and rewrites the old internal barcodes (built from the variant's own identifier). Variants that
    /// already follow the new scheme keep theirs. Returns how many variants changed. Safe to run on every start: it does nothing when all is current.
    /// </summary>
    public static int Run(EstoqDbContext context)
    {
        var rows = context.ProductVariants.AsNoTracking()
            .Select(v => new { v.VariantId, v.ProductId, v.InternalBarcode, v.SupplierBarcode })
            .ToList();
        var pending = rows.Where(v => string.IsNullOrEmpty(v.InternalBarcode) || ProductBarcode.IsLegacy(v.InternalBarcode, v.VariantId)).ToList();
        if (pending.Count == 0)
        {
            return 0;
        }

        // Every barcode that stays, so a new one never clashes with it.
        var pendingIds = pending.Select(v => v.VariantId).ToHashSet();
        var taken = rows.Where(v => !pendingIds.Contains(v.VariantId) && !string.IsNullOrEmpty(v.InternalBarcode)).Select(v => v.InternalBarcode!).ToHashSet();
        var mainOf = rows.Where(v => !pendingIds.Contains(v.VariantId) && ProductBarcode.MainOf(v.InternalBarcode).Length > 0)
            .GroupBy(v => v.ProductId)
            .ToDictionary(g => g.Key, g => g.Select(v => v.InternalBarcode!).ToList());

        var changed = 0;
        foreach (var product in pending.GroupBy(v => v.ProductId))
        {
            var variants = product.OrderBy(v => v.VariantId).ToList();
            var kept = mainOf.TryGetValue(product.Key, out var existing) ? existing : [];
            var main = kept.Count > 0
                ? ProductBarcode.MainOf(kept[0])
                : ChooseMain(variants.Select(v => v.SupplierBarcode).FirstOrDefault(s => ProductBarcode.CanBeMain(s?.Trim())), product.Key, taken);
            var number = ProductBarcode.NextNumber(kept);
            foreach (var variant in variants)
            {
                var barcode = ProductBarcode.ForVariant(main, number++);
                taken.Add(barcode);
                context.ProductVariants.Where(v => v.VariantId == variant.VariantId).ExecuteUpdate(set => set.SetProperty(v => v.InternalBarcode, barcode));
                changed++;
            }
        }

        return changed;
    }

    /// <summary>The main barcode for a product: its supplier barcode, unless another product already uses it, else the generated one.</summary>
    public static string ChooseMain(string? supplierBarcode, long productId, ISet<string> taken)
    {
        var main = ProductBarcode.MainFor(supplierBarcode, productId);
        return taken.Contains(ProductBarcode.ForVariant(main, 1)) ? ProductBarcode.Generate(productId) : main;
    }
}
