using System.Globalization;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Estoq.Infrastructure.Persistence;

/// <summary>Stores timestamps as UTC text "yyyy-MM-dd HH:mm:ss" so they sort and compare as text and stay readable.</summary>
public sealed class UtcTextConverter : ValueConverter<DateTime, string>
{
    public const string Format = "yyyy-MM-dd HH:mm:ss";

    public UtcTextConverter()
        : base(value => ToText(value), text => FromText(text))
    {
    }

    public static string ToText(DateTime value) =>
        value.ToUniversalTime().ToString(Format, CultureInfo.InvariantCulture);

    public static DateTime FromText(string text) =>
        DateTime.SpecifyKind(DateTime.ParseExact(text, Format, CultureInfo.InvariantCulture), DateTimeKind.Utc);
}
