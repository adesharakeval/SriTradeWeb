namespace TradeDeskAPI.Models
{
    public class Stock
    {
        public int    Id          { get; set; }
        public string Symbol      { get; set; } = string.Empty;
        public string Name        { get; set; } = string.Empty;
        public string Sector      { get; set; } = string.Empty;
        public string Exchange    { get; set; } = "NSE";
        public string YahooSymbol { get; set; } = string.Empty;
        public bool   IsActive    { get; set; } = true;
    }
}
