using Estoq.Core.Products;
using SkiaSharp;

namespace Estoq.Infrastructure.Images;

/// <summary>
/// <see cref="IProductImageStore"/> on disk with SkiaSharp (decode, resize, WebP). Files are written to a temporary name and moved into place,
/// so a crash never leaves a half-written image that a row points to. Work runs on the thread pool.
/// </summary>
public sealed class SkiaProductImageStore(string root) : IProductImageStore
{
    private const int MasterQuality = 82;
    private const int ThumbnailQuality = 75;

    public string Root => root;

    public Task<StoredImage> ImportAsync(int productId, string sourcePath, CancellationToken cancellationToken = default) =>
        Task.Run(() => Import(productId, sourcePath, cancellationToken), cancellationToken);

    public string? Resolve(string? relativePath) =>
        ProductImageRules.IsSafeRelative(relativePath) ? Path.Combine(root, relativePath!.Replace('/', Path.DirectorySeparatorChar)) : null;

    public bool Exists(string? relativePath) => Resolve(relativePath) is { } full && File.Exists(full);

    public void Delete(StoredImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        DeleteFile(image.MasterPath);
        DeleteFile(image.ThumbnailPath);
    }

    public void DeleteProduct(int productId)
    {
        var folder = Path.Combine(root, ProductImageRules.ProductFolder(productId));
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A locked folder is cleaned up by the next orphan sweep.
        }
    }

    public int RemoveOrphans(IReadOnlySet<string> knownRelativePaths)
    {
        ArgumentNullException.ThrowIfNull(knownRelativePaths);
        if (!Directory.Exists(root))
        {
            return 0;
        }

        var removed = 0;
        foreach (var folder in Directory.EnumerateDirectories(root).Where(d => int.TryParse(Path.GetFileName(d), out _)))
        {
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                var relative = $"{Path.GetFileName(folder)}/{Path.GetFileName(file)}";
                if (knownRelativePaths.Contains(relative))
                {
                    continue;
                }

                try
                {
                    File.Delete(file);
                    removed++;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // Skipped now, swept next time.
                }
            }

            if (!Directory.EnumerateFileSystemEntries(folder).Any())
            {
                try
                {
                    Directory.Delete(folder);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // Leave it.
                }
            }
        }

        return removed;
    }

    private StoredImage Import(int productId, string sourcePath, CancellationToken cancellationToken)
    {
        if (!ProductImageRules.IsSupportedInput(sourcePath))
        {
            throw new InvalidDataException("The file is not a png, jpg, jpeg or webp image.");
        }

        using var source = SKBitmap.Decode(sourcePath) ?? throw new InvalidDataException("The image could not be read.");
        var token = Guid.NewGuid().ToString("N");
        var master = new StoredImage(ProductImageRules.MasterPath(productId, token), ProductImageRules.ThumbnailPath(productId, token));
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            Write(source, ProductImageRules.MasterLongEdge, MasterQuality, master.MasterPath);
            cancellationToken.ThrowIfCancellationRequested();
            Write(source, ProductImageRules.ThumbnailLongEdge, ThumbnailQuality, master.ThumbnailPath);
        }
        catch
        {
            Delete(master);
            throw;
        }

        return master;
    }

    private void Write(SKBitmap source, int longEdge, int quality, string relativePath)
    {
        var (width, height) = ProductImageRules.Fit(source.Width, source.Height, longEdge);
        using var resized = width == source.Width && height == source.Height
            ? source.Copy()
            : source.Resize(new SKImageInfo(width, height), new SKSamplingOptions(SKCubicResampler.Mitchell))
                ?? throw new InvalidDataException("The image could not be resized.");
        using var image = SKImage.FromBitmap(resized);
        using var data = image.Encode(SKEncodedImageFormat.Webp, quality) ?? throw new InvalidDataException("The image could not be encoded.");

        var target = Resolve(relativePath) ?? throw new InvalidOperationException("Unsafe image path.");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temporary = target + ".tmp";
        using (var stream = File.Create(temporary))
        {
            data.SaveTo(stream);
        }

        File.Move(temporary, target, overwrite: true);
    }

    private void DeleteFile(string relativePath)
    {
        if (Resolve(relativePath) is not { } full)
        {
            return;
        }

        try
        {
            File.Delete(full);
            var folder = Path.GetDirectoryName(full);
            if (folder is not null && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Swept later by RemoveOrphans.
        }
    }
}
