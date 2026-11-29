using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Estoq.App.Controls;
using Estoq.App.Services;
using Estoq.App.ViewModels.PointOfSale;
using Estoq.Core.Dashboard;
using Estoq.Core.Sales;
using Estoq.Core.Setup;

namespace Estoq.App.ViewModels;

/// <summary>
/// The dashboard overview (docs/features/dashboard.md): KPI cards with the change against the previous period, sales over time,
/// top brands, low stock and the stock by product type. The figures come from <see cref="DashboardCalculator"/>;
/// this class picks what the signed-in role may see, formats it and keeps the range and granularity choices.
/// </summary>
public sealed partial class DashboardViewModel : ObservableObject
{

    private readonly ILocalizer _localizer;
    private readonly ISessionService _session;
    private readonly IDashboardService _data;
    private readonly IPointOfSaleService _pointOfSale;
    private readonly IReportExportService _export;

    // Default display formats until the user-configurable settings exist: DD/MM/YYYY, and DD/MM on the chart axis.
    private const string DateFormat = "dd/MM/yyyy";
    private const string AxisDateFormat = "dd/MM";
    private const string HourFormat = "HH:mm";

    private DateRange? _dates = DateRange.Of(QuickRange.ThisMonth, DateOnly.FromDateTime(DateTime.Today));
    private SeriesGranularity _granularity = SeriesGranularity.Daily;
    private DashboardAccess _access = DashboardAccess.For(Estoq.Core.Roles.UserRole.Cashier);
    private List<(string Section, string Label, string Value)> _report = [];

    public DashboardViewModel(
        ILocalizer localizer, ISessionService session, IDashboardService data, IPointOfSaleService pointOfSale, IReportExportService export)
    {
        _localizer = localizer;
        _session = session;
        _data = data;
        _pointOfSale = pointOfSale;
        _export = export;
        _localizer.LanguageChanged += (_, _) => Refresh();
        Refresh();
    }

    public ObservableCollection<CurrencyChipViewModel> Granularities { get; } = [];

    /// <summary>False when the period allows a single granularity (a day, or a short range): the chips are hidden then.</summary>
    [ObservableProperty]
    public partial bool HasGranularityChoice { get; set; }

    public ObservableCollection<DashboardKpi> Kpis { get; } = [];

    public ObservableCollection<BrandRow> TopBrands { get; } = [];

    /// <summary>The product types legend in up to three columns, filled column by column (the biggest types first). Every entry is shown.</summary>
    public ObservableCollection<LegendRow> StockLegendFirst { get; } = [];

    public ObservableCollection<LegendRow> StockLegendSecond { get; } = [];

    public ObservableCollection<LegendRow> StockLegendThird { get; } = [];

    // The full lists and how many rows of each the card can show (the page reports it from the card's height); the collections above and below show that many.
    private List<BrandRow> _brandRows = [];
    private int _brandLimit = 5;
    private List<LegendRow> _legend = [];
    // What the user picked in the visualizations; the three combine. The time bucket belongs to the granularity and period shown, so it goes when they change.
    private TimeBucket? _timeFilter;
    private string? _brandFilter;
    private string? _typeFilterKey;
    private List<SeriesPoint> _seriesPoints = [];
    private BrandRow? _selectedBrandRow;
    private IReadOnlyList<TypeShare> _types = [];



    public string Title => _localizer["Nav_Dashboard"];

    /// <summary>The range the date picker shows as chosen; null means all dates.</summary>
    public DateRange? Dates => _dates;

    public CultureInfo Culture => _localizer.Culture;

    /// <summary>Text of the date button: the chosen days, or "All dates".</summary>
    [ObservableProperty]
    public partial string DateButtonText { get; set; } = string.Empty;

    /// <summary>Called by the date picker: a shortcut or an applied range. Every card follows it.</summary>
    public void ApplyDates(DateRange? range)
    {
        _dates = range;
        ExportStatus = string.Empty;
        Refresh();
    }

    [ObservableProperty]
    public partial IReadOnlyList<ChartPoint> SalesSeries { get; set; } = [];

