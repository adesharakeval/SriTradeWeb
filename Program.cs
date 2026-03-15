using TradeDeskAPI.Data;
using TradeDeskAPI.Models;
using TradeDeskAPI.Services;

var builder = WebApplication.CreateBuilder(args);

// ── SERVICES ─────────────────────────────────────────────────
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddSingleton<DatabaseService>();
builder.Services.AddHttpClient<PriceFetcher>();
builder.Services.AddSingleton<SignalGenerator>();

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader());
});

// ── RAILWAY PORT HANDLING ────────────────────────────────────
// Railway injects PORT env variable dynamically
var port = Environment.GetEnvironmentVariable("PORT") ?? "8080";
builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

var app = builder.Build();

// ── MIDDLEWARE ORDER (critical) ───────────────────────────────
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "TradeDeskAPI v1");
        c.RoutePrefix = "swagger";
    });
}

app.UseCors();
app.UseDefaultFiles();   // serves wwwroot/index.html at /
app.UseStaticFiles();    // serves all files in wwwroot

// ── DATABASE INIT ─────────────────────────────────────────────
// Ensure data directory exists (Railway persistent volume)
var dbPath = builder.Configuration["TradeDeskSettings:DatabasePath"] ?? "tradedesk.db";
var dbDir  = Path.GetDirectoryName(dbPath);
if (!string.IsNullOrEmpty(dbDir) && !Directory.Exists(dbDir))
    Directory.CreateDirectory(dbDir);

var db = app.Services.GetRequiredService<DatabaseService>();
await db.InitialiseAsync();

// Seed your 9 stocks
var stocks = new List<Stock>
{
    new(){Symbol="IOC",       YahooSymbol="IOC.NS",        Sector="Energy",         Name="Indian Oil Corp"},
    new(){Symbol="TATASTEEL", YahooSymbol="TATASTEEL.NS",  Sector="Metals",         Name="Tata Steel"},
    new(){Symbol="BSE",       YahooSymbol="BSE.NS",        Sector="Financial Svcs", Name="BSE Ltd"},
    new(){Symbol="JIOFIN",    YahooSymbol="JIOFIN.NS",     Sector="Financial Svcs", Name="Jio Financial"},
    new(){Symbol="ETERNAL",   YahooSymbol="ETERNAL.NS",    Sector="IT",             Name="Eternal Ltd"},
    new(){Symbol="LTF",       YahooSymbol="LTF.NS",        Sector="Financial Svcs", Name="LT Finance"},
    new(){Symbol="MCX",       YahooSymbol="MCX.NS",        Sector="Financial Svcs", Name="MCX India"},
    new(){Symbol="SILVERI",   YahooSymbol="SILVERIETF.NS", Sector="ETF",            Name="Silver ETF"},
    new(){Symbol="GOLDI",     YahooSymbol="GOLDBEES.NS",   Sector="ETF",            Name="Gold ETF"},
};
foreach (var s in stocks) await db.UpsertStockAsync(s);

// ════════════════════════════════════════════════════════════
// ENDPOINTS
// ════════════════════════════════════════════════════════════

// Health
app.MapGet("/api/health", () =>
    new { status = "ok", time = DateTime.Now, version = "1.0" });

// Stocks
app.MapGet("/api/stocks", async (DatabaseService d) =>
    Results.Ok(await d.GetStocksAsync()));

// Single live price
app.MapGet("/api/prices/{symbol}", async (
    string symbol, PriceFetcher fetcher, DatabaseService d) =>
{
    var all   = await d.GetStocksAsync();
    var stock = all.FirstOrDefault(s => s.Symbol == symbol.ToUpper());
    if (stock == null) return Results.NotFound($"{symbol} not found");
    var price = await fetcher.FetchLivePriceAsync(stock.YahooSymbol);
    return Results.Ok(new { symbol = symbol.ToUpper(), price, time = DateTime.Now });
});

// All live prices
app.MapGet("/api/prices", async (PriceFetcher fetcher, DatabaseService d) =>
{
    var all     = (await d.GetStocksAsync()).ToList();
    var symbols = all.Select(s => s.YahooSymbol)
                     .Where(y => !string.IsNullOrEmpty(y)).ToList();
    var prices  = await fetcher.FetchLivePricesAsync(symbols);
    return Results.Ok(new { prices, count = prices.Count, time = DateTime.Now });
});

// Download history for one stock
app.MapGet("/api/history/{symbol}", async (
    string symbol, PriceFetcher fetcher, DatabaseService d, int days = 365) =>
{
    var all   = await d.GetStocksAsync();
    var stock = all.FirstOrDefault(s => s.Symbol == symbol.ToUpper());
    if (stock == null) return Results.NotFound($"{symbol} not found");

    var bars = await fetcher.FetchHistoryAsync(stock.YahooSymbol, days);
    if (bars.Count == 0) return Results.Problem($"No data returned for {symbol}");

    await d.SavePricesAsync(bars);
    return Results.Ok(new {
        symbol  = symbol.ToUpper(),
        bars    = bars.Count,
        from    = bars[0].Date.ToString("yyyy-MM-dd"),
        to      = bars[^1].Date.ToString("yyyy-MM-dd"),
        latest  = bars[^1].Close
    });
});

// Download history for ALL stocks at once
app.MapGet("/api/history", async (PriceFetcher fetcher, DatabaseService d) =>
{
    var all     = (await d.GetStocksAsync()).ToList();
    var results = new List<object>();

    foreach (var stock in all)
    {
        var bars = await fetcher.FetchHistoryAsync(stock.YahooSymbol, 365);
        if (bars.Count > 0)
        {
            await d.SavePricesAsync(bars);
            results.Add(new {
                symbol = stock.Symbol,
                bars   = bars.Count,
                latest = bars[^1].Close
            });
        }
        await Task.Delay(300); // avoid rate limit
    }

    return Results.Ok(new {
        message = "History downloaded for all stocks",
        count   = results.Count,
        stocks  = results
    });
});

