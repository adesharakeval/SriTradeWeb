using TradeDeskAPI.Models;

namespace TradeDeskAPI.Services
{
    public class IndicatorSnapshot
    {
        public decimal MA20          { get; set; }
        public decimal MA50          { get; set; }
        public decimal EMA9          { get; set; }
        public decimal BBUpper       { get; set; }
        public decimal BBMiddle      { get; set; }
        public decimal BBLower       { get; set; }
        public decimal BBWidth       { get; set; }
        public bool    BBSqueeze     { get; set; }
        public decimal RSI           { get; set; }
        public decimal RSIPrevious   { get; set; }
        public decimal AMA           { get; set; }
        public bool    AMARising     { get; set; }
        public decimal ATR           { get; set; }
        public decimal CurrentClose  { get; set; }
        public decimal PreviousClose { get; set; }
    }

    public static class IndicatorCalculator
    {
        // ── SIMPLE MOVING AVERAGE ────────────────────────────────
        public static decimal MA(List<decimal> closes, int period)
        {
            if (closes.Count < period) return 0;
            return closes.TakeLast(period).Average();
        }

        // ── EXPONENTIAL MOVING AVERAGE ───────────────────────────
        public static List<decimal> EMAList(List<decimal> closes, int period)
        {
            var ema = new List<decimal>();
            if (closes.Count < period) return ema;

            decimal k = 2m / (period + 1);
            ema.Add(closes.Take(period).Average());

            for (int i = period; i < closes.Count; i++)
                ema.Add((closes[i] - ema.Last()) * k + ema.Last());

            return ema;
        }

        // ── BOLLINGER BANDS ──────────────────────────────────────
        public static (decimal Upper, decimal Middle, decimal Lower,
                        decimal Width, bool Squeeze)
            BollingerBands(List<decimal> closes, int period = 20, decimal mult = 2)
        {
            if (closes.Count < period) return (0, 0, 0, 0, false);

            var recent  = closes.TakeLast(period).ToList();
            decimal mid = recent.Average();
            decimal std = (decimal)Math.Sqrt(
                (double)recent.Select(c => (c - mid) * (c - mid)).Average());

            decimal upper = mid + mult * std;
            decimal lower = mid - mult * std;
            decimal width = upper - lower;
            bool squeeze  = width < (mid * 0.04m);

            return (upper, mid, lower, width, squeeze);
        }

        // ── RSI 14 ───────────────────────────────────────────────
        public static decimal RSI(List<decimal> closes, int period = 14)
        {
            if (closes.Count < period + 1) return 50;

            var gains  = new List<decimal>();
            var losses = new List<decimal>();

            for (int i = 1; i < closes.Count; i++)
            {
                decimal change = closes[i] - closes[i - 1];
                gains.Add(change > 0 ? change : 0);
                losses.Add(change < 0 ? Math.Abs(change) : 0);
            }

            decimal avgGain = gains.Take(period).Average();
            decimal avgLoss = losses.Take(period).Average();

            for (int i = period; i < gains.Count; i++)
            {
                avgGain = (avgGain * (period - 1) + gains[i])  / period;
                avgLoss = (avgLoss * (period - 1) + losses[i]) / period;
            }

            if (avgLoss == 0) return 100;
            decimal rs = avgGain / avgLoss;
            return 100 - (100 / (1 + rs));
        }

        // ── AMA (Adaptive Moving Average) ────────────────────────
        public static List<decimal> AMAList(
            List<decimal> closes,
            int erPeriod = 10, int fast = 2, int slow = 30)
        {
            var ama = new List<decimal>();
            if (closes.Count < erPeriod + 1) return ama;

            decimal fastK = 2m / (fast + 1);
            decimal slowK = 2m / (slow + 1);
            ama.Add(closes[erPeriod]);

            for (int i = erPeriod + 1; i < closes.Count; i++)
            {
                decimal direction  = Math.Abs(closes[i] - closes[i - erPeriod]);
                decimal volatility = 0;
                for (int j = i - erPeriod + 1; j <= i; j++)
                    volatility += Math.Abs(closes[j] - closes[j - 1]);

                decimal er = volatility == 0 ? 0 : direction / volatility;
                decimal sc = (decimal)Math.Pow(
                    (double)(er * (fastK - slowK) + slowK), 2);

                ama.Add(ama.Last() + sc * (closes[i] - ama.Last()));
            }
            return ama;
        }

        // ── ATR ──────────────────────────────────────────────────
        public static decimal ATR(List<PriceBar> bars, int period = 14)
        {
            if (bars.Count < period + 1) return 0;

            var trs = new List<decimal>();
            for (int i = 1; i < bars.Count; i++)
            {
                decimal tr = Math.Max(bars[i].High - bars[i].Low,
                             Math.Max(Math.Abs(bars[i].High - bars[i-1].Close),
                                      Math.Abs(bars[i].Low  - bars[i-1].Close)));
                trs.Add(tr);
            }

            decimal atr = trs.Take(period).Average();
            for (int i = period; i < trs.Count; i++)
                atr = (atr * (period - 1) + trs[i]) / period;

            return atr;
        }

        // ── COMPUTE ALL ──────────────────────────────────────────
        public static IndicatorSnapshot Compute(List<PriceBar> bars)
        {
            if (bars == null || bars.Count < 50)
                return new IndicatorSnapshot();

            var closes  = bars.Select(b => b.Close).ToList();
            var emaList = EMAList(closes, 9);
            var amaList = AMAList(closes);
            var bb      = BollingerBands(closes);

            decimal rsiNow  = RSI(closes);
            decimal rsiPrev = RSI(closes.Take(closes.Count - 1).ToList());

            bool amaRising = amaList.Count >= 2 &&
                             amaList.Last() > amaList[amaList.Count - 2];

            return new IndicatorSnapshot
            {
                MA20          = MA(closes, 20),
                MA50          = MA(closes, 50),
                EMA9          = emaList.LastOrDefault(),
                BBUpper       = bb.Upper,
                BBMiddle      = bb.Middle,
                BBLower       = bb.Lower,
                BBWidth       = bb.Width,
                BBSqueeze     = bb.Squeeze,
                RSI           = rsiNow,
                RSIPrevious   = rsiPrev,
                AMA           = amaList.LastOrDefault(),
                AMARising     = amaRising,
                ATR           = ATR(bars),
                CurrentClose  = closes.Last(),
                PreviousClose = closes.Count >= 2 ? closes[closes.Count - 2] : 0
            };
        }
    }
}
