# TradeDeskAPI — Setup Guide
# ================================================

## STEP 1 — Open in Visual Studio 2022
Double-click TradeDeskAPI.csproj
Visual Studio opens the project automatically.

## STEP 2 — Restore NuGet Packages
Visual Studio does this automatically.
If not: Tools → NuGet → Restore NuGet Packages

## STEP 3 — Run the project
Press F5
Browser opens at https://localhost:7133
You should see your TradeDesk dashboard.

## STEP 4 — Load price history (do this once)
Open a new browser tab and paste this URL:
  http://localhost:5000/api/history
This downloads 365 days of data for ALL 9 stocks at once.
Wait for JSON response — takes about 30 seconds.

## STEP 5 — Add your positions
Go to: http://localhost:5000/swagger
Find POST /api/positions
Click Try it out
Paste this JSON (edit with your real details):

{
  "symbol": "IOC",
  "sector": "Energy",
  "quantity": 70,
  "averagePrice": 129.00,
  "entryDate": "2025-11-01",
  "status": "OPEN"
}

Repeat for each stock you hold.

## STEP 6 — Generate signals
Open browser tab:
  http://localhost:5000/api/signals
This calculates P&F + indicators + zones for all stocks.

## STEP 7 — Refresh dashboard
Go back to your dashboard tab.
Click REFRESH button.
All data loads from your real database.

## YOUR 9 STOCKS (pre-seeded)
IOC, TATASTEEL, BSE, JIOFIN, ETERNAL, LTF, MCX, SILVERI, GOLDI

## API ENDPOINTS REFERENCE
GET  /api/health              Test server
GET  /api/stocks              All stocks
GET  /api/history             Download ALL stock history at once
GET  /api/history/{symbol}    Download one stock history
GET  /api/prices              Live prices all stocks
GET  /api/prices/{symbol}     Live price one stock
GET  /api/indicators/{symbol} All indicators calculated
GET  /api/pnf/{symbol}        P&F signal
GET  /api/signal/{symbol}     Full signal with reason
GET  /api/signals             Signals for all stocks
GET  /api/positions           All open positions
POST /api/positions           Add new position
PUT  /api/positions/{id}/close Close a position
PUT  /api/positions/update-prices  Update all live prices
GET  /api/dashboard           Everything dashboard needs
GET  /api/journal             Trade journal
POST /api/journal             Add journal entry
GET  /api/watchlist           Watchlist
POST /api/watchlist/{symbol}  Add to watchlist

## FOLDER STRUCTURE
TradeDeskAPI/
├── Program.cs              Main API + all endpoints
├── appsettings.json        Config + port settings
├── TradeDeskAPI.csproj     Project file
├── Models/
│   ├── PriceBar.cs
│   ├── Stock.cs
│   ├── Position.cs
│   ├── SignalResult.cs
│   └── JournalEntry.cs
├── Services/
│   ├── PriceFetcher.cs     Yahoo Finance downloader
│   ├── IndicatorCalculator.cs  MA BB RSI EMA AMA ATR
│   ├── PnFEngine.cs        P&F signal engine
│   ├── ZoneEngine.cs       Zone 1/2/3 stop logic
│   └── SignalGenerator.cs  Final signal combiner
├── Data/
│   └── DatabaseService.cs  SQLite database
└── wwwroot/
    └── index.html          Dashboard UI

## COMMON ERRORS

ERROR: Port 5000 not loading
FIX: Go to Settings tab in dashboard, change URL to https://localhost:7133

ERROR: "Not enough history"  
FIX: Call /api/history first to download price data

ERROR: Dashboard shows zeros
FIX: Add positions via POST /api/positions, then call /api/signals

ERROR: Yahoo Finance returns empty
FIX: Wait 30 seconds and retry - Yahoo has rate limiting