// Indicators
app.MapGet("/api/indicators/{symbol}", async (
    string symbol, DatabaseService d) =>
{
    var bars = await d.GetPriceHistoryAsync(symbol.ToUpper());
    if (bars.Count < 50)
        return Results.Problem($"Not enough data. Call /api/history/{symbol} first.");

    var snap = IndicatorCalculator.Compute(bars);
    return Results.Ok(new {
        symbol    = symbol.ToUpper(),
        date      = DateTime.Today,
        close     = snap.CurrentClose,
        ma20      = Math.Round(snap.MA20,     2),
        ma50      = Math.Round(snap.MA50,     2),
        ema9      = Math.Round(snap.EMA9,     2),
        bbUpper   = Math.Round(snap.BBUpper,  2),
        bbMiddle  = Math.Round(snap.BBMiddle, 2),
        bbLower   = Math.Round(snap.BBLower,  2),
        bbSqueeze = snap.BBSqueeze,
        rsi14     = Math.Round(snap.RSI,      2),
        ama       = Math.Round(snap.AMA,      2),
        amaRising = snap.AMARising,
        atr       = Math.Round(snap.ATR,      2)
    });
});

// P&F
app.MapGet("/api/pnf/{symbol}", async (
    string symbol, DatabaseService d) =>
{
    var bars = await d.GetPriceHistoryAsync(symbol.ToUpper());
    if (bars.Count < 50)
        return Results.Problem($"Not enough data for {symbol}.");

    var pnf = new PnFEngine().Calculate(bars);
    return Results.Ok(new {
        symbol            = symbol.ToUpper(),
        currentColumn     = pnf.CurrentColumn.ToString(),
        signalType        = pnf.SignalType,
        isNewSignal       = pnf.IsNewSignal,
        newXColumn        = pnf.NewXColumn,
        doubleTopBreakout = pnf.DoubleTopBreakout,
        tripleTopBreakout = pnf.TripleTopBreakout,
        bullishCatapult   = pnf.BullishCatapult,
        newOColumn        = pnf.NewOColumn,
        doubleBottomSell  = pnf.DoubleBottomSell,
        totalColumns      = pnf.Columns.Count
    });
});

// Signal for one stock
app.MapGet("/api/signal/{symbol}", async (
    string symbol, DatabaseService d) =>
{
    var bars = await d.GetPriceHistoryAsync(symbol.ToUpper());
    if (bars.Count < 50)
        return Results.Problem($"Not enough data. Call /api/history/{symbol} first.");

    var positions = await d.GetOpenPositionsAsync();
    var position  = positions.FirstOrDefault(p => p.Symbol == symbol.ToUpper());
    var signal    = SignalGenerator.Generate(symbol.ToUpper(), bars, position);
    await d.SaveSignalAsync(signal);
    return Results.Ok(signal);
});

// Signals for ALL stocks
app.MapGet("/api/signals", async (DatabaseService d) =>
{
    var allStocks = await d.GetStocksAsync();
    var positions = await d.GetOpenPositionsAsync();
    var results   = new List<SignalResult>();

    foreach (var stock in allStocks)
    {
        var bars = await d.GetPriceHistoryAsync(stock.Symbol);
        if (bars.Count < 50) continue;

        var pos    = positions.FirstOrDefault(p => p.Symbol == stock.Symbol);
        var signal = SignalGenerator.Generate(stock.Symbol, bars, pos);
        results.Add(signal);
        await d.SaveSignalAsync(signal);
    }

    return Results.Ok(new {
        date    = DateTime.Today,
        count   = results.Count,
        signals = results
    });
});

// Get all open positions
app.MapGet("/api/positions", async (DatabaseService d) =>
    Results.Ok(await d.GetOpenPositionsAsync()));

// Add new position — prevents duplicate open positions for same symbol
app.MapPost("/api/positions", async (Position p, DatabaseService d) =>
{
    // Check for existing open position with same symbol
    var existing = (await d.GetOpenPositionsAsync())
        .FirstOrDefault(x => x.Symbol == p.Symbol.ToUpper());

    if (existing != null)
        return Results.Conflict(new {
            error   = $"{p.Symbol} already has an open position (Id: {existing.Id})",
            tip     = $"Close it first via PUT /api/positions/{existing.Id}/close",
            existingId = existing.Id
        });

    p.Symbol                 = p.Symbol.ToUpper().Trim();
    p.HardStop               = p.AveragePrice * 0.90m;
    p.TrailingStop           = p.AveragePrice * 0.90m;
    p.HighestCloseSinceEntry = p.AveragePrice;
    p.CurrentPrice           = p.AveragePrice;
    p.CurrentZone            = 1;
    p.Status                 = "OPEN";

    await d.SavePositionAsync(p);

    return Results.Created($"/api/positions/{p.Symbol}", new {
        message  = $"{p.Symbol} position saved",
        symbol   = p.Symbol,
        quantity = p.Quantity,
        avgPrice = p.AveragePrice,
        hardStop = p.HardStop,
        zone1Stop = Math.Round(p.AveragePrice * 0.90m, 2),
        zone2At   = Math.Round(p.AveragePrice * 1.05m, 2),
        zone3At   = Math.Round(p.AveragePrice * 1.10m, 2)
    });
});

// DELETE a position by ID — removes from database completely
app.MapDelete("/api/positions/{id}", async (int id, DatabaseService d) =>
{
    await d.DeletePositionAsync(id);
    return Results.Ok(new { message = $"Position {id} deleted", id });
});

// GET all positions including closed ones
app.MapGet("/api/positions/all", async (DatabaseService d) =>
    Results.Ok(await d.GetAllPositionsAsync()));

// Close a position (marks as CLOSED, keeps history)
app.MapPut("/api/positions/{id}/close", async (int id, DatabaseService d) =>
{
    await d.ClosePositionAsync(id);
    return Results.Ok(new { message = "Position closed", id });
});

