namespace TradeDeskAPI.Models
{
    public class JournalEntry
    {
        public int      Id            { get; set; }
        public string   Symbol        { get; set; } = string.Empty;
        public DateTime EntryDate     { get; set; }
        public DateTime? ExitDate     { get; set; }
        public decimal  EntryPrice    { get; set; }
        public decimal  ExitPrice     { get; set; }
        public int      Quantity      { get; set; }
        public decimal  PnL           { get; set; }
        public string   PnFSignal     { get; set; } = string.Empty;
        public string   ExitReason    { get; set; } = string.Empty;
        public string   Notes         { get; set; } = string.Empty;
        public string   Emotion       { get; set; } = string.Empty;
        public bool     FollowedRules { get; set; } = true;
        public int      ConfScore     { get; set; }
        public decimal  RsiAtEntry    { get; set; }
    }
}
