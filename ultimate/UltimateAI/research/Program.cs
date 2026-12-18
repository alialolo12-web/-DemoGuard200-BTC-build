// Shared-source historical execution simulator. These are MODEL fills, never broker fills.
// Signals, sizing, correlation and causal arm ranking compile directly from production Core.cs.
using System.Globalization;
using System.Text.Json;
using cAlgo.Robots.UltimateAI;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length > 0 && args[0] == "--selftest") { SelfTests.Run(); return; }
var root = args.Length > 0 ? Path.GetFullPath(args[0]) : Directory.GetCurrentDirectory();
var output = args.Length > 1 ? Path.GetFullPath(args[1]) : Path.Combine(root, "../reports/research_results.json");
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
var config = new ResearchConfig();
var datasets = new List<Dataset>();
foreach (var name in new[] { "historical", "recent", "crypto", "crossasset" })
{
    var path = Path.Combine(root, "data", name);
    if (Directory.Exists(path) && Directory.GetFiles(path, "*.csv").Length > 0)
        datasets.Add(Dataset.Load(name, path));
}
if (!datasets.Any(d => d.Name == "historical") || !datasets.Any(d => d.Name == "recent"))
    throw new InvalidDataException("Recovered historical and recent FX quotes are required.");
var allResults = new List<ReplayResult>();
var folds = new List<FoldResult>();
foreach (var data in datasets)
{
    data.Prepare();
    var phases = data.Name switch
    {
        "historical" => new[] { new Phase("2019-H1", "2019-01-01", "2019-07-01"), new Phase("2019-H2", "2019-07-01", "2020-01-01"),
                               new Phase("2020-H1", "2020-01-01", "2020-07-01"), new Phase("2020-H2", "2020-07-01", "2021-01-01") },
        "recent" => new[] { new Phase("2026-Jan-May", "2026-01-01", "2026-06-01"), new Phase("2026-Jun-Aug", "2026-06-01", "2026-09-01"),
                           new Phase("2026-Sep-Dec11", "2026-09-01", "2026-12-12") },
        _ => new[] { new Phase("2024-H1", "2024-01-01", "2024-07-01"), new Phase("2024-H2", "2024-07-01", "2025-01-01"),
                     new Phase("2025-H1", "2025-01-01", "2025-07-01"), new Phase("2025-H2", "2025-07-01", "2026-01-01") }
    };
    foreach (var phase in phases)
        foreach (var profile in new[] { "base", "stress" })
            foreach (var arm in StrategyEngine.Strategies.Concat(new[] { "ADAPTIVE_ALL" }))
            {
                var result = Replay.Run(data, phase, profile, arm, config);
                allResults.Add(result);
                Console.WriteLine($"REPLAY {data.Name} {phase.Name} {profile} {arm} closed={result.ClosedTrades} net={result.EquityPnl:F3} PF={result.ProfitFactor} DD={result.MaximumDrawdownPercent:F2}");
            }
    // Selection uses ONLY the immediately preceding training segment, both cost profiles.
    // No test-period threshold search, no changing rules after an unfavorable comparison.
    for (int i = 1; i < phases.Length; i++)
    {
        var training = allResults.Where(r => r.Dataset == data.Name && r.Phase == phases[i - 1].Name && r.Arm != "ADAPTIVE_ALL").ToArray();
        var qualified = StrategyEngine.Strategies.Where(arm => training.Where(r => r.Arm == arm).All(r =>
            r.ClosedTrades >= 30 && r.EquityPnl > 0 && r.ProfitFactor >= 1.05 && r.MaximumDrawdownPercent <= 20 && r.MeanR > 0)).ToArray();
        var chosen = qualified.OrderByDescending(arm => training.Where(r => r.Arm == arm).Min(r => r.MeanR ?? -99)).ThenBy(x => x).FirstOrDefault();
        var fold = new FoldResult { Dataset = data.Name, Training = phases[i - 1].Name, Test = phases[i].Name,
            QualifiedStrategies = qualified, SelectedStrategy = chosen,
            TestResults = new[] { "base", "stress" }.Select(profile => Replay.Run(data, phases[i], profile, chosen ?? "NO_TRAINING_QUALIFIER", config)).ToArray() };
        folds.Add(fold);
        Console.WriteLine($"WALK_FORWARD {data.Name} {fold.Training} -> {fold.Test} selected={chosen ?? "NONE"}");
    }
}
var settings = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
File.WriteAllText(output, JsonSerializer.Serialize(new
{
    schema = 1,
    status = "HISTORICAL_MODEL_REPLAY_NOT_BROKER_VALIDATION",
    engine = StrategyEngine.Version,
    generatedUtc = DateTime.UtcNow,
    config,
    datasets = datasets.Select(d => d.Description()),
    limitations = new[] {
        "Previously accessed FX periods are chronological out-of-fit comparisons, not independently untouched holdouts.",
        "FX data are Dukascopy executable-side M15 candles, not the user's broker and not native cTrader ticks.",
        "Crypto is Binance spot USDT hourly last-trade OHLCV with explicitly modeled spread and CFD-like margin. It is an auxiliary proxy, not BTCUSD/ETHUSD broker execution.",
        "Crossasset H1/H4 uses real Dukascopy separate bid/ask for XAUUSD,XAGUSD,LIGHTCMDUSD,USA500IDXUSD,AAPLUSUSD,BTCUSD,ETHUSD; user-broker contract grids/fees/margin remain declared proxies.",
        "Broker minimum volume, leverage, commission, carry and slippage are declared modeling assumptions. Runtime reads the real broker metadata.",
        "Stop-first is used for bars that touch both SL and TP. Gaps execute at the worse open for stops; targets never receive favorable gap improvement.",
        "There are no ordinary timed exits. Unresolved positions remain open and are marked separately at segment end.",
        "Every research segment starts a hypothetical $200 account for comparisons. This does not reset any actual account.",
        "Daily 5% and peak 20% drawdown pause new entries; they do not manufacture timed exits. Margin stopout is not fully simulated.",
        "Drawdown is observed on executable bar opens and after modeled fills; true intrabar tick peaks/lows may be worse.",
        "Missing historical economic news is not filled in. No real news prediction, exchange order book or native broker execution is tested.",
        "Bootstrap resamples dependent blocks of realized trade R; it is a sensitivity diagnostic, not a forecast probability or new-market test.",
        "Scalping is inactive on M15 and H1 by the shared strategy design; zero scalping trades are an expected untested-timeframe result."
    },
    results = allResults,
    walkForward = folds,
    actualBrokerOrders = 0,
    nativeCTraderBacktests = 0
}, settings) + "\n");
Console.WriteLine($"WROTE {output} results={allResults.Count} folds={folds.Count}");

