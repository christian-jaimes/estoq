using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Estoq.App.Controls;
using Estoq.App.Services;
using Estoq.App.ViewModels.PointOfSale;
using Estoq.Core.Dashboard;
using Estoq.Core.Sales;
using Estoq.Core.Settings;
using Estoq.Core.Setup;

namespace Estoq.App.ViewModels;

/// <summary>
/// The dashboard overview (docs/features/dashboard.md): KPI cards with the change against the previous period, sales over time,
/// top brands, low stock and the sales by product type. The figures come from <see cref="DashboardCalculator"/>;
/// this class picks what the signed-in role may see, formats it and keeps the range and granularity choices.
/// </summary>
public sealed partial class DashboardViewModel : ObservableObject, IScreenReset
{

    private readonly ILocalizer _localizer;
    private readonly ISessionService _session;
    private readonly IDashboardService _data;
    private readonly IPointOfSaleService _pointOfSale;
    private readonly IReportExportService _export;
    private readonly IDisplayFormat _display;

    // Date and time patterns follow Settings > Preferences: the full date, the date without the year on the chart axis, and the clock.
    private string DateFormat => _display.Current.DatePattern;
    private string AxisDateFormat => _display.Current.DayMonthPattern;
    private string HourFormat => _display.Current.TimePattern;
    private string WholeHourFormat => _display.Current.TimeFormat == TimeFormatChoice.Hours12 ? "hh':00' tt" : "HH':00'";

    private DateRange? _dates = DateRange.Of(QuickRange.ThisMonth, DateOnly.FromDateTime(DateTime.Today));
    private SeriesGranularity _granularity = SeriesGranularity.Daily;
    private DashboardAccess _access = DashboardAccess.For(Estoq.Core.Roles.UserRole.Cashier);
    private List<(string Section, string Label, string Value)> _report = [];

    public DashboardViewModel(
        ILocalizer localizer, ISessionService session, IDashboardService data, IPointOfSaleService pointOfSale, IReportExportService export, IDisplayFormat display)
    {
        _display = display;
        _localizer = localizer;
        _session = session;
        _data = data;
        _pointOfSale = pointOfSale;
        _export = export;
        // Nobody is signed in while sign-in applies a person's language and formats: the page refreshes itself when it opens.
        _localizer.LanguageChanged += (_, _) => RefreshWhenSignedIn();
        _display.Changed += (_, _) => RefreshWhenSignedIn();
    }

    public ObservableCollection<CurrencyChipViewModel> Granularities { get; } = [];

    /// <summary>False when the period allows a single granularity (a day, or a short range): the chips are hidden then.</summary>
    [ObservableProperty]
    public partial bool HasGranularityChoice { get; set; }

    public ObservableCollection<KpiCard> Kpis { get; } = [];


    /// <summary>The entries of the product types legend, the biggest type first and "Other types" last; the page lays them out in rows.</summary>
    public ObservableCollection<LegendRow> StockLegend { get; } = [];

    // The full lists and how many rows of each the card can show (the page reports it from the card's height); the collections above and below show that many.
    private List<LegendRow> _legend = [];
    // What the user picked in the visualizations; the three combine. The time bucket belongs to the granularity and period shown, so it goes when they change.
    private TimeBucket? _timeFilter;
    private string? _brandFilter;
    private string? _typeFilterKey;
    private List<SeriesPoint> _seriesPoints = [];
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

    /// <summary>The five slots of the top brands card, filled from the top (null when there are fewer brands); the card gives each slot the same height.</summary>
    [ObservableProperty]
    public partial BrandRow? Brand1 { get; set; }

    [ObservableProperty]
    public partial BrandRow? Brand2 { get; set; }

    [ObservableProperty]
    public partial BrandRow? Brand3 { get; set; }

    [ObservableProperty]
    public partial BrandRow? Brand4 { get; set; }

    [ObservableProperty]
    public partial BrandRow? Brand5 { get; set; }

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

    [ObservableProperty]
    public partial IReadOnlyList<StackedSegment> StockSegments { get; set; } = [];

