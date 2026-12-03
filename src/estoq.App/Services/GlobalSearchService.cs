using Estoq.Core.Products;
using Estoq.Core.Sales;

namespace Estoq.App.Services;

public enum SearchHitKind
{
    Receipt,
    Product,
}

/// <summary>
/// One result of the top bar search. <see cref="Id"/> is the receipt number or the product id the target page selects.
/// The first hit of each kind carries the section title ("Receipts (6)") so the results list can show sections.
/// </summary>
public sealed record SearchHit(SearchHitKind Kind, string Id, string Title, string Subtitle, string SectionTitle, bool ShowSection)
{
    public string Glyph => Kind == SearchHitKind.Receipt ? "" : "";
}

/// <summary>What a top bar search found: the hits to list, and how many matches each kind has in all (the filter chips show these counts).</summary>
public sealed record SearchResultSet(IReadOnlyList<SearchHit> Hits, int ReceiptCount, int ProductCount)
{
    public static SearchResultSet Empty { get; } = new([], 0, 0);

    public int Total => ReceiptCount + ProductCount;
}

/// <summary>
/// The search of the top bar (the only search that reaches across pages; every other search bar looks only at its own list).
/// It finds receipts and products, and opens the hit's page with that record selected (docs/technical/ui-implementation.md, "Search fields").
/// </summary>
public interface IGlobalSearchService
{
    /// <summary>
    /// Receipts and products that match the text, receipts first. <paramref name="only"/> limits the list to one kind (the filter chips);
    /// the counts always cover both kinds. Empty text finds nothing.
    /// </summary>
    SearchResultSet Search(string text, SearchHitKind? only = null);

    /// <summary>Opens the page of the hit and selects the record: Sales for a receipt, Inventory for a product.</summary>
    void Open(SearchHit hit);

    /// <summary>The id waiting for a page of this kind to select, once; null when none is waiting.</summary>
    string? TakePending(SearchHitKind kind);

    /// <summary>Forgets a chosen result no page has taken yet (sign-out).</summary>
    void ClearPending();

    /// <summary>Raised when a hit is opened while its page is already showing, so that page selects the record at once.</summary>
    event EventHandler<SearchHitKind>? TargetRequested;
}

public sealed class GlobalSearchService : IGlobalSearchService
{
    /// <summary>Results shown per section.</summary>
    public const int PerSection = 5;

    /// <summary>Results shown when one kind is chosen with the filter chips.</summary>
    public const int PerFilteredSection = 10;

    private readonly ISalesService _sales;
    private readonly IInventoryService _inventory;
    private readonly ISessionService _session;
    private readonly INavigationService _navigation;
    private readonly ILocalizer _localizer;
    private readonly IDisplayFormat _display;

    private (SearchHitKind Kind, string Id)? _pending;

    public GlobalSearchService(ISalesService sales, IInventoryService inventory, ISessionService session, INavigationService navigation, ILocalizer localizer, IDisplayFormat display)
    {
        _display = display;
        _sales = sales;
        _inventory = inventory;
        _session = session;
        _navigation = navigation;
        _localizer = localizer;
    }

    public event EventHandler<SearchHitKind>? TargetRequested;

    public SearchResultSet Search(string text, SearchHitKind? only = null)
    {
        var query = (text ?? string.Empty).Trim().TrimStart('#');
        if (query.Length == 0)
        {
            return SearchResultSet.Empty;
        }

        var limit = only is null ? PerSection : PerFilteredSection;
        var culture = _localizer.Culture;
        var hits = new List<SearchHit>();

        // Receipts: the same role visibility as the Sales page (a cashier finds only their own sales).
        var receipts = SalesHistory.Apply(_sales.GetSales(), new SalesFilter(), _session.Role, _session.UserName ?? string.Empty, DateOnly.FromDateTime(DateTime.Today))
            .Where(sale => sale.ReceiptNumber.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var section = _localizer.Format("Search_Section", _localizer["Search_Receipts"], receipts.Count.ToString("N0", culture));
        if (only != SearchHitKind.Product)
        {
            hits.AddRange(receipts.Take(limit).Select((sale, index) => new SearchHit(
            SearchHitKind.Receipt,
            sale.ReceiptNumber,
            _localizer.Format("Sales_ReceiptTitle", sale.ReceiptNumber),
            _localizer.Format(
                "Search_ReceiptLine",
                _display.Date(sale.SoldAt),
                sale.ItemCount.ToString("N0", culture),
                CurrencyFormat.Amount(sale.Totals.Total, _sales.BaseCurrency, culture)),
            section,
            index == 0)));
        }

        // Products: by name, brand, code, SKU or barcode (the Inventory page's own rule).
        var key = ProductNaming.Key(query);
        var products = _inventory.GetProducts().Where(product => Matches(product, key)).ToList();
        section = _localizer.Format("Search_Section", _localizer["Search_Products"], products.Count.ToString("N0", culture));
        if (only != SearchHitKind.Receipt)
        {
        hits.AddRange(products.Take(limit).Select((product, index) =>
        {
            var variant = product.Variants.FirstOrDefault(v => ProductNaming.Key(v.Sku).Contains(key, StringComparison.Ordinal)
                    || ProductNaming.Key(v.Barcode).Contains(key, StringComparison.Ordinal))
                ?? product.Variants.FirstOrDefault();
            return new SearchHit(
                SearchHitKind.Product,
                product.Id,
                product.Name,
                _localizer.Format("Search_ProductLine", variant?.Sku ?? product.Code, variant?.Barcode ?? string.Empty),
                section,
                index == 0);
        }));
        }

        return new SearchResultSet(hits, receipts.Count, products.Count);
    }

    public void Open(SearchHit hit)
    {
        var route = hit.Kind == SearchHitKind.Receipt ? AppRoute.Sales : AppRoute.Inventory;
        _pending = (hit.Kind, hit.Id);
        if (_navigation.Current == route)
        {
            TargetRequested?.Invoke(this, hit.Kind);
        }
        else
        {
            // The page takes the pending record when it opens.
            _navigation.NavigateTo(route);
        }
    }

    public void ClearPending() => _pending = null;

    public string? TakePending(SearchHitKind kind)
    {
        if (_pending is not { } pending || pending.Kind != kind)
        {
            return null;
        }

        _pending = null;
        return pending.Id;
    }

    private static bool Matches(InventoryProduct product, string key) =>
        ProductNaming.Key(product.Name).Contains(key, StringComparison.Ordinal)
        || ProductNaming.Key(product.Brand).Contains(key, StringComparison.Ordinal)
        || ProductNaming.Key(product.Code).Contains(key, StringComparison.Ordinal)
        || product.Variants.Any(v => ProductNaming.Key(v.Sku).Contains(key, StringComparison.Ordinal)
            || ProductNaming.Key(v.Barcode).Contains(key, StringComparison.Ordinal));
}