    [ObservableProperty]
    public partial bool ShowCharts { get; set; }

    [ObservableProperty]
    public partial bool CanExport { get; set; }

    [ObservableProperty]
    public partial bool HasSalesSeries { get; set; }

    [ObservableProperty]
    public partial bool HasTopBrands { get; set; }

    /// <summary>The active filters as chips (one per dimension); empty when nothing is picked.</summary>
    public ObservableCollection<FilterChipRow> ActiveFilters { get; } = [];

    [ObservableProperty]
    public partial bool HasFilters { get; set; }

    [ObservableProperty]
    public partial bool HasSeveralFilters { get; set; }

    /// <summary>The index of the selected trendline point (-1 for none).</summary>
    [ObservableProperty]
    public partial int SelectedBucketIndex { get; set; } = -1;

    /// <summary>The key of the selected stock bar segment (null for none); the bar keeps it popped and dims the rest.</summary>
    [ObservableProperty]
    public partial string? SelectedStockKey { get; set; }

    [ObservableProperty]
    public partial bool HasStockTypes { get; set; }

    /// <summary>How many legend columns are in use (1 to 3); the page gives the unused ones no width.</summary>
    [ObservableProperty]
    public partial int LegendColumns { get; set; } = 1;

    [ObservableProperty]
    public partial string StockTotalText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<StackedSegment> StockSegments { get; set; } = [];

    [ObservableProperty]
    public partial string ExportStatus { get; set; } = string.Empty;

    /// <summary>Formats a value-axis label compactly ("$1.2K"), for the area chart.</summary>
    public Func<decimal, string> AxisFormat => value => Compact(value, _currency, _localizer.Culture);

    private string _currency = string.Empty;