// Update position prices (called every 3 min by scheduler)
app.MapPut("/api/positions/update-prices", async (
    PriceFetcher fetcher, DatabaseService d) =>
{
    var positions = (await d.GetOpenPositionsAsync()).ToList();
    var allStocks = (await d.GetStocksAsync()).ToList();
    var updated   = 0;

    foreach (var pos in positions)
    {
        var stock = allStocks.FirstOrDefault(
            s => s.Symbol == pos.Symbol);
        if (stock == null) continue;

        var livePrice = await fetcher.FetchLivePriceAsync(stock.YahooSymbol);
        if (livePrice <= 0) continue;

        var zone          = ZoneEngine.Evaluate(pos, livePrice);
        pos.CurrentPrice  = livePrice;
        pos.CurrentZone   = zone.Zone;
        pos.TrailingStop  = zone.TrailingStop;
        pos.HighestCloseSinceEntry = pos.HighestCloseSinceEntry;

        await d.SavePositionAsync(pos);
        await Task.Delay(200);
        updated++;
    }

    return Results.Ok(new {
        message = "Prices updated",
        updated,
        time    = DateTime.Now
    });
});

// Journal - get all
app.MapGet("/api/journal", async (DatabaseService d) =>
    Results.Ok(await d.GetJournalAsync()));

// Journal - add entry
app.MapPost("/api/journal", async (JournalEntry j, DatabaseService d) =>
{
    await d.SaveJournalAsync(j);
    return Results.Created("/api/journal", new { message = "Journal entry saved" });
});

// Watchlist
app.MapGet("/api/watchlist", async (DatabaseService d) =>
    Results.Ok(await d.GetWatchlistAsync()));

app.MapPost("/api/watchlist/{symbol}", async (string symbol, DatabaseService d) =>
{
    await d.AddToWatchlistAsync(symbol);
    return Results.Ok(new { message = symbol + " added to watchlist" });
});

// Dashboard — single call returns everything
app.MapGet("/api/dashboard", async (DatabaseService d, PriceFetcher fetcher) =>
{
    var positions  = (await d.GetOpenPositionsAsync()).ToList();
    var signals    = (await d.GetTodaySignalsAsync()).ToList();
    var allStocks  = (await d.GetStocksAsync()).ToList();

    // ── AUTO-FETCH LIVE PRICES FOR ALL OPEN POSITIONS ────────────
    // Runs every time dashboard is called — keeps CMP up to date
    if (positions.Count > 0)
    {
        var fetchTasks = positions.Select(async pos =>
        {
            var stock = allStocks.FirstOrDefault(s => s.Symbol == pos.Symbol);
            if (stock == null || string.IsNullOrEmpty(stock.YahooSymbol))
                return;

            var livePrice = await fetcher.FetchLivePriceAsync(stock.YahooSymbol);
            if (livePrice <= 0) return;

            // Update highest close for trailing stop
            if (livePrice > pos.HighestCloseSinceEntry)
                pos.HighestCloseSinceEntry = livePrice;

            // Recalculate zone
            var zone = ZoneEngine.Evaluate(pos, livePrice);
            pos.CurrentPrice  = livePrice;
            pos.CurrentZone   = zone.Zone;
            pos.TrailingStop  = zone.TrailingStop;

            // Save updated price + zone back to DB
            await d.SavePositionAsync(pos);
            await Task.Delay(150); // gentle rate limiting
        });

        await Task.WhenAll(fetchTasks);

        // Reload positions from DB after price update
        positions = (await d.GetOpenPositionsAsync()).ToList();
    }

    // ── CALCULATE TOTALS ─────────────────────────────────────────
    decimal invested = 0, value = 0;
    foreach (var p in positions)
    {
        invested += p.AveragePrice * p.Quantity;
        // Use live price if available, otherwise fall back to avg price
        var cmp = p.CurrentPrice > 0 ? p.CurrentPrice : p.AveragePrice;
        value   += cmp * p.Quantity;
    }

    // ── ENRICH POSITIONS ─────────────────────────────────────────
    var enriched = positions.Select(p => {
        var cmp    = p.CurrentPrice > 0 ? p.CurrentPrice : p.AveragePrice;
        var pnl    = (cmp - p.AveragePrice) * p.Quantity;
        var pnlPct = p.AveragePrice > 0
            ? (cmp - p.AveragePrice) / p.AveragePrice * 100 : 0;

        return new {
            p.Id, p.Symbol, p.Sector, p.Quantity,
            p.AveragePrice,
            currentPrice           = Math.Round(cmp, 2),
            entryDate              = p.EntryDate.ToString("yyyy-MM-dd"),
            p.HighestCloseSinceEntry, p.CurrentZone,
            p.TrailingStop, p.HardStop, p.Status,
            p.PnFColumn, p.ConfidenceScore,
            pnl                    = Math.Round(pnl, 2),
            pnlPercent             = Math.Round(pnlPct, 2),
            holdingDays            = p.HoldingDays,
            todayEvent             = GetTodayEvent(p)
        };
    }).ToList();

    return Results.Ok(new {
        summary = new {
            totalInvested  = Math.Round(invested, 2),
            totalValue     = Math.Round(value, 2),
            totalPnL       = Math.Round(value - invested, 2),
            pnlPercent     = invested > 0
                ? Math.Round((value - invested) / invested * 100, 2) : 0,
            openPositions  = positions.Count,
            exitSignals    = signals.Count(s => s.Signal == "EXIT"),
            buySignals     = signals.Count(s => s.Signal == "BUY"),
            trailUpdates   = enriched.Count(p => p.todayEvent == "trail"),
            zoneUpgrades   = enriched.Count(p => p.todayEvent == "zone")
        },
        positions = enriched,
        signals,
        lastUpdated = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
    });
});

