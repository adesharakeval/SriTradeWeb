using TradeDeskAPI.Models;

namespace TradeDeskAPI.Services
{
    public enum PnFColumnType { X, O }

    public class PnFColumn
    {
        public PnFColumnType Type       { get; set; }
        public decimal       StartPrice { get; set; }
        public decimal       EndPrice   { get; set; }
        public DateTime      StartDate  { get; set; }
        public DateTime      EndDate    { get; set; }
        public int BoxCount => (int)Math.Abs(
            Math.Round((EndPrice - StartPrice) / StartPrice * 100));
    }

    public class PnFResult
    {
        public List<PnFColumn> Columns           { get; set; } = new();
        public PnFColumnType   CurrentColumn     { get; set; }
        public decimal         CurrentPrice      { get; set; }
        public string          SignalType        { get; set; } = string.Empty;
        public bool            IsNewSignal       { get; set; }
        public bool            NewXColumn        { get; set; }
        public bool            DoubleTopBreakout { get; set; }
        public bool            TripleTopBreakout { get; set; }
        public bool            BullishCatapult   { get; set; }
        public bool            NewOColumn        { get; set; }
        public bool            DoubleBottomSell  { get; set; }
    }

    public class PnFEngine
    {
        private readonly decimal _boxPct;
        private readonly int     _reversal;

        public PnFEngine(decimal boxPct = 0.01m, int reversal = 3)
        {
            _boxPct   = boxPct;
            _reversal = reversal;
        }

        public PnFResult Calculate(List<PriceBar> bars)
        {
            var result = new PnFResult();
            if (bars == null || bars.Count < 10) return result;

            var prices  = bars.OrderBy(b => b.Date).ToList();
            var columns = new List<PnFColumn>();

            var cur = new PnFColumn
            {
                Type       = PnFColumnType.X,
                StartPrice = prices[0].Close,
                EndPrice   = prices[0].Close,
                StartDate  = prices[0].Date,
                EndDate    = prices[0].Date
            };

            foreach (var bar in prices.Skip(1))
            {
                decimal price    = bar.Close;
                decimal boxSize  = cur.EndPrice * _boxPct;
                decimal reversal = boxSize * _reversal;

                if (cur.Type == PnFColumnType.X)
                {
                    if (price >= cur.EndPrice + boxSize)
                    {
                        cur.EndPrice = price;
                        cur.EndDate  = bar.Date;
                    }
                    else if (price <= cur.EndPrice - reversal)
                    {
                        columns.Add(cur);
                        cur = new PnFColumn
                        {
                            Type       = PnFColumnType.O,
                            StartPrice = cur.EndPrice,
                            EndPrice   = price,
                            StartDate  = bar.Date,
                            EndDate    = bar.Date
                        };
                    }
                }
                else
                {
                    if (price <= cur.EndPrice - boxSize)
                    {
                        cur.EndPrice = price;
                        cur.EndDate  = bar.Date;
                    }
                    else if (price >= cur.EndPrice + reversal)
                    {
                        columns.Add(cur);
                        cur = new PnFColumn
                        {
                            Type       = PnFColumnType.X,
                            StartPrice = cur.EndPrice,
                            EndPrice   = price,
                            StartDate  = bar.Date,
                            EndDate    = bar.Date
                        };
                    }
                }
            }

            columns.Add(cur);
            result.Columns       = columns;
            result.CurrentColumn = cur.Type;
            result.CurrentPrice  = prices.Last().Close;

            DetectSignals(result, columns);
            return result;
        }

        private static void DetectSignals(PnFResult r, List<PnFColumn> cols)
        {
            if (cols.Count < 3) return;

            var c0 = cols[cols.Count - 1];
            var c1 = cols.Count >= 2 ? cols[cols.Count - 2] : null;
            var c2 = cols.Count >= 3 ? cols[cols.Count - 3] : null;
            var c3 = cols.Count >= 4 ? cols[cols.Count - 4] : null;

            r.NewXColumn = c0.Type == PnFColumnType.X &&
                           c1?.Type == PnFColumnType.O;

            r.NewOColumn = c0.Type == PnFColumnType.O &&
                           c1?.Type == PnFColumnType.X;

            if (c0.Type == PnFColumnType.X && c2?.Type == PnFColumnType.X)
                r.DoubleTopBreakout = c0.EndPrice > c2.EndPrice;

            if (c0.Type == PnFColumnType.O && c2?.Type == PnFColumnType.O)
                r.DoubleBottomSell = c0.EndPrice < c2.EndPrice;

            if (c0.Type == PnFColumnType.X &&
                c2?.Type == PnFColumnType.X &&
                c3?.Type == PnFColumnType.X)
            {
                r.TripleTopBreakout =
                    c0.EndPrice > c2.EndPrice &&
                    c0.EndPrice > c3.EndPrice;
            }

            r.BullishCatapult =
                r.TripleTopBreakout && c2 != null && c2.BoxCount <= 3;

            r.SignalType =
                r.BullishCatapult    ? "Bullish Catapult"    :
                r.TripleTopBreakout  ? "Triple Top Breakout" :
                r.DoubleTopBreakout  ? "Double Top Breakout" :
                r.NewXColumn         ? "New X Column"        :
                r.DoubleBottomSell   ? "Double Bottom Sell"  :
                r.NewOColumn         ? "New O Column"        : string.Empty;

            r.IsNewSignal =
                r.NewXColumn || r.DoubleTopBreakout ||
                r.TripleTopBreakout || r.BullishCatapult ||
                r.DoubleBottomSell;
        }
    }
}
