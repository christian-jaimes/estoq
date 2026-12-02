using System.Globalization;

namespace Estoq.Core.Settings;

/// <summary>How dates are written. The order matches the choices in Settings > Preferences.</summary>
public enum DateFormatChoice
{
    DayMonthYearDash,
    DayMonthYearSlash,
    MonthDayYearSlash,
    YearMonthDayDash,
}

/// <summary>24-hour or 12-hour clock.</summary>
public enum TimeFormatChoice
{
    Hours24,
    Hours12,
}

/// <summary>First day of the week in calendars.</summary>
public enum WeekStart
{
    Monday,
    Sunday,
    Saturday,
}

/// <summary>
/// The display preferences of one person: date format, time format, first day of the week and the frosted glass look (frost and transparency, in %). Language and theme are
/// kept by their own services. The default is dd-MM-yyyy with a 24-hour clock and weeks starting on Monday.
/// </summary>
public sealed record DisplayPreferences(
    DateFormatChoice DateFormat,
    TimeFormatChoice TimeFormat,
    WeekStart FirstDayOfWeek,
    int GlassFrostPercent = GlassSettings.DefaultFrostPercent,
    int GlassTransparencyPercent = GlassSettings.DefaultTransparencyPercent)
{
    public static DisplayPreferences Default { get; } = new(DateFormatChoice.DayMonthYearDash, TimeFormatChoice.Hours24, WeekStart.Monday);

    public string DatePattern => PatternOf(DateFormat);

    public string TimePattern => PatternOf(TimeFormat);

    public string DateTimePattern => DatePattern + " " + TimePattern;

    public static string PatternOf(DateFormatChoice choice) => choice switch
    {
        DateFormatChoice.DayMonthYearSlash => "dd/MM/yyyy",
        DateFormatChoice.MonthDayYearSlash => "MM/dd/yyyy",
        DateFormatChoice.YearMonthDayDash => "yyyy-MM-dd",
        _ => "dd-MM-yyyy",
    };

    public static string PatternOf(TimeFormatChoice choice) => choice == TimeFormatChoice.Hours12 ? "hh:mm tt" : "HH:mm";

    public string FormatDate(DateTime value) => value.ToString(DatePattern, CultureInfo.InvariantCulture);

    public string FormatTime(DateTime value) => value.ToString(TimePattern, CultureInfo.InvariantCulture);

    public string FormatDateTime(DateTime value) => value.ToString(DateTimePattern, CultureInfo.InvariantCulture);

    /// <summary>The fields used by the audit trail (old and new value per field).</summary>
    public IReadOnlyDictionary<string, string> ToFields() => new Dictionary<string, string>
    {
        ["DateFormat"] = DatePattern,
        ["TimeFormat"] = TimePattern,
        ["FirstDayOfWeek"] = FirstDayOfWeek.ToString(),
        ["GlassFrost"] = GlassFrostPercent + " %",
        ["GlassTransparency"] = GlassTransparencyPercent + " %",
    };
}