// Helper — determines what happened to a position today
static string GetTodayEvent(Position p)
{
    var pct = p.AveragePrice > 0
        ? (p.CurrentPrice - p.AveragePrice) / p.AveragePrice * 100 : 0;

    if (pct <= -10 || (p.CurrentZone >= 3 && p.CurrentPrice <= p.TrailingStop))
        return "stop";
    if (pct <= -7 && pct > -10)
        return "warn";
    if (p.CurrentZone == 2 && pct >= 10)
        return "zone";
    if (p.CurrentZone >= 3 && p.CurrentPrice >= p.HighestCloseSinceEntry * 0.999m)
        return "trail";
    return "none";
}

// ════════════════════════════════════════════════════════════
// NEW ENDPOINT 1 — ADD ANY STOCK
// POST /api/stocks/add/{symbol}
// Adds stock to DB, downloads 365 days history automatically
// Example: POST /api/stocks/add/HDFCBANK
// Optional query param: exchange=BSE (default NSE)
// ════════════════════════════════════════════════════════════
app.MapPost("/api/stocks/add/{symbol}", async (
    string symbol,
    string? exchange,
    string? name,
    string? sector,
    PriceFetcher fetcher,
    DatabaseService d) =>
{
    symbol = symbol.ToUpper().Trim();

    // Determine Yahoo Finance suffix
    var exch        = (exchange ?? "NSE").ToUpper();
    var suffix      = exch == "BSE" ? ".BO" : ".NS";
    var yahooSymbol = symbol + suffix;

    // Save stock to DB
    var stock = new Stock
    {
        Symbol      = symbol,
        Name        = name   ?? symbol,
        Sector      = sector ?? "Unknown",
        Exchange    = exch,
        YahooSymbol = yahooSymbol,
        IsActive    = true
    };
    await d.UpsertStockAsync(stock);

    // Auto-download 365 days history
    var bars = await fetcher.FetchHistoryAsync(yahooSymbol, 365);

    if (bars.Count == 0)
    {
        return Results.Ok(new {
            success      = false,
            symbol,
            yahooSymbol,
            message      = $"Stock saved but no price data found. " +
                           $"Check symbol spelling. Try exchange=BSE if NSE fails.",
            stockSaved   = true,
            barsDownloaded = 0
        });
    }

    await d.SavePricesAsync(bars);

    return Results.Ok(new {
        success        = true,
        symbol,
        yahooSymbol,
        exchange       = exch,
        name           = stock.Name,
        sector         = stock.Sector,
        barsDownloaded = bars.Count,
        from           = bars[0].Date.ToString("yyyy-MM-dd"),
        to             = bars[^1].Date.ToString("yyyy-MM-dd"),
        latestClose    = bars[^1].Close,
        message        = $"✅ {symbol} added and {bars.Count} days of history downloaded. " +
                         $"Now call /api/analyse/{symbol} for full analysis."
    });
});

