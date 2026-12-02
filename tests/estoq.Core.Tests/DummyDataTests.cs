using System.Globalization;
using System.Text;
using Xunit;

namespace Estoq.Core.Tests;

/// <summary>
/// Guards the development data in <c>data/dummy_*.csv</c>: the tables the app reads must agree with each other (every sale has lines and payments,
/// the sale lines match the stock movements, every person and article that is referred to exists). A hand edit that breaks one of these fails here
/// instead of showing up as a strange screen.
/// </summary>
public class DummyDataTests
{
    private static readonly Lazy<string> DataFolder = new(() =>
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "estoq.sln")))
            {
                return Path.Combine(directory.FullName, "data");
            }
        }

        throw new DirectoryNotFoundException("The repository root (estoq.sln) was not found above the test output.");
    });

    private static List<Dictionary<string, string>> Table(string name)
    {
        var lines = File.ReadAllLines(Path.Combine(DataFolder.Value, name), Encoding.UTF8);
        var headers = Split(lines[0]);
        var rows = new List<Dictionary<string, string>>();
        foreach (var line in lines.Skip(1).Where(line => line.Length > 0))
        {
            var cells = Split(line);
            Assert.True(cells.Count == headers.Count, $"{name}: a row has {cells.Count} cells but the header has {headers.Count}: {line}");
            rows.Add(headers.Zip(cells).ToDictionary(pair => pair.First, pair => pair.Second, StringComparer.OrdinalIgnoreCase));
        }

        return rows;
    }

    private static List<string> Split(string line)
    {
        var cells = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"' && quoted && i + 1 < line.Length && line[i + 1] == '"')
            {
                cell.Append('"');
                i++;
            }
            else if (c == '"')
            {
                quoted = !quoted;
            }
            else if (c == ',' && !quoted)
            {
                cells.Add(cell.ToString());
                cell.Clear();
            }
            else
            {
                cell.Append(c);
            }
        }

        cells.Add(cell.ToString());
        return cells;
    }

    private static decimal Number(string text) => decimal.Parse(text, NumberStyles.Number, CultureInfo.InvariantCulture);

    [Fact]
    public void EverySaleHasLinesAndPaymentsAndNothingPointsToAMissingSale()
    {
        var receipts = Table("dummy_sales.csv").Select(row => row["receipt_number"]).ToList();
        Assert.Equal(receipts.Count, receipts.Distinct().Count());
        var lines = Table("dummy_sale_lines.csv").Select(row => row["receipt_number"]).ToHashSet();
        var payments = Table("dummy_sale_payments.csv").Select(row => row["receipt_number"]).ToHashSet();
        Assert.All(receipts, receipt =>
        {
            Assert.Contains(receipt, lines);
            Assert.Contains(receipt, payments);
        });
        Assert.Subset(receipts.ToHashSet(), lines);
        Assert.Subset(receipts.ToHashSet(), payments);
    }

    [Fact]
    public void SaleTotalsAddUpAndPaymentsCoverThem()
    {
        var payments = Table("dummy_sale_payments.csv").GroupBy(row => row["receipt_number"]).ToDictionary(group => group.Key, group => group.ToList());
        foreach (var sale in Table("dummy_sales.csv"))
        {
            var receipt = sale["receipt_number"];
            var net = Number(sale["subtotal_amount"]) - Number(sale["discount_amount"]);
            Assert.True(Math.Abs(net - Number(sale["total_amount"])) < 0.005m, $"{receipt}: subtotal less discount is not the total (prices include tax)");

            // Each payment is worth its amount divided by the rate of the day; together they cover the total (rounding of a few cents allowed).
            var paid = payments[receipt].Sum(row => Number(row["amount"]) / Number(row["exchange_rate"]));
            Assert.True(Math.Abs(paid - Number(sale["total_amount"])) < 0.05m + (0.01m * payments[receipt].Count), $"{receipt}: payments are worth {paid}, the total is {sale["total_amount"]}");
        }
    }

    [Fact]
    public void SaleLinesMatchTheStockMovementsOfTheirReceipt()
    {
        var movements = Table("dummy_stock_movements.csv").Where(row => row["receipt_number"].Length > 0).ToList();
        var voided = Table("dummy_sales.csv").Where(row => row["status"] == "Voided").Select(row => row["receipt_number"]).ToHashSet();
        foreach (var line in Table("dummy_sale_lines.csv"))
        {
            var receipt = line["receipt_number"];
            var article = line["article_id"];
            var mine = movements.Where(row => row["receipt_number"] == receipt && row["article_id"] == article).ToList();
            var sold = -mine.Where(row => row["movement_type"] == "sale").Sum(row => (int)Number(row["stock_quantity"]));
            var back = mine.Where(row => row["movement_type"] == "return").Sum(row => (int)Number(row["stock_quantity"]));
            Assert.True(sold == int.Parse(line["quantity"], CultureInfo.InvariantCulture), $"{receipt} {article}: the line sold {line["quantity"]} but the movements sold {sold}");
            if (!voided.Contains(receipt))
            {
                Assert.True(back == int.Parse(line["returned_quantity"], CultureInfo.InvariantCulture), $"{receipt} {article}: the line shows {line["returned_quantity"]} returned but the movements returned {back}");
            }
        }
    }

    [Fact]
    public void EveryArticleAndPersonThatIsReferredToExists()
    {
        var articles = Table("dummy_article.csv").Select(row => row["article_id"]).ToHashSet();
        var staff = Table("dummy_staff.csv").Select(row => row["staff_id"]).ToHashSet();
        Assert.All(Table("dummy_stock_movements.csv"), row =>
        {
            Assert.Contains(row["article_id"], articles);
            Assert.Contains(row["staff_id"], staff);
        });
        Assert.All(Table("dummy_sale_lines.csv"), row => Assert.Contains(row["article_id"], articles));
        Assert.All(Table("dummy_sales.csv"), row => Assert.Contains(row["staff_id"], staff));
        Assert.All(Table("dummy_returns.csv"), row => Assert.Contains(row["staff_id"], staff));
        Assert.All(Table("dummy_user_preferences.csv"), row => Assert.Contains(row["staff_id"], staff));
        Assert.All(Table("dummy_exchange_rates.csv"), row => Assert.Contains(row["staff_id"], staff));
    }

    [Fact]
    public void ThereIsExactlyOneOwnerAndCodesAreUnique()
    {
        var staff = Table("dummy_staff.csv");
        Assert.Single(staff, row => row["role"] == "Owner");
        Assert.Equal(staff.Count, staff.Select(row => row["user_code"]).Distinct().Count());
        Assert.All(staff, row => Assert.Equal(6, row["user_code"].Length));
    }

    [Fact]
    public void OnePreferencesRowPerPerson()
    {
        var rows = Table("dummy_user_preferences.csv").Select(row => row["staff_id"]).ToList();
        Assert.Equal(rows.Count, rows.Distinct().Count());
    }

    [Fact]
    public void TheStoreSettingsHaveTheKeysTheAppReads()
    {
        var keys = Table("dummy_store_settings.csv").Select(row => row["setting_key"]).ToHashSet();
        string[] needed =
        [
            "store_name", "base_currency", "accepted_currencies", "tax_percent", "tax_mode", "store_language", "low_stock_threshold",
            "inactivity_timeout_minutes", "return_window_days", "default_location_code",
        ];
        Assert.All(needed, key => Assert.Contains(key, keys));
    }
}