    [ObservableProperty]
    public partial string ExportStatus { get; set; } = string.Empty;

    /// <summary>Formats a value-axis label compactly ("$1.2K"), for the area chart.</summary>
    public Func<decimal, string> AxisFormat => value => Compact(value, _currency, _localizer.Culture);

    private string _currency = string.Empty;

    /// <summary>Reads the data again and rebuilds every figure. Called when the page opens, when the language changes and after a range, granularity or filter choice.</summary>
    private void RefreshWhenSignedIn()
    {
        if (_session.CurrentUser is not null)
        {
            Refresh();
        }
    }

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
        var till = _pointOfSale.GetSettings();
        var currency = _currency = till.Rates.BaseCurrency;
        var rate = till.TaxRate;
        var mode = till.TaxMode;
        // Only the period on screen and the one before it are read (everything when no range is picked), so years of history never slow the page.
        var today = DateOnly.FromDateTime(DateTime.Today);
        DatePeriod? window = null;
        if (_dates is { } shown)
        {
            var shownPeriod = DatePeriod.From(shown, today);
            window = new DatePeriod(shownPeriod.Previous().Start, shownPeriod.End);
        }

        var allLines = _data.LoadLines(window);
        if (_access.OwnFiguresOnly)
        {
            allLines = DashboardCalculator.OwnedBy(allLines, _session.UserName ?? string.Empty);
        }

        var lowStock = _data.CountLowStock(LowStock.DefaultThreshold);

        // The period never depends on the filters, so picking something does not move the axis.
        var period = _dates is { } picked
            ? DatePeriod.From(picked, today)
            : new DatePeriod(allLines.Count == 0 ? today : DateOnly.FromDateTime(allLines.Min(line => line.At)), today);
        var previous = period.Previous();
        BuildChoices(period);

        // The types bar is the type selector: sales by type over the lines the time and brand picks leave (never its own type pick), so it keeps every type.
        // The trendline shows every bucket, filtered by the brand and the type; a time pick that is no longer one of its buckets (another granularity or range) goes.
        var (types, members) = ResolveTypes(allLines, period, rate, mode, _timeFilter);
        var filter = new DashboardFilter(_timeFilter, _brandFilter, members);
        _seriesPoints = _access.ShowCharts
            ? [.. DashboardCalculator.SalesOverTime(filter.Without(FilterDimension.Time).Apply(allLines), period, _granularity, rate, mode)]
            : [];
        if (_timeFilter is not null && !_seriesPoints.Any(point => _timeFilter.IsPoint(_granularity, point)))
        {
            _timeFilter = null;
            (types, members) = ResolveTypes(allLines, period, rate, mode, null);
            filter = new DashboardFilter(null, _brandFilter, members);
        }