// ════════════════════════════════════════════════════════════
// NEW ENDPOINT 2 — FULL STOCK ANALYSIS
// GET /api/analyse/{symbol}
// Returns everything: price, indicators, P&F, signal,
// confidence breakdown, entry recommendation
// Works for ANY stock — portfolio or watchlist
// ════════════════════════════════════════════════════════════
app.MapGet("/api/analyse/{symbol}", async (
    string symbol,
    DatabaseService d) =>
{
    symbol = symbol.ToUpper().Trim();

    var bars = await d.GetPriceHistoryAsync(symbol);

    if (bars.Count == 0)
        return Results.NotFound(new {
            symbol,
            error   = "No price history found.",
            fix     = $"First call: POST /api/stocks/add/{symbol}"
        });

    if (bars.Count < 50)
        return Results.Problem(
            $"Only {bars.Count} bars found for {symbol}. " +
            $"Need at least 50. Call POST /api/stocks/add/{symbol} again.");

    // ── INDICATORS ───────────────────────────────────────────
    var snap = IndicatorCalculator.Compute(bars);

    // ── P&F ──────────────────────────────────────────────────
    var pnf = new PnFEngine().Calculate(bars);

    // ── CONFIDENCE SCORE ─────────────────────────────────────
    var (score, level, posSize, details) =
        SignalGenerator.ScoreConfidence(snap);

    // ── SIGNAL ───────────────────────────────────────────────
    var positions = await d.GetOpenPositionsAsync();
    var position  = positions.FirstOrDefault(p => p.Symbol == symbol);
    var signal    = SignalGenerator.Generate(symbol, bars, position);

    // ── PRICE LEVELS ─────────────────────────────────────────
    var latestBar  = bars[^1];
    var price      = snap.CurrentClose;
    var hardStop   = price * 0.90m;
    var be5pct     = price * 1.05m;
    var target10   = price * 1.10m;
    var target20   = price * 1.20m;

    // ── REWARD RISK ──────────────────────────────────────────
    var risk       = price - hardStop;
    var reward     = target10 - price;
    var rr         = risk > 0 ? Math.Round(reward / risk, 2) : 0;

    // ── TREND ASSESSMENT ─────────────────────────────────────
    var trend =
        price > snap.MA50 && price > snap.MA20 && snap.AMARising ? "STRONG UPTREND" :
        price > snap.MA50 && price > snap.MA20                   ? "UPTREND" :
        price > snap.MA50                                        ? "ABOVE MA50 — WEAK" :
        price < snap.MA50 && price < snap.MA20                   ? "DOWNTREND" :
                                                                   "SIDEWAYS / MIXED";

    // ── ENTRY RECOMMENDATION ─────────────────────────────────
    bool pfBullish = pnf.NewXColumn || pnf.DoubleTopBreakout ||
                     pnf.TripleTopBreakout || pnf.BullishCatapult;

    var recommendation =
        pfBullish && score >= 4 ? "STRONG BUY — Enter full position" :
        pfBullish && score == 3 ? "BUY — Enter half position" :
        pfBullish && score <= 2 ? "WAIT — P&F signal but confidence low" :
        !pfBullish && score >= 4 ? "WATCH — Good indicators, wait for P&F signal" :
        pnf.NewOColumn || pnf.DoubleBottomSell ? "AVOID — P&F bearish signal" :
                                                  "NEUTRAL — No clear signal";

    return Results.Ok(new {

        // ── BASIC INFO ───────────────────────────────────────
        symbol,
        analysedAt  = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
        dataFrom    = bars[0].Date.ToString("yyyy-MM-dd"),
        totalBars   = bars.Count,
        inPortfolio = position != null,

        // ── PRICE ────────────────────────────────────────────
        price = new {
            current     = Math.Round(price,      2),
            high52W     = Math.Round(bars.TakeLast(252).Max(b => b.High), 2),
            low52W      = Math.Round(bars.TakeLast(252).Min(b => b.Low),  2),
            prevClose   = Math.Round(snap.PreviousClose,   2),
            changeToday = Math.Round(price - snap.PreviousClose, 2),
            changePct   = snap.PreviousClose > 0
                ? Math.Round((price - snap.PreviousClose)
                    / snap.PreviousClose * 100, 2) : 0
        },

        // ── TREND ────────────────────────────────────────────
        trend,

        // ── INDICATORS ───────────────────────────────────────
        indicators = new {
            ma20        = Math.Round(snap.MA20,     2),
            ma50        = Math.Round(snap.MA50,     2),
            ema9        = Math.Round(snap.EMA9,     2),
            bbUpper     = Math.Round(snap.BBUpper,  2),
            bbMiddle    = Math.Round(snap.BBMiddle, 2),
            bbLower     = Math.Round(snap.BBLower,  2),
            bbSqueeze   = snap.BBSqueeze,
            rsi14       = Math.Round(snap.RSI,      2),
            rsiStatus   = snap.RSI > 70 ? "OVERBOUGHT" :
                          snap.RSI < 30 ? "OVERSOLD"   :
                          snap.RSI >= 45 && snap.RSI <= 65 ? "HEALTHY" : "NEUTRAL",
            ama         = Math.Round(snap.AMA, 2),
            amaRising   = snap.AMARising,
            atr         = Math.Round(snap.ATR, 2),
            priceVsMA20 = price > snap.MA20 ? "ABOVE" : "BELOW",
            priceVsMA50 = price > snap.MA50 ? "ABOVE" : "BELOW",
            priceVsEMA9 = price > snap.EMA9 ? "ABOVE" : "BELOW"
        },

        // ── POINT & FIGURE ───────────────────────────────────
        pnf = new {
            currentColumn     = pnf.CurrentColumn.ToString(),
            signalType        = pnf.SignalType,
            isNewSignal       = pnf.IsNewSignal,
            newXColumn        = pnf.NewXColumn,
            doubleTopBreakout = pnf.DoubleTopBreakout,
            tripleTopBreakout = pnf.TripleTopBreakout,
            bullishCatapult   = pnf.BullishCatapult,
            newOColumn        = pnf.NewOColumn,
            doubleBottomSell  = pnf.DoubleBottomSell,
            totalColumns      = pnf.Columns.Count,
            isBullish         = pfBullish,
            isBearish         = pnf.NewOColumn || pnf.DoubleBottomSell
        },

        // ── CONFIDENCE SCORE ─────────────────────────────────
        confidence = new {
            score,
            level,
            positionSize = posSize,
            breakdown    = details   // ["BB ✅ Squeeze breakout", "RSI ✅ 58 healthy", ...]
        },

        // ── SIGNAL ───────────────────────────────────────────
        signal = new {
            action    = signal.Signal,
            reason    = signal.Reason,
            zone      = signal.Zone,
            stopStatus= signal.StopStatus
        },

        // ── PRICE LEVELS ─────────────────────────────────────
        levels = new {
            currentPrice  = Math.Round(price,    2),
            hardStop10pct = Math.Round(hardStop,  2),
            breakEven5pct = Math.Round(be5pct,    2),
            target10pct   = Math.Round(target10,  2),
            target20pct   = Math.Round(target20,  2),
            rewardRisk    = rr,
            rrInterpret   = rr >= 2 ? "GOOD — reward ≥ 2x risk" :
                            rr >= 1 ? "ACCEPTABLE — reward ≥ 1x risk" :
                                      "POOR — risk exceeds reward"
        },

        // ── FINAL RECOMMENDATION ─────────────────────────────
        recommendation,
        summary = $"{symbol} @ ₹{price:F2} | P&F: {pnf.CurrentColumn} " +
                  $"| RSI: {snap.RSI:F1} | Conf: {score}/5 | {recommendation}"
    });
});


