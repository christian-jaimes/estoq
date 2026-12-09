using System.Globalization;
using Estoq.Core.Sales;

namespace Estoq.Core.Catalog;

/// <summary>Prices as the catalog prints them: the base currency plus every accepted currency that has a rate (decision 13: prices are stored in the base currency).</summary>
public static class CatalogPrices
{
    /// <summary>"USD 12.50".</summary>
    public static string Format(string currency, decimal amount) => $"{currency} {amount.ToString("N2", CultureInfo.InvariantCulture)}";

    /// <summary>
    /// One text per currency, base first, in the order of <paramref name="currencies"/>; a currency with no rate is left out rather than guessed.
    /// <paramref name="ratesPerBase"/> are units of each currency per one base unit.
    /// </summary>
    public static IReadOnlyList<string> Lines(decimal basePrice, string baseCurrency, IReadOnlyList<string> currencies, IReadOnlyDictionary<string, decimal> ratesPerBase)
    {
        ArgumentNullException.ThrowIfNull(currencies);
        ArgumentNullException.ThrowIfNull(ratesPerBase);
        var lines = new List<string> { Format(baseCurrency, Money.Round(basePrice)) };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { baseCurrency };
        foreach (var code in currencies)
        {
            if (!seen.Add(code) || !ratesPerBase.TryGetValue(code, out var rate) || rate <= 0m)
            {
                continue;
            }

            lines.Add(Format(code, Money.Round(basePrice * rate)));
        }

        return lines;
    }

    /// <summary>The prices on one line, "USD 12.50 · VES 450.00".</summary>
    public static string Joined(decimal basePrice, string baseCurrency, IReadOnlyList<string> currencies, IReadOnlyDictionary<string, decimal> ratesPerBase) =>
        string.Join("  ·  ", Lines(basePrice, baseCurrency, currencies, ratesPerBase));
}
