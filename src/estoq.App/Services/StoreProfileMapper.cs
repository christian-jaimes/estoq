using System.Globalization;
using Estoq.Core.Labels;
using Estoq.Core.Receipts;
using Estoq.Core.Settings;
using Estoq.Core.Setup;

namespace Estoq.App.Services;

/// <summary>Reads and writes the store profile, receipt printer and the other store-wide values as rows of the store settings table.</summary>
internal static class StoreProfileMapper
{
    public static StoreProfile Read(IStoreSettingsTable table)
    {
        var accepted = table.Value(StoreKeys.AcceptedCurrencies)
            .Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        var logo = table.Value(StoreKeys.LogoPath);
        return new StoreProfile(
            table.Value(StoreKeys.Name),
            table.Value(StoreKeys.TaxId),
            table.Value(StoreKeys.Address),
            table.Value(StoreKeys.City),
            table.Value(StoreKeys.PostalCode),
            table.Value(StoreKeys.CountryCode) is { Length: > 0 } country ? country : null,
            table.Value(StoreKeys.Phone),
            table.Value(StoreKeys.Email),
            table.Value(StoreKeys.BaseCurrency, Currencies.Default),
            accepted,
            decimal.TryParse(table.Value(StoreKeys.TaxPercent), NumberStyles.Number, CultureInfo.InvariantCulture, out var percent) && TaxRate.TryCreate(percent, out var rate) ? rate : TaxRate.Default,
            Enum.TryParse<TaxMode>(table.Value(StoreKeys.TaxMode), true, out var mode) ? mode : TaxMode.Excluded,
            Enum.TryParse<AppLanguage>(table.Value(StoreKeys.StoreLanguage), true, out var language) ? language : AppLanguage.English,
            logo.Length == 0 ? null : logo);
    }

    public static Dictionary<string, string> ToValues(StoreProfile profile) => new()
    {
        [StoreKeys.Name] = profile.Name,
        [StoreKeys.TaxId] = profile.TaxId,
        [StoreKeys.Address] = profile.Address,
        [StoreKeys.City] = profile.City,
        [StoreKeys.PostalCode] = profile.PostalCode,
        [StoreKeys.CountryCode] = profile.CountryCode ?? string.Empty,
        [StoreKeys.Phone] = profile.Phone,
        [StoreKeys.Email] = profile.Email,
        [StoreKeys.LogoPath] = profile.LogoPath ?? string.Empty,
        [StoreKeys.BaseCurrency] = profile.BaseCurrency,
        [StoreKeys.AcceptedCurrencies] = string.Join('|', profile.AcceptedCurrencies),
        [StoreKeys.TaxPercent] = profile.TaxRate.Percent.ToString("0.##", CultureInfo.InvariantCulture),
        [StoreKeys.TaxMode] = profile.TaxMode.ToString(),
        [StoreKeys.StoreLanguage] = profile.StoreLanguage.ToString(),
    };

    public static ReceiptPrinterSettings ReadPrinter(IStoreSettingsTable table) => new(
        table.Value(StoreKeys.ReceiptPrinter),
        table.Value(StoreKeys.ReceiptPaperMillimetres) == "58" ? ReceiptWidth.Mm58 : ReceiptWidth.Mm80);

    public static LabelPrinterSettings ReadLabelPrinter(IStoreSettingsTable table) => new(
        table.Value(StoreKeys.LabelPrinter),
        LabelSize.FromKey(table.Value(StoreKeys.LabelSize)),
        !string.Equals(table.Value(StoreKeys.LabelAutoPrint), "false", StringComparison.OrdinalIgnoreCase),
        Enum.TryParse<LabelBarcodeSource>(table.Value(StoreKeys.LabelBarcode), ignoreCase: true, out var source) ? source : LabelBarcodeSource.Internal,
        LabelContent.FromKey(table.Value(StoreKeys.LabelFields)));

    public static Dictionary<string, string> ToValues(LabelPrinterSettings labels) => new()
    {
        [StoreKeys.LabelPrinter] = labels.PrinterName.Trim(),
        [StoreKeys.LabelSize] = labels.Size.Key,
        [StoreKeys.LabelAutoPrint] = labels.AutoPrint ? "true" : "false",
        [StoreKeys.LabelBarcode] = labels.BarcodeSource.ToString(),
        [StoreKeys.LabelFields] = labels.Fields.ToKey(),
    };

    public static Dictionary<string, string> ToValues(ReceiptPrinterSettings printer) => new()
    {
        [StoreKeys.ReceiptPrinter] = printer.PrinterName.Trim(),
        [StoreKeys.ReceiptPaperMillimetres] = ReceiptPrinterSettings.Millimetres(printer.Paper).ToString(CultureInfo.InvariantCulture),
    };
}
