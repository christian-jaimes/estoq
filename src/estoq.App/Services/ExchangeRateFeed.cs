using System.Net.Http;
using System.Text.Json;

namespace Estoq.App.Services;

/// <summary>How a fetch of live exchange rates ended.</summary>
public enum RateFeedStatus
{
    Ok,

    /// <summary>No internet connection (or the service could not be reached at all).</summary>
    Offline,

    /// <summary>The service answered with an error or something unreadable.</summary>
    Failed,
}

/// <summary>The outcome of <see cref="IRateFeed.GetRatesAsync"/>; <see cref="Rates"/> holds units of each currency per 1 unit of the base currency.</summary>
public sealed record RateFeedResult(RateFeedStatus Status, IReadOnlyDictionary<string, decimal> Rates)
{
    public static RateFeedResult Offline { get; } = new(RateFeedStatus.Offline, new Dictionary<string, decimal>());

    public static RateFeedResult Failed { get; } = new(RateFeedStatus.Failed, new Dictionary<string, decimal>());
}

/// <summary>Live exchange rates from an online service. Only the base currency code is sent; nothing else about the store leaves the device.</summary>
public interface IRateFeed
{
    Task<RateFeedResult> GetRatesAsync(string baseCurrency, CancellationToken cancellationToken = default);
}

/// <summary>
/// Rates from the free open endpoint of exchangerate-api.com (no key; updated once a day; attribution is shown in the Exchange rates section).
/// </summary>
public sealed class ExchangeRateApiFeed : IRateFeed
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(10) };

    public async Task<RateFeedResult> GetRatesAsync(string baseCurrency, CancellationToken cancellationToken = default)
    {
        if (!System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable())
        {
            return RateFeedResult.Offline;
        }

        try
        {
            var url = $"https://open.er-api.com/v6/latest/{Uri.EscapeDataString(baseCurrency.Trim().ToUpperInvariant())}";
            using var response = await Client.GetAsync(url, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return RateFeedResult.Failed;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var root = json.RootElement;
            if (!root.TryGetProperty("result", out var result) || result.GetString() != "success"
                || !root.TryGetProperty("rates", out var rates) || rates.ValueKind != JsonValueKind.Object)
            {
                return RateFeedResult.Failed;
            }

            var map = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in rates.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetDecimal(out var value) && value > 0)
                {
                    map[property.Name] = value;
                }
            }

            return new RateFeedResult(RateFeedStatus.Ok, map);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is null)
        {
            // No status code means the request never got an answer: no connection, DNS failure, refused.
            return RateFeedResult.Offline;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or InvalidOperationException)
        {
            return RateFeedResult.Failed;
        }
    }
}
