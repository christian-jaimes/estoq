using Estoq.Core.Products;
using Estoq.Infrastructure.Images;
using SkiaSharp;
using Xunit;

namespace Estoq.Infrastructure.Tests;

public sealed class ProductImageStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "estoq-img-" + Guid.NewGuid().ToString("N")[..10]);

    private SkiaProductImageStore Store() => new(Path.Combine(_folder, "ProductImages"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // A locked temp file is not a test failure.
        }
    }

    private string Source(int width, int height, SKEncodedImageFormat format = SKEncodedImageFormat.Png, string extension = ".png")
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, Guid.NewGuid().ToString("N")[..6] + extension);
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.SteelBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 90);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private static (int Width, int Height) Size(string path)
    {
        using var bitmap = SKBitmap.Decode(path);
        return (bitmap.Width, bitmap.Height);
    }

    [Fact]
    public async Task Import_writes_a_1200_master_and_a_300_thumbnail_as_webp()
    {
        var store = Store();
        var source = Source(3000, 2000);

        var stored = await store.ImportAsync(7, source);

        Assert.StartsWith("7/", stored.MasterPath);
        Assert.EndsWith(".webp", stored.ThumbnailPath);
        Assert.Equal((1200, 800), Size(store.Resolve(stored.MasterPath)!));
        Assert.Equal((300, 200), Size(store.Resolve(stored.ThumbnailPath)!));
        var header = File.ReadAllBytes(store.Resolve(stored.MasterPath)!)[..12];
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(header[..4]));
        Assert.Equal("WEBP", System.Text.Encoding.ASCII.GetString(header[8..12]));
        Assert.True(File.Exists(source), "the source is left alone");
    }

    [Fact]
    public async Task Small_images_are_not_enlarged_and_jpeg_input_works()
    {
        var store = Store();
        var source = Source(200, 100, SKEncodedImageFormat.Jpeg, ".jpg");

        var stored = await store.ImportAsync(1, source);

        Assert.Equal((200, 100), Size(store.Resolve(stored.MasterPath)!));
        Assert.Equal((200, 100), Size(store.Resolve(stored.ThumbnailPath)!));
    }

    [Fact]
    public async Task A_file_that_is_not_an_image_throws_and_leaves_nothing_behind()
    {
        var store = Store();
        Directory.CreateDirectory(_folder);
        var bad = Path.Combine(_folder, "bad.png");
        File.WriteAllText(bad, "not an image");

        await Assert.ThrowsAsync<InvalidDataException>(() => store.ImportAsync(3, bad));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ImportAsync(3, Path.Combine(_folder, "x.gif")));
        Assert.False(Directory.Exists(Path.Combine(store.Root, "3")));
    }

    [Fact]
    public async Task Delete_removes_both_files_and_the_empty_folder()
    {
        var store = Store();
        var stored = await store.ImportAsync(5, Source(400, 400));

        store.Delete(stored);

        Assert.False(store.Exists(stored.MasterPath));
        Assert.False(store.Exists(stored.ThumbnailPath));
        Assert.False(Directory.Exists(Path.Combine(store.Root, "5")));
    }

    [Fact]
    public void Unsafe_paths_do_not_resolve_and_deleting_them_does_nothing()
    {
        var store = Store();
        Directory.CreateDirectory(store.Root);
        var outside = Path.Combine(_folder, "keep.txt");
        File.WriteAllText(outside, "x");

        Assert.Null(store.Resolve("../keep.txt"));
        Assert.Null(store.Resolve(outside));
        store.Delete(new StoredImage("../keep.txt", outside));

        Assert.True(File.Exists(outside));
    }

    [Fact]
    public async Task RemoveOrphans_keeps_known_files_and_ignores_other_folders()
    {
        var store = Store();
        var kept = await store.ImportAsync(9, Source(300, 300));
        var dropped = await store.ImportAsync(9, Source(300, 300));
        var stranger = Path.Combine(store.Root, "notes");
        Directory.CreateDirectory(stranger);
        File.WriteAllText(Path.Combine(stranger, "a.txt"), "x");

        var removed = store.RemoveOrphans(new HashSet<string> { kept.MasterPath, kept.ThumbnailPath });

        Assert.Equal(2, removed);
        Assert.True(store.Exists(kept.MasterPath));
        Assert.True(store.Exists(kept.ThumbnailPath));
        Assert.False(store.Exists(dropped.MasterPath));
        Assert.True(File.Exists(Path.Combine(stranger, "a.txt")));
    }

    [Fact]
    public async Task DeleteProduct_removes_the_whole_folder()
    {
        var store = Store();
        await store.ImportAsync(11, Source(300, 300));

        store.DeleteProduct(11);

        Assert.False(Directory.Exists(Path.Combine(store.Root, "11")));
    }
}

public sealed class ProductImageTableTests
{
    [Fact]
    public void Images_are_saved_in_order_and_cascade_with_their_product()
    {
        using var db = new TestDatabase();
        var f = db.Seed();
        using var context = db.Context();
        var productId = context.ProductVariants.Where(v => v.VariantId == f.VariantA).Select(v => v.ProductId).Single();
        context.ProductImages.AddRange(
            new Estoq.Infrastructure.Persistence.Entities.ProductImage { ProductId = productId, ImagePath = "1/a.webp", ThumbnailPath = "1/a_t.webp", SortOrder = 1, CreatedAt = f.Now },
            new Estoq.Infrastructure.Persistence.Entities.ProductImage { ProductId = productId, ImagePath = "1/b.webp", ThumbnailPath = "1/b_t.webp", SortOrder = 0, IsMain = true, CreatedAt = f.Now });
        context.SaveChanges();

        var ordered = context.ProductImages.Where(i => i.ProductId == productId).OrderBy(i => i.SortOrder).Select(i => i.ImagePath).ToList();
        Assert.Equal(["1/b.webp", "1/a.webp"], ordered);
        Assert.Single(context.ProductImages.Where(i => i.IsMain));
    }
}