    /// <summary>Reads the data again and rebuilds every figure. Called when the page opens, when the language changes and after a range, granularity or filter choice.</summary>
    public void Refresh()
    {
        _access = DashboardAccess.For(_session.Role);
        ShowCharts = _access.ShowCharts;
        CanExport = _access.CanExport;
        if (!_access.ShowCharts)
        {
            // A cashier has no charts to pick from.
            _timeFilter = null;
            _brandFilter = null;
            _typeFilterKey = null;
        }

        var culture = _localizer.Culture;
        var currency = _currency = _pointOfSale.GetSettings().Rates.BaseCurrency;
        var rate = SampleStoreTax.Rate;
        var mode = SampleStoreTax.Mode;
        var allLines = _data.LoadLines();
        if (_access.OwnFiguresOnly)
        {
            allLines = DashboardCalculator.OwnedBy(allLines, _session.UserName ?? string.Empty);
        }

        var stock = _data.LoadStock();

        // The period never depends on the filters, so picking something does not move the axis.
        var today = DateOnly.FromDateTime(DateTime.Today);
        var period = _dates is { } picked
            ? DatePeriod.From(picked, today)
            : new DatePeriod(allLines.Count == 0 ? today : DateOnly.FromDateTime(allLines.Min(line => line.At)), today);
        var previous = period.Previous();
        BuildChoices(period);

        // The stock bar is the type selector, so it shows every type of the brand picked (stock is today's position: no time filter).
        _types = StockDistribution.FoldBeyond(StockDistribution.ByType(new DashboardFilter(null, _brandFilter).ApplyToStock(stock)));
        IReadOnlyList<string>? typeMembers = null;
        if (_typeFilterKey == TypeShare.OtherKey)
        {
            var other = _types.FirstOrDefault(type => type.IsOther);
            typeMembers = other?.Members;
            _typeFilterKey = other is null ? null : _typeFilterKey;
        }
        else if (_typeFilterKey is not null)
        {
            typeMembers = [_typeFilterKey];
        }

        var filter = new DashboardFilter(_timeFilter, _brandFilter, typeMembers);

        // The trendline shows every bucket, filtered by the brand and the type; a time pick that is no longer one of its buckets (another granularity or range) goes.
        _seriesPoints = _access.ShowCharts
            ? [.. DashboardCalculator.SalesOverTime(filter.Without(FilterDimension.Time).Apply(allLines), period, _granularity, rate, mode)]
            : [];
        if (_timeFilter is not null && !_seriesPoints.Any(point => _timeFilter.IsPoint(_granularity, point)))
        {
            _timeFilter = null;
            filter = filter.Without(FilterDimension.Time);
        }

        SelectedBucketIndex = _timeFilter is null ? -1 : _seriesPoints.FindIndex(point => _timeFilter.IsPoint(_granularity, point));
        SelectedStockKey = _typeFilterKey;
        BuildFilterChips(culture);

        DateButtonText = _dates is { } chosen
            ? _localizer.Format("Sales_DateLabel", chosen.From.ToString(DateFormat, CultureInfo.InvariantCulture), chosen.To.ToString(DateFormat, CultureInfo.InvariantCulture))
            : _localizer["Sales_AllDates"];

        _report = [(_localizer["Dash_ReportSection_Period"], _localizer["Dash_ReportLabel_From"], period.Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                   (_localizer["Dash_ReportSection_Period"], _localizer["Dash_ReportLabel_To"], period.End.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))];
        foreach (var chip in ActiveFilters)
        {
            var label = chip.Dimension switch { "time" => "Dash_ReportLabel_Time", "brand" => "Dash_ReportLabel_Brand", _ => "Dash_ReportLabel_Type" };
            _report.Add((_localizer["Dash_ReportSection_Period"], _localizer[label], chip.Label));
        }

        // The KPI cards use every filter. With a bucket picked they compare with the bucket just before it, the other filters applied to both.
        var kpiLines = filter.Apply(allLines);
        DatePeriod nowPeriod = period, beforePeriod = previous;
        var beforeLines = kpiLines;
        if (filter.Time is { } bucket)
        {
            var earlier = bucket.Previous();
            nowPeriod = bucket.Days;
            beforePeriod = earlier.Days;
            beforeLines = (filter with { Time = earlier }).Apply(allLines);
        }

        var now = DashboardCalculator.Totals(kpiLines, nowPeriod, rate, mode);
        var before = DashboardCalculator.Totals(beforeLines, beforePeriod, rate, mode);
        BuildKpis(now, before, currency, culture);

        if (_access.ShowCharts)
        {
            BuildCharts(_seriesPoints, filter.Without(FilterDimension.Brand).Apply(allLines), period, rate, mode, currency, culture);
        }
        else
        {
            SalesSeries = [];
            HasSalesSeries = HasTopBrands = false;
            _brandRows = [];
            _selectedBrandRow = null;
            TopBrands.Clear();
        }

        AddLowStockToReport(stock);
        BuildStockTypes(_types, culture);
    }

    /// <summary>
    /// Builds the daily/weekly chips. While the language is unchanged the existing chips only move their selection, so the chip being
    /// clicked is not torn out from under the pointer.
    /// </summary>
    private void BuildChoices(DatePeriod period)
    {
        // Only the granularities that make sense for the period; the choice is kept while it is still offered, else the default for the period.
        var available = DashboardCalculator.AvailableGranularities(period);
        if (!available.Contains(_granularity))
        {
            _granularity = DashboardCalculator.DefaultGranularity(period);
        }

        HasGranularityChoice = available.Count > 1;
        Sync(Granularities, [.. available], _granularity, granularity => _localizer["Dash_Granularity_" + granularity], SelectGranularity);
    }

    private static void Sync<T>(ObservableCollection<CurrencyChipViewModel> chips, T[] values, T selected, Func<T, string> label, Action<string> select)
        where T : struct, Enum
    {
        if (chips.Count == values.Length && chips.Select((chip, i) => chip.Label == label(values[i])).All(same => same))
        {
            for (var i = 0; i < values.Length; i++)
            {
                chips[i].IsSelected = EqualityComparer<T>.Default.Equals(values[i], selected);
            }

            return;
        }

        chips.Clear();
        foreach (var value in values)
        {
            chips.Add(new CurrencyChipViewModel(value.ToString(), label(value), EqualityComparer<T>.Default.Equals(value, selected), select));
        }
    }