// ════════════════════════════════════════════════════════════
// SCREENER ENDPOINT
// GET /api/screener
// Scans ALL stocks in DB with P&F + confidence scoring
// Returns traffic light: GREEN (BUY) / YELLOW (WATCH) / RED (AVOID)
// ════════════════════════════════════════════════════════════
app.MapGet("/api/screener", async (DatabaseService d) =>
{
    var stocks    = (await d.GetStocksAsync()).ToList();
    var positions = (await d.GetOpenPositionsAsync()).ToList();
    var results   = new List<object>();

    foreach (var stock in stocks)
    {
        var bars = await d.GetPriceHistoryAsync(stock.Symbol);
        if (bars.Count < 50)
        {
            results.Add(new {
                symbol      = stock.Symbol,
                name        = stock.Name,
                sector      = stock.Sector,
                light       = "GREY",
                rating      = "NO DATA",
                reason      = $"Only {bars.Count} bars. Call /api/history/{stock.Symbol} first.",
                score       = 0,
                pnfColumn   = "—",
                pnfSignal   = "—",
                rsi         = 0m,
                trend       = "—",
                cmp         = 0m,
                inPortfolio = positions.Any(p => p.Symbol == stock.Symbol),
                canBuy      = false
            });
            continue;
        }

        // ── INDICATORS ──────────────────────────────────────────
        var snap = IndicatorCalculator.Compute(bars);
        var pnf  = new PnFEngine().Calculate(bars);
        var (score, level, posSize, details) = SignalGenerator.ScoreConfidence(snap);

        // ── P&F SIGNAL CLASSIFICATION ───────────────────────────
        bool pfBullish = pnf.NewXColumn || pnf.DoubleTopBreakout ||
                         pnf.TripleTopBreakout || pnf.BullishCatapult;
        bool pfBearish = pnf.NewOColumn || pnf.DoubleBottomSell;

        // ── TREND ───────────────────────────────────────────────
        var price = snap.CurrentClose;
        var trend =
            price > snap.MA50 && price > snap.MA20 && snap.AMARising ? "STRONG UP" :
            price > snap.MA50 && price > snap.MA20                   ? "UP"        :
            price > snap.MA50                                        ? "WEAK UP"   :
            price < snap.MA50 && price < snap.MA20                   ? "DOWN"      : "SIDEWAYS";

        // ── TRAFFIC LIGHT LOGIC ─────────────────────────────────
        // 🟢 GREEN  = P&F bullish signal + conf >= 3 → GOOD TO BUY
        // 🟡 YELLOW = P&F X column but conf < 3, OR neutral → WATCH
        // 🔴 RED    = P&F O column / bearish signal   → AVOID
        string light, rating, reason;

        if (pfBullish && score >= 4)
        {
            light  = "GREEN";
            rating = "STRONG BUY";
            reason = $"P&F {pnf.SignalType} + Conf {score}/5 ({level}). {trend} trend.";
        }
        else if (pfBullish && score == 3)
        {
            light  = "GREEN";
            rating = "BUY";
            reason = $"P&F {pnf.SignalType} + Conf {score}/5. Consider half position.";
        }
        else if (pfBullish && score <= 2)
        {
            light  = "YELLOW";
            rating = "WATCH";
            reason = $"P&F bullish ({pnf.SignalType}) but confidence low ({score}/5). Wait for more confirmation.";
        }
        else if (!pfBullish && !pfBearish && score >= 3)
        {
            light  = "YELLOW";
            rating = "WATCH";
            reason = $"Good indicators (conf {score}/5) but no P&F signal yet. X column: {pnf.CurrentColumn}. Wait.";
        }
        else if (pfBearish)
        {
            light  = "RED";
            rating = "AVOID";
            reason = $"P&F bearish: {pnf.SignalType}. O column active. Do not enter.";
        }
        else
        {
            light  = "RED";
            rating = "AVOID";
            reason = $"P&F O column. Conf {score}/5. Trend: {trend}. Not ready.";
        }

        // Already in portfolio = show as HOLDING, not BUY
        bool inPort = positions.Any(p => p.Symbol == stock.Symbol);
        if (inPort)
        {
            rating = "HOLDING";
            reason = "Already in your portfolio. " + reason;
        }

        results.Add(new {
            symbol      = stock.Symbol,
            name        = stock.Name,
            sector      = stock.Sector,
            light,
            rating,
            reason,
            score,
            confidenceLevel = level,
            pnfColumn   = pnf.CurrentColumn.ToString(),
            pnfSignal   = pnf.SignalType,
            isBullish   = pfBullish,
            isBearish   = pfBearish,
            rsi         = Math.Round(snap.RSI, 1),
            rsiStatus   = snap.RSI > 70 ? "OVERBOUGHT" : snap.RSI < 30 ? "OVERSOLD" :
                          snap.RSI >= 45 && snap.RSI <= 65 ? "HEALTHY" : "NEUTRAL",
            ma20        = Math.Round(snap.MA20, 2),
            ma50        = Math.Round(snap.MA50, 2),
            ema9        = Math.Round(snap.EMA9, 2),
            bbSqueeze   = snap.BBSqueeze,
            amaRising   = snap.AMARising,
            trend,
            cmp         = Math.Round(price, 2),
            inPortfolio = inPort,
            canBuy      = pfBullish && score >= 3 && !inPort
        });
    }

    // Sort: GREEN first, then YELLOW, then RED, then GREY
    var order = new[] { "GREEN", "YELLOW", "RED", "GREY" };
    var sorted = results
        .OrderBy(r => Array.IndexOf(order, ((dynamic)r).light))
        .ThenByDescending(r => ((dynamic)r).score)
        .ToList();

    var greenCount  = sorted.Count(r => ((dynamic)r).light == "GREEN");
    var yellowCount = sorted.Count(r => ((dynamic)r).light == "YELLOW");
    var redCount    = sorted.Count(r => ((dynamic)r).light == "RED");

    return Results.Ok(new {
        scannedAt   = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
        totalScanned= sorted.Count,
        greenCount,
        yellowCount,
        redCount,
        summary     = $"{greenCount} BUY · {yellowCount} WATCH · {redCount} AVOID",
        stocks      = sorted
    });
});

// ════════════════════════════════════════════════════════════
// BACKTEST ENDPOINT
// GET /api/backtest/{symbol}?days=180
// GET /api/backtest?days=180   ← all stocks
// Simulates entry/exit using P&F + Zone strategy
// ════════════════════════════════════════════════════════════

app.MapGet("/api/backtest/{symbol}", async (
    string symbol, int days, DatabaseService d) =>
{
    symbol = symbol.ToUpper().Trim();
    if (days <= 0) days = 180;

    try
    {
        var bars = await d.GetPriceHistoryAsync(symbol, days + 60);
        if (bars.Count < 60)
            return Results.Ok(new {
                symbol, error = $"Not enough data ({bars.Count} bars). Call /api/history/{symbol} first.",
                totalTrades = 0, grade = "N/A"
            });

        var result = RunBacktest(symbol, bars, days);
        return Results.Ok(result);
    }
    catch (Exception ex)
    {
        return Results.Ok(new {
            symbol, error = ex.Message,
            totalTrades = 0, grade = "N/A"
        });
    }
});