record Phase(string Name, DateTime Start, DateTime End)
{
    public Phase(string n, string a, string b) : this(n, DateTime.SpecifyKind(DateTime.Parse(a), DateTimeKind.Utc), DateTime.SpecifyKind(DateTime.Parse(b), DateTimeKind.Utc)) { }
}
sealed class ResearchConfig
{
    public double InitialEquity { get; set; } = 200;
    public double RiskPercent { get; set; } = .75;
    public double PortfolioRiskPercent { get; set; } = 6;
    public double ClassRiskPercent { get; set; } = 4;
    public double CorrelatedRiskPercent { get; set; } = 3;
    public double CorrelationThreshold { get; set; } = .70;
    public int CarryReserveDays { get; set; } = 3;
    public double UsedMarginPercent { get; set; } = 40;
    public double MinimumNetTarget { get; set; } = .50;
    public double MinimumNetRewardRisk { get; set; } = 1;
    public double DailyLossPercent { get; set; } = 5;
    public double MaximumDrawdownPercent { get; set; } = 20;
    public int MaximumPositions { get; set; } = 8;
    public int DailyEntryCap { get; set; } = 300;
    public int WeeklyEntryCap { get; set; } = 1500;
    public double FxLeverageProxy { get; set; } = 100;
    public double CryptoLeverageProxy { get; set; } = 2;
    public string CostModel { get; set; } = "FX base: observed spread, RT $7/100000 base units,0.1 pip slippage per side,1 pip/day carry; stress adds1 pip spread,RT$10/100000,0.4pip slip,2pip/day. Crypto base:10bps total spread,RT10bps fee,2bps slip per side,5% annual carry; stress25bps spread,20bps fee,5bps slip,10%carry. All cost/leverage/volume assumptions are research proxies.";
}
readonly record struct Quote(DateTime Time, MarketBar Bid, MarketBar Ask)
{
    public Quote Widen(double distance) => new(Time,
        new MarketBar(Time, Bid.Open - distance / 2, Bid.High - distance / 2, Bid.Low - distance / 2, Bid.Close - distance / 2, Bid.Volume),
        new MarketBar(Time, Ask.Open + distance / 2, Ask.High + distance / 2, Ask.Low + distance / 2, Ask.Close + distance / 2, Ask.Volume));
}
sealed class Series
{
    public string Symbol = "";
    public AssetKind Kind;
    public bool TradeCandlesOnly;
    public List<Quote> Quotes = new();
    public List<MarketBar> Bars = new();
    public List<MarketBar> Higher = new();
    public Dictionary<DateTime, int> Index = new();
    public double Pip => Kind == AssetKind.Forex ? (Symbol.EndsWith("JPY") ? .01 : .0001) : Kind == AssetKind.Index ? .1 : .01;
    public double Tick => Kind == AssetKind.Forex ? Pip / 10 : Kind == AssetKind.Metal || Kind == AssetKind.Energy ? .001 : .01;
    public double MinimumUnits => Kind switch
    {
        AssetKind.Forex => 1000,
        AssetKind.Crypto => TradeCandlesOnly ? (Symbol.StartsWith("BTC") ? .0001 : .001) : (Symbol.StartsWith("BTC") ? .001 : .01),
        AssetKind.Metal => Symbol.StartsWith("XAU") ? 1 : 50,
        AssetKind.Energy => 10, AssetKind.Index => .1, AssetKind.Equity => 1,
        _ => throw new InvalidDataException("Unknown proxy contract class")
    };
    public double Conversion(double price) => Kind == AssetKind.Forex && Symbol.StartsWith("USD") ? 1 / price : 1;
    public double SpreadMarkup(Quote q, string profile)
    {
        if (Kind == AssetKind.Forex) return profile == "stress" ? Pip : 0;
        if (TradeCandlesOnly) return q.Bid.Open * (profile == "stress" ? .0025 : .0010);
        return profile == "stress" ? q.Bid.Open * (Kind == AssetKind.Crypto ? .0015 : .0002) : 0;
    }
    public double Slip(double price, string profile) => Kind == AssetKind.Forex ? Pip * (profile == "stress" ? .4 : .1)
        : Kind == AssetKind.Crypto ? price * (profile == "stress" ? .0005 : .0002)
        : Math.Max(2 * Tick, price * (profile == "stress" ? .0002 : .00005));
    public double Fee(double units, double price, string profile) => Kind == AssetKind.Forex ? units / 100000 * (profile == "stress" ? 10 : 7)
        : Kind == AssetKind.Crypto ? units * price * (profile == "stress" ? .002 : .001)
        : Kind == AssetKind.Equity ? Math.Max(profile == "stress" ? .20 : .10, units * (profile == "stress" ? .04 : .02)) : 0;
    public double Carry(double units, double price, string profile, int days) => Kind == AssetKind.Forex ? units * Pip * Conversion(price) * (profile == "stress" ? 2 : 1) * days
        : units * price * (Kind == AssetKind.Crypto ? (profile == "stress" ? .10 : .05) : (profile == "stress" ? .12 : .08)) / 365 * days;
    public double Leverage(ResearchConfig config) => Kind switch
    {
        AssetKind.Forex => config.FxLeverageProxy, AssetKind.Crypto => config.CryptoLeverageProxy,
        AssetKind.Metal => Symbol.StartsWith("XAU") ? 20 : 10, AssetKind.Energy => 10, AssetKind.Index => 20, AssetKind.Equity => 5,
        _ => throw new InvalidDataException("Unknown proxy leverage")
    };
    public double Margin(double units, double price, ResearchConfig config) => units * price * Conversion(price) / Leverage(config);
    public InstrumentSpec Spec(double price) => new InstrumentSpec { Symbol = Symbol, Kind = Kind, PipSize = Pip,
        TickSize = Tick, MinUnits = MinimumUnits, StepUnits = MinimumUnits,
        MaxUnits = Kind == AssetKind.Crypto ? 100 : 1000000,
        MoneyPerPriceUnit = Conversion(price), MinStopDistance = 0, MinTargetDistance = 0 };
    public MarketBar[] Window(int index) => Bars.GetRange(Math.Max(0, index - 160), Math.Min(index, 160)).ToArray();
    public MarketBar[] HigherWindow(DateTime now, TimeSpan period)
    {
        int lo = 0, hi = Higher.Count;
        while (lo < hi) { int m = lo + (hi - lo) / 2; if (Higher[m].Time + period <= now) lo = m + 1; else hi = m; }
        return Higher.GetRange(Math.Max(0, lo - 160), Math.Min(lo, 160)).ToArray();
    }
}
record Evaluation(Series Series, int Index, Candidate[] Candidates, string Reason);
sealed class Frame
{
    public DateTime Time;
    public Dictionary<string, (Series Series, int Index)> Quotes = new();
    public Dictionary<string, List<Evaluation>> Evaluations = new();
}
sealed class Dataset
{
    public string Name = "";
    public TimeSpan Fast, Slow;
    public List<Series> Series = new();
    public List<Frame> Frames = new();
    public object Description() => new { Name, fastMinutes = Fast.TotalMinutes, higherMinutes = Slow.TotalMinutes,
        rows = Series.Sum(s => s.Quotes.Count), instruments = Series.Select(s => new { s.Symbol, kind = s.Kind.ToString(),
            rows = s.Quotes.Count, start = s.Quotes[0].Time, end = s.Quotes[^1].Time,
            flatCandles = s.Bars.Count(b => b.High == b.Low), tradeCandlesOnly = s.TradeCandlesOnly,
            proxyMinimumAndStepUnits = s.MinimumUnits, proxyLeverage = s.Leverage(new ResearchConfig()), proxyTickSize = s.Tick }).ToArray() };
    static List<MarketBar> Read(string path)
    {
        var bars = new List<MarketBar>();
        foreach (var line in File.ReadLines(path).Skip(1))
        {
            var c = line.Split(',');
            if (c.Length < 5) throw new InvalidDataException(path);
            var ts = DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(c[0])).UtcDateTime;
            var b = new MarketBar(ts, double.Parse(c[1]), double.Parse(c[2]), double.Parse(c[3]), double.Parse(c[4]), c.Length > 5 ? double.Parse(c[5]) : 0);
            if (!b.Valid || bars.Count > 0 && b.Time <= bars[^1].Time) throw new InvalidDataException($"Invalid/crossed chronological candle: {path} {ts}");
            bars.Add(b);
        }
        return bars;
    }
    public static Dataset Load(string name, string folder)
    {
        bool hourly = name == "crypto" || name == "crossasset";
        var data = new Dataset { Name = name, Fast = TimeSpan.FromMinutes(hourly ? 60 : 15), Slow = TimeSpan.FromMinutes(hourly ? 240 : 60) };
        foreach (var path in Directory.GetFiles(folder, name == "crypto" ? "*-trade.csv" : "*-bid.csv").OrderBy(x => x))
        {
            var symbol = Path.GetFileName(path).Split('-')[0].ToUpperInvariant();
            var bids = Read(path); var asks = name == "crypto" ? bids : Read(path.Replace("-bid.csv", "-ask.csv"));
            var lookup = asks.ToDictionary(x => x.Time);
            var kind = name == "crypto" ? AssetKind.Crypto : name != "crossasset" ? AssetKind.Forex : symbol switch
            {
                "BTCUSD" or "ETHUSD" => AssetKind.Crypto, "XAUUSD" or "XAGUSD" => AssetKind.Metal,
                "LIGHTCMDUSD" => AssetKind.Energy, "USA500IDXUSD" => AssetKind.Index, "AAPLUSUSD" => AssetKind.Equity,
                _ => throw new InvalidDataException("Unexpected crossasset instrument")
            };
            var series = new Series { Symbol = symbol, Kind = kind, TradeCandlesOnly = name == "crypto" };
            foreach (var b in bids)
                if (lookup.TryGetValue(b.Time, out var a) && b.Open <= a.Open + 1e-10 && b.Close <= a.Close + 1e-10 && b.High <= a.High + 1e-10 && b.Low <= a.Low + 1e-10)
                { series.Index.Add(b.Time, series.Quotes.Count); series.Quotes.Add(new Quote(b.Time, b, a)); series.Bars.Add(b); }
            if (series.Quotes.Count < .98 * Math.Max(bids.Count, asks.Count)) throw new InvalidDataException("Inadequate bid/ask coverage");
            if (series.Quotes.Any(q => q.Time.Ticks % data.Fast.Ticks != 0)) throw new InvalidDataException("Off-grid quote candle");
            if (name == "crossasset" && (series.Quotes[0].Time > new DateTime(2024, 1, 8, 0, 0, 0, DateTimeKind.Utc) ||
                series.Quotes[^1].Time < new DateTime(2025, 12, 25, 0, 0, 0, DateTimeKind.Utc))) throw new InvalidDataException("Incomplete crossasset date range");
            foreach (var group in series.Bars.GroupBy(b => new DateTime(b.Time.Ticks / data.Slow.Ticks * data.Slow.Ticks, DateTimeKind.Utc)))
            {
                var bs = group.ToArray();
                if (bs.Length != (int)(data.Slow.Ticks / data.Fast.Ticks) || bs[0].Time != group.Key || bs[^1].Time + data.Fast != group.Key + data.Slow) continue;
                series.Higher.Add(new MarketBar(group.Key, bs[0].Open, bs.Max(b => b.High), bs.Min(b => b.Low), bs[^1].Close, bs.Sum(b => b.Volume)));
            }
            data.Series.Add(series);
        }
        if (name != "crypto" && data.Series.Count != 7) throw new InvalidDataException("All seven FX series are required");
        return data;
    }
    public void Prepare()
    {
        var frames = new SortedDictionary<DateTime, Frame>();
        foreach (var series in Series)
        {
            int h = 0;
            for (int i = 0; i < series.Quotes.Count; i++)
            {
                var q = series.Quotes[i];
                if (!frames.TryGetValue(q.Time, out var f)) { f = new Frame { Time = q.Time }; frames.Add(q.Time, f); }
                f.Quotes.Add(series.Symbol, (series, i));
                while (h < series.Higher.Count && series.Higher[h].Time + Slow <= q.Time) h++;
                var fast = series.Window(i);
                var higher = series.Higher.GetRange(Math.Max(0, h - 100), Math.Min(h, 100)).ToArray();
                foreach (var profile in new[] { "base", "stress" })
                {
                    var adjusted = q.Widen(series.SpreadMarkup(q, profile));
                    var candidates = StrategyEngine.Evaluate(fast, higher, series.Kind, q.Time, Fast, Slow, adjusted.Ask.Open - adjusted.Bid.Open, out var reason);
                    if (!f.Evaluations.TryGetValue(profile, out var evaluations)) { evaluations = new List<Evaluation>(); f.Evaluations.Add(profile, evaluations); }
                    evaluations.Add(new Evaluation(series, i, candidates.ToArray(), reason));
                }
            }
            Console.WriteLine($"DATA_READY {Name} {series.Symbol} rows={series.Quotes.Count}");
        }
        Frames = frames.Values.ToList();
    }
}
sealed class Position
{
    public Series Series = null!; public Candidate Signal = null!; public OrderPlan Plan = null!;
    public DateTime EntryTime; public double Entry, Stop, Target, Fees;
    public int EntryIndex;
}
sealed class ClosedTrade
{
    public string Symbol { get; set; } = "";
    public string Strategy { get; set; } = "";
    public string Regime { get; set; } = "";
    public DateTime Entry { get; set; } public DateTime Exit { get; set; }
    public double Net { get; set; } public double R { get; set; }
    public string Reason { get; set; } = "";
}
sealed class ReplayResult
{
    public string Dataset { get; set; } = ""; public string Phase { get; set; } = ""; public string Profile { get; set; } = ""; public string Arm { get; set; } = "";
    public double StartEquity { get; set; } public double EndBalance { get; set; } public double EndEquity { get; set; } public double EquityPnl { get; set; }
    public double ClosedNetPnl { get; set; } public int ClosedTrades { get; set; } public int OpenAtEnd { get; set; }
    public int SimulatedFills { get; set; } public int BrokerOrders { get; set; }
    public double? WinPercent { get; set; } public double? ProfitFactor { get; set; } public double? ExpectedNetPerClosedTrade { get; set; }
    public double? MeanR { get; set; } public double? AverageWinLoss { get; set; }
    public double MaximumDrawdownPercent { get; set; } public double PeakEquity { get; set; }
    public double MaximumUsedMarginPercent { get; set; } public int MaxConcurrentPositions { get; set; }
    public int MaximumFillsInDay { get; set; } public double AverageFillsPerCalendarDay { get; set; }
    public bool DrawdownEntryHalt { get; set; }
    public Dictionary<string, int> Funnel { get; set; } = new();
    public Dictionary<string, Dictionary<string, int>> SymbolFunnel { get; set; } = new();
    public object[] Strategies { get; set; } = Array.Empty<object>();
    public object? MonteCarlo { get; set; }
    public List<ClosedTrade> Trades { get; set; } = new();
}
sealed class FoldResult
{
    public string Dataset { get; set; } = ""; public string Training { get; set; } = ""; public string Test { get; set; } = "";
    public string[] QualifiedStrategies { get; set; } = Array.Empty<string>(); public string? SelectedStrategy { get; set; }
    public ReplayResult[] TestResults { get; set; } = Array.Empty<ReplayResult>();
}
static class Replay
{
    static void Count(Dictionary<string, int> d, string key, int n = 1) { d.TryGetValue(key, out int v); d[key] = v + n; }
    static DateTime Week(DateTime t) => t.Date.AddDays(-((int)t.DayOfWeek + 6) % 7);
    public static ReplayResult Run(Dataset data, Phase phase, string profile, string arm, ResearchConfig cfg)
    {
        var r = new ReplayResult { Dataset = data.Name, Phase = phase.Name, Profile = profile, Arm = arm, StartEquity = cfg.InitialEquity };
        void SymbolCount(Series s, string key)
        {
            if (!r.SymbolFunnel.TryGetValue(s.Symbol, out var f)) { f = new Dictionary<string, int>(); r.SymbolFunnel.Add(s.Symbol, f); }
            Count(f, key);
        }
        var positions = new List<Position>(); var last = new Dictionary<string, Quote>();
        var outcomes = new Dictionary<string, ArmPerformance>();
        var dayCounts = new Dictionary<DateTime, int>(); var weekCounts = new Dictionary<DateTime, int>();
        double balance = cfg.InitialEquity, peak = cfg.InitialEquity, dayStart = cfg.InitialEquity, lastEquity = cfg.InitialEquity;
        DateTime day = DateTime.MinValue; bool dailyPaused = false, ddPaused = false;
        var frames = data.Frames.Where(f => f.Time >= phase.Start && f.Time < phase.End).ToArray();
        string PerformanceKey(Series s, Candidate c) => s.Kind + "|" + c.Strategy;
        ArmPerformance Performance(Series s, Candidate c)
        { var key = PerformanceKey(s, c); if (!outcomes.TryGetValue(key, out var p)) { p = new ArmPerformance { Key = key }; outcomes.Add(key, p); } return p; }
        double Pnl(Position p, double exit, DateTime at)
        {
            int days = Math.Max(0, (at.Date - p.EntryTime.Date).Days);
            return p.Plan.Units * p.Signal.Direction * (exit - p.Entry) * p.Series.Conversion(exit) - p.Fees - p.Series.Carry(p.Plan.Units, exit, profile, days);
        }
        double Equity(bool close)
        {
            double e = balance;
            foreach (var p in positions)
            {
                var q = last[p.Series.Symbol];
                double px = p.Signal.Direction > 0 ? (close ? q.Bid.Close : q.Bid.Open) : (close ? q.Ask.Close : q.Ask.Open);
                e += Pnl(p, px, close ? q.Time + data.Fast : q.Time);
            }
            return e;
        }
        void ObserveEquity(double e)
        {
            peak = Math.Max(peak, e); r.MaximumDrawdownPercent = Math.Max(r.MaximumDrawdownPercent, 100 * (peak - e) / peak);
            if (e <= peak * (1 - cfg.MaximumDrawdownPercent / 100)) ddPaused = true;
            if (e <= dayStart * (1 - cfg.DailyLossPercent / 100)) dailyPaused = true;
            lastEquity = e;
        }
        void Close(Position p, double px, DateTime at, string reason)
        {
            px -= p.Signal.Direction * p.Series.Slip(px, profile);
            double net = Pnl(p, px, at); balance += net;
            var trade = new ClosedTrade { Symbol = p.Series.Symbol, Strategy = p.Signal.Strategy, Regime = p.Signal.Regime,
                Entry = p.EntryTime, Exit = at, Net = net, R = net / p.Plan.Risk, Reason = reason };
            r.Trades.Add(trade); positions.Remove(p);
            Performance(p.Series, p.Signal).Observe(trade.R, at);
        }
        foreach (var frame in frames)
        {
            foreach (var (symbol, q) in frame.Quotes)
            { var raw = q.Series.Quotes[q.Index]; last[symbol] = raw.Widen(q.Series.SpreadMarkup(raw, profile)); }
            // Previous positions encountering a gap exit before this bar's entries.
            foreach (var p in positions.ToArray())
            {
                if (!frame.Quotes.ContainsKey(p.Series.Symbol)) continue;
                var q = last[p.Series.Symbol]; double op = p.Signal.Direction > 0 ? q.Bid.Open : q.Ask.Open;
                if (p.Signal.Direction * (op - p.Stop) <= 0) Close(p, op, frame.Time, "GAP_STOP");
                else if (p.Signal.Direction * (op - p.Target) >= 0) Close(p, p.Target, frame.Time, "GAP_TARGET_CAPPED");
            }
            double equity = Equity(false);
            if (frame.Time.Date != day) { day = frame.Time.Date; dayStart = equity; dailyPaused = false; }
            ObserveEquity(equity);
            var candidates = new List<(Evaluation E, Candidate C, double Rank)>();
            foreach (var e in frame.Evaluations[profile])
            {
                Count(r.Funnel, "SCANS"); Count(r.Funnel, "SCAN_" + e.Reason);
                SymbolCount(e.Series, "SCANS"); SymbolCount(e.Series, "SCAN_" + e.Reason);
                foreach (var c in e.Candidates)
                {
                    Count(r.Funnel, "CANDIDATES_ALL_ARMS");
                    SymbolCount(e.Series, "CANDIDATES_ALL_ARMS");
                    if (arm != "ADAPTIVE_ALL" && c.Strategy != arm) continue;
                    Count(r.Funnel, "CANDIDATES_SELECTED_ARMS");
                    SymbolCount(e.Series, "CANDIDATES_SELECTED_ARMS");
                    candidates.Add((e, c, c.Score * (arm == "ADAPTIVE_ALL" ? Performance(e.Series, c).Weight : 1)));
                }
            }
            foreach (var item in candidates.OrderByDescending(x => x.Rank).ThenBy(x => x.E.Series.Symbol).ThenBy(x => x.C.Strategy))
            {
                var e = item.E; var c = item.C; var s = e.Series; var q = last[s.Symbol];
                string? blocked = null;
                if (ddPaused) blocked = "MAX_DRAWDOWN_ENTRIES_PAUSED";
                else if (dailyPaused) blocked = "DAILY_LOSS_ENTRIES_PAUSED";
                else if (positions.Any(p => p.Series.Symbol == s.Symbol)) blocked = "SYMBOL_ALREADY_OPEN";
                else if (positions.Count >= cfg.MaximumPositions) blocked = "MAX_POSITIONS";
                else if (dayCounts.GetValueOrDefault(day) >= cfg.DailyEntryCap) blocked = "DAILY_ENTRY_CAP";
                else if (weekCounts.GetValueOrDefault(Week(day)) >= cfg.WeeklyEntryCap) blocked = "WEEKLY_ENTRY_CAP";
                else if (arm == "ADAPTIVE_ALL" && Performance(s, c).Weak) blocked = "WEAK_ARM_FROM_PAST_CLOSES";
                else if (Math.Abs(q.Bid.Open - c.ReferencePrice) > .25 * c.Atr) blocked = "SIGNAL_PRICE_DRIFT";
                if (blocked != null) { Count(r.Funnel, blocked); SymbolCount(s, blocked); continue; }
                equity = Equity(false);
                // Runtime conservatively retains original risk and any larger marked
                // distance back to stop, using current conversion and one exit fee.
                double ReservedRisk(Position p)
                {
                    var mark = last[p.Series.Symbol];
                    double price = p.Signal.Direction > 0 ? mark.Bid.Open : mark.Ask.Open;
                    double distance = p.Signal.Direction * (price - p.Stop);
                    return Math.Max(p.Plan.Risk, p.Plan.Units * Math.Max(0, distance) * p.Series.Conversion(price) + p.Series.Fee(p.Plan.Units, price, profile) / 2);
                }
                double riskEquity = Math.Min(balance, equity);
                double totalRisk = positions.Sum(ReservedRisk), classRisk = positions.Where(p => p.Series.Kind == s.Kind).Sum(ReservedRisk);
                double correlatedRisk = 0;
                foreach (var p in positions)
                {
                    var correlation = PortfolioMath.SignedCorrelation(s.HigherWindow(frame.Time, data.Slow), p.Series.HigherWindow(frame.Time, data.Slow), c.Direction, p.Signal.Direction, out int samples);
                    if (correlation >= cfg.CorrelationThreshold || !MathEx.Finite(correlation)) correlatedRisk += ReservedRisk(p);
                }
                double lossHeadroom = Math.Min(equity - dayStart * (1 - cfg.DailyLossPercent / 100), equity - peak * (1 - cfg.MaximumDrawdownPercent / 100));
                double allocation = Math.Min(riskEquity * cfg.RiskPercent / 100 * AssetProfile.For(s.Kind).RiskScale, lossHeadroom - totalRisk);
                double budget = Math.Min(allocation,
                    Math.Min(riskEquity * cfg.PortfolioRiskPercent / 100 - totalRisk,
                    Math.Min(riskEquity * cfg.ClassRiskPercent / 100 - classRisk, riskEquity * cfg.CorrelatedRiskPercent / 100 - correlatedRisk)));
                double usedMargin = positions.Sum(p => p.Series.Margin(p.Plan.Units, (last[p.Series.Symbol].Bid.Open + last[p.Series.Symbol].Ask.Open) / 2, cfg));
                double marginRoom = Math.Min((equity - usedMargin) * .9, riskEquity * cfg.UsedMarginPercent / 100 - usedMargin);
                if (budget <= 0) { Count(r.Funnel, "PORTFOLIO_CLASS_OR_CORRELATION_BUDGET"); SymbolCount(s, "PORTFOLIO_CLASS_OR_CORRELATION_BUDGET"); continue; }
                if (marginRoom <= 0) { Count(r.Funnel, "MARGIN_BUDGET"); SymbolCount(s, "MARGIN_BUDGET"); continue; }
                double mid = (q.Bid.Open + q.Ask.Open) / 2;
                var plan = OrderPlanner.Plan(s.Spec(mid), c, q.Bid.Open, q.Ask.Open, budget, marginRoom,
                    cfg.MinimumNetTarget, cfg.MinimumNetRewardRisk, s.Slip(mid, profile), s.Carry(1, mid, profile, cfg.CarryReserveDays),
                    units => s.Fee(units, mid, profile), units => s.Margin(units, mid, cfg));
                Count(r.Funnel, "PLAN_" + plan.Reason);
                SymbolCount(s, "PLAN_" + plan.Reason);
                if (!plan.Accepted) continue;
                double entry = (c.Direction > 0 ? q.Ask.Open : q.Bid.Open) + c.Direction * s.Slip(mid, profile);
                positions.Add(new Position { Series = s, Signal = c, Plan = plan, Entry = entry, EntryTime = frame.Time, EntryIndex = e.Index,
                    Stop = entry - c.Direction * plan.StopDistance, Target = entry + c.Direction * plan.TargetDistance, Fees = s.Fee(plan.Units, entry, profile) });
                r.SimulatedFills++; Count(dayCounts, day); Count(weekCounts, Week(day));
                r.MaxConcurrentPositions = Math.Max(r.MaxConcurrentPositions, positions.Count);
                r.MaximumUsedMarginPercent = Math.Max(r.MaximumUsedMarginPercent, 100 * (usedMargin + plan.Margin) / equity);
                ObserveEquity(Equity(false));
            }
            // All new orders have been decided without this bar's future high/low.
            // SL-first handles unknowable OHLC event order conservatively.
            foreach (var p in positions.ToArray())
            {
                if (!frame.Quotes.ContainsKey(p.Series.Symbol)) continue;
                var q = last[p.Series.Symbol]; var side = p.Signal.Direction > 0 ? q.Bid : q.Ask;
                bool stop = p.Signal.Direction > 0 ? side.Low <= p.Stop : side.High >= p.Stop;
                bool target = p.Signal.Direction > 0 ? side.High >= p.Target : side.Low <= p.Target;
                if (stop) Close(p, p.Stop, frame.Time + data.Fast, target ? "BOTH_TOUCHED_STOP_FIRST" : "STOP");
                else if (target) Close(p, p.Target, frame.Time + data.Fast, "TARGET");
            }
            ObserveEquity(Equity(true));
        }
        r.EndBalance = balance; r.EndEquity = lastEquity; r.EquityPnl = lastEquity - cfg.InitialEquity;
        r.ClosedNetPnl = r.Trades.Sum(x => x.Net); r.ClosedTrades = r.Trades.Count; r.OpenAtEnd = positions.Count;
        var wins = r.Trades.Where(x => x.Net > 0).ToArray(); var losses = r.Trades.Where(x => x.Net < 0).ToArray();
        r.WinPercent = r.ClosedTrades > 0 ? 100.0 * wins.Length / r.ClosedTrades : null;
        r.ProfitFactor = losses.Length > 0 ? wins.Sum(x => x.Net) / -losses.Sum(x => x.Net) : null;
        r.ExpectedNetPerClosedTrade = r.ClosedTrades > 0 ? r.ClosedNetPnl / r.ClosedTrades : null;
        r.MeanR = r.ClosedTrades > 0 ? r.Trades.Average(x => x.R) : null;
        r.AverageWinLoss = wins.Length > 0 && losses.Length > 0 ? wins.Average(x => x.Net) / -losses.Average(x => x.Net) : null;
        r.PeakEquity = peak; r.DrawdownEntryHalt = ddPaused; r.MaximumFillsInDay = dayCounts.Values.DefaultIfEmpty(0).Max();
        r.AverageFillsPerCalendarDay = r.SimulatedFills / Math.Max(1, (phase.End - phase.Start).TotalDays);
        r.Strategies = r.Trades.GroupBy(t => t.Strategy).Select(g => (object)new { strategy = g.Key, trades = g.Count(), net = g.Sum(t => t.Net),
            winPercent = 100.0 * g.Count(t => t.Net > 0) / g.Count(), meanR = g.Average(t => t.R) }).ToArray();
        if (arm == "ADAPTIVE_ALL" && r.ClosedTrades >= 50) r.MonteCarlo = Bootstrap(r.Trades, cfg);
        return r;
    }
    static void Count(Dictionary<DateTime, int> d, DateTime k) { d[k] = d.GetValueOrDefault(k) + 1; }
    static object Bootstrap(List<ClosedTrade> trades, ResearchConfig cfg)
    {
        const int paths = 2000, block = 10;
        var rng = new Random(20261218); var profits = new double[paths]; var draws = new double[paths];
        // Consecutive R blocks preserve some local dependence. This does not recreate
        // margin/correlation/signal changes or unresolved positions under new markets.
        for (int p = 0; p < paths; p++)
        {
            double equity = cfg.InitialEquity, peak = equity, dd = 0; int count = 0;
            while (count < trades.Count)
            {
                int start = rng.Next(trades.Count);
                for (int j = 0; j < block && count < trades.Count; j++, count++)
                {
                    equity = Math.Max(0, equity * (1 + cfg.RiskPercent / 100 * trades[(start + j) % trades.Count].R));
                    peak = Math.Max(peak, equity); dd = Math.Max(dd, 100 * (peak - equity) / peak);
                }
            }
            profits[p] = equity - cfg.InitialEquity; draws[p] = dd;
        }
        Array.Sort(profits); Array.Sort(draws);
        double Q(double[] x, double q) => x[(int)Math.Round((x.Length - 1) * q)];
        return new { kind = "circular_block_bootstrap_closed_trade_R_not_forecast", paths, blockTrades = block, seed = 20261218,
            sampleClosedTrades = trades.Count, pnlP05 = Q(profits, .05), pnlMedian = Q(profits, .5), pnlP95 = Q(profits, .95),
            maximumDrawdownP50 = Q(draws, .5), maximumDrawdownP95 = Q(draws, .95), losingPathsPercent = 100.0 * profits.Count(x => x < 0) / paths };
    }
}
static class SelfTests
{
    public static void Run()
    {
        int passed = 0;
        void Check(bool value, string name) { if (!value) throw new Exception("RESEARCH_SELFTEST_FAILED " + name); passed++; Console.WriteLine("PASS " + name); }
        var t = new DateTime(2025, 1, 6, 0, 0, 0, DateTimeKind.Utc);
        Dataset Scenario(params (double Open, double High, double Low, double Close)[] bars)
        {
            var d = new Dataset { Name = "synthetic_sanity_only", Fast = TimeSpan.FromMinutes(15), Slow = TimeSpan.FromHours(1) };
            var s = new Series { Symbol = "EURUSD", Kind = AssetKind.Forex }; d.Series.Add(s);
            for (int i = 0; i < bars.Length; i++)
            {
                var b = bars[i]; var now = t + i * d.Fast;
                var bid = new MarketBar(now, b.Open, b.High, b.Low, b.Close);
                var ask = new MarketBar(now, b.Open + .0001, b.High + .0001, b.Low + .0001, b.Close + .0001);
                s.Index.Add(now, i); s.Bars.Add(bid); s.Quotes.Add(new Quote(now, bid, ask));
                var c = new Candidate { Strategy = "TREND", Regime = "TREND", Direction = 1, SignalTime = now,
                    ReferencePrice = b.Open, StopDistance = .001, TargetDistance = .002, Score = .7, Atr = .001 };
                var f = new Frame { Time = now }; f.Quotes.Add(s.Symbol, (s, i));
                f.Evaluations.Add("base", new List<Evaluation> { new Evaluation(s, i, new[] { c }, "CANDIDATE") });
                d.Frames.Add(f);
            }
            return d;
        }
        var cfg = new ResearchConfig(); var phase = new Phase("synthetic_only", t, t.AddDays(2));
        var both = Replay.Run(Scenario((1.1, 1.103, 1.098, 1.101)), phase, "base", "TREND", cfg);
        Check(both.SimulatedFills == 1, "qualified candidate reaches simulated fill");
        Check(both.ClosedTrades == 1 && both.Trades[0].Reason == "BOTH_TOUCHED_STOP_FIRST" && both.ClosedNetPnl < 0, "ambiguous OHLC uses adverse stop-first");
        var target = Replay.Run(Scenario((1.1, 1.103, 1.1, 1.102)), phase, "base", "TREND", cfg);
        Check(target.ClosedTrades == 1 && target.Trades[0].Reason == "TARGET" && target.ClosedNetPnl > 0, "target closes after executable spread and fees");
        Check(target.ClosedNetPnl < 2, "commission and adverse exit slippage reduce target PnL");
        var unresolved = Replay.Run(Scenario((1.1, 1.1005, 1.0999, 1.1002)), phase, "base", "TREND", cfg);
        Check(unresolved.OpenAtEnd == 1 && unresolved.ClosedTrades == 0, "end of segment does not time-close unresolved trade");
        Check(unresolved.EndBalance == 200 && unresolved.EndEquity != 200, "unresolved mark is separate from realized balance");
        var gap = Replay.Run(Scenario((1.1, 1.1005, 1.0999, 1.1002), (1.095, 1.0955, 1.0949, 1.0952)), phase, "base", "TREND", cfg);
        Check(gap.Trades.Any(x => x.Reason == "GAP_STOP" && x.Net < -4), "gap stop loss may exceed initial risk");
        var small = Replay.Run(Scenario((1.1, 1.103, 1.1, 1.102)), phase, "base", "TREND", new ResearchConfig { RiskPercent = .1 });
        Check(small.SimulatedFills == 0 && small.Funnel.GetValueOrDefault("PLAN_MIN_VOLUME_EXCEEDS_RISK") > 0, "minimum lot never rounds risk upward");
        var cap = Replay.Run(Scenario((1.1, 1.103, 1.1, 1.102), (1.102, 1.105, 1.102, 1.104)), phase, "base", "TREND", new ResearchConfig { DailyEntryCap = 1 });
        Check(cap.SimulatedFills == 1 && cap.Funnel.GetValueOrDefault("DAILY_ENTRY_CAP") > 0, "daily maximum is an upper bound");
        var noSelection = Replay.Run(Scenario((1.1, 1.103, 1.1, 1.102)), phase, "base", "NO_TRAINING_QUALIFIER", cfg);
        Check(noSelection.SimulatedFills == 0, "no training qualifier does not invent test orders");
        var duplicate = Scenario((1.1, 1.103, 1.1, 1.102));
        var e = duplicate.Frames[0].Evaluations["base"][0]; duplicate.Frames[0].Evaluations["base"].Add(e);
        var duplicated = Replay.Run(duplicate, phase, "base", "TREND", cfg);
        Check(duplicated.SimulatedFills == 1 && duplicated.Funnel.GetValueOrDefault("SYMBOL_ALREADY_OPEN") == 1, "same-bar duplicates cannot compound future realized profits");
        Check(both.BrokerOrders == 0 && target.BrokerOrders == 0, "model fills are explicitly distinct from broker orders");
        Console.WriteLine(JsonSerializer.Serialize(new { status = "PASS", passed, data = "synthetic execution sanity fixtures only", historicalPerformance = false }));
    }
}
