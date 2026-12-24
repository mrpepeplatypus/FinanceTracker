using System.Globalization;
using System.Net;
using System.Text.Json;

namespace FinanceTracker.Core.Services;

public sealed class NbpFxRateService : IFxRateService
{
    private const string BaseUrl = "https://api.nbp.pl/api/exchangerates";
    private readonly HttpClient _httpClient;

    public NbpFxRateService(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<IReadOnlyDictionary<string, decimal>> GetLatestRatesToPlnAsync(
        CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
        {
            ["PLN"] = 1m
        };

        using var request = new HttpRequestMessage(HttpMethod.Get, $"{BaseUrl}/tables/A/?format=json");
        request.Headers.TryAddWithoutValidation("Accept", "application/json");

        using HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using JsonDocument doc = await ParseJsonOrThrowHttpAsync(stream, cancellationToken);

        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
        {
            return result;
        }

        if (!doc.RootElement[0].TryGetProperty("rates", out JsonElement rates) ||
            rates.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (JsonElement item in rates.EnumerateArray())
        {
            if (item.TryGetProperty("code", out JsonElement codeEl) &&
                codeEl.ValueKind == JsonValueKind.String &&
                item.TryGetProperty("mid", out JsonElement midEl) &&
                midEl.ValueKind == JsonValueKind.Number)
            {
                string? code = codeEl.GetString()?.Trim().ToUpperInvariant();
                decimal mid = midEl.GetDecimal();
                if (!string.IsNullOrEmpty(code) && mid > 0m)
                {
                    result[code] = mid;
                }
            }
        }

        return result;
    }

    public async Task<decimal?> GetRateToPlnAsync(
        string currency,
        DateOnly date,
        CancellationToken cancellationToken = default)
    {
        string code = string.IsNullOrWhiteSpace(currency) ? string.Empty : currency.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(code))
        {
            return null;
        }

        if (string.Equals(code, "PLN", StringComparison.OrdinalIgnoreCase))
        {
            return 1m;
        }

        DateOnly today = DateOnly.FromDateTime(DateTime.UtcNow);
        foreach (string table in new[] { "A", "B" })
        {
            string url = date >= today
                ? $"{BaseUrl}/rates/{table}/{Uri.EscapeDataString(code)}/last/1/?format=json"
                : BuildRangeUrl(table, code, date);

            decimal? rate = await FetchSingleSeriesLatestAsync(url, cancellationToken);
            if (rate.HasValue)
            {
                return rate;
            }
        }

        return null;
    }

    private static string BuildRangeUrl(string table, string code, DateOnly date)
    {
        // Query a 10-day window because NBP returns 404 on weekends and Polish holidays.
        string start = date.AddDays(-10).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string end = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return $"{BaseUrl}/rates/{table}/{Uri.EscapeDataString(code)}/{start}/{end}/?format=json";
    }

    private async Task<decimal?> FetchSingleSeriesLatestAsync(string url, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");

        using HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using JsonDocument doc = await ParseJsonOrThrowHttpAsync(stream, cancellationToken);

        if (!doc.RootElement.TryGetProperty("rates", out JsonElement rates) ||
            rates.ValueKind != JsonValueKind.Array ||
            rates.GetArrayLength() == 0)
        {
            return null;
        }

        for (int i = rates.GetArrayLength() - 1; i >= 0; i--)
        {
            if (rates[i].TryGetProperty("mid", out JsonElement midEl) &&
                midEl.ValueKind == JsonValueKind.Number)
            {
                decimal mid = midEl.GetDecimal();
                if (mid > 0m)
                {
                    return mid;
                }
            }
        }

        return null;
    }

    private static async Task<JsonDocument> ParseJsonOrThrowHttpAsync(
        Stream stream,
        CancellationToken cancellationToken)
    {
        try
        {
            return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        }
        catch (JsonException ex)
        {
            throw new HttpRequestException("NBP API returned invalid JSON.", ex);
        }
    }
}