        _types = types;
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
            HasSalesSeries = false;
            ShowBrands([]);
        }

        AddLowStockToReport(lowStock);
        BuildTypes(_types, currency, culture);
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
        string Money(decimal amount) => CurrencyFormat.Amount(amount, currency, culture);
        Func<double, string> count = value => ((long)Math.Round(value)).ToString("N0", culture);
        Func<double, string> money = value => Money((decimal)value);
        var specs = new List<(string Glyph, string Label, string Value, Func<double, string> Format, double Number, string Change, string ChangeGlyph, int Tone, string Tip)>();

        void Add(string glyph, string labelKey, Func<double, string> format, decimal current, decimal previous, bool risingIsBad = false)
        {
            _report.Add((_localizer["Dash_ReportSection_Totals"], _localizer[labelKey], DashboardReport.Number(current)));
            var value = format((double)current);
            var change = DashboardCalculator.PercentChange(current, previous);
            if (change is not { } percent)
            {
                specs.Add((glyph, _localizer[labelKey], value, format, (double)current, string.Empty, string.Empty, 0, string.Empty));
                return;
            }

            var glyphOfChange = percent > 0 ? "" : percent < 0 ? "" : string.Empty;
            var tone = percent == 0 ? 0 : (percent > 0) != risingIsBad ? 1 : -1;
            var text = (percent > 0 ? "+" : string.Empty) + percent.ToString("0.0", culture) + "%";
            specs.Add((glyph, _localizer[labelKey], value, format, (double)current, text, glyphOfChange, tone, _localizer.Format("Dash_ChangeVsPrevious", text)));
        }

        Add("\uEF6E", "Dash_KpiTransactions", count, now.Transactions, before.Transactions);
        Add("\uE53B", "Dash_KpiItems", count, now.ItemsSold, before.ItemsSold);
        Add("\uE8CC", "Dash_KpiSales", money, now.Sales, before.Sales);
        Add("\uEF63", "Dash_KpiRefunds", money, now.Refunds, before.Refunds, risingIsBad: true);
        if (_access.ShowGrossProfit)
        {
            Add("\uE8E5", "Dash_KpiProfit", money, now.GrossProfit, before.GrossProfit);
        }

        // The same cards are updated in place (so each figure counts to its new value); they are rebuilt only when the set of cards changes (a role without gross profit).
        if (Kpis.Count == specs.Count && Kpis.Select(card => card.Glyph).SequenceEqual(specs.Select(spec => spec.Glyph)))
        {
            for (var i = 0; i < specs.Count; i++)
            {
                var spec = specs[i];
                Kpis[i].Set(spec.Label, spec.Value, spec.Format, spec.Number, spec.Change, spec.ChangeGlyph, spec.Tone, spec.Tip);
            }

            return;
        }

        Kpis.Clear();
        foreach (var spec in specs)
        {
            var card = new KpiCard(spec.Glyph);
            card.Set(spec.Label, spec.Value, spec.Format, spec.Number, spec.Change, spec.ChangeGlyph, spec.Tone, spec.Tip);
            Kpis.Add(card);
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
        Func<double, string> unitsFormat = value => ((long)Math.Round(value)).ToString("N0", culture);
        var rows = new List<BrandRow>();
        foreach (var brand in shown)
        {
            var isSelected = _brandFilter is not null && string.Equals(brand.Brand, _brandFilter, StringComparison.OrdinalIgnoreCase);
            var row = new BrandRow(brand.Brand, brand.Units.ToString("N0", culture), brand.Units, unitsFormat, Money(brand.Sales), (double)brand.Units / largest, _brandFilter is null || isSelected ? 1 : 0.55, isSelected);
            rows.Add(row);
            _report.Add((_localizer["Dash_ReportSection_Brands"], brand.Brand, brand.Units.ToString(CultureInfo.InvariantCulture)));
        }

        ShowBrands(rows);
    }

    /// <summary>Puts up to five rows in the slots from the top (the picked brand is always among them: it took the fifth place when it was not in the top five).</summary>
    private void ShowBrands(IReadOnlyList<BrandRow> rows)
    {
        Brand1 = rows.ElementAtOrDefault(0);
        Brand2 = rows.ElementAtOrDefault(1);
        Brand3 = rows.ElementAtOrDefault(2);
        Brand4 = rows.ElementAtOrDefault(3);
        Brand5 = rows.ElementAtOrDefault(4);
        HasTopBrands = rows.Count > 0;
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

    /// <summary>Sign-out: filters and the date range go back to their opening values (this month); the page refreshes when it opens.</summary>
    public void ResetForSignOut()
    {
        ResetFilters();
        _dates = DateRange.Of(QuickRange.ThisMonth, DateOnly.FromDateTime(DateTime.Today));
        ExportStatus = string.Empty;
    }

    /// <summary>Drops every filter without refreshing; the page calls it when it is opened, so filters never outlive the visit.</summary>
    public void ResetFilters()
    {
        _timeFilter = null;
        _brandFilter = null;
        _typeFilterKey = null;
    }

    /// <summary>
    /// The sales by product type for the types bar, folded to the ten biggest and "other", and the product types the type pick stands for (null for none).
    /// A pick on the "other" group maps to the types it holds now; with no such group left the pick goes.
    /// </summary>
    private (IReadOnlyList<TypeShare> Types, IReadOnlyList<string>? Members) ResolveTypes(
        IReadOnlyList<DashboardLine> allLines, DatePeriod period, TaxRate rate, TaxMode mode, TimeBucket? time)
    {
        var types = TypeDistribution.FoldBeyond(DashboardCalculator.SalesByType(new DashboardFilter(time, _brandFilter).Apply(allLines), period, rate, mode));
        IReadOnlyList<string>? members = null;
        if (_typeFilterKey == TypeShare.OtherKey)
        {
            var other = types.FirstOrDefault(type => type.IsOther);
            members = other?.Members;
            _typeFilterKey = other is null ? null : _typeFilterKey;
        }
        else if (_typeFilterKey is not null)
        {
            members = [_typeFilterKey];
        }

        return (types, members);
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
        SeriesGranularity.Hourly => bucket.From.ToString(DateFormat + " " + WholeHourFormat, CultureInfo.InvariantCulture),
        SeriesGranularity.Daily => _localizer.Format("Dash_FilterDay", bucket.From.ToString(DateFormat, CultureInfo.InvariantCulture)),
        SeriesGranularity.Weekly => $"W{ISOWeek.GetWeekOfYear(bucket.From)} {ISOWeek.GetYear(bucket.From)}",
        _ => Capitalise(bucket.From.ToString("MMMM yyyy", culture), culture),
    };

    /// <summary>Puts the legend entries on the page. With the same number of entries they are updated in place (a colour, a name or a dimming then animates).</summary>
    private void ShowLegend()
    {
        if (StockLegend.Count == _legend.Count)
        {
            for (var i = 0; i < _legend.Count; i++)
            {
                StockLegend[i].CopyFrom(_legend[i]);
            }

            return;
        }

        StockLegend.Clear();
        foreach (var entry in _legend)
        {
            StockLegend.Add(entry);
        }
    }

    /// <summary>The CSV report keeps the count of low articles (there is no low-stock card any more).</summary>
    private void AddLowStockToReport(int lowStock) =>
        _report.Add((_localizer["Dash_ReportSection_Stock"], _localizer["Dash_LowStockTitle"], lowStock.ToString(CultureInfo.InvariantCulture)));

    /// <summary>The sales by product type: the ten biggest types, the rest folded into "Other types". Charts only, so a cashier's report has none.</summary>
    private void BuildTypes(IReadOnlyList<TypeShare> types, string currency, CultureInfo culture)
    {
        HasStockTypes = false;
        StockSegments = [];
        _legend = [];
        ShowLegend();
        if (!_access.ShowCharts)
        {
            return;
        }

        // The ten biggest product types by sales, the rest as one "Other types" segment; the legend lists the same entries, and hovering a segment shows its card.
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
            var amount = CurrencyFormat.Amount(type.Amount, currency, culture);
            var units = _localizer.Format("Dash_UnitsCount", type.Units.ToString("N0", culture));
            segments.Add(new StackedSegment((double)type.Share, color, title, amount, units, share, share, type.Key));
            _legend.Add(new LegendRow(type.IsOther ? _localizer["Dash_TypeOther"] : type.ProductType, color, type.Key,
                !dimOthers || string.Equals(type.Key, _typeFilterKey, StringComparison.OrdinalIgnoreCase) ? 1 : 0.55));
            _report.Add((_localizer["Dash_ReportSection_Types"], type.IsOther ? _localizer["Dash_TypeOther"] : type.ProductType, DashboardReport.Number(type.Amount)));
            _report.Add((_localizer["Dash_ReportSection_TypeUnits"], type.IsOther ? _localizer["Dash_TypeOther"] : type.ProductType, type.Units.ToString(CultureInfo.InvariantCulture)));
        }

        ShowLegend();
        StockSegments = segments;
        HasStockTypes = types.Count > 0;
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
        if (path is not null)
        {
            UserFeedback.Success("Toast_ExportSaved");
        }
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