    /// <summary>Under-axis label: "HH:mm", "dd/MM", "W47" (ISO week of the bucket start) or the abbreviated month, with the two-digit year when the series crosses a year.</summary>
    private string AxisLabel(SeriesPoint point, bool spansYears)
    {
        var culture = _localizer.Culture;
        switch (_granularity)
        {
            case SeriesGranularity.Hourly:
                return point.From.ToString(HourFormat, CultureInfo.InvariantCulture);
            case SeriesGranularity.Weekly:
                return "W" + ISOWeek.GetWeekOfYear(point.From).ToString(CultureInfo.InvariantCulture);
            case SeriesGranularity.Monthly:
                var month = Capitalise(culture.DateTimeFormat.AbbreviatedMonthNames[point.From.Month - 1].TrimEnd('.'), culture);
                return spansYears ? month + " " + (point.From.Year % 100).ToString("00", CultureInfo.InvariantCulture) : month;
            default:
                return point.From.ToString(AxisDateFormat, CultureInfo.InvariantCulture);
        }
    }

    private string TooltipTitle(SeriesPoint point)
    {
        var invariant = CultureInfo.InvariantCulture;
        return _granularity switch
        {
            SeriesGranularity.Hourly => point.From.ToString(DateFormat + " " + HourFormat, invariant),
            SeriesGranularity.Monthly => Capitalise(point.From.ToString("MMMM yyyy", _localizer.Culture), _localizer.Culture),
            SeriesGranularity.Weekly => "W" + ISOWeek.GetWeekOfYear(point.From).ToString(invariant) + " · "
                + (point.To != point.From ? point.From.ToString(DateFormat, invariant) + " - " + point.To.ToString(DateFormat, invariant) : point.From.ToString(DateFormat, invariant)),
            _ => point.From.ToString(DateFormat, invariant),
        };
    }

    private static string Capitalise(string text, CultureInfo culture) =>
        text.Length == 0 ? text : char.ToUpper(text[0], culture) + text[1..];

    private void SelectGranularity(string code)
    {
        if (Enum.TryParse<SeriesGranularity>(code, out var granularity) && granularity != _granularity)
        {
            _granularity = granularity;
            Refresh();
        }
    }

    private void BuildKpis(DashboardTotals now, DashboardTotals before, string currency, CultureInfo culture)
    {
        Kpis.Clear();
        string Money(decimal amount) => CurrencyFormat.Amount(amount, currency, culture);

        void Add(string glyph, string labelKey, string value, decimal current, decimal previous, bool risingIsBad = false)
        {
            _report.Add((_localizer["Dash_ReportSection_Totals"], _localizer[labelKey], DashboardReport.Number(current)));
            var change = DashboardCalculator.PercentChange(current, previous);
            if (change is not { } percent)
            {
                Kpis.Add(new DashboardKpi(glyph, _localizer[labelKey], value, string.Empty, string.Empty, 0, string.Empty));
                return;
            }

            var glyphOfChange = percent > 0 ? "" : percent < 0 ? "" : string.Empty;
            var tone = percent == 0 ? 0 : (percent > 0) != risingIsBad ? 1 : -1;
            var text = (percent > 0 ? "+" : string.Empty) + percent.ToString("0.0", culture) + "%";
            Kpis.Add(new DashboardKpi(glyph, _localizer[labelKey], value, text, glyphOfChange, tone, _localizer.Format("Dash_ChangeVsPrevious", text)));
        }

        Add("\uEF6E", "Dash_KpiTransactions", now.Transactions.ToString("N0", culture), now.Transactions, before.Transactions);
        Add("\uE53B", "Dash_KpiItems", now.ItemsSold.ToString("N0", culture), now.ItemsSold, before.ItemsSold);
        Add("\uE8CC", "Dash_KpiSales", Money(now.Sales), now.Sales, before.Sales);
        Add("\uEF63", "Dash_KpiRefunds", Money(now.Refunds), now.Refunds, before.Refunds, risingIsBad: true);
        if (_access.ShowGrossProfit)
        {
            Add("\uE8E5", "Dash_KpiProfit", Money(now.GrossProfit), now.GrossProfit, before.GrossProfit);
        }
    }

