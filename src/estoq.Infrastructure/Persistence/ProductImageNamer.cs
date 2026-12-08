using Estoq.Core.Products;
using Microsoft.EntityFrameworkCore;

namespace Estoq.Infrastructure.Persistence;

/// <summary>Keeps <c>product_images.image_name</c> in step with the product name, the picture order and the linked variant's colour (<see cref="ProductImageRules.ImageName"/>).</summary>
public static class ProductImageNamer
{
    /// <summary>Names every picture of one product, including rows added to the context but not saved yet. The caller saves.</summary>
    public static void Apply(EstoqDbContext context, int productId, string productName)
    {
        var rows = context.ProductImages.Where(i => i.ProductId == productId).AsEnumerable()
            .Union(context.ProductImages.Local.Where(i => i.ProductId == productId))
            .OrderBy(i => i.SortOrder).ThenBy(i => i.ProductImageId)
            .ToList();
        if (rows.Count == 0)
        {
            return;
        }

        var colourOf = (from v in context.ProductVariants.AsNoTracking()
                        join c in context.Colors.AsNoTracking() on v.ColorId equals c.ColorId
                        where v.ProductId == productId
                        select new { v.VariantId, c.ColorName }).ToDictionary(x => x.VariantId, x => x.ColorName);
        for (var index = 0; index < rows.Count; index++)
        {
            string? colour = null;
            if (rows[index].VariantId is { } variantId)
            {
                colourOf.TryGetValue(variantId, out colour);
            }

            rows[index].ImageName = ProductImageRules.ImageName(productName, index + 1, colour);
        }
    }

    /// <summary>One-off upgrade: names the pictures stored before the column existed. Does nothing when all have a name.</summary>
    public static int Backfill(EstoqDbContext context)
    {
        var products = context.ProductImages.AsNoTracking().Where(i => i.ImageName == null).Select(i => i.ProductId).Distinct().ToList();
        foreach (var productId in products)
        {
            var name = context.Products.AsNoTracking().Where(p => p.ProductId == productId).Select(p => p.ProductName).FirstOrDefault();
            if (name is not null)
            {
                Apply(context, productId, name);
            }
        }

        return products.Count == 0 ? 0 : context.SaveChanges();
    }
}
