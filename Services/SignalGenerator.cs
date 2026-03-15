using TradeDeskAPI.Models;

namespace TradeDeskAPI.Services
{
    public class SignalGenerator
    {
        // ── CONFIDENCE SCORING ───────────────────────────────────
        public static (int Score, string Level, string PositionSize,
                        List<string> Details)
            ScoreConfidence(IndicatorSnapshot snap)
        {
            int score    = 0;
            var details  = new List<string>();

            // 1. BB
            if (snap.BBSqueeze || snap.CurrentClose > snap.BBUpper)
            { score++; details.Add("BB ✅ " + (snap.BBSqueeze ? "Squeeze breakout" : "Above upper band")); }
            else
              details.Add($"BB ➖ Inside bands");

            // 2. RSI 45-65
            if (snap.RSI >= 45 && snap.RSI <= 65)
            { score++; details.Add($"RSI ✅ {snap.RSI:F1} healthy"); }
            else
              details.Add($"RSI ➖ {snap.RSI:F1} " + (snap.RSI > 65 ? "overbought" : "weak"));

            // 3. EMA9 vs MA20
            if (snap.EMA9 > snap.MA20)
            { score++; details.Add($"EMA9 ✅ {snap.EMA9:F2} above MA20 {snap.MA20:F2}"); }
            else
              details.Add($"EMA9 ➖ {snap.EMA9:F2} below MA20 {snap.MA20:F2}");

            // 4. AMA rising
            if (snap.AMARising)
            { score++; details.Add("AMA ✅ Sloping upward"); }
            else
              details.Add("AMA ➖ Flat or falling");

            // 5. MA50
            if (snap.CurrentClose > snap.MA50)
            { score++; details.Add($"MA50 ✅ Above {snap.MA50:F2}"); }
            else
              details.Add($"MA50 ➖ Below {snap.MA50:F2}");

            string level, posSize;
            if      (score >= 4) { level = score == 5 ? "VERY HIGH" : "HIGH";   posSize = "FULL SIZE — up to 33% of capital"; }
            else if (score == 3) { level = "MEDIUM";                             posSize = "HALF SIZE — up to 15% of capital"; }
            else if (score == 2) { level = "LOW";                                posSize = "NO ENTRY — wait"; }
            else                 { level = score == 1 ? "VERY LOW" : "NONE";    posSize = "NO ENTRY"; }

            return (score, level, posSize, details);
        }

        // ── GENERATE FINAL SIGNAL ────────────────────────────────
        public static SignalResult Generate(
            string symbol,
            List<PriceBar> bars,
            Position? position = null)
        {
            var result = new SignalResult { Symbol = symbol };

            if (bars == null || bars.Count < 50)
            {
                result.Signal = "NO SIGNAL";
                result.Reason = "Insufficient price history — call /api/history/" + symbol;
                return result;
            }

            // Step 1 — Indicators
            var snap           = IndicatorCalculator.Compute(bars);
            result.CurrentPrice = snap.CurrentClose;
            result.MA20         = snap.MA20;
            result.MA50         = snap.MA50;
            result.EMA9         = snap.EMA9;
            result.BBUpper      = snap.BBUpper;
            result.BBMiddle     = snap.BBMiddle;
            result.BBLower      = snap.BBLower;
            result.BBSqueeze    = snap.BBSqueeze;
            result.RSI14        = snap.RSI;
            result.RSIPrev      = snap.RSIPrevious;

            // Step 2 — P&F
            var pnf            = new PnFEngine().Calculate(bars);
            result.PnFColumn    = pnf.CurrentColumn.ToString();
            result.PnFSignalType = pnf.SignalType;

            // Step 3 — Confidence
            var (score, level, posSize, _) = ScoreConfidence(snap);
            result.ConfidenceScore = score;
            result.ConfidenceLevel = level;
            result.PositionSize    = posSize;

            // Step 4 — EXIT checks if in position
            if (position != null && position.Status == "OPEN")
            {
                var zone          = ZoneEngine.Evaluate(position, snap.CurrentClose);
                result.Zone        = zone.Zone;
                result.TrailingStop= zone.TrailingStop;
                result.StopStatus  = zone.StopStatus;

                if (zone.HardStopHit || zone.TrailingStopHit)
                {
                    result.Signal = "EXIT";
                    result.Reason = zone.HardStopHit
                        ? $"Hard stop hit. Down {position.PnLPercent:F2}% from entry ₹{position.AveragePrice:F2}"
                        : $"Trailing stop hit at ₹{zone.TrailingStop:F2}";
                    return result;
                }

                if (pnf.DoubleBottomSell || pnf.NewOColumn)
                {
                    result.Signal = "EXIT";
                    result.Reason = $"P&F signal: {pnf.SignalType}";
                    return result;
                }

                if (snap.RSIPrevious > 70 && snap.RSI < 70)
                {
                    result.Signal = "EXIT";
                    result.Reason = $"RSI crossed below 70 ({snap.RSIPrevious:F1} → {snap.RSI:F1})";
                    return result;
                }

                if (zone.WarningZone)
                {
                    result.Signal = "WARNING";
                    result.Reason = $"7% warning zone. Stop at ₹{zone.TrailingStop:F2}. Review P&F.";
                    return result;
                }

                if (position.HoldingDays >= 252)
                {
                    result.Signal = "EXIT";
                    result.Reason = "Maximum hold period reached (252 trading days)";
                    return result;
                }

                result.Signal = "HOLD";
                result.Reason = $"Zone {zone.Zone} · Trail ₹{zone.TrailingStop:F2} · Conf {score}/5 · {level}";
                return result;
            }

            // Step 5 — ENTRY check
            bool pfBullish = pnf.NewXColumn || pnf.DoubleTopBreakout ||
                             pnf.TripleTopBreakout || pnf.BullishCatapult;

            if (!pfBullish)
            {
                result.Signal = "NO SIGNAL";
                result.Reason = $"P&F: No bullish signal. Column: {pnf.CurrentColumn}";
                return result;
            }

            if (score >= 3)
            {
                result.Signal = "BUY";
                result.Reason = $"P&F: {pnf.SignalType} · Conf {score}/5 ({level}) · {posSize}";
            }
            else
            {
                result.Signal = "NO SIGNAL";
                result.Reason = $"P&F {pnf.SignalType} but confidence too low ({score}/5). Wait.";
            }

            return result;
        }
    }
}
