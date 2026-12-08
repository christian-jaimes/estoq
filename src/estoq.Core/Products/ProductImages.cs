namespace Estoq.Core.Products;

/// <summary>A stored image: the paths are relative to the images folder (docs/features/add-product.md, "Product images").</summary>
public sealed record StoredImage(string MasterPath, string ThumbnailPath);

/// <summary>Rules for where product images live and how big they are. Pure, so it is unit-tested without a disk.</summary>
public static class ProductImageRules
{
    public const int MaxImages = 30;

    /// <summary>Long edge of the full-size copy shown in the pop-up and the detail card.</summary>
    public const int MasterLongEdge = 1200;

    /// <summary>Long edge of the list copy shown in tables and the cart.</summary>
    public const int ThumbnailLongEdge = 300;

    public const string Extension = ".webp";

    public static readonly IReadOnlySet<string> InputExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp",
    };

    public static bool IsSupportedInput(string path) => InputExtensions.Contains(System.IO.Path.GetExtension(path));

    /// <summary>The folder of one product, relative to the images folder.</summary>
    public static string ProductFolder(int productId) => productId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Relative path of a master file. The file name is a random token, so a replaced image never reuses a cached name.</summary>
    public static string MasterPath(int productId, string token) => $"{ProductFolder(productId)}/{token}{Extension}";

    public static string ThumbnailPath(int productId, string token) => $"{ProductFolder(productId)}/{token}_t{Extension}";

    /// <summary>
    /// The descriptive name of a picture: the product name, the picture's number and, when it shows one variant, the colour (never the size,
    /// because the product is the same, only smaller). For example "Zara Shoes, Chelsea boots 2 Black". Characters a file name cannot hold are dropped.
    /// </summary>
    public static string ImageName(string productName, int number, string? colour)
    {
        var parts = new[] { productName, number.ToString(System.Globalization.CultureInfo.InvariantCulture), colour }
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p!.Trim());
        var text = string.Join(' ', parts);
        var invalid = System.IO.Path.GetInvalidFileNameChars();
        var cleaned = new string([.. text.Where(c => !invalid.Contains(c) && !char.IsControl(c))]);
        return string.Join(' ', cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// True for a relative path that stays inside the images folder: no root, no drive, no "..", only forward slashes.
    /// Anything else (a damaged row, an old absolute path) is ignored, never opened or deleted.
    /// </summary>
    public static bool IsSafeRelative(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\\') || path.Contains(':') || path.StartsWith('/'))
        {
            return false;
        }

        return path.Split('/').All(part => part.Length > 0 && part != "." && part != "..");
    }

    /// <summary>Size that fits the long edge into <paramref name="longEdge"/>; never enlarges.</summary>
    public static (int Width, int Height) Fit(int width, int height, int longEdge)
    {
        if (width <= 0 || height <= 0)
        {
            return (1, 1);
        }

        var longest = Math.Max(width, height);
        if (longest <= longEdge)
        {
            return (width, height);
        }

        var scale = (double)longEdge / longest;
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }
}

/// <summary>
/// Reads, resizes and writes product image files under <c>%ProgramData%\estoq\ProductImages</c>. Methods that touch pixels are async so callers
/// keep them off the UI thread. Paths in and out are relative to the images folder.
/// </summary>
public interface IProductImageStore
{
    /// <summary>The images folder.</summary>
    string Root { get; }

    /// <summary>Decodes the source (png, jpg, jpeg or webp), writes the master and the thumbnail as WebP and returns their relative paths. The source is not kept or changed.</summary>
    Task<StoredImage> ImportAsync(int productId, string sourcePath, CancellationToken cancellationToken = default);

    /// <summary>Full path of a relative path, or null when the path is not safe.</summary>
    string? Resolve(string? relativePath);

    /// <summary>True when the file exists.</summary>
    bool Exists(string? relativePath);

    /// <summary>Deletes the master and the thumbnail. A missing or unsafe path is ignored.</summary>
    void Delete(StoredImage image);

    /// <summary>Deletes the whole folder of a product (after a failed save). Ignores a missing folder.</summary>
    void DeleteProduct(int productId);

    /// <summary>Deletes files no row refers to. Only files inside numbered product folders are considered; returns how many were deleted.</summary>
    int RemoveOrphans(IReadOnlySet<string> knownRelativePaths);
}

/// <summary>A picture in the final list of an edit: a stored one (<see cref="Id"/> set) or a newly picked one (<see cref="Id"/> null).</summary>
public sealed record ImageSlot(string? Id, bool IsMain);

/// <summary>What an edit changed about a product's pictures.</summary>
/// <param name="RemovedIds">Stored pictures that are no longer in the list.</param>
/// <param name="AddedCount">Newly picked pictures.</param>
/// <param name="OldMainPosition">1-based position of the stored main picture, or 0 when there was none.</param>
/// <param name="NewMainPosition">1-based position of the main picture in the new list, or 0 when the list is empty.</param>
/// <param name="MainChanged">The stored main picture is still there but another picture is main now.</param>
/// <param name="OrderChanged">The stored pictures that are still there were put in a different order.</param>
public sealed record ImageDiff(IReadOnlyList<string> RemovedIds, int AddedCount, int OldMainPosition, int NewMainPosition, bool MainChanged, bool OrderChanged = false)
{
    public bool HasChanges => RemovedIds.Count > 0 || AddedCount > 0 || MainChanged || OrderChanged;

    /// <summary>
    /// Compares the stored pictures (in display order, with the main one's id) with the list the user ended up with. Pure, so the edit summary
    /// and the audit entries agree. When the main picture was removed or none was stored, a different main is a consequence, not a change of its own.
    /// </summary>
    public static ImageDiff Compare(IReadOnlyList<string> storedIds, string? storedMainId, IReadOnlyList<ImageSlot> current)
    {
        ArgumentNullException.ThrowIfNull(storedIds);
        ArgumentNullException.ThrowIfNull(current);
        var kept = current.Where(slot => slot.Id is not null).Select(slot => slot.Id!).ToHashSet(StringComparer.Ordinal);
        var removed = storedIds.Where(id => !kept.Contains(id)).ToList();
        var added = current.Count(slot => slot.Id is null);
        var newMain = current.ToList().FindIndex(slot => slot.IsMain);
        if (newMain < 0 && current.Count > 0)
        {
            newMain = 0;
        }

        var oldMain = storedMainId is null ? -1 : storedIds.ToList().IndexOf(storedMainId);
        var mainChanged = storedMainId is not null && kept.Contains(storedMainId) && newMain >= 0 && current[newMain].Id != storedMainId;
        var keptStored = storedIds.Where(kept.Contains).ToList();
        var orderChanged = !keptStored.SequenceEqual(current.Where(slot => slot.Id is not null && keptStored.Contains(slot.Id)).Select(slot => slot.Id!));
        return new ImageDiff(removed, added, oldMain + 1, newMain + 1, mainChanged, orderChanged);
    }
}
