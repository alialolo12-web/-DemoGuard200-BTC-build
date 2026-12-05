using System;

namespace cAlgo.Robots
{
    public static class TrendSignalRules
    {
        private static bool Finite(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }

        // Last M15 bar whose close is at or before the M5 decision time. Never inspect an unfinished M15 candle.
        public static int ClosedTrendIndex(int count, Func<int, DateTime> openTime, DateTime decision)
        {
            int lo = 0, hi = count - 1, result = -1;
            while (lo <= hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (openTime(mid).AddMinutes(15) <= decision) { result = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return result;
        }

        // M15 establishes direction; M5 closes back through EMA9 or breaks the prior candle in that direction.
        public static int Direction(double trendFast, double trendSlow, double trendClose,
            double fast, double slow, double priorFast, double open, double close,
            double priorClose, double priorHigh, double priorLow, out string reason)
        {
            foreach (double x in new[] {trendFast, trendSlow, trendClose, fast, slow, priorFast, open, close, priorClose, priorHigh, priorLow})
                if (!Finite(x) || x <= 0) { reason = "invalid data"; return 0; }
            if (priorHigh < priorLow || priorClose > priorHigh || priorClose < priorLow)
            { reason = "invalid previous candle"; return 0; }
            bool up = trendFast > trendSlow && trendClose > trendFast;
            bool down = trendFast < trendSlow && trendClose < trendFast;
            if (!up && !down) { reason = "M15 trend not confirmed"; return 0; }
            if (up)
            {
                if (fast <= slow || close <= fast || close <= open) { reason = "M5 bullish alignment not confirmed"; return 0; }
                if (priorClose <= priorFast || close > priorHigh) { reason = priorClose <= priorFast ? "bullish EMA9 reclaim" : "bullish continuation"; return 1; }
                reason = "no bullish pullback or continuation trigger"; return 0;
            }
            if (fast >= slow || close >= fast || close >= open) { reason = "M5 bearish alignment not confirmed"; return 0; }
            if (priorClose >= priorFast || close < priorLow) { reason = priorClose >= priorFast ? "bearish EMA9 rejection" : "bearish continuation"; return -1; }
            reason = "no bearish pullback or continuation trigger"; return 0;
        }
        public static bool RiskAllows(double budget, double risk, double margin, double marginCap, double spread, double stop)
        {
            foreach (double x in new[] {budget,risk,margin,marginCap,spread,stop}) if (!Finite(x)) return false;
            return budget > 0 && risk > 0 && risk <= budget && margin > 0 && marginCap > 0 &&
                margin <= marginCap && spread >= 0 && stop > 0 && spread <= Math.Min(1.5, stop * 0.2);
        }
    }
}
