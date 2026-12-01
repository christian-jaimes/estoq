namespace Estoq.Core.Receipts;

/// <summary>
/// Builds the universal receipt (docs/features/receipts.md): store header, details, items, totals, payments, exchange rates,
/// policy and thank-you, in monospace columns that fit 58 mm (32) and 80 mm (48) paper without colour or special fonts.
/// </summary>
public static class ReceiptLayout
{
    private const char Thin = '─';
    private const char Heavy = '═';
    private const char Dot = '·';
    private const string Indent = "  ";

    public static IReadOnlyList<ReceiptLine> Build(ReceiptData data, ReceiptLabels labels, ReceiptOptions options)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(labels);
        ArgumentNullException.ThrowIfNull(options);

        var width = options.Width.Columns();
        var lines = new List<ReceiptLine>();

        AddHeader(lines, data, width);
        AddDetails(lines, data, labels, options, width);
        AddItems(lines, data, labels, options, width);
        AddTotals(lines, data, labels, options, width);
        AddPayments(lines, data, labels, options, width);
        AddRates(lines, data, labels, options, width);
        AddFooter(lines, data, labels, width);
        return lines;
    }

    /// <summary>The receipt as plain text, one string; centered lines are padded. Barcodes are left out.</summary>
    public static string RenderText(ReceiptData data, ReceiptLabels labels, ReceiptOptions options)
    {
        var width = options.Width.Columns();
        var rows = Build(data, labels, options)
            .Where(line => line.Kind == ReceiptLineKind.Text)
            .Select(line =>
            {
                // A double-width line is shown with a space after every character, as wide as it prints.
                var large = line.Style == ReceiptStyle.Large;
                var shown = large ? string.Concat(line.Text.Select(character => character + " ")).TrimEnd() : line.Text;
                var text = line.Align == ReceiptAlign.Center ? ReceiptText.Center(shown, width) : shown;
                return text.TrimEnd();
            });
        return string.Join('\n', rows);
    }

    private static void AddHeader(List<ReceiptLine> lines, ReceiptData data, int width)
    {
        var store = data.Store;
        var name = store.Name.Trim().ToUpperInvariant();
        if (name.Length <= width / 2)
        {
            lines.Add(Centered(name, ReceiptStyle.Large));
        }
        else
        {
            var spaced = ReceiptText.LetterSpace(name);
            var text = spaced.Length <= width ? spaced : name;
            lines.AddRange(ReceiptText.Wrap(text, width).Select(part => Centered(part, ReceiptStyle.Bold)));
        }

        lines.Add(Centered($"{Dot} {Dot} {Dot}"));

        var cityLine = string.Join(" ", new[] { store.PostalCode, store.City }.Where(part => !string.IsNullOrWhiteSpace(part)).Select(part => part.Trim()));
        var place = string.Join(", ", new[] { cityLine, store.Country }.Where(part => !string.IsNullOrWhiteSpace(part)));
        foreach (var text in new[] { store.Address, place })
        {
            lines.AddRange(ReceiptText.Wrap(text, width).Select(part => Centered(part)));
        }

        foreach (var text in new[] { store.Phone, store.Email })
        {
            lines.AddRange(ReceiptText.Wrap(text, width).Select(part => Centered(part)));
        }
    }

    private static void AddDetails(List<ReceiptLine> lines, ReceiptData data, ReceiptLabels labels, ReceiptOptions options, int width)
    {
        if (!string.IsNullOrWhiteSpace(data.Store.TaxId))
        {
            lines.Add(Centered($"{labels.TaxId} {data.Store.TaxId.Trim()}"));
        }

        lines.Add(Rule(Thin, width));
        if (data.IsReprint)
        {
            lines.Add(Centered($"* {labels.Reprint.ToUpperInvariant()} *", ReceiptStyle.Bold));
        }

        AddRow(lines, labels.Receipt, "#" + data.ReceiptNumber, width);
        AddRow(lines, labels.Date, options.Timestamp(data.SoldAt), width);
        if (!string.IsNullOrWhiteSpace(data.Cashier))
        {
            AddRow(lines, labels.Cashier, data.Cashier.Trim(), width);
        }

        lines.Add(Rule(Heavy, width));
    }

    private static void AddItems(List<ReceiptLine> lines, ReceiptData data, ReceiptLabels labels, ReceiptOptions options, int width)
    {
        foreach (var part in ReceiptText.Columns(labels.Item.ToUpperInvariant(), labels.Amount.ToUpperInvariant(), width))
        {
            lines.Add(new ReceiptLine(part, Style: ReceiptStyle.Bold));
        }

        lines.Add(Rule(Thin, width));
        foreach (var item in data.Lines)
        {
            lines.AddRange(ReceiptText.Wrap(item.Name, width).Select(part => new ReceiptLine(part, Style: ReceiptStyle.Bold)));

            var detail = string.Join($" {Dot} ", new[] { item.Detail, item.Sku }.Where(part => !string.IsNullOrWhiteSpace(part)));
            lines.AddRange(ReceiptText.Wrap(detail, width - Indent.Length).Select(part => new ReceiptLine(Indent + part)));

            var unit = $"{Indent}{item.Quantity.ToString(options.Culture)} x {options.Amount(item.UnitPrice, data.BaseCurrency)}";
            lines.AddRange(ReceiptText.Columns(unit, options.Amount(item.LineTotal, data.BaseCurrency), width).Select(part => new ReceiptLine(part)));
        }

        lines.Add(Rule(Thin, width));
    }

    private static void AddTotals(List<ReceiptLine> lines, ReceiptData data, ReceiptLabels labels, ReceiptOptions options, int width)
    {
        var currency = data.BaseCurrency;
        var count = data.Lines.Sum(item => item.Quantity);
        lines.Add(new ReceiptLine(count == 1 ? labels.ItemCountOne : string.Format(options.Culture, labels.ItemCount, count)));
        AddRow(lines, labels.Subtotal, options.Amount(data.Subtotal, currency), width);
        if (data.Discount > 0m)
        {
            AddRow(lines, string.Format(options.Culture, labels.Discount, options.Number(data.DiscountPercent)), options.Amount(-data.Discount, currency), width);
        }

        if (data.TaxPercent > 0m || data.Tax > 0m)
        {
            var taxLabel = data.TaxIncluded ? labels.TaxIncluded : labels.TaxAdded;
            AddRow(lines, string.Format(options.Culture, taxLabel, options.Number(data.TaxPercent)), options.Amount(data.Tax, currency), width);
        }

        lines.Add(Rule(Heavy, width));
        var total = options.Amount(data.Total, currency);
        var label = labels.Total.ToUpperInvariant();
        if (label.Length + 1 + total.Length <= width / 2)
        {
            lines.Add(new ReceiptLine(label + new string(' ', width / 2 - label.Length - total.Length) + total, Style: ReceiptStyle.Large));
        }
        else
        {
            foreach (var part in ReceiptText.Columns(label, total, width))
            {
                lines.Add(new ReceiptLine(part, Style: ReceiptStyle.Bold));
            }
        }

        lines.Add(Rule(Heavy, width));
    }

    private static void AddPayments(List<ReceiptLine> lines, ReceiptData data, ReceiptLabels labels, ReceiptOptions options, int width)
    {
        if (data.Payments.Count == 0)
        {
            return;
        }

        lines.Add(new ReceiptLine(labels.Payment.ToUpperInvariant(), Style: ReceiptStyle.Bold));
        decimal paid = 0m;
        foreach (var payment in data.Payments)
        {
            AddRow(lines, payment.Method, options.Amount(payment.Amount, payment.Currency), width);
            var foreign = !string.Equals(payment.Currency, data.BaseCurrency, StringComparison.OrdinalIgnoreCase);
            if (foreign)
            {
                lines.AddRange(ReceiptText.Wrap(RateText(labels, options, data.BaseCurrency, payment.Currency, payment.Rate), width - Indent.Length)
                    .Select(part => new ReceiptLine(Indent + part)));
            }

            paid += payment.Rate <= 0m ? 0m : Sales.Money.Round(payment.Amount / payment.Rate);
        }

        lines.Add(Rule(Thin, width));
        AddRow(lines, labels.Paid, options.Amount(paid, data.BaseCurrency), width);
        if (data.Change > 0m)
        {
            foreach (var part in ReceiptText.Columns(labels.Change, options.Amount(data.Change, data.BaseCurrency), width))
            {
                lines.Add(new ReceiptLine(part, Style: ReceiptStyle.Bold));
            }
        }
    }

    private static void AddRates(List<ReceiptLine> lines, ReceiptData data, ReceiptLabels labels, ReceiptOptions options, int width)
    {
        var others = data.OtherCurrencies
            .Where(rate => rate.Rate > 0m && !string.Equals(rate.Currency, data.BaseCurrency, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (others.Count == 0)
        {
            return;
        }

        lines.Add(ReceiptLine.Blank);
        lines.Add(new ReceiptLine(labels.ExchangeRates.ToUpperInvariant(), Style: ReceiptStyle.Bold));
        lines.Add(Rule(Thin, width));
        foreach (var rate in others)
        {
            var converted = Sales.Money.Round(data.Total * rate.Rate);
            AddRow(lines, RateText(labels, options, data.BaseCurrency, rate.Currency, rate.Rate), options.Amount(converted, rate.Currency), width);
        }
    }

    private static void AddFooter(List<ReceiptLine> lines, ReceiptData data, ReceiptLabels labels, int width)
    {
        lines.Add(ReceiptLine.Blank);
        if (!string.IsNullOrWhiteSpace(data.PolicyText))
        {
            lines.Add(Centered(labels.PolicyHeading.ToUpperInvariant(), ReceiptStyle.Bold));
            lines.AddRange(ReceiptText.Wrap(data.PolicyText, width).Select(part => Centered(part)));
            lines.Add(ReceiptLine.Blank);
        }

        lines.Add(Centered(labels.ThankYou, ReceiptStyle.Bold));
        lines.Add(Centered($"{Dot} {Dot} {Dot}"));
        if (!string.IsNullOrWhiteSpace(data.ReceiptNumber))
        {
            lines.Add(new ReceiptLine(data.ReceiptNumber.Trim(), ReceiptAlign.Center, Kind: ReceiptLineKind.Barcode));
            lines.Add(Centered(data.ReceiptNumber.Trim()));
        }
    }

    private static string RateText(ReceiptLabels labels, ReceiptOptions options, string baseCurrency, string currency, decimal rate) =>
        string.Format(options.Culture, labels.RateLine, baseCurrency, options.Number(rate, "0.####"), currency);

    private static void AddRow(List<ReceiptLine> lines, string left, string right, int width) =>
        lines.AddRange(ReceiptText.Columns(left, right, width).Select(part => new ReceiptLine(part)));

    private static ReceiptLine Rule(char character, int width) => new(ReceiptText.Rule(character, width));

    private static ReceiptLine Centered(string text, ReceiptStyle style = ReceiptStyle.Normal) => new(text, ReceiptAlign.Center, style);
}