app.MapGet("/api/backtest", async (int days, DatabaseService d) =>
{
    if (days <= 0) days = 180;
    var stocks  = (await d.GetStocksAsync()).ToList();
    var results = new List<object>();

    foreach (var stock in stocks)
    {
        try
        {
            var bars = await d.GetPriceHistoryAsync(stock.Symbol, days + 60);
            if (bars.Count < 60) continue;
            results.Add(RunBacktest(stock.Symbol, bars, days));
        }
        catch { /* skip bad stock */ }
    }

    var sorted = results
        .OrderByDescending(r => ((dynamic)r).grade)
        .ThenByDescending(r => (double)((dynamic)r).expectancy)
        .ToList();

    return Results.Ok(new {
        days,
        totalStocks = sorted.Count,
        results     = sorted
    });
});

// ── BACKTEST HELPER ──────────────────────────────────────────
static object RunBacktest(string symbol, List<PriceBar> allBars, int days)
{
    // Only use the last `days` bars for the backtest window
    var cutoff = DateTime.Today.AddDays(-days);
    var bars   = allBars.Where(b => b.Date >= cutoff).ToList();
    if (bars.Count < 20)
        return new { symbol, error = "Not enough bars in window", totalTrades = 0, grade = "N/A" };

    var trades     = new List<object>();
    int i          = 50; // need at least 50 bars of history before first signal
    bool inTrade   = false;
    decimal entry  = 0, highest = 0, hardStop = 0, trailStop = 0;
    int zone       = 0, entryIdx = 0;

    while (i < bars.Count)
    {
        var slice = allBars.Take(allBars.IndexOf(bars[i]) + 1).ToList();
        if (slice.Count < 50) { i++; continue; }

        if (!inTrade)
        {
            // Check for entry signal
            var snap      = IndicatorCalculator.Compute(slice);
            var pnf       = new PnFEngine().Calculate(slice);
            var (score, _, _, _) = SignalGenerator.ScoreConfidence(snap);

            bool pfBullish = pnf.NewXColumn || pnf.DoubleTopBreakout ||
                             pnf.TripleTopBreakout || pnf.BullishCatapult;

            if (pfBullish && score >= 3)
            {
                inTrade   = true;
                entry     = bars[i].Close;
                highest   = entry;
                hardStop  = entry * 0.90m;
                trailStop = hardStop;
                zone      = 1;
                entryIdx  = i;
            }
            i++;
        }
        else
        {
            var price = bars[i].Close;
            if (price > highest) highest = price;

            // Zone upgrades
            var pctFromEntry = (price - entry) / entry * 100m;
            if (pctFromEntry >= 10m)
            {
                zone      = 3;
                trailStop = highest * 0.93m;  // trail 7% from highest
            }
            else if (pctFromEntry >= 5m)
            {
                zone      = 2;
                trailStop = entry; // breakeven
            }

            // Exit conditions
            bool hardHit  = price <= hardStop;
            bool trailHit = zone >= 2 && price <= trailStop;
            bool maxHold  = (i - entryIdx) >= 90;

            if (hardHit || trailHit || maxHold)
            {
                decimal exitPrice = price;
                decimal pnlPct    = (exitPrice - entry) / entry * 100m;
                string  exitWhy   = hardHit  ? "Hard Stop"  :
                                    trailHit ? "Trail Stop" : "Max Hold (90d)";

                trades.Add(new {
                    entryDate  = bars[entryIdx].Date.ToString("yyyy-MM-dd"),
                    exitDate   = bars[i].Date.ToString("yyyy-MM-dd"),
                    entryPrice = Math.Round(entry,     2),
                    exitPrice  = Math.Round(exitPrice, 2),
                    pnlPct     = Math.Round(pnlPct,    2),
                    holdDays   = i - entryIdx,
                    exitReason = exitWhy,
                    zone
                });

                inTrade = false;
                i++;
                // Skip 3 bars cooldown after exit
                i = Math.Min(i + 3, bars.Count);
            }
            else
            {
                i++;
            }
        }
    }

    if (!trades.Any())
        return new { symbol, totalTrades = 0, grade = "N/A",
                     message = "No trades triggered in this window" };

    var tradeList = trades.Cast<dynamic>().ToList();
    int  wins     = tradeList.Count(t => (decimal)t.pnlPct > 0);
    int  losses   = tradeList.Count(t => (decimal)t.pnlPct <= 0);
    double winRate   = (double)wins / tradeList.Count * 100;
    double avgWin    = wins  > 0 ? (double)tradeList.Where(t => (decimal)t.pnlPct > 0).Average(t => (decimal)t.pnlPct) : 0;
    double avgLoss   = losses > 0 ? (double)tradeList.Where(t => (decimal)t.pnlPct <= 0).Average(t => (decimal)t.pnlPct) : 0;
    double expectancy = (winRate / 100 * avgWin) + ((1 - winRate / 100) * avgLoss);
    double stopHitRate = (double)tradeList.Count(t => ((string)t.exitReason).Contains("Stop")) / tradeList.Count * 100;
    double t1HitRate   = (double)tradeList.Count(t => (decimal)t.pnlPct >= 10) / tradeList.Count * 100;
    double t2HitRate   = (double)tradeList.Count(t => (decimal)t.pnlPct >= 20) / tradeList.Count * 100;
    double t3HitRate   = (double)tradeList.Count(t => (decimal)t.pnlPct >= 30) / tradeList.Count * 100;

    string grade   =
        expectancy >= 3  && winRate >= 55 ? "A" :
        expectancy >= 1  && winRate >= 45 ? "B" :
        expectancy >= 0                   ? "C" : "D";

    string verdict =
        grade == "A" ? "Excellent — strong edge, trade full size" :
        grade == "B" ? "Good — decent edge, trade half size" :
        grade == "C" ? "Marginal — weak edge, paper trade only" :
                       "Poor — no edge, avoid this stock";

    return new {
        symbol,
        days,
        totalTrades  = tradeList.Count,
        wins,
        losses,
        winRate      = Math.Round(winRate,    1),
        avgWinPct    = Math.Round(avgWin,     2),
        avgLossPct   = Math.Round(avgLoss,    2),
        expectancy   = Math.Round(expectancy, 2),
        stopHitRate  = Math.Round(stopHitRate,1),
        t1HitRate    = Math.Round(t1HitRate,  1),
        t2HitRate    = Math.Round(t2HitRate,  1),
        t3HitRate    = Math.Round(t3HitRate,  1),
        grade,
        verdict,
        trades       = tradeList
    };
}


