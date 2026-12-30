using System.Net;
using System.Text.Json;
using FinanceTracker.Core.Domain;

namespace FinanceTracker.Core.Services;

public sealed class YahooFinanceMarketDataService : IMarketDataService
{
    private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36";

    private static readonly string[] Hosts =
    {
        "https://query1.finance.yahoo.com",
        "https://query2.finance.yahoo.com"
    };

    private readonly HttpClient _httpClient;

    public YahooFinanceMarketDataService(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<MarketQuote?> GetQuoteAsync(string ticker, CancellationToken cancellationToken = default)
    {
        string normalized = NormalizeTicker(ticker);
        if (string.IsNullOrEmpty(normalized))
        {
            return null;
        }

        string path = $"/v8/finance/chart/{Uri.EscapeDataString(normalized)}?interval=1d&range=5d";
        using JsonDocument? doc = await FetchChartDocumentAsync(path, cancellationToken);
        return doc is null ? null : ParseLatestQuote(doc, normalized);
    }

    public async Task<MarketQuote?> GetHistoricalCloseAsync(
        string ticker,
        DateOnly date,
        CancellationToken cancellationToken = default)
    {
        string normalized = NormalizeTicker(ticker);
        if (string.IsNullOrEmpty(normalized))
        {
            return null;
        }

        if (date >= DateOnly.FromDateTime(DateTime.UtcNow))
        {
            return await GetQuoteAsync(normalized, cancellationToken);
        }

        // Look back 10 days to cover weekends and market holidays before the requested date.
        long period1 = new DateTimeOffset(date.AddDays(-10).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)).ToUnixTimeSeconds();
        long period2 = new DateTimeOffset(date.AddDays(2).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)).ToUnixTimeSeconds();

