using Newtonsoft.Json.Linq;
using TradeDeskAPI.Models;

namespace TradeDeskAPI.Services
{
    public class PriceFetcher
    {
        private readonly HttpClient _http;
        private readonly ILogger<PriceFetcher> _logger;
        private const string Base = "https://query1.finance.yahoo.com";

        public PriceFetcher(HttpClient http, ILogger<PriceFetcher> logger)
        {
            _http   = http;
            _logger = logger;

            _http.DefaultRequestHeaders.Clear();
            _http.DefaultRequestHeaders.Add("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/120.0.0.0 Safari/537.36");
            _http.DefaultRequestHeaders.Add("Accept",
                "application/json,text/html,application/xhtml+xml,*/*");
            _http.DefaultRequestHeaders.Add("Accept-Language", "en-US,en;q=0.9");
        }

        // ── FETCH FULL PRICE HISTORY ─────────────────────────────
        public async Task<List<PriceBar>> FetchHistoryAsync(
            string yahooSymbol, int days = 365)
        {
            var result = new List<PriceBar>();
            try
            {
                var end   = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var start = DateTimeOffset.UtcNow.AddDays(-days).ToUnixTimeSeconds();
                var url   = $"{Base}/v8/finance/chart/{yahooSymbol}" +
                            $"?period1={start}&period2={end}&interval=1d&events=history";

                _logger.LogInformation("Fetching history: {Symbol}", yahooSymbol);

                var raw  = await _http.GetStringAsync(url);
                var json = JObject.Parse(raw);

                var chart = json["chart"]?["result"]?[0];
                if (chart == null) return result;

                var timestamps = chart["timestamp"]?.ToObject<long[]>();
                var quote      = chart["indicators"]?["quote"]?[0];
                if (timestamps == null || quote == null) return result;

                var opens   = quote["open"]?.ToObject<decimal?[]>();
                var highs   = quote["high"]?.ToObject<decimal?[]>();
                var lows    = quote["low"]?.ToObject<decimal?[]>();
                var closes  = quote["close"]?.ToObject<decimal?[]>();
                var volumes = quote["volume"]?.ToObject<long?[]>();

                var cleanSym = yahooSymbol.Replace(".NS","").Replace(".BO","");

                for (int i = 0; i < timestamps.Length; i++)
                {
                    if (closes?[i] == null) continue;
                    result.Add(new PriceBar
                    {
                        Symbol = cleanSym,
                        Date   = DateTimeOffset.FromUnixTimeSeconds(timestamps[i]).LocalDateTime,
                        Open   = opens?[i]   ?? 0,
                        High   = highs?[i]   ?? 0,
                        Low    = lows?[i]    ?? 0,
                        Close  = closes[i]   ?? 0,
                        Volume = volumes?[i] ?? 0
                    });
                }

                _logger.LogInformation("Fetched {Count} bars for {Symbol}",
                    result.Count, yahooSymbol);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching history for {Symbol}", yahooSymbol);
            }
            return result;
        }

        // ── FETCH LIVE PRICE ─────────────────────────────────────
        public async Task<decimal> FetchLivePriceAsync(string yahooSymbol)
        {
            try
            {
                var url  = $"{Base}/v8/finance/chart/{yahooSymbol}?interval=1m&range=1d";
                var raw  = await _http.GetStringAsync(url);
                var json = JObject.Parse(raw);
                var price = json["chart"]?["result"]?[0]?["meta"]?
                    ["regularMarketPrice"]?.Value<decimal>();
                return price ?? 0;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching live price for {Symbol}", yahooSymbol);
                return 0;
            }
        }

        // ── FETCH MULTIPLE LIVE PRICES ───────────────────────────
        public async Task<Dictionary<string, decimal>> FetchLivePricesAsync(
            List<string> yahooSymbols)
        {
            var prices = new Dictionary<string, decimal>();
            var tasks  = yahooSymbols.Select(async sym =>
            {
                await Task.Delay(200); // small delay to avoid rate limit
                var price = await FetchLivePriceAsync(sym);
                return (sym, price);
            });

            var results = await Task.WhenAll(tasks);
            foreach (var (sym, price) in results)
            {
                var clean = sym.Replace(".NS","").Replace(".BO","");
                prices[clean] = price;
            }
            return prices;
        }
    }
}