// ════════════════════════════════════════════════════════════
// GET /api/reports  — full portfolio analytics
// ════════════════════════════════════════════════════════════
app.MapGet("/api/reports", async (DatabaseService d) =>
{
    var allPos  = (await d.GetAllPositionsAsync()).ToList();
    var journal = (await d.GetJournalAsync()).ToList();
    var open    = allPos.Where(p => p.Status == "OPEN").ToList();

    // ── Portfolio ────────────────────────────────────────────
    decimal totalInvested = open.Sum(p => p.AveragePrice * p.Quantity);
    decimal totalValue    = open.Sum(p =>
        (p.CurrentPrice > 0 ? p.CurrentPrice : p.AveragePrice) * p.Quantity);
    decimal unrealPnL     = totalValue - totalInvested;

    // ── Trade stats ──────────────────────────────────────────
    decimal realPnL   = journal.Sum(j => j.PnL);
    var wins          = journal.Where(j => j.PnL > 0).ToList();
    var losses        = journal.Where(j => j.PnL <= 0).ToList();
    double winRate    = journal.Any()
        ? Math.Round((double)wins.Count / journal.Count * 100, 1) : 0;
    double avgWin     = wins.Any()
        ? Math.Round((double)wins.Average(j => j.PnL), 2) : 0;
    double avgLoss    = losses.Any()
        ? Math.Round((double)losses.Average(j => j.PnL), 2) : 0;
    double expectancy = Math.Round(winRate / 100 * avgWin + (1 - winRate / 100) * avgLoss, 2);

    // ── Hold time ────────────────────────────────────────────
    double avgHold = journal.Any(j => j.ExitDate.HasValue)
        ? Math.Round(journal.Where(j => j.ExitDate.HasValue)
            .Average(j => (j.ExitDate!.Value - j.EntryDate).TotalDays), 1) : 0;
    double avgWinHold = wins.Any(j => j.ExitDate.HasValue)
        ? Math.Round(wins.Where(j => j.ExitDate.HasValue)
            .Average(j => (j.ExitDate!.Value - j.EntryDate).TotalDays), 1) : 0;
    double avgLossHold = losses.Any(j => j.ExitDate.HasValue)
        ? Math.Round(losses.Where(j => j.ExitDate.HasValue)
            .Average(j => (j.ExitDate!.Value - j.EntryDate).TotalDays), 1) : 0;

    // ── Sector exposure ──────────────────────────────────────
    decimal totalSec = totalInvested > 0 ? totalInvested : 1;
    var sectors = open
        .GroupBy(p => string.IsNullOrEmpty(p.Sector) ? "Unknown" : p.Sector)
        .Select(g => new {
            sector   = g.Key,
            count    = g.Count(),
            invested = Math.Round(g.Sum(p => p.AveragePrice * p.Quantity), 2),
            pct      = Math.Round((double)(g.Sum(p => p.AveragePrice * p.Quantity) / totalSec) * 100, 1)
        })
        .OrderByDescending(x => x.invested)
        .ToList<object>();

    // ── Monthly P&L ──────────────────────────────────────────
    var monthly = journal
        .Where(j => j.ExitDate.HasValue)
        .GroupBy(j => j.ExitDate!.Value.ToString("yyyy-MM"))
        .Select(g => new {
            month  = g.Key,
            pnl    = Math.Round(g.Sum(x => x.PnL), 2),
            trades = g.Count(),
            wins   = g.Count(x => x.PnL > 0)
        })
        .OrderBy(x => x.month)
        .ToList<object>();

    // ── Best / worst trades ──────────────────────────────────
    var best = journal.OrderByDescending(j => j.PnL).Take(5).Select(j => new {
        j.Symbol,
        pnl       = Math.Round(j.PnL, 2),
        entryDate = j.EntryDate.ToString("yyyy-MM-dd"),
        exitDate  = j.ExitDate?.ToString("yyyy-MM-dd") ?? "",
        pnlPct    = j.EntryPrice > 0
            ? Math.Round((double)((j.ExitPrice - j.EntryPrice) / j.EntryPrice * 100), 2) : 0
    }).ToList<object>();

    var worst = journal.OrderBy(j => j.PnL).Take(5).Select(j => new {
        j.Symbol,
        pnl       = Math.Round(j.PnL, 2),
        entryDate = j.EntryDate.ToString("yyyy-MM-dd"),
        exitDate  = j.ExitDate?.ToString("yyyy-MM-dd") ?? "",
        pnlPct    = j.EntryPrice > 0
            ? Math.Round((double)((j.ExitPrice - j.EntryPrice) / j.EntryPrice * 100), 2) : 0
    }).ToList<object>();

    // ── Zone distribution ────────────────────────────────────
    var zones = new {
        zone1 = open.Count(p => p.CurrentZone == 1),
        zone2 = open.Count(p => p.CurrentZone == 2),
        zone3 = open.Count(p => p.CurrentZone == 3)
    };

    return Results.Ok(new {
        generatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
        summary = new {
            openPositions  = open.Count,
            closedTrades   = journal.Count,
            wins           = wins.Count,
            losses         = losses.Count,
            winRate, avgWin, avgLoss, expectancy,
            avgHoldDays    = avgHold,
            avgWinHold, avgLossHold,
            totalInvested  = Math.Round(totalInvested, 2),
            totalValue     = Math.Round(totalValue, 2),
            unrealizedPnL  = Math.Round(unrealPnL, 2),
            realizedPnL    = Math.Round(realPnL, 2)
        },
        sectorExposure   = sectors,
        monthlyPnL       = monthly,
        bestTrades       = best,
        worstTrades      = worst,
        zoneDistribution = zones
    });
});

app.MapFallbackToFile("index.html");

app.Run();