    private void BuildCharts(IReadOnlyList<SeriesPoint> series, IReadOnlyList<DashboardLine> brandLines, DatePeriod period, TaxRate rate, TaxMode mode, string currency, CultureInfo culture)
    {
        string Money(decimal amount) => CurrencyFormat.Amount(amount, currency, culture);

        var spansYears = series.Count > 0 && series[0].From.Year != series[^1].From.Year;
        SalesSeries = [.. series.Select(point => new ChartPoint(
            AxisLabel(point, spansYears),
            point.Amount,
            TooltipTitle(point),
            Money(point.Amount)))];
        HasSalesSeries = series.Count >= 2 && series.Any(point => point.Amount > 0m);
        foreach (var point in series)
        {
            _report.Add((_localizer["Dash_ReportSection_Series"], point.From.ToString(_granularity == SeriesGranularity.Hourly ? "yyyy-MM-dd HH:mm" : "yyyy-MM-dd", CultureInfo.InvariantCulture), DashboardReport.Number(point.Amount)));
        }

        // The five top brands of the lines the time and type picks leave (the brand pick does not narrow its own list). The picked brand stays in the list even
        // when it is not one of the five, or has no sales in these lines; the first bar is full and the others are scaled to it.
        var ranked = DashboardCalculator.TopBrands(brandLines, period, rate, mode, int.MaxValue);
        var shown = ranked.Take(5).ToList();
        if (_brandFilter is { } picked && !shown.Any(brand => string.Equals(brand.Brand, picked, StringComparison.OrdinalIgnoreCase)))
        {
            var entry = ranked.FirstOrDefault(brand => string.Equals(brand.Brand, picked, StringComparison.OrdinalIgnoreCase)) ?? new BrandSales(0, picked, 0, 0m);
            if (shown.Count >= 5)
            {
                shown.RemoveAt(shown.Count - 1);
            }

            shown.Add(entry);
        }

        var largest = Math.Max(1, shown.Count == 0 ? 1 : shown.Max(brand => brand.Units));
        _brandRows = [];
        _selectedBrandRow = null;
        foreach (var brand in shown)
        {
            var isSelected = _brandFilter is not null && string.Equals(brand.Brand, _brandFilter, StringComparison.OrdinalIgnoreCase);
            var row = new BrandRow(brand.Brand, brand.Units.ToString("N0", culture), Money(brand.Sales), (double)brand.Units / largest, _brandFilter is null || isSelected ? 1 : 0.55, isSelected);
            _brandRows.Add(row);
            _selectedBrandRow = isSelected ? row : _selectedBrandRow;
            _report.Add((_localizer["Dash_ReportSection_Brands"], brand.Brand, brand.Units.ToString(CultureInfo.InvariantCulture)));
        }

        HasTopBrands = _brandRows.Count > 0;
        ShowBrandRows();
    }

    /// <summary>The brand rows that fit; the picked brand is always one of them (it takes the last visible place when the limit would hide it).</summary>
    private void ShowBrandRows()
    {
        var visible = _brandRows.Take(_brandLimit).ToList();
        if (_selectedBrandRow is { } selected && !visible.Contains(selected) && visible.Count > 0)
        {
            visible[^1] = selected;
        }

        TopBrands.Clear();
        foreach (var row in visible)
        {
            TopBrands.Add(row);
        }
    }

    /// <summary>How many brand rows fit the card. The page reports it from the card's height; only the rows shown change, never the figures.</summary>
    public void SetBrandRowLimit(int limit)
    {
        if (limit != _brandLimit)
        {
            _brandLimit = limit;
            ShowBrandRows();
        }
    }

