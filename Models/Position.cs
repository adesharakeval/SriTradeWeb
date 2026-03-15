namespace TradeDeskAPI.Models
{
    public class Position
    {
        public int      Id                      { get; set; }
        public string   Symbol                  { get; set; } = string.Empty;
        public string   Sector                  { get; set; } = string.Empty;
        public int      Quantity                { get; set; }
        public decimal  AveragePrice            { get; set; }
        public DateTime EntryDate               { get; set; }
        public decimal  HighestCloseSinceEntry  { get; set; }
        public int      CurrentZone             { get; set; } = 1;
        public decimal  TrailingStop            { get; set; }
        public decimal  HardStop                { get; set; }
        public string   Status                  { get; set; } = "OPEN";
        public decimal  CurrentPrice            { get; set; }
        public string   PnFColumn               { get; set; } = string.Empty;
        public int      ConfidenceScore         { get; set; }

        // Calculated — not stored in DB
        public decimal PnL        => (CurrentPrice - AveragePrice) * Quantity;
        public decimal PnLPercent => AveragePrice > 0
            ? ((CurrentPrice - AveragePrice) / AveragePrice) * 100 : 0;
        public int HoldingDays    => (DateTime.Today - EntryDate.Date).Days;
    }
}
