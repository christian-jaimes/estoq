using Estoq.Core.Settings;

namespace Estoq.App.Services;

/// <summary>
/// The signed-in person's date, time and first-day-of-week choice (Settings > Preferences), read by every screen that shows a date: tables, detail cards,
/// the date range picker, charts, notifications and receipts. It starts at the default (dd-MM-yyyy, 24-hour clock, Monday) and follows the person
/// at sign-in and whenever they save Preferences.
/// </summary>
public interface IDisplayFormat
{
    /// <summary>The preferences now in force.</summary>
    DisplayPreferences Current { get; }

    /// <summary>Raised after <see cref="Set"/>, so a screen that already shows dates can write them again.</summary>
    event EventHandler? Changed;

    /// <summary>Date only, for example 30-11-2026.</summary>
    string Date(DateTime value);

    /// <summary>Date only for a calendar day.</summary>
    string Date(DateOnly value);

    /// <summary>Date and time without seconds, for example 30-11-2026 15:05.</summary>
    string DateAndTime(DateTime value);

    /// <summary>Date and time with seconds, for example 30-11-2026 15:05:09.</summary>
    string Timestamp(DateTime value);

    /// <summary>Time only, in the chosen clock.</summary>
    string Time(DateTime value);

    /// <summary>Replaces the preferences in force.</summary>
    void Set(DisplayPreferences preferences);
}

public sealed class DisplayFormat : IDisplayFormat
{
    private DisplayPreferences _current = DisplayPreferences.Default;

    public DisplayPreferences Current => _current;

    public event EventHandler? Changed;

    public string Date(DateTime value) => _current.FormatDate(value);

    public string Date(DateOnly value) => value.ToString(_current.DatePattern, System.Globalization.CultureInfo.InvariantCulture);

    public string DateAndTime(DateTime value) => _current.FormatDateTime(value);

    public string Timestamp(DateTime value) => _current.FormatTimestamp(value);

    public string Time(DateTime value) => _current.FormatTime(value);

    public void Set(DisplayPreferences preferences)
    {
        if (preferences == _current)
        {
            return;
        }

        _current = preferences;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