    /// <summary>Picks the bucket of a trendline point as the time filter; the same bucket again clears it.</summary>
    public void SelectTimeBucket(int pointIndex)
    {
        if (pointIndex < 0 || pointIndex >= _seriesPoints.Count)
        {
            return;
        }

        var bucket = TimeBucket.Of(_granularity, _seriesPoints[pointIndex]);
        _timeFilter = _timeFilter is not null && bucket.IsPoint(_timeFilter.Granularity, new SeriesPoint(_timeFilter.From, _timeFilter.To, 0m)) ? null : bucket;
        Refresh();
    }

    /// <summary>Picks a brand of the top brands as the brand filter; the same brand again clears it.</summary>
    public void SelectBrand(string brand)
    {
        _brandFilter = string.Equals(_brandFilter, brand, StringComparison.OrdinalIgnoreCase) ? null : brand;
        Refresh();
    }

    /// <summary>Picks a product type of the stock bar (or the "other" group) as the type filter; the same one again clears it.</summary>
    public void SelectType(string key)
    {
        _typeFilterKey = string.Equals(_typeFilterKey, key, StringComparison.OrdinalIgnoreCase) ? null : key;
        Refresh();
    }

    /// <summary>Removes one filter: <paramref name="dimension"/> is "time", "brand" or "type".</summary>
    public void ClearFilter(string dimension)
    {
        switch (dimension)
        {
            case "time":
                _timeFilter = null;
                break;
            case "brand":
                _brandFilter = null;
                break;
            default:
                _typeFilterKey = null;
                break;
        }

        Refresh();
    }

    public void ClearAllFilters()
    {
        if (_timeFilter is not null || _brandFilter is not null || _typeFilterKey is not null)
        {
            _timeFilter = null;
            _brandFilter = null;
            _typeFilterKey = null;
            Refresh();
        }
    }

    /// <summary>Drops every filter without refreshing; the page calls it when it is opened, so filters never outlive the visit.</summary>
    public void ResetFilters()
    {
        _timeFilter = null;
        _brandFilter = null;
        _typeFilterKey = null;
    }

    /// <summary>One chip per active filter, in the order time, brand, type.</summary>
    private void BuildFilterChips(CultureInfo culture)
    {
        ActiveFilters.Clear();
        if (_timeFilter is { } bucket)
        {
            ActiveFilters.Add(new FilterChipRow(TimeLabel(bucket, culture), "time"));
        }

        if (_brandFilter is { } brand)
        {
            ActiveFilters.Add(new FilterChipRow(_localizer.Format("Dash_FilterBrand", brand), "brand"));
        }

        if (_typeFilterKey is { } type)
        {
            ActiveFilters.Add(new FilterChipRow(_localizer.Format("Dash_FilterType", type == TypeShare.OtherKey ? _localizer["Dash_TypeOther"] : type), "type"));
        }

        HasFilters = ActiveFilters.Count > 0;
        HasSeveralFilters = ActiveFilters.Count > 1;
    }

    private string TimeLabel(TimeBucket bucket, CultureInfo culture) => bucket.Granularity switch
    {
        SeriesGranularity.Hourly => bucket.From.ToString("dd/MM/yyyy HH':00'", CultureInfo.InvariantCulture),
        SeriesGranularity.Daily => _localizer.Format("Dash_FilterDay", bucket.From.ToString(DateFormat, CultureInfo.InvariantCulture)),
        SeriesGranularity.Weekly => $"W{ISOWeek.GetWeekOfYear(bucket.From)} {ISOWeek.GetYear(bucket.From)}",
        _ => Capitalise(bucket.From.ToString("MMMM yyyy", culture), culture),
    };

    /// <summary>One column for up to three entries, two for four to six, three from seven; the legend fills them one after the other.</summary>
    private void ShowLegend()
    {
        var columns = _legend.Count >= 7 ? 3 : _legend.Count >= 4 ? 2 : 1;
        var perColumn = columns == 0 || _legend.Count == 0 ? 0 : (_legend.Count + columns - 1) / columns;
        ShowRows(StockLegendFirst, _legend, perColumn);
        ShowRows(StockLegendSecond, [.. _legend.Skip(perColumn)], perColumn);
        ShowRows(StockLegendThird, [.. _legend.Skip(2 * perColumn)], perColumn);
        LegendColumns = _legend.Count == 0 ? 1 : columns;
    }

