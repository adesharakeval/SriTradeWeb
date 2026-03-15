using TradeDeskAPI.Models;

namespace TradeDeskAPI.Services
{
    public class ZoneEvaluation
    {
        public int     Zone             { get; set; }
        public decimal TrailingStop     { get; set; }
        public string  StopStatus       { get; set; } = string.Empty;
        public bool    HardStopHit      { get; set; }
        public bool    TrailingStopHit  { get; set; }
        public bool    WarningZone      { get; set; }
        public bool    ZoneChanged      { get; set; }
        public int     PreviousZone     { get; set; }
        public string  TodayEvent       { get; set; } = "none";
    }

    public static class ZoneEngine
    {
        public static ZoneEvaluation Evaluate(
            Position position, decimal currentPrice)
        {
            var result = new ZoneEvaluation
            { PreviousZone = position.CurrentZone };

            decimal entry   = position.AveragePrice;
            decimal pct     = (currentPrice - entry) / entry * 100;

            // Update highest close
            if (currentPrice > position.HighestCloseSinceEntry)
                position.HighestCloseSinceEntry = currentPrice;

            decimal highest = position.HighestCloseSinceEntry;

            if (pct >= 10)
            {
                result.Zone             = 3;
                result.TrailingStop     = highest * 0.95m;
                result.TrailingStopHit  = currentPrice <= result.TrailingStop;
                result.StopStatus       = result.TrailingStopHit ? "EXIT" : "SAFE";
                result.TodayEvent       = result.TrailingStopHit ? "stop" :
                                          currentPrice > highest * 0.999m ? "trail" : "none";
            }
            else if (pct >= 5)
            {
                result.Zone             = 2;
                result.TrailingStop     = entry;
                result.TrailingStopHit  = currentPrice <= entry;
                result.StopStatus       = result.TrailingStopHit ? "EXIT" : "SAFE";
                result.TodayEvent       = result.TrailingStopHit ? "stop" : "none";
            }
            else
            {
                result.Zone             = 1;
                result.TrailingStop     = entry * 0.90m;
                result.HardStopHit      = pct <= -10;
                result.WarningZone      = pct <= -7 && pct > -10;
                result.StopStatus       = result.HardStopHit ? "EXIT" :
                                          result.WarningZone ? "WARNING" : "SAFE";
                result.TodayEvent       = result.HardStopHit ? "stop" :
                                          result.WarningZone ? "warn" : "none";
            }

            result.ZoneChanged = result.Zone != result.PreviousZone;
            if (result.ZoneChanged && result.Zone > result.PreviousZone)
                result.TodayEvent = "zone";

            return result;
        }
    }
}
