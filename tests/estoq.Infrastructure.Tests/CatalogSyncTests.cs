using Estoq.Core.Catalog;
using Estoq.Infrastructure.Backup;
using Estoq.Infrastructure.Catalog;
using SkiaSharp;
using Xunit;

namespace Estoq.Infrastructure.Tests;

public sealed class CatalogSyncTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "estoq-catalog-" + Guid.NewGuid().ToString("N"));

    public CatalogSyncTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static CatalogProduct Product(int id, string name, int images = 1, decimal price = 50m, int typeId = 1) => new(
        id, name, "Zara", typeId, typeId == 1 ? "Shoes" : "Shirts", 1, null, [new CatalogVariant("Black", "42", price)],
        [.. Enumerable.Range(1, images).Select(n => new CatalogImage((id * 100) + n, $"{name} {n}", $"{id}/t{n}.webp"))]);

    private static CatalogSnapshot Snapshot(params CatalogProduct[] products) => new(
        "My Store", ["USD", "VES"], new Dictionary<string, decimal> { ["VES"] = 40m }, "USD", CatalogLabels.English, products);

    [Fact]
    public async Task First_sync_builds_the_tree_and_the_second_does_nothing()
    {
        var drive = new FakeCatalogDrive();
        var source = new FakeSource(Snapshot(Product(1, "Boots", images: 2)));
        var sync = new CatalogSync(source, drive, new FakeRenderer(), () => CatalogOptions.Default);

        var first = await sync.SyncAsync(CancellationToken.None);
        var second = await sync.SyncAsync(CancellationToken.None);

        Assert.True(first.Succeeded);
        Assert.Equal(6, first.Created);
        Assert.Equal(1, first.Products);
        Assert.Equal(["Boots", "Boots 1.jpg", "Boots 2.jpg", "Boots.pdf", "My Store", "Shoes"], drive.Names());
        Assert.Equal((0, 0, 0), (second.Created, second.Updated, second.Deleted));
        Assert.Equal("image/jpeg", drive.Item("i101").Mime);
        Assert.Equal("application/pdf", drive.Item("p1.pdf").Mime);
    }

    [Fact]
    public async Task Changes_update_in_place_keep_folder_ids_and_delete_what_is_gone()
    {
        var drive = new FakeCatalogDrive();
        var source = new FakeSource(Snapshot(Product(1, "Boots", images: 2), Product(2, "Tee", typeId: 2)));
        var sync = new CatalogSync(source, drive, new FakeRenderer(), () => CatalogOptions.Default);
        await sync.SyncAsync(CancellationToken.None);
        var rootId = drive.Item("root").Id;
        var bootsId = drive.Item("p1").Id;
        var sheetBefore = drive.Item("p1.pdf").Bytes;

        // The product is renamed and repriced, one picture is removed and the other product lost its pictures.
        source.Current = Snapshot(Product(1, "Winter boots", images: 1, price: 80m), Product(2, "Tee", images: 0, typeId: 2));
        var result = await sync.SyncAsync(CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(rootId, drive.Item("root").Id);
        Assert.Equal(bootsId, drive.Item("p1").Id);
        Assert.Equal("Winter boots", drive.Item("p1").Name);
        Assert.Equal("Winter boots.pdf", drive.Item("p1.pdf").Name);
        Assert.NotEqual(sheetBefore, drive.Item("p1.pdf").Bytes);
        Assert.False(drive.Has("i102"));
        Assert.False(drive.Has("p2"));
        Assert.False(drive.Has("f:t2"));
        Assert.True(result.Deleted >= 2);
    }

    [Fact]
    public async Task Missing_permission_is_reported_and_nothing_is_touched()
    {
        var drive = new FakeCatalogDrive { Access = false };
        var result = await new CatalogSync(new FakeSource(Snapshot(Product(1, "Boots"))), drive, new FakeRenderer(), () => CatalogOptions.Default).SyncAsync(CancellationToken.None);

        Assert.Equal(CatalogErrors.Access, result.Error);
        Assert.Empty(drive.Names());
    }

    [Fact]
    public async Task Offline_is_reported_as_offline()
    {
        var drive = new FakeCatalogDrive { Offline = true };
        var result = await new CatalogSync(new FakeSource(Snapshot(Product(1, "Boots"))), drive, new FakeRenderer(), () => CatalogOptions.Default).SyncAsync(CancellationToken.None);

        Assert.Equal(CatalogErrors.Offline, result.Error);
    }

    [Fact]
    public async Task A_damaged_picture_is_skipped_without_failing_the_catalog()
    {
        var drive = new FakeCatalogDrive();
        var sync = new CatalogSync(new FakeSource(Snapshot(Product(1, "Boots", images: 2))), drive, new FakeRenderer { BadPath = "1/t1.webp" }, () => CatalogOptions.Default);

        var result = await sync.SyncAsync(CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.False(drive.Has("i101"));
        Assert.True(drive.Has("i102"));
    }

    [Fact]
    public void Real_renderer_makes_a_jpg_from_webp_and_a_pdf_sheet_with_public_info_only()
    {
        var picture = Path.Combine(_folder, "p.webp");
        using (var bitmap = new SKBitmap(400, 300))
        {
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.SeaGreen);
            }

            using var image = SKImage.FromBitmap(bitmap);
            File.WriteAllBytes(picture, image.Encode(SKEncodedImageFormat.Webp, 80).ToArray());
        }

        var renderer = new SkiaCatalogRenderer();
        var jpg = renderer.RenderJpeg(picture);
        var product = Product(1, "Chelsea boots") with { Description = "Leather boots with an elastic side panel. " + string.Join(' ', Enumerable.Repeat("Very comfortable.", 30)) };
        var pdf = renderer.RenderSheet(Snapshot(product), product, picture);

        Assert.Equal([0xFF, 0xD8], jpg[..2]);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
        Assert.True(pdf.Length > 1000);
    }

    private sealed class FakeSource(CatalogSnapshot snapshot) : ICatalogSource
    {
        public CatalogSnapshot Current { get; set; } = snapshot;

        public CatalogSnapshot Load() => Current;

        public string? ResolveImage(string relativePath) => relativePath;
    }

    private sealed class FakeRenderer : ICatalogRenderer
    {
        public string? BadPath { get; set; }

        public byte[] RenderJpeg(string imagePath) =>
            imagePath == BadPath ? throw new InvalidDataException("bad") : System.Text.Encoding.UTF8.GetBytes("jpg:" + imagePath);

        public byte[] RenderSheet(CatalogSnapshot snapshot, CatalogProduct product, string? mainImagePath) =>
            System.Text.Encoding.UTF8.GetBytes($"pdf:{product.Name}:{string.Join('|', product.Variants.Select(v => CatalogPrices.Joined(v.BasePrice, snapshot.BaseCurrency, snapshot.Currencies, snapshot.RatesPerBase)))}");
    }

    private sealed class FakeCatalogDrive : ICatalogDriveStorage
    {
        public sealed record Stored(string Id, string Key, string? ParentId, string Name, string Fingerprint, string Mime, byte[] Bytes);

        private readonly Dictionary<string, Stored> _items = [];
        private int _next;

        public bool IsConnected => true;

        public bool Access { get; set; } = true;

        public bool Offline { get; set; }

        public bool HasCatalogAccess => Access;

        public Task GrantCatalogAccessAsync(Action<Uri> openBrowser, CancellationToken cancellationToken) => Task.CompletedTask;

        public Stored Item(string key) => _items.Values.Single(i => i.Key == key);

        public bool Has(string key) => _items.Values.Any(i => i.Key == key);

        public List<string> Names() => [.. _items.Values.Select(i => i.Name).Order(StringComparer.Ordinal)];

        public Task<IReadOnlyList<CatalogRemote>> ListCatalogAsync(CancellationToken cancellationToken)
        {
            if (Offline)
            {
                throw new DriveUnavailableException("offline");
            }

            return Task.FromResult<IReadOnlyList<CatalogRemote>>([.. _items.Values.Select(i => new CatalogRemote(i.Id, i.Key, i.ParentId, i.Name, i.Fingerprint))]);
        }

        public Task<string> CreateCatalogFolderAsync(string name, string? parentId, string key, CancellationToken cancellationToken)
        {
            var id = "id" + (++_next);
            _items[id] = new Stored(id, key, parentId, name, string.Empty, "folder", []);
            return Task.FromResult(id);
        }

        public Task<string> CreateCatalogFileAsync(string name, string parentId, string key, CatalogContent content, CancellationToken cancellationToken)
        {
            var id = "id" + (++_next);
            _items[id] = new Stored(id, key, parentId, name, content.Fingerprint, content.MimeType, content.Bytes);
            return Task.FromResult(id);
        }

        public Task UpdateCatalogItemAsync(string id, string? newName, string? addParentId, string? removeParentId, CatalogContent? content, CancellationToken cancellationToken)
        {
            var old = _items[id];
            _items[id] = old with
            {
                Name = newName ?? old.Name,
                ParentId = addParentId ?? old.ParentId,
                Fingerprint = content?.Fingerprint ?? old.Fingerprint,
                Bytes = content?.Bytes ?? old.Bytes,
            };
            return Task.CompletedTask;
        }

        public Task DeleteCatalogItemAsync(string id, CancellationToken cancellationToken)
        {
            // A folder takes its contents with it.
            var doomed = new HashSet<string> { id };
            int before;
            do
            {
                before = doomed.Count;
                foreach (var item in _items.Values.Where(i => i.ParentId is not null && doomed.Contains(i.ParentId)).ToList())
                {
                    doomed.Add(item.Id);
                }
            }
            while (doomed.Count != before);
            foreach (var gone in doomed)
            {
                _items.Remove(gone);
            }

            return Task.CompletedTask;
        }
    }
}

public sealed class CatalogSettingsMapperTests
{
    [Fact]
    public void Defaults_are_product_type_on_and_brand_off()
    {
        var options = CatalogSettingsMapper.Options(new BackupState());

        Assert.Equal([CatalogLevel.ProductType], options.Levels);
        Assert.False(options.InStockOnly);
    }

    [Fact]
    public void Order_and_switches_round_trip_and_damaged_values_fall_back()
    {
        var state = new BackupState { CatalogInStockOnly = true };
        CatalogSettingsMapper.Apply(state, [new CatalogLevelSetting(CatalogLevel.Brand, true), new CatalogLevelSetting(CatalogLevel.ProductType, true)]);

        Assert.Equal([CatalogLevel.Brand, CatalogLevel.ProductType], CatalogSettingsMapper.Options(state).Levels);
        Assert.True(CatalogSettingsMapper.Options(state).InStockOnly);

        state.CatalogOrder = ["Nonsense"];
        Assert.Equal([CatalogLevel.ProductType, CatalogLevel.Brand], CatalogSettingsMapper.Levels(state).Select(l => l.Level));
    }
}