    private static void ShowRows<T>(ObservableCollection<T> shown, List<T> all, int limit)
    {
        shown.Clear();
        foreach (var row in all.Take(limit))
        {
            shown.Add(row);
        }
    }

    /// <summary>The CSV report keeps the count of low articles (there is no low-stock card any more).</summary>
    private void AddLowStockToReport(IReadOnlyList<StockOnHand> stock) =>
        _report.Add((_localizer["Dash_ReportSection_Stock"], _localizer["Dash_LowStockTitle"], LowStock.Items(stock).Count.ToString(CultureInfo.InvariantCulture)));

    /// <summary>The units in stock by product type: the four biggest types, the rest folded into "Other types". Charts only, so a cashier's report has none.</summary>
    private void BuildStockTypes(IReadOnlyList<TypeShare> types, CultureInfo culture)
    {
        HasStockTypes = false;
        StockTotalText = string.Empty;
        StockSegments = [];
        _legend = [];
        ShowLegend();
        if (!_access.ShowCharts)
        {
            return;
        }

        // The ten biggest product types, the rest as one "Other types" segment; the legend lists the same entries, and hovering a segment shows its card.
        // Every type has its own colour by rank (the largest takes the first), the muted slot is for "Other".
        var dimOthers = _typeFilterKey is not null && types.Any(type => string.Equals(type.Key, _typeFilterKey, StringComparison.OrdinalIgnoreCase));
        var segments = new List<StackedSegment>();
        _legend = [];
        for (var i = 0; i < types.Count; i++)
        {
            var type = types[i];
            var color = type.IsOther ? ChartPalette.Colors - 1 : i;
            var title = type.IsOther ? _localizer.Format("Dash_TypeOtherCount", type.Types) : type.ProductType;
            var share = type.Share.ToString(type.Share < 0.01m ? "P1" : "P0", culture);
            var units = type.Units.ToString("N0", culture);
            segments.Add(new StackedSegment((double)type.Share, color, title, $"{units} · {share}", share, type.Key));
            _legend.Add(new LegendRow(type.IsOther ? _localizer["Dash_TypeOther"] : type.ProductType, _localizer.Format("Dash_UnitsCount", units), color, type.Key,
                !dimOthers || string.Equals(type.Key, _typeFilterKey, StringComparison.OrdinalIgnoreCase) ? 1 : 0.55));
            _report.Add((_localizer["Dash_ReportSection_StockTypes"], type.IsOther ? _localizer["Dash_TypeOther"] : type.ProductType, type.Units.ToString(CultureInfo.InvariantCulture)));
        }

        ShowLegend();
        StockSegments = segments;
        HasStockTypes = types.Count > 0;
        StockTotalText = _localizer.Format("Dash_TotalStock", types.Sum(item => item.Units).ToString("N0", culture));
    }

    [RelayCommand]
    private async Task ExportAsync()
    {
        if (!_access.CanExport)
        {
            return;
        }

        var name = _localizer.Format("Dash_ReportFileName", DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        var path = await _export.SaveCsvAsync(name, DashboardReport.ToCsv(_report));
        ExportStatus = path is null ? string.Empty : _localizer["Dash_ReportSaved"];
    }

    /// <summary>"$1.2K", "$3.4M" or "$850": the symbol and a short number, for the chart axis.</summary>
    internal static string Compact(decimal value, string currency, CultureInfo culture)
    {
        var symbol = CurrencyFormat.Symbol(currency);
        var separator = symbol == currency ? " " : string.Empty;
        var (scaled, suffix) = value >= 1_000_000m ? (value / 1_000_000m, "M") : value >= 1_000m ? (value / 1_000m, "K") : (value, string.Empty);
        return symbol + separator + scaled.ToString(suffix.Length == 0 ? "0" : "0.#", culture) + suffix;
    }
}
