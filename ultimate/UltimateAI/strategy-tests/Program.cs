using System;
using System.Collections.Generic;
using System.Linq;
using cAlgo.Robots.UltimateAI;

internal static class Program
{
    private static int checks;
    private static void Check(bool ok, string message)
    { checks++; if (!ok) throw new InvalidOperationException("FAIL: " + message); }
    private static void Near(double actual, double expected, string message)
    { Check(Math.Abs(actual - expected) <= 1e-9 * Math.Max(1, Math.Abs(expected)), message + " actual=" + actual + " expected=" + expected); }
    private static IReadOnlyList<Candidate> Evaluate(StrategyFixture f, out string reason)
    { return StrategiesV2.Evaluate(f.Fast, f.Higher, f.Kind, f.Now, f.FastPeriod, f.HigherPeriod, f.Spread, out reason); }
    private static Candidate Signal(StrategyFixture f, string strategy, int direction = 1)
    {
        var values = Evaluate(f, out string reason);
        var signal = values.FirstOrDefault(s => s.Strategy == strategy && s.Direction == direction);
        Check(signal != null, strategy + " deterministic trigger direction=" + direction + " reason=" + reason + " observed=" + string.Join(",", values.Select(s => s.Strategy)));
        return signal;
    }
    private static void NoSignal(StrategyFixture f, string expectedReason, string test)
    { var values = Evaluate(f, out string reason); Check(values.Count == 0 && reason == expectedReason, test + " reason=" + reason); }

