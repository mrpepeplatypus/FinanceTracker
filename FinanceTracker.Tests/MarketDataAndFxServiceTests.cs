using System.Net;
using System.Net.Http;
using System.Text;
using FinanceTracker.Core.Domain;
using FinanceTracker.Core.Services;
using Xunit;

namespace FinanceTracker.Tests;

public sealed class MarketDataAndFxServiceTests
{
    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
        public List<Uri> RequestedUris { get; } = new();

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.RequestUri is not null)
            {
                RequestedUris.Add(request.RequestUri);
            }

            return Task.FromResult(_responder(request));
        }
    }

    private static HttpResponseMessage JsonResponse(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    [Fact]
    public async Task YahooFinance_GetQuoteAsync_ParsesEtfQuoteAndCurrency()
    {
        const string payload = """
        {
          "chart": {
            "result": [
              {
                "meta": {
                  "currency": "EUR",
                  "symbol": "SPYL.DE",
                  "instrumentType": "ETF",
                  "regularMarketPrice": 13.75,
                  "regularMarketTime": 1766419200
                }
              }
            ],
            "error": null
          }
        }
        """;

        var handler = new StubHttpMessageHandler(_ => JsonResponse(payload));
        var service = new YahooFinanceMarketDataService(new HttpClient(handler));

        MarketQuote? quote = await service.GetQuoteAsync("spyl.de");

        Assert.NotNull(quote);
        Assert.Equal("SPYL.DE", quote.Ticker);
        Assert.Equal(13.75m, quote.Price);
        Assert.Equal("EUR", quote.Currency);
        Assert.Equal(AssetClass.Etf, quote.SuggestedAssetClass);
    }

    [Fact]
    public async Task YahooFinance_GetQuoteAsync_NormalizesBritishPenceToGbp()
    {
        const string payload = """
        {
          "chart": {
            "result": [
              {
                "meta": {
                  "currency": "GBp",
                  "symbol": "VUAA.L",
                  "instrumentType": "ETF",
                  "regularMarketPrice": 8450
                }
              }
            ]
          }
        }
        """;

        var handler = new StubHttpMessageHandler(_ => JsonResponse(payload));
        var service = new YahooFinanceMarketDataService(new HttpClient(handler));

        MarketQuote? quote = await service.GetQuoteAsync("VUAA.L");

        Assert.NotNull(quote);
        Assert.Equal(84.50m, quote.Price);
        Assert.Equal("GBP", quote.Currency);
    }

    [Fact]
    public async Task YahooFinance_GetQuoteAsync_FallsBackToSecondHostOnRateLimit()
    {
        const string payload = """
        {
          "chart": {
            "result": [
              {
                "meta": {
                  "currency": "PLN",
                  "symbol": "XTB.WA",
                  "instrumentType": "EQUITY",
                  "regularMarketPrice": 72.40
                }
              }
            ]
          }
        }
        """;

        var handler = new StubHttpMessageHandler(req =>
            req.RequestUri!.Host == "query1.finance.yahoo.com"
                ? new HttpResponseMessage((HttpStatusCode)429)
                : JsonResponse(payload));

        var service = new YahooFinanceMarketDataService(new HttpClient(handler));
        MarketQuote? quote = await service.GetQuoteAsync("XTB.WA");

        Assert.NotNull(quote);
        Assert.Equal(72.40m, quote.Price);
        Assert.Equal(AssetClass.Stock, quote.SuggestedAssetClass);
        Assert.Equal(2, handler.RequestedUris.Count);
        Assert.Equal("query2.finance.yahoo.com", handler.RequestedUris[1].Host);
    }

    [Fact]
    public async Task YahooFinance_GetHistoricalCloseAsync_SelectsLastBarOnOrBeforeWeekendDate()
    {
        long thuTs = new DateTimeOffset(2025, 6, 12, 15, 30, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        long friTs = new DateTimeOffset(2025, 6, 13, 15, 30, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        long monTs = new DateTimeOffset(2025, 6, 16, 15, 30, 0, TimeSpan.Zero).ToUnixTimeSeconds();

        string payload = $$"""
        {
          "chart": {
            "result": [
              {
                "meta": {
                  "currency": "EUR",
                  "symbol": "SPYL.DE",
                  "instrumentType": "ETF",
                  "gmtoffset": 7200
                },
                "timestamp": [{{thuTs}}, {{friTs}}, {{monTs}}],
                "indicators": {
                  "quote": [
                    {
                      "close": [12.10, 12.45, 12.80]
                    }
                  ]
                }
              }
            ]
          }
        }
        """;

        var handler = new StubHttpMessageHandler(_ => JsonResponse(payload));
        var service = new YahooFinanceMarketDataService(new HttpClient(handler));

        // 2025-06-15 is Sunday; service must return Friday 2025-06-13 close rather than Monday.
        MarketQuote? quote = await service.GetHistoricalCloseAsync("SPYL.DE", new DateOnly(2025, 6, 15));

        Assert.NotNull(quote);
        Assert.Equal(12.45m, quote.Price);
        Assert.Equal("EUR", quote.Currency);
    }

    [Fact]
    public async Task YahooFinance_GetQuoteAsync_ReturnsNullOnNotFound()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var service = new YahooFinanceMarketDataService(new HttpClient(handler));

        Assert.Null(await service.GetQuoteAsync("EDO0136"));
    }

    [Fact]
    public async Task NbpFxRateService_GetLatestRatesToPlnAsync_ParsesTableA()
    {
        const string payload = """
        [
          {
            "table": "A",
            "effectiveDate": "2026-12-22",
            "rates": [
              { "currency": "euro", "code": "EUR", "mid": 4.2815 },
              { "currency": "dolar amerykański", "code": "USD", "mid": 4.0512 }
            ]
          }
        ]
        """;

        var handler = new StubHttpMessageHandler(_ => JsonResponse(payload));
        var service = new NbpFxRateService(new HttpClient(handler));

        var rates = await service.GetLatestRatesToPlnAsync();

        Assert.Equal(1m, rates["PLN"]);
        Assert.Equal(4.2815m, rates["EUR"]);
        Assert.Equal(4.0512m, rates["USD"]);
    }

    [Fact]
    public async Task NbpFxRateService_GetRateToPlnAsync_ReturnsPlnWithoutNetworkAndHistoricalLastRate()
    {
        const string payload = """
        {
          "table": "A",
          "code": "EUR",
          "rates": [
            { "effectiveDate": "2025-06-12", "mid": 4.2600 },
            { "effectiveDate": "2025-06-13", "mid": 4.2750 }
          ]
        }
        """;

        var handler = new StubHttpMessageHandler(_ => JsonResponse(payload));
        var service = new NbpFxRateService(new HttpClient(handler));

        decimal? pln = await service.GetRateToPlnAsync("PLN", new DateOnly(2025, 6, 15));
        Assert.Equal(1m, pln);
        Assert.Empty(handler.RequestedUris);

        decimal? eur = await service.GetRateToPlnAsync("EUR", new DateOnly(2025, 6, 15));
        Assert.Equal(4.2750m, eur);
        Assert.Single(handler.RequestedUris);
        Assert.Contains("2025-06-05/2025-06-15", handler.RequestedUris[0].AbsoluteUri);
    }
}
