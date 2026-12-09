using Estoq.Core.Catalog;
using Estoq.Infrastructure.Catalog;

namespace Estoq.App.Services;

/// <summary>Reads the store-wide values the Google Drive catalog prints (docs/features/catalog.md): the store name, the currencies in use with their current rates, and the sheet's words in the store language.</summary>
internal static class CatalogStoreInfoProvider
{
    public static CatalogStoreInfo Read(ISettingsService settings, ILocalizer localizer)
    {
        var store = settings.GetStore();
        var rates = settings.CurrentRates()
            .Where(rate => !rate.IsBase && rate.Entry is not null)
            .ToDictionary(rate => rate.Currency, rate => rate.Entry!.Rate, StringComparer.OrdinalIgnoreCase);
        var labels = new CatalogLabels(
            localizer["Catalog_Brand"], localizer["Catalog_Type"], localizer["Catalog_Colour"], localizer["Catalog_Size"],
            localizer["Catalog_Price"], localizer["Catalog_Variants"], localizer["Catalog_Description"]);
        return new CatalogStoreInfo(store.Name, store.BaseCurrency, [.. store.AcceptedCurrencies], rates, labels);
    }
}