        string path = $"/v8/finance/chart/{Uri.EscapeDataString(normalized)}?interval=1d&period1={period1}&period2={period2}";
        using JsonDocument? doc = await FetchChartDocumentAsync(path, cancellationToken);
        return doc is null ? null : ParseHistoricalQuote(doc, normalized, date);
    }

    public async Task<IReadOnlyList<MarketPriceHistoryEntry>> GetHistoricalSeriesAsync(
        string ticker,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        string normalized = NormalizeTicker(ticker);
        if (string.IsNullOrEmpty(normalized) || toDate < fromDate)
        {
            return Array.Empty<MarketPriceHistoryEntry>();
        }

        // Include a 7-day lookback so weekend or holiday start dates inherit the prior session close.
        DateOnly queryStart = fromDate.AddDays(-7);
        long period1 = new DateTimeOffset(queryStart.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)).ToUnixTimeSeconds();
        long period2 = new DateTimeOffset(toDate.AddDays(2).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)).ToUnixTimeSeconds();

        string path = $"/v8/finance/chart/{Uri.EscapeDataString(normalized)}?interval=1d&period1={period1}&period2={period2}";
        using JsonDocument? doc = await FetchChartDocumentAsync(path, cancellationToken);
        return doc is null ? Array.Empty<MarketPriceHistoryEntry>() : ParseHistoricalSeries(doc, normalized, queryStart, toDate);
    }

    private async Task<JsonDocument?> FetchChartDocumentAsync(string path, CancellationToken cancellationToken)
    {
        Exception? lastTransientError = null;

        foreach (string host in Hosts)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, host + path);
                request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
                request.Headers.TryAddWithoutValidation("Accept", "application/json");

                using HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken);
                if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest)
                {
                    return null;
                }

                if ((int)response.StatusCode == 429 || (int)response.StatusCode >= 500)
                {
                    lastTransientError = new HttpRequestException(
                        $"Yahoo Finance returned HTTP {(int)response.StatusCode}.",
                        null,
                        response.StatusCode);
                    continue;
                }

                response.EnsureSuccessStatusCode();
                await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            }
            catch (HttpRequestException ex)
            {
                lastTransientError = ex;
            }
            catch (JsonException ex)
            {
                lastTransientError = new HttpRequestException("Yahoo Finance returned invalid JSON.", ex);
            }
        }

        if (lastTransientError is not null)
        {
            throw lastTransientError;
        }

        return null;
    }

    private static MarketQuote? ParseLatestQuote(JsonDocument doc, string fallbackTicker)
    {
        if (!TryGetFirstResult(doc, out JsonElement result, out JsonElement meta))
        {
            return null;
        }

        decimal? rawPrice = TryGetDecimal(meta, "regularMarketPrice");
        if (rawPrice is null or <= 0m)
        {
            rawPrice = TryGetLastClose(result);
        }

        if (rawPrice is null or <= 0m)
        {
            rawPrice = TryGetDecimal(meta, "chartPreviousClose");
        }

        if (rawPrice is null or <= 0m)
        {
            return null;
        }

        DateTime quotedAtUtc = TryGetUnixTimeUtc(meta, "regularMarketTime") ?? DateTime.UtcNow;
        return BuildQuote(meta, fallbackTicker, rawPrice.Value, quotedAtUtc);
    }

    private static MarketQuote? ParseHistoricalQuote(JsonDocument doc, string fallbackTicker, DateOnly targetDate)
    {
        if (!TryGetFirstResult(doc, out JsonElement result, out JsonElement meta))
        {
            return null;
        }

        long gmtOffsetSeconds = TryGetInt64(meta, "gmtoffset") ?? 0L;
        decimal? matchedPrice = null;
        DateTime? matchedUtc = null;

        if (TryGetCloseSeries(result, out JsonElement timestamps, out JsonElement closes))
        {
            int count = Math.Min(timestamps.GetArrayLength(), closes.GetArrayLength());
            for (int i = 0; i < count; i++)
            {
                if (timestamps[i].ValueKind != JsonValueKind.Number || closes[i].ValueKind != JsonValueKind.Number)
                {
                    continue;
                }

                long unixSeconds = timestamps[i].GetInt64();
                decimal close = closes[i].GetDecimal();
                if (close <= 0m)
                {
                    continue;
                }

                DateOnly barDate = DateOnly.FromDateTime(
                    DateTimeOffset.FromUnixTimeSeconds(unixSeconds + gmtOffsetSeconds).UtcDateTime);
                if (barDate <= targetDate)
                {
                    matchedPrice = close;
                    matchedUtc = DateTimeOffset.FromUnixTimeSeconds(unixSeconds).UtcDateTime;
                }
            }
        }

        if (matchedPrice is null)
        {
            matchedPrice = TryGetDecimal(meta, "chartPreviousClose");
        }

        if (matchedPrice is null or <= 0m)
        {
            return null;
        }

        return BuildQuote(meta, fallbackTicker, matchedPrice.Value, matchedUtc ?? DateTime.UtcNow);
    }

    private static IReadOnlyList<MarketPriceHistoryEntry> ParseHistoricalSeries(
        JsonDocument doc,
        string canonicalTicker,
        DateOnly minDate,
        DateOnly maxDate)
    {
        if (!TryGetFirstResult(doc, out JsonElement result, out JsonElement meta) ||
            !TryGetCloseSeries(result, out JsonElement timestamps, out JsonElement closes))
        {
            return Array.Empty<MarketPriceHistoryEntry>();
        }

        string rawCurrency = TryGetString(meta, "currency") ?? "USD";
        long gmtOffsetSeconds = TryGetInt64(meta, "gmtoffset") ?? 0L;
        var entriesByDate = new SortedDictionary<DateOnly, MarketPriceHistoryEntry>();

        int count = Math.Min(timestamps.GetArrayLength(), closes.GetArrayLength());
        for (int i = 0; i < count; i++)
        {
            if (timestamps[i].ValueKind != JsonValueKind.Number || closes[i].ValueKind != JsonValueKind.Number)
            {
                continue;
            }

            decimal rawClose = closes[i].GetDecimal();
            if (rawClose <= 0m)
            {
                continue;
            }

            long unixSeconds = timestamps[i].GetInt64();
            DateOnly barDate = DateOnly.FromDateTime(
                DateTimeOffset.FromUnixTimeSeconds(unixSeconds + gmtOffsetSeconds).UtcDateTime);
            if (barDate < minDate || barDate > maxDate)
            {
                continue;
            }

            (decimal normalizedPrice, string normalizedCurrency) = NormalizePriceAndCurrency(rawClose, rawCurrency);
            entriesByDate[barDate] = new MarketPriceHistoryEntry
            {
                Ticker = canonicalTicker,
                PriceDate = barDate,
                ClosePrice = normalizedPrice,
                Currency = normalizedCurrency
            };
        }

        return entriesByDate.Count == 0
            ? Array.Empty<MarketPriceHistoryEntry>()
            : entriesByDate.Values.ToList();
    }

    private static MarketQuote BuildQuote(
        JsonElement meta,
        string fallbackTicker,
        decimal rawPrice,
        DateTime quotedAtUtc)
    {
        string rawCurrency = TryGetString(meta, "currency") ?? "USD";
        (decimal price, string currency) = NormalizePriceAndCurrency(rawPrice, rawCurrency);
        string symbol = NormalizeTicker(TryGetString(meta, "symbol")) is { Length: > 0 } s ? s : fallbackTicker;
        AssetClass? assetClass = MapInstrumentType(TryGetString(meta, "instrumentType"));

        return new MarketQuote(symbol, price, currency, assetClass, quotedAtUtc);
    }

    private static bool TryGetFirstResult(
        JsonDocument doc,
        out JsonElement result,
        out JsonElement meta)
    {
        result = default;
        meta = default;

        if (!doc.RootElement.TryGetProperty("chart", out JsonElement chart) ||
            !chart.TryGetProperty("result", out JsonElement results) ||
            results.ValueKind != JsonValueKind.Array ||
            results.GetArrayLength() == 0)
        {
            return false;
        }

        result = results[0];
        return result.TryGetProperty("meta", out meta) && meta.ValueKind == JsonValueKind.Object;
    }

    private static bool TryGetCloseSeries(
        JsonElement result,
        out JsonElement timestamps,
        out JsonElement closes)
    {
        timestamps = default;
        closes = default;

        if (!result.TryGetProperty("timestamp", out timestamps) ||
            timestamps.ValueKind != JsonValueKind.Array ||
            !result.TryGetProperty("indicators", out JsonElement indicators) ||
            !indicators.TryGetProperty("quote", out JsonElement quoteArr) ||
            quoteArr.ValueKind != JsonValueKind.Array ||
            quoteArr.GetArrayLength() == 0 ||
            !quoteArr[0].TryGetProperty("close", out closes) ||
            closes.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        return true;
    }

    private static decimal? TryGetLastClose(JsonElement result)
    {
        if (!TryGetCloseSeries(result, out _, out JsonElement closes))
        {
            return null;
        }

        for (int i = closes.GetArrayLength() - 1; i >= 0; i--)
        {
            if (closes[i].ValueKind == JsonValueKind.Number)
            {
                decimal val = closes[i].GetDecimal();
                if (val > 0m)
                {
                    return val;
                }
            }
        }

        return null;
    }

    private static (decimal Price, string Currency) NormalizePriceAndCurrency(decimal price, string rawCurrency)
    {
        string trimmed = rawCurrency.Trim();

        // Yahoo quotes London, Johannesburg, and Tel Aviv listings in currency subunits (1/100).
        if (string.Equals(trimmed, "GBp", StringComparison.Ordinal) ||
            string.Equals(trimmed, "GBX", StringComparison.OrdinalIgnoreCase))
        {
            return (price / 100m, "GBP");
        }

        if (string.Equals(trimmed, "ZAc", StringComparison.Ordinal))
        {
            return (price / 100m, "ZAR");
        }

        if (string.Equals(trimmed, "ILA", StringComparison.OrdinalIgnoreCase))
        {
            return (price / 100m, "ILS");
        }

        return (price, string.IsNullOrEmpty(trimmed) ? "USD" : trimmed.ToUpperInvariant());
    }

    private static AssetClass? MapInstrumentType(string? instrumentType) =>
        instrumentType?.Trim().ToUpperInvariant() switch
        {
            "ETF" or "MUTUALFUND" => AssetClass.Etf,
            "EQUITY" => AssetClass.Stock,
            "CRYPTOCURRENCY" => AssetClass.Crypto,
            "BOND" => AssetClass.Bond,
            "CURRENCY" => AssetClass.Cash,
            _ => null
        };

    private static string? TryGetString(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static decimal? TryGetDecimal(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement prop) && prop.ValueKind == JsonValueKind.Number
            ? prop.GetDecimal()
            : null;

    private static long? TryGetInt64(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement prop) && prop.ValueKind == JsonValueKind.Number
            ? prop.GetInt64()
            : null;

    private static DateTime? TryGetUnixTimeUtc(JsonElement element, string property)
    {
        long? unix = TryGetInt64(element, property);
        return unix is > 0 ? DateTimeOffset.FromUnixTimeSeconds(unix.Value).UtcDateTime : null;
    }

    private static string NormalizeTicker(string? ticker) =>
        string.IsNullOrWhiteSpace(ticker) ? string.Empty : ticker.Trim().ToUpperInvariant();
}

