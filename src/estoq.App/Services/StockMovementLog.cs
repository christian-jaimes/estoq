using System.Globalization;

namespace Estoq.App.Services;

/// <summary>One stock movement to log. <paramref name="Quantity"/> is signed: a sale takes stock (negative), a return gives it back.</summary>
/// <param name="ReceiptNumber">The sale's receipt number for a sale or a return of that sale; empty otherwise.</param>
/// <param name="Description">Free text for the movement; for a return "&lt;reason&gt; - &lt;note&gt;".</param>
internal sealed record MovementEntry(string ArticleId, string Type, decimal Price, int Quantity, string ReceiptNumber = "", string Description = "");

/// <summary>
/// Appends movements to <c>dummy_stock_movements.csv</c> (columns: movement_id, article_id, movement_type, cost_price, selling_price, stock_quantity,
/// created_at, location_code, receipt_number, movement_description, staff_id). The receipt number ties a sale's or return's movements to the sale; the staff id
/// is the signed-in person who made the movement.
/// </summary>
internal static class StockMovementLog
{
    public const string MovementFile = "dummy_stock_movements.csv";
    public const string ArticleFile = "dummy_article.csv";

    /// <summary>
    /// The movement description "&lt;first&gt; - &lt;note&gt;" (a return's reason and note, an adjustment's reference and notes); just one of
    /// them when the other is empty. Line breaks become spaces, because the CSV files are read line by line.
    /// </summary>
    public static string Describe(string first, string note)
    {
        var head = first.ReplaceLineEndings(" ").Trim();
        var tail = note.ReplaceLineEndings(" ").Trim();
        return head.Length > 0 && tail.Length > 0 ? $"{head} - {tail}" : head.Length > 0 ? head : tail;
    }

    /// <summary>The location new movements are booked to: the store's default location (Settings), or "MAIN" when none is set.</summary>
    public static string DefaultLocation(this IStoreSettingsTable store) => store.Value(StoreKeys.DefaultLocation, "MAIN");

    /// <summary>The staff id as written in the tables; empty when nobody is signed in.</summary>
    public static string StaffText(Guid staffId) => staffId == Guid.Empty ? string.Empty : staffId.ToString("D", CultureInfo.InvariantCulture);

    /// <summary>Writes the movements and returns the ids they were given, in the order of <paramref name="entries"/>.</summary>
    public static IReadOnlyList<string> Append(IReadOnlyList<MovementEntry> entries, Guid staffId, string location)
    {
        if (entries.Count == 0)
        {
            return [];
        }

        var costs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var article in CsvFile.Read(ArticleFile))
        {
            costs[CsvFile.Get(article, "article_id")] = CsvFile.Get(article, "standard_cost_price");
        }

        var next = CsvFile.Read(MovementFile)
            .Select(row => CsvFile.Get(row, "movement_id"))
            .Where(id => id.StartsWith("MOV-", StringComparison.OrdinalIgnoreCase))
            .Select(id => int.TryParse(id.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0)
            .DefaultIfEmpty(0).Max() + 1;
        var now = DateTime.Now.ToString("dd-MM-yy HH:mm", CultureInfo.InvariantCulture);

        var ids = entries.Select(_ => $"MOV-{next++}").ToList();
        var lines = entries.Select((entry, index) => string.Join(',',
            ids[index],
            entry.ArticleId,
            entry.Type,
            costs.GetValueOrDefault(entry.ArticleId, "0"),
            entry.Price.ToString("0.##", CultureInfo.InvariantCulture),
            entry.Quantity.ToString(CultureInfo.InvariantCulture),
            now,
            location,
            entry.ReceiptNumber,
            CsvFile.Escape(entry.Description),
            StaffText(staffId))).ToList();
        CsvFile.Append(MovementFile, lines);
        return ids;
    }
}
