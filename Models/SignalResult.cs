namespace TradeDeskAPI.Models
{
    public class SignalResult
    {
        public string   Symbol          { get; set; } = string.Empty;
        public DateTime Date            { get; set; } = DateTime.Today;
        public string   Signal          { get; set; } = "NO SIGNAL";
        public string   Reason          { get; set; } = string.Empty;
        public string   PnFColumn       { get; set; } = string.Empty;
        public string   PnFSignalType   { get; set; } = string.Empty;
        public int      ConfidenceScore { get; set; }
        public string   ConfidenceLevel { get; set; } = string.Empty;
        public string   PositionSize    { get; set; } = string.Empty;
        public decimal  CurrentPrice    { get; set; }
        public decimal  TrailingStop    { get; set; }
        public string   StopStatus      { get; set; } = string.Empty;
        public int      Zone            { get; set; }
        public decimal  MA20            { get; set; }
        public decimal  MA50            { get; set; }
        public decimal  EMA9            { get; set; }
        public decimal  BBUpper         { get; set; }
        public decimal  BBMiddle        { get; set; }
        public decimal  BBLower         { get; set; }
        public decimal  RSI14           { get; set; }
        public decimal  RSIPrev         { get; set; }
        public bool     BBSqueeze       { get; set; }
    }
}
