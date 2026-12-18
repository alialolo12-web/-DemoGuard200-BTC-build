using System;
using System.Collections.Generic;
using System.Linq;

namespace cAlgo.Robots.UltimateAI
{
    /// <summary>
    /// Four fixed research hypotheses, not a trained model or a profitability claim.
    /// Formulas and applicability were declared in reports/v2_research_sources.md
    /// before observing the new validation outcomes. Every input candle is closed.
    /// Candidate distances still require the shared production OrderPlanner.
    /// </summary>
    public static class StrategiesV2
    {
        public const string Version = "UAI-2.0-fixed-hypotheses";
        public const int FastWarmup = 160, HigherWarmup = 80;
        public static readonly string[] Strategies =
        {
            "V2_CHANNEL_TREND", "V2_FX_RANGE_FAILURE", "V2_COMPRESSION_RELEASE", "V2_TREND_PULLBACK"
        };
        public static readonly int[] SupportedFastMinutes = { 1, 5, 15, 30, 60, 240 };

        public static bool IsApplicable(string strategy, AssetKind kind, int fastMinutes)
        {
            if (!Enum.IsDefined(typeof(AssetKind), kind) || kind == AssetKind.Unknown ||
                Array.IndexOf(SupportedFastMinutes, fastMinutes) < 0) return false;
            switch (strategy)
            {
                case "V2_CHANNEL_TREND": return kind == AssetKind.Forex ? fastMinutes >= 60 : fastMinutes >= 30;
                case "V2_FX_RANGE_FAILURE": return kind == AssetKind.Forex && fastMinutes <= 60;
                case "V2_COMPRESSION_RELEASE": return kind != AssetKind.Forex && fastMinutes >= 15;
                case "V2_TREND_PULLBACK": return fastMinutes >= 15;
                default: return false;
            }
        }

        private static double Mean(IReadOnlyList<MarketBar> bars, int end, int length)
        { double sum = 0; for (int i = end - length + 1; i <= end; i++) sum += bars[i].Close; return sum / length; }

        private static double TrueRange(IReadOnlyList<MarketBar> bars, int i)
        {
            return Math.Max(bars[i].High - bars[i].Low,
                Math.Max(Math.Abs(bars[i].High - bars[i - 1].Close), Math.Abs(bars[i].Low - bars[i - 1].Close)));
        }

        private static double Atr(IReadOnlyList<MarketBar> bars, int end, int length)
        { double sum = 0; for (int i = end - length + 1; i <= end; i++) sum += TrueRange(bars, i); return sum / length; }

        private static double Efficiency(IReadOnlyList<MarketBar> bars, int end, int length)
        {
            double path = 0;
            for (int i = end - length + 1; i <= end; i++) path += Math.Abs(bars[i].Close - bars[i - 1].Close);
            return path > 0 ? Math.Abs(bars[end].Close - bars[end - length].Close) / path : 0;
        }

        private static void Channel(IReadOnlyList<MarketBar> bars, int end, int length, out double high, out double low)
        {
            high = double.MinValue; low = double.MaxValue;
            for (int i = end - length + 1; i <= end; i++) { high = Math.Max(high, bars[i].High); low = Math.Min(low, bars[i].Low); }
        }

        private static bool ClosedSeries(IReadOnlyList<MarketBar> bars, TimeSpan period, DateTime now, int warmup)
        {
            if (bars == null || bars.Count < warmup || period <= TimeSpan.Zero) return false;
            for (int i = 0; i < bars.Count; i++)
            {
                var bar = bars[i];
                // Subtract ticks to avoid throwing on a malformed date near DateTime.MaxValue.
                if (!bar.Valid || bar.Time.Ticks > now.Ticks - period.Ticks ||
                    (i > 0 && bar.Time <= bars[i - 1].Time)) return false;
            }
            return true;
        }

        public static IReadOnlyList<Candidate> Evaluate(IReadOnlyList<MarketBar> fast, IReadOnlyList<MarketBar> higher,
            AssetKind kind, DateTime now, TimeSpan fastPeriod, TimeSpan higherPeriod, double spread)
        { return Evaluate(fast, higher, kind, now, fastPeriod, higherPeriod, spread, out _); }

