using Dapper;
using Microsoft.Data.Sqlite;
using TradeDeskAPI.Models;

namespace TradeDeskAPI.Data
{
    public class DatabaseService
    {
        private readonly string _connStr;

        public DatabaseService(IConfiguration config)
        {
            var path = config["TradeDeskSettings:DatabasePath"] ?? "tradedesk.db";
            _connStr = $"Data Source={path}";
        }

        private SqliteConnection Conn() => new SqliteConnection(_connStr);

        // ── CREATE TABLES ────────────────────────────────────────
        public async Task InitialiseAsync()
        {
            using var conn = Conn();
            await conn.OpenAsync();
            await conn.ExecuteAsync(@"
                CREATE TABLE IF NOT EXISTS Stocks (
                    Id          INTEGER PRIMARY KEY AUTOINCREMENT,
                    Symbol      TEXT NOT NULL UNIQUE,
                    Name        TEXT,
                    Sector      TEXT,
                    Exchange    TEXT DEFAULT 'NSE',
                    YahooSymbol TEXT,
                    IsActive    INTEGER DEFAULT 1
                );
                CREATE TABLE IF NOT EXISTS PriceHistory (
                    Id      INTEGER PRIMARY KEY AUTOINCREMENT,
                    Symbol  TEXT NOT NULL,
                    Date    TEXT NOT NULL,
                    Open    REAL, High REAL, Low REAL,
                    Close   REAL NOT NULL,
                    Volume  INTEGER,
                    UNIQUE(Symbol, Date)
                );
                CREATE TABLE IF NOT EXISTS Positions (
                    Id                      INTEGER PRIMARY KEY AUTOINCREMENT,
                    Symbol                  TEXT NOT NULL,
                    Sector                  TEXT,
                    Quantity                INTEGER NOT NULL,
                    AveragePrice            REAL NOT NULL,
                    EntryDate               TEXT NOT NULL,
                    HighestCloseSinceEntry  REAL DEFAULT 0,
                    CurrentZone             INTEGER DEFAULT 1,
                    TrailingStop            REAL DEFAULT 0,
                    HardStop                REAL DEFAULT 0,
                    Status                  TEXT DEFAULT 'OPEN',
                    CurrentPrice            REAL DEFAULT 0,
                    PnFColumn               TEXT DEFAULT '',
                    ConfidenceScore         INTEGER DEFAULT 0
                );
                CREATE TABLE IF NOT EXISTS Signals (
                    Id              INTEGER PRIMARY KEY AUTOINCREMENT,
                    Symbol          TEXT NOT NULL,
                    Date            TEXT NOT NULL,
                    Signal          TEXT,
                    Reason          TEXT,
                    PnFColumn       TEXT,
                    PnFSignalType   TEXT,
                    ConfidenceScore INTEGER,
                    CurrentPrice    REAL
                );
                CREATE TABLE IF NOT EXISTS Journal (
                    Id            INTEGER PRIMARY KEY AUTOINCREMENT,
                    Symbol        TEXT NOT NULL,
                    EntryDate     TEXT,
                    ExitDate      TEXT,
                    EntryPrice    REAL,
                    ExitPrice     REAL DEFAULT 0,
                    Quantity      INTEGER,
                    PnL           REAL DEFAULT 0,
                    PnFSignal     TEXT,
                    ExitReason    TEXT,
                    Notes         TEXT,
                    Emotion       TEXT,
                    FollowedRules INTEGER DEFAULT 1,
                    ConfScore     INTEGER DEFAULT 0,
                    RsiAtEntry    REAL DEFAULT 0
                );
                CREATE TABLE IF NOT EXISTS Watchlist (
                    Id        INTEGER PRIMARY KEY AUTOINCREMENT,
                    Symbol    TEXT NOT NULL UNIQUE,
                    AddedDate TEXT,
                    Notes     TEXT
                );
            ");
        }

        // ── STOCKS ───────────────────────────────────────────────
        public async Task<IEnumerable<Stock>> GetStocksAsync()
        {
            using var conn = Conn();
            return await conn.QueryAsync<Stock>(
                "SELECT * FROM Stocks WHERE IsActive = 1");
        }

        public async Task UpsertStockAsync(Stock s)
        {
            using var conn = Conn();
            await conn.ExecuteAsync(@"
                INSERT INTO Stocks (Symbol,Name,Sector,Exchange,YahooSymbol)
                VALUES (@Symbol,@Name,@Sector,@Exchange,@YahooSymbol)
                ON CONFLICT(Symbol) DO UPDATE SET
                    Name=excluded.Name, Sector=excluded.Sector,
                    YahooSymbol=excluded.YahooSymbol", s);
        }

        // ── PRICE HISTORY ────────────────────────────────────────
        public async Task SavePricesAsync(List<PriceBar> bars)
        {
            using var conn = Conn();
            await conn.OpenAsync();
            using var tx = conn.BeginTransaction();
            foreach (var b in bars)
            {
                await conn.ExecuteAsync(@"
                    INSERT OR IGNORE INTO PriceHistory
                        (Symbol,Date,Open,High,Low,Close,Volume)
                    VALUES
                        (@Symbol,@Date,@Open,@High,@Low,@Close,@Volume)",
                    new {
                        b.Symbol,
                        Date = b.Date.ToString("yyyy-MM-dd"),
                        b.Open, b.High, b.Low, b.Close, b.Volume
                    }, tx);
            }
            tx.Commit();
        }

        public async Task<List<PriceBar>> GetPriceHistoryAsync(
            string symbol, int days = 400)
        {
            using var conn = Conn();
            var cutoff = DateTime.Today.AddDays(-days).ToString("yyyy-MM-dd");
            var rows = await conn.QueryAsync<dynamic>(@"
                SELECT * FROM PriceHistory
                WHERE Symbol = @Symbol AND Date >= @Cutoff
                ORDER BY Date ASC",
                new { Symbol = symbol.ToUpper(), Cutoff = cutoff });

            return rows.Select(r => new PriceBar
            {
                Symbol = r.Symbol,
                Date   = DateTime.Parse((string)r.Date),
                Open   = (decimal)(double)r.Open,
                High   = (decimal)(double)r.High,
                Low    = (decimal)(double)r.Low,
                Close  = (decimal)(double)r.Close,
                Volume = (long)r.Volume
            }).ToList();
        }

        // ── POSITIONS ────────────────────────────────────────────
        public async Task<IEnumerable<Position>> GetOpenPositionsAsync()
        {
            using var conn = Conn();
            var rows = await conn.QueryAsync<dynamic>(
                "SELECT * FROM Positions WHERE Status = 'OPEN'");

            return rows.Select(r => new Position
            {
                Id                     = (int)(long)r.Id,
                Symbol                 = r.Symbol,
                Sector                 = r.Sector ?? "",
                Quantity               = (int)(long)r.Quantity,
                AveragePrice           = (decimal)(double)r.AveragePrice,
                EntryDate              = DateTime.Parse((string)r.EntryDate),
                HighestCloseSinceEntry = (decimal)(double)(r.HighestCloseSinceEntry ?? 0.0),
                CurrentZone            = (int)(long)(r.CurrentZone ?? 1L),
                TrailingStop           = (decimal)(double)(r.TrailingStop ?? 0.0),
                HardStop               = (decimal)(double)(r.HardStop ?? 0.0),
                Status                 = r.Status,
                CurrentPrice           = (decimal)(double)(r.CurrentPrice ?? 0.0),
                PnFColumn              = r.PnFColumn ?? "",
                ConfidenceScore        = (int)(long)(r.ConfidenceScore ?? 0L)
            });
        }

        public async Task SavePositionAsync(Position p)
        {
            using var conn = Conn();
            if (p.Id == 0)
            {
                await conn.ExecuteAsync(@"
                    INSERT INTO Positions
                        (Symbol,Sector,Quantity,AveragePrice,EntryDate,
                         HighestCloseSinceEntry,CurrentZone,TrailingStop,
                         HardStop,Status,CurrentPrice,PnFColumn,ConfidenceScore)
                    VALUES
                        (@Symbol,@Sector,@Quantity,@AveragePrice,@EntryDate,
                         @HighestCloseSinceEntry,@CurrentZone,@TrailingStop,
                         @HardStop,@Status,@CurrentPrice,@PnFColumn,@ConfidenceScore)",
                    new {
                        p.Symbol, p.Sector, p.Quantity, p.AveragePrice,
                        EntryDate = p.EntryDate.ToString("yyyy-MM-dd"),
                        p.HighestCloseSinceEntry, p.CurrentZone,
                        p.TrailingStop, p.HardStop, p.Status,
                        p.CurrentPrice, p.PnFColumn, p.ConfidenceScore
                    });
            }
            else
            {
                await conn.ExecuteAsync(@"
                    UPDATE Positions SET
                        Sector=@Sector, Quantity=@Quantity,
                        AveragePrice=@AveragePrice,
                        HighestCloseSinceEntry=@HighestCloseSinceEntry,
                        CurrentZone=@CurrentZone, TrailingStop=@TrailingStop,
                        HardStop=@HardStop, Status=@Status,
                        CurrentPrice=@CurrentPrice, PnFColumn=@PnFColumn,
                        ConfidenceScore=@ConfidenceScore
                    WHERE Id=@Id",
                    new {
                        p.Id, p.Sector, p.Quantity, p.AveragePrice,
                        p.HighestCloseSinceEntry, p.CurrentZone,
                        p.TrailingStop, p.HardStop, p.Status,
                        p.CurrentPrice, p.PnFColumn, p.ConfidenceScore
                    });
            }
        }

        public async Task ClosePositionAsync(int id)
        {
            using var conn = Conn();
            await conn.ExecuteAsync(
                "UPDATE Positions SET Status='CLOSED' WHERE Id=@Id",
                new { Id = id });
        }

        public async Task DeletePositionAsync(int id)
        {
            using var conn = Conn();
            await conn.ExecuteAsync(
                "DELETE FROM Positions WHERE Id=@Id",
                new { Id = id });
        }

        public async Task<IEnumerable<Position>> GetAllPositionsAsync()
        {
            using var conn = Conn();
            var rows = await conn.QueryAsync<dynamic>(
                "SELECT * FROM Positions ORDER BY EntryDate DESC");

            return rows.Select(r => new Position
            {
                Id                     = (int)(long)r.Id,
                Symbol                 = r.Symbol,
                Sector                 = r.Sector ?? "",
                Quantity               = (int)(long)r.Quantity,
                AveragePrice           = (decimal)(double)r.AveragePrice,
                EntryDate              = DateTime.Parse((string)r.EntryDate),
                HighestCloseSinceEntry = (decimal)(double)(r.HighestCloseSinceEntry ?? 0.0),
                CurrentZone            = (int)(long)(r.CurrentZone ?? 1L),
                TrailingStop           = (decimal)(double)(r.TrailingStop ?? 0.0),
                HardStop               = (decimal)(double)(r.HardStop ?? 0.0),
                Status                 = r.Status,
                CurrentPrice           = (decimal)(double)(r.CurrentPrice ?? 0.0),
                PnFColumn              = r.PnFColumn ?? "",
                ConfidenceScore        = (int)(long)(r.ConfidenceScore ?? 0L)
            });
        }

        // ── SIGNALS ──────────────────────────────────────────────
        public async Task SaveSignalAsync(SignalResult s)
        {
            using var conn = Conn();
            await conn.ExecuteAsync(@"
                INSERT INTO Signals
                    (Symbol,Date,Signal,Reason,PnFColumn,
                     PnFSignalType,ConfidenceScore,CurrentPrice)
                VALUES
                    (@Symbol,@Date,@Signal,@Reason,@PnFColumn,
                     @PnFSignalType,@ConfidenceScore,@CurrentPrice)",
                new {
                    s.Symbol,
                    Date = s.Date.ToString("yyyy-MM-dd HH:mm"),
                    s.Signal, s.Reason, s.PnFColumn,
                    s.PnFSignalType, s.ConfidenceScore, s.CurrentPrice
                });
        }

        public async Task<IEnumerable<SignalResult>> GetTodaySignalsAsync()
        {
            using var conn = Conn();
            var today = DateTime.Today.ToString("yyyy-MM-dd");
            return await conn.QueryAsync<SignalResult>(@"
                SELECT * FROM Signals
                WHERE Date LIKE @Today
                ORDER BY Date DESC",
                new { Today = today + "%" });
        }

        // ── JOURNAL ──────────────────────────────────────────────
        public async Task SaveJournalAsync(JournalEntry j)
        {
            using var conn = Conn();
            await conn.ExecuteAsync(@"
                INSERT INTO Journal
                    (Symbol,EntryDate,ExitDate,EntryPrice,ExitPrice,
                     Quantity,PnL,PnFSignal,ExitReason,Notes,
                     Emotion,FollowedRules,ConfScore,RsiAtEntry)
                VALUES
                    (@Symbol,@EntryDate,@ExitDate,@EntryPrice,@ExitPrice,
                     @Quantity,@PnL,@PnFSignal,@ExitReason,@Notes,
                     @Emotion,@FollowedRules,@ConfScore,@RsiAtEntry)",
                new {
                    j.Symbol,
                    EntryDate = j.EntryDate.ToString("yyyy-MM-dd"),
                    ExitDate  = j.ExitDate?.ToString("yyyy-MM-dd"),
                    j.EntryPrice, j.ExitPrice, j.Quantity, j.PnL,
                    j.PnFSignal, j.ExitReason, j.Notes, j.Emotion,
                    FollowedRules = j.FollowedRules ? 1 : 0,
                    j.ConfScore, j.RsiAtEntry
                });
        }

        public async Task<IEnumerable<JournalEntry>> GetJournalAsync()
        {
            using var conn = Conn();
            return await conn.QueryAsync<JournalEntry>(
                "SELECT * FROM Journal ORDER BY EntryDate DESC");
        }

        // ── WATCHLIST ─────────────────────────────────────────────
        public async Task<IEnumerable<dynamic>> GetWatchlistAsync()
        {
            using var conn = Conn();
            return await conn.QueryAsync<dynamic>(
                "SELECT * FROM Watchlist ORDER BY AddedDate DESC");
        }

        public async Task AddToWatchlistAsync(string symbol, string notes = "")
        {
            using var conn = Conn();
            await conn.ExecuteAsync(@"
                INSERT OR IGNORE INTO Watchlist (Symbol, AddedDate, Notes)
                VALUES (@Symbol, @Date, @Notes)",
                new { Symbol = symbol.ToUpper(),
                      Date = DateTime.Today.ToString("yyyy-MM-dd"),
                      Notes = notes });
        }
    }
}