    public static int Main()
    {
        Check(StrategiesV2.Strategies.Length == 4 && StrategiesV2.Strategies.Distinct().Count() == 4, "bounded unique hypotheses");
        Check(StrategyEngine.Version == "UAI-1.0-research" && StrategyEngine.Strategies.Length == 6, "baseline remains available");
        foreach (var strategy in StrategiesV2.Strategies)
        {
            var f = StrategyFixtures.Create(strategy);
            var signal = Signal(f, strategy);
            Check(signal.SignalTime == f.Now && signal.SignalTime.Kind == DateTimeKind.Utc, strategy + " exact closed signal time");
            Near(signal.ReferencePrice, f.Fast.Last().Close, strategy + " reference close");
            Check(MathEx.Positive(signal.Atr) && MathEx.Positive(signal.StopDistance) && MathEx.Positive(signal.TargetDistance), strategy + " positive geometry");
            Check(signal.TargetDistance / signal.StopDistance >= 1.5 - 1e-12 && signal.TargetDistance / signal.StopDistance <= 3.01, strategy + " bounded reward/risk");
            Check(signal.StopDistance >= 12 * f.Spread && signal.TargetDistance >= 24 * f.Spread, strategy + " spread room");
            Check(MathEx.Finite(signal.Score) && signal.Score >= .1 && signal.Score <= 1, strategy + " finite ranking");
            var repeat = Signal(f, strategy);
            Check(signal.Key("TEST") == repeat.Key("TEST"), strategy + " stable idempotent key");
            Near(signal.Score, repeat.Score, strategy + " deterministic rank");
            var mirrored = Signal(StrategyFixtures.Transform(f, 1, true), strategy, -1);
            Near(mirrored.StopDistance, signal.StopDistance, strategy + " short mirrored stop");
            Near(mirrored.TargetDistance, signal.TargetDistance, strategy + " short mirrored target");
            foreach (double scale in new[] { .01, 10.0 })
            {
                var scaled = Signal(StrategyFixtures.Transform(f, scale, false), strategy);
                Near(scaled.StopDistance, signal.StopDistance * scale, strategy + " quote-scale stop");
                Near(scaled.TargetDistance, signal.TargetDistance * scale, strategy + " quote-scale target");
            }
            var futureFast = StrategyFixtures.Create(strategy);
            var last = futureFast.Fast.Last();
            futureFast.Fast[futureFast.Fast.Count - 1] = new MarketBar(futureFast.Now, last.Open, last.High, last.Low, last.Close, last.Volume);
            NoSignal(futureFast, "HISTORY_WARMUP_OR_INVALID", strategy + " unfinished fast rejected");
            var futureHigher = StrategyFixtures.Create(strategy); last = futureHigher.Higher.Last();
            futureHigher.Higher[futureHigher.Higher.Count - 1] = new MarketBar(futureHigher.Now, last.Open, last.High, last.Low, last.Close);
            NoSignal(futureHigher, "HISTORY_WARMUP_OR_INVALID", strategy + " unfinished higher rejected");
        }

        foreach (int minutes in StrategiesV2.SupportedFastMinutes)
        {
            foreach (AssetKind kind in Enum.GetValues(typeof(AssetKind)))
            {
                var applicable = StrategiesV2.Strategies.Where(s => StrategiesV2.IsApplicable(s, kind, minutes)).ToArray();
                Check(kind == AssetKind.Unknown ? applicable.Length == 0 : minutes <= 5 && kind != AssetKind.Forex ? applicable.Length == 0 : applicable.Length > 0,
                    "explicit class/timeframe applicability " + kind + "/" + minutes);
            }
            if (minutes <= 60)
                Signal(StrategyFixtures.Create("V2_FX_RANGE_FAILURE", minutes), "V2_FX_RANGE_FAILURE");
            if (minutes >= 15)
                Signal(StrategyFixtures.Create("V2_TREND_PULLBACK", minutes), "V2_TREND_PULLBACK");
            if (minutes >= 60)
                Signal(StrategyFixtures.Create("V2_CHANNEL_TREND", minutes), "V2_CHANNEL_TREND");
        }
        Check(!StrategiesV2.IsApplicable("V2_FX_RANGE_FAILURE", AssetKind.Crypto, 1), "FX specialization");
        Check(!StrategiesV2.IsApplicable("V2_FX_RANGE_FAILURE", AssetKind.Forex, 240), "range excludes H4");
        Check(!StrategiesV2.IsApplicable("V2_CHANNEL_TREND", AssetKind.Forex, 30), "FX channel uses longer horizon");
        Check(!StrategiesV2.IsApplicable("V2_COMPRESSION_RELEASE", AssetKind.Forex, 60), "compression separate asset family");
        Check(!StrategiesV2.IsApplicable("other", AssetKind.Forex, 60) && !StrategiesV2.IsApplicable(StrategiesV2.Strategies[0], (AssetKind)999, 60), "unknown arm/class rejected");

        var invalid = StrategyFixtures.Create("V2_FX_RANGE_FAILURE");
        invalid.Fast = invalid.Fast.Take(StrategiesV2.FastWarmup - 1).ToList();
        NoSignal(invalid, "HISTORY_WARMUP_OR_INVALID", "fast warmup");
        invalid = StrategyFixtures.Create("V2_FX_RANGE_FAILURE"); invalid.Higher = invalid.Higher.Take(StrategiesV2.HigherWarmup - 1).ToList();
        NoSignal(invalid, "HISTORY_WARMUP_OR_INVALID", "higher warmup");
        invalid = StrategyFixtures.Create("V2_FX_RANGE_FAILURE"); invalid.Fast[5] = invalid.Fast[4];
        NoSignal(invalid, "HISTORY_WARMUP_OR_INVALID", "duplicate timestamp");
        invalid = StrategyFixtures.Create("V2_FX_RANGE_FAILURE"); var b = invalid.Fast[5];
        invalid.Fast[5] = new MarketBar(b.Time, b.Open, b.Low, b.High, b.Close);
        NoSignal(invalid, "HISTORY_WARMUP_OR_INVALID", "malformed OHLC");
        invalid = StrategyFixtures.Create("V2_FX_RANGE_FAILURE"); invalid.Now += TimeSpan.FromHours(3);
        NoSignal(invalid, "STALE_BAR", "stale fast");
        invalid = StrategyFixtures.Create("V2_FX_RANGE_FAILURE"); invalid.Fast.RemoveAt(invalid.Fast.Count - 2);
        NoSignal(invalid, "RECENT_SESSION_GAP", "entry after recent missing candle");
        invalid = StrategyFixtures.Create("V2_FX_RANGE_FAILURE"); invalid.Spread = 1;
        NoSignal(invalid, "SPREAD_TO_VOLATILITY", "economic spread barrier");
        foreach (double spread in new[] { double.NaN, double.PositiveInfinity, -.01 })
        {
            invalid = StrategyFixtures.Create("V2_FX_RANGE_FAILURE"); invalid.Spread = spread;
            NoSignal(invalid, "INVALID_ASSET_QUOTE_OR_TIMEFRAME", "invalid quote");
        }
        invalid = StrategyFixtures.Create("V2_FX_RANGE_FAILURE"); invalid.Kind = AssetKind.Unknown;
        NoSignal(invalid, "INVALID_ASSET_QUOTE_OR_TIMEFRAME", "unknown class");
        invalid = StrategyFixtures.Create("V2_FX_RANGE_FAILURE"); invalid.Now = DateTime.SpecifyKind(invalid.Now, DateTimeKind.Local);
        NoSignal(invalid, "INVALID_ASSET_QUOTE_OR_TIMEFRAME", "local decision time");
        invalid = StrategyFixtures.Create("V2_FX_RANGE_FAILURE"); invalid.HigherPeriod = invalid.FastPeriod;
        NoSignal(invalid, "INVALID_ASSET_QUOTE_OR_TIMEFRAME", "no independent higher period");
        invalid = StrategyFixtures.Create("V2_FX_RANGE_FAILURE"); invalid.FastPeriod = TimeSpan.FromMinutes(2);
        NoSignal(invalid, "INVALID_ASSET_QUOTE_OR_TIMEFRAME", "unplanned fast interval");
        invalid = StrategyFixtures.Create("V2_FX_RANGE_FAILURE"); invalid.HigherPeriod = TimeSpan.FromMinutes(91);
        NoSignal(invalid, "INVALID_ASSET_QUOTE_OR_TIMEFRAME", "nonintegral higher interval");

        // End-to-end handoff into the exact production planner, including refusal
        // to force an unaffordable minimum lot or invent larger protection.
        var fixture = StrategyFixtures.Create("V2_FX_RANGE_FAILURE");
        var candidate = Signal(fixture, "V2_FX_RANGE_FAILURE");
        var spec = new InstrumentSpec { Symbol = "TEST", Kind = AssetKind.Forex, TickSize = .001, PipSize = .01,
            MinUnits = 1, MaxUnits = 100, StepUnits = 1, MoneyPerPriceUnit = 1 };
        OrderPlan Plan(double targetFloor = .5) => OrderPlanner.Plan(spec, candidate, candidate.ReferencePrice - .0005,
            candidate.ReferencePrice + .0005, 2, 100, targetFloor, 1.0, .001, 0, units => .005 * units, units => units);
        var plan = Plan();
        Check(plan.Accepted && plan.Risk <= 2 + 1e-12 && plan.ExpectedNetTarget >= .5 && plan.Units >= spec.MinUnits, "shared planner accepts viable V2 signal " + plan.Reason);
        Near(plan.Units, Math.Floor(plan.Units), "actual volume grid");
        Check(!Plan(1000).Accepted, "dollar target cannot be manufactured");
        spec.MinUnits = spec.MaxUnits = 1000;
        Check(!Plan().Accepted, "minimum lot risk remains binding");
        spec.MinUnits = 1; spec.MaxUnits = 100; spec.MinStopDistance = 100;
        Check(!Plan().Accepted && Plan().Reason == "BROKER_PROTECTION_MINIMUM", "broker minimum does not silently widen stop");

        Console.WriteLine("PASS " + checks + " focused V2 strategy checks; four deterministic long/short hypotheses; no market performance claims.");
        return 0;
    }
}