        public static IReadOnlyList<Candidate> Evaluate(IReadOnlyList<MarketBar> fast, IReadOnlyList<MarketBar> higher,
            AssetKind kind, DateTime now, TimeSpan fastPeriod, TimeSpan higherPeriod, double spread, out string reason)
        {
            var result = new List<Candidate>();
            reason = "INVALID_ASSET_QUOTE_OR_TIMEFRAME";
            if (now.Kind == DateTimeKind.Local || !Enum.IsDefined(typeof(AssetKind), kind) || kind == AssetKind.Unknown ||
                !MathEx.Finite(spread) || spread < 0 || fastPeriod <= TimeSpan.Zero ||
                fastPeriod.Ticks % TimeSpan.TicksPerMinute != 0 ||
                higherPeriod <= fastPeriod || higherPeriod > TimeSpan.FromDays(1) || higherPeriod.Ticks % fastPeriod.Ticks != 0)
                return result;
            int minutes = (int)fastPeriod.TotalMinutes;
            if (Array.IndexOf(SupportedFastMinutes, minutes) < 0) return result;
            reason = "HISTORY_WARMUP_OR_INVALID";
            if (!ClosedSeries(fast, fastPeriod, now, FastWarmup) || !ClosedSeries(higher, higherPeriod, now, HigherWarmup)) return result;
            int n = fast.Count - 1, h = higher.Count - 1;
            if (now - (fast[n].Time + fastPeriod) > fastPeriod || now - (higher[h].Time + higherPeriod) > higherPeriod)
            { reason = "STALE_BAR"; return result; }
            // Session-aware: reject the first bar following a gap, but do not demand
            // five continuous H4 bars from an exchange with a shorter trading session.
            if (fast[n].Time - fast[n - 1].Time != fastPeriod)
            { reason = "RECENT_SESSION_GAP"; return result; }
            if (!Strategies.Any(s => IsApplicable(s, kind, minutes)))
            { reason = "ASSET_TIMEFRAME_NOT_APPLICABLE"; return result; }

            double atr = Atr(fast, n, 20), priorAtr = Atr(fast, n - 1, 20), longAtr = Atr(fast, n - 1, 80);
            double higherAtr = Atr(higher, h, 20), price = fast[n].Close;
            if (!new[] { atr, priorAtr, longAtr, higherAtr }.All(MathEx.Positive) || atr / price > AssetProfile.For(kind).MaxAtrFraction)
            { reason = "VOLATILITY_INVALID_OR_EXTREME"; return result; }
            if (spread > .12 * atr)
            { reason = "SPREAD_TO_VOLATILITY"; return result; }
            if (TrueRange(fast, n) > 4 * longAtr || atr > 2.5 * longAtr)
            { reason = "VOLATILITY_SHOCK"; return result; }

            double er = Efficiency(fast, n, 64);
            double higherMean16 = Mean(higher, h, 16), higherMean64 = Mean(higher, h, 64);
            double higherTrend = (higherMean16 - higherMean64) / higherAtr;
            double higherSlope = (higherMean16 - Mean(higher, h - 4, 16)) / higherAtr;
            double mean16 = Mean(fast, n, 16), mean64 = Mean(fast, n, 64), priorMean16 = Mean(fast, n - 1, 16);
            double body = price - fast[n].Open, range = fast[n].High - fast[n].Low;
            if (!MathEx.Positive(range)) { reason = "NO_QUALIFIED_PATTERN"; return result; }

            void Add(string strategy, string regime, int direction, double stop, double target)
            {
                // These price-only checks supplement, never replace, actual fees,
                // margin, volume minima and net reward/risk in OrderPlanner.Plan.
                if (!MathEx.Positive(stop) || !MathEx.Positive(target) || stop < 12 * spread || target < 24 * spread ||
                    target < 1.5 * stop || target > 3.01 * stop || stop > 4 * Math.Max(atr, longAtr)) return;
                result.Add(new Candidate
                {
                    Strategy = strategy, Regime = regime, Direction = direction,
                    SignalTime = MathEx.Utc(fast[n].Time + fastPeriod), ReferencePrice = price,
                    StopDistance = stop, TargetDistance = target, Atr = atr, Efficiency = er,
                    // A geometry ranking, not a calibrated probability or learned edge.
                    Score = MathEx.Clamp(.5 + .1 * Math.Min(3, target / stop) - Math.Min(.1, spread / atr), .1, 1)
                });
            }

            Channel(fast, n - 1, 64, out double high64, out double low64);
            Channel(fast, n - 2, 64, out double previousHigh64, out double previousLow64);
            Channel(fast, n - 1, 48, out double high48, out double low48);
            Channel(fast, n - 1, 20, out double high20, out double low20);
            Channel(fast, n - 2, 20, out double previousHigh20, out double previousLow20);
            Channel(fast, n - 1, 3, out double pullbackHigh, out double pullbackLow);

            foreach (int d in new[] { 1, -1 })
            {
                double closeLocation = d > 0 ? (price - fast[n].Low) / range : (fast[n].High - price) / range;
                double breakout64 = d > 0 ? price - high64 : low64 - price;
                bool fresh64 = d > 0 ? fast[n - 1].Close <= previousHigh64 : fast[n - 1].Close >= previousLow64;
                if (IsApplicable("V2_CHANNEL_TREND", kind, minutes) &&
                    d * higherTrend >= .50 && d * higherSlope > 0 && er >= .25 &&
                    d * (price - fast[n - 128].Close) >= 2 * atr && fresh64 &&
                    breakout64 > .10 * atr && breakout64 <= atr && d * body >= .25 * atr && closeLocation >= .70)
                    Add("V2_CHANNEL_TREND", "V2_TREND", d, 2.5 * atr, 7.5 * atr);

                double width48 = high48 - low48, midpoint48 = (high48 + low48) / 2;
                double rejectionDepth = d > 0 ? low48 - fast[n].Low : fast[n].High - high48;
                double recovery = d > 0 ? price - low48 : high48 - price;
                if (IsApplicable("V2_FX_RANGE_FAILURE", kind, minutes) && er <= .25 && Math.Abs(higherTrend) <= .65 &&
                    width48 >= 4 * atr && width48 <= 16 * atr &&
                    fast[n - 1].Close >= low48 && fast[n - 1].Close <= high48 &&
                    rejectionDepth >= .10 * atr && recovery >= .20 * atr && recovery <= .40 * width48 && d * body >= .10 * atr)
                {
                    double extreme = d > 0 ? fast[n].Low : fast[n].High;
                    double stop = Math.Max(1.25 * atr, d * (price - extreme) + .25 * atr);
                    double target = d * (midpoint48 - price);
                    if (stop <= 2.5 * atr && target >= 1.5 * stop)
                        Add("V2_FX_RANGE_FAILURE", "V2_RANGE_REJECTION", d, stop, target);
                }

                double breakout20 = d > 0 ? price - high20 : low20 - price;
                bool fresh20 = d > 0 ? fast[n - 1].Close <= previousHigh20 : fast[n - 1].Close >= previousLow20;
                if (IsApplicable("V2_COMPRESSION_RELEASE", kind, minutes) &&
                    Atr(fast, n - 1, 10) <= .75 * longAtr && high20 - low20 <= 6 * longAtr &&
                    d * (higher[h].Close - higherMean64) >= 0 && fresh20 &&
                    breakout20 > .10 * priorAtr && breakout20 <= 1.25 * longAtr &&
                    TrueRange(fast, n) >= 1.2 * priorAtr && TrueRange(fast, n) <= 3 * longAtr &&
                    d * body >= .50 * range && closeLocation >= .75)
                    Add("V2_COMPRESSION_RELEASE", "V2_COMPRESSION_RELEASE", d, 2.25 * longAtr, 6.75 * longAtr);

                if (IsApplicable("V2_TREND_PULLBACK", kind, minutes) &&
                    d * higherTrend >= .75 && d * higherSlope > 0 && er >= .30 &&
                    d * (mean16 - mean64) >= .50 * atr && d * (price - mean64) > 0 &&
                    d * (fast[n - 1].Close - priorMean16) <= 0 && d * (price - mean16) > 0 &&
                    d * (fast[n - 1].Close - fast[n - 4].Close) <= -.50 * atr &&
                    Atr(fast, n - 1, 6) <= 1.15 * priorAtr && d * body >= .20 * atr && d * body <= 1.5 * atr)
                {
                    double extreme = d > 0 ? pullbackLow : pullbackHigh;
                    double stop = Math.Max(1.75 * atr, d * (price - extreme) + .25 * atr);
                    if (stop <= 3.5 * atr)
                        Add("V2_TREND_PULLBACK", "V2_TREND_PULLBACK", d, stop, 2.5 * stop);
                }
            }
            reason = result.Count == 0 ? "NO_QUALIFIED_PATTERN" : "CANDIDATE";
            return result.OrderByDescending(x => x.Score).ThenBy(x => x.Strategy, StringComparer.Ordinal).ThenBy(x => x.Direction).ToArray();
        }
    }
}
