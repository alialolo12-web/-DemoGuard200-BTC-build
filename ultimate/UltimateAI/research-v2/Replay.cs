using System.Globalization;
using System.Text.Json;
using cAlgo.Robots.UltimateAI;

record Phase(string Name, DateTime Start, DateTime End)
{
    public Phase(string n, string a, string b) : this(n, DateTime.SpecifyKind(DateTime.Parse(a), DateTimeKind.Utc), DateTime.SpecifyKind(DateTime.Parse(b), DateTimeKind.Utc)) { }
}
sealed class ResearchConfig
{
    public string Name { get; set; } = "default";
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
    public bool TradeCandlesOnly = false;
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
record Evaluation(Series Series, int Index, Candidate[] Candidates, string Reason, string V1Reason = "");
sealed class Frame
{
    public DateTime Time;
    public Dictionary<string, (Series Series, int Index)> Quotes = new();
    public Dictionary<string, List<Evaluation>> Evaluations = new();
}
sealed class SourceSet
{
    public List<(string Symbol, AssetKind Kind, int Minutes, List<Quote> Quotes, object Quality)> Sources = new();
    static List<MarketBar> Read(string path, DateTime until)
    {
        var bars = new List<MarketBar>();
        foreach (var line in File.ReadLines(path).Skip(1))
        {
            var c = line.Split(',');
            if (c.Length < 5) throw new InvalidDataException(path);
            var ts = DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(c[0])).UtcDateTime;
            if (ts >= until) break; // Fit physically does not parse later holdout prices.
            var b = new MarketBar(ts, double.Parse(c[1]), double.Parse(c[2]), double.Parse(c[3]), double.Parse(c[4]), c.Length > 5 ? double.Parse(c[5]) : 0);
            if (!b.Valid || bars.Count > 0 && b.Time <= bars[^1].Time) throw new InvalidDataException($"Invalid/duplicate/nonchronological candle: {path} {ts}");
            bars.Add(b);
        }
        return bars;
    }
    public static SourceSet Load(string root, DateTime until)
    {
        var data = new SourceSet();
        foreach (var (folder, minutes) in new[] { ("m1", 1), ("h1", 60) })
        foreach (var path in Directory.GetFiles(Path.Combine(root,"data",folder), "*-bid.csv").OrderBy(x=>x))
        {
            var symbol = Path.GetFileName(path).Split('-')[0].ToUpperInvariant();
            var kind = symbol switch { "USDJPY" => AssetKind.Forex, "BTCUSD" or "ETHUSD" => AssetKind.Crypto,
                "XAUUSD" or "XAGUSD" => AssetKind.Metal, "LIGHTCMDUSD" => AssetKind.Energy,
                "USA500IDXUSD" => AssetKind.Index, "AAPLUSUSD" => AssetKind.Equity, _ => throw new InvalidDataException("Unexpected frozen symbol " + symbol) };
            if (minutes == 1 && symbol != "USDJPY" || minutes == 60 && symbol == "USDJPY") throw new InvalidDataException("Unexpected frozen source resolution");
            var bids = Read(path,until); var asks = Read(path.Replace("-bid.csv","-ask.csv"),until);
            var quotes = new List<Quote>(Math.Min(bids.Count,asks.Count)); int j = 0, missing = 0, crossed = 0;
            foreach (var b in bids)
            {
                while (j < asks.Count && asks[j].Time < b.Time) j++;
                if (j == asks.Count || asks[j].Time != b.Time) { missing++; continue; }
                var a = asks[j];
                if (b.Open > a.Open + 1e-10 || b.Close > a.Close + 1e-10 || b.High > a.High + 1e-10 || b.Low > a.Low + 1e-10) { crossed++; continue; }
                if (b.Time.Ticks % TimeSpan.FromMinutes(minutes).Ticks != 0) throw new InvalidDataException("Off-grid quote candle");
                quotes.Add(new Quote(b.Time,b,a));
            }
            if (quotes.Count < .98 * Math.Max(bids.Count,asks.Count) || quotes.Count < 500) throw new InvalidDataException("Inadequate paired coverage " + symbol);
            if (quotes[0].Time > new DateTime(2021,1,15,0,0,0,DateTimeKind.Utc) || quotes[^1].Time < until.AddDays(-15)) throw new InvalidDataException("Incomplete frozen date range " + symbol);
            object quality = new { symbol, sourceMinutes=minutes, bidRows=bids.Count, askRows=asks.Count, pairedRows=quotes.Count, missingBidTimeInAsk=missing,
                excludedCrossedCandles=crossed, start=quotes[0].Time, end=quotes[^1].Time, flatCandles=quotes.Count(q=>q.Bid.High==q.Bid.Low),
                meanOpenSpread=quotes.Average(q=>q.Ask.Open-q.Bid.Open), largestOpenSpread=quotes.Max(q=>q.Ask.Open-q.Bid.Open),
                largeGaps=quotes.Zip(quotes.Skip(1),(a,b)=>(b.Time-a.Time).TotalMinutes).Count(x=>x>minutes),
                notice="Separate Dukascopy executable-side candles, not broker ticks; inactive flat provider candles and session gaps retained and disclosed." };
            data.Sources.Add((symbol,kind,minutes,quotes,quality));
            Console.WriteLine($"SOURCE {symbol} m{minutes} rows={quotes.Count} crossed={crossed} missing={missing}");
        }
        if (data.Sources.Count != 8) throw new InvalidDataException("All eight frozen source series required; never silently change universe");
        return data;
    }
}
sealed class Dataset
{
    public string Name = "";
    public TimeSpan Fast, Slow;
    public List<Series> Series = new();
    public List<Frame> Frames = new();
    public List<object> Aggregation = new();
    public object Description() => new { Name, fastMinutes=Fast.TotalMinutes, higherMinutes=Slow.TotalMinutes,
        rows=Series.Sum(s=>s.Quotes.Count), instruments=Series.Select(s=>new {s.Symbol,kind=s.Kind.ToString(),rows=s.Quotes.Count,
            start=s.Quotes[0].Time,end=s.Quotes[^1].Time,higherBars=s.Higher.Count,flatCandles=s.Bars.Count(b=>b.High==b.Low),
            proxyMinimumAndStepUnits=s.MinimumUnits,proxyLeverage=s.Leverage(new ResearchConfig()),proxyTickSize=s.Tick}).ToArray(),aggregation=Aggregation };
    static List<Quote> Aggregate(List<Quote> source, int sourceMinutes, int targetMinutes, out int incomplete)
    {
        incomplete=0;
        if(sourceMinutes==targetMinutes) return source;
        long ticks=TimeSpan.FromMinutes(targetMinutes).Ticks, step=TimeSpan.FromMinutes(sourceMinutes).Ticks;
        var output=new List<Quote>(); int i=0, needed=targetMinutes/sourceMinutes;
        while(i<source.Count)
        {
            long bucket=source[i].Time.Ticks/ticks*ticks; int start=i;
            double bh=double.MinValue,bl=double.MaxValue,ah=double.MinValue,al=double.MaxValue,bv=0,av=0;
            bool contiguous=true;
            while(i<source.Count && source[i].Time.Ticks/ticks*ticks==bucket)
            {
                var q=source[i]; if(q.Time.Ticks!=bucket+(i-start)*step) contiguous=false;
                bh=Math.Max(bh,q.Bid.High); bl=Math.Min(bl,q.Bid.Low); ah=Math.Max(ah,q.Ask.High); al=Math.Min(al,q.Ask.Low); bv+=q.Bid.Volume; av+=q.Ask.Volume; i++;
            }
            if(!contiguous || i-start!=needed) {incomplete++;continue;}
            var first=source[start];var last=source[i-1];var time=new DateTime(bucket,DateTimeKind.Utc);
            output.Add(new Quote(time,new MarketBar(time,first.Bid.Open,bh,bl,last.Bid.Close,bv),new MarketBar(time,first.Ask.Open,ah,al,last.Ask.Close,av)));
        }
        return output;
    }
    public static Dataset Build(SourceSet source,int minutes)
    {
        int higher=SignalTimeframes.HigherMinutes(minutes);
        var d=new Dataset {Name="V2_2021_2023_M"+minutes,Fast=TimeSpan.FromMinutes(minutes),Slow=TimeSpan.FromMinutes(higher)};
        foreach(var x in source.Sources.Where(x=>x.Minutes<=minutes))
        {
            var quotes=Aggregate(x.Quotes,x.Minutes,minutes,out int skipped);
            var high=Aggregate(quotes,minutes,higher,out int higherSkipped);
            var series=new Series {Symbol=x.Symbol,Kind=x.Kind,Quotes=quotes,Bars=quotes.Select(q=>q.Bid).ToList(),Higher=high.Select(q=>q.Bid).ToList()};
            d.Series.Add(series);d.Aggregation.Add(new {x.Symbol,sourceMinutes=x.Minutes,minutes,higherMinutes=higher,incompleteFastGroups=skipped,incompleteHigherGroups=higherSkipped});
        }
        return d;
    }
    public void Prepare(Phase phase)
    {
        var frames=new Dictionary<DateTime,Frame>();
        foreach(var series in Series)
        {
            int h=0;
            for(int i=0;i<series.Quotes.Count;i++)
            {
                var q=series.Quotes[i];if(q.Time<phase.Start) continue;if(q.Time>=phase.End) break;
                if(!frames.TryGetValue(q.Time,out var f)) {f=new Frame{Time=q.Time};frames.Add(q.Time,f);}
                f.Quotes.Add(series.Symbol,(series,i));
                while(h<series.Higher.Count && series.Higher[h].Time+Slow<=q.Time)h++;
                var fast=series.Window(i);var higher=series.Higher.GetRange(Math.Max(0,h-100),Math.Min(h,100)).ToArray();
                foreach(var profile in new[]{"base","stress"})
                {
                    var adjusted=q.Widen(series.SpreadMarkup(q,profile));double spread=adjusted.Ask.Open-adjusted.Bid.Open;
                    var v1=StrategyEngine.Evaluate(fast,higher,series.Kind,q.Time,Fast,Slow,spread,out var reason1);
                    var v2=StrategiesV2.Evaluate(fast,higher,series.Kind,q.Time,Fast,Slow,spread,out var reason2);
                    if(!f.Evaluations.TryGetValue(profile,out var es)){es=new List<Evaluation>();f.Evaluations.Add(profile,es);}
                    es.Add(new Evaluation(series,i,v1.Concat(v2).ToArray(),reason2,reason1));
                }
            }
            Console.WriteLine($"DATA_READY {Name} {phase.Name} {series.Symbol}");
        }
        Frames=frames.Values.OrderBy(f=>f.Time).ToList();
    }
}
sealed class Position
{
    public Series Series = null!; public Candidate Signal = null!; public OrderPlan Plan = null!;
    public DateTime EntryTime; public double Entry, Stop, Target, Fees, EntryExecutable, EntrySlip, EntrySpread;
    public int EntryIndex;
}
sealed class ClosedTrade
{
    public string Symbol { get; set; } = "";
    public string Strategy { get; set; } = "";
    public string Regime { get; set; } = "";
    public DateTime Entry { get; set; } public DateTime Exit { get; set; }
    public double Net { get; set; } public double R { get; set; }
    public double Units { get; set; } public int Direction { get; set; }
    public double InitialPlannedRisk { get; set; } public double InitialMargin { get; set; }
    public double EntryPrice { get; set; } public double ExitPrice { get; set; }
    public double StopDistance { get; set; } public double TargetDistance { get; set; }
    public double ExecutableGross { get; set; } public double GrossBeforeModeledSlippage { get; set; }
    public double ModeledSlippageCost { get; set; } public double Commission { get; set; } public double Carry { get; set; }
    public double EntryHalfSpreadCost { get; set; } public double? ExitHalfSpreadCostIfKnown { get; set; }
    public double ExitBarOpenHalfSpreadContext { get; set; }
    public double ReconciliationResidual { get; set; }
    public string Reason { get; set; } = "";
}
sealed class ReplayResult
{
    public string Dataset { get; set; } = ""; public string Phase { get; set; } = ""; public string Profile { get; set; } = ""; public string Arm { get; set; } = "";
    public string RiskProfile { get; set; } = ""; public int TimeframeMinutes { get; set; }
    public double? BlockMeanStandardError { get; set; } public double? FamilywiseLowerMeanR { get; set; }
    public int CompleteTradeBlocks { get; set; }
    public double ExecutableGross { get; set; } public double GrossBeforeModeledSlippage { get; set; }
    public double ModeledSlippageCost { get; set; } public double Commission { get; set; } public double Carry { get; set; }
    public double EntryHalfSpreadCost { get; set; } public int UnknownIntrabarExitSpreadTrades { get; set; }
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
        var r = new ReplayResult { Dataset = data.Name, Phase = phase.Name, Profile = profile, Arm = arm, RiskProfile=cfg.Name, TimeframeMinutes=(int)data.Fast.TotalMinutes, StartEquity = cfg.InitialEquity };
        void SymbolCount(Series s, string key)
        {
            if (!r.SymbolFunnel.TryGetValue(s.Symbol, out var f)) { f = new Dictionary<string, int>(); r.SymbolFunnel.Add(s.Symbol, f); }
            Count(f, key);
        }
        bool isV1 = arm.StartsWith("V1_") || StrategyEngine.Strategies.Contains(arm);
        bool adaptive = arm.Contains("ADAPTIVE");
        bool originalPriority = arm == "V1_ADAPTIVE_ORIGINAL_PRIORITY";
        bool Selects(Candidate c) => arm == "V2_ADAPTIVE_READY_PRIORITY" ? c.Strategy.StartsWith("V2_") :
            arm.StartsWith("V1_ADAPTIVE_") ? !c.Strategy.StartsWith("V2_") : c.Strategy == arm;
        var positions = new List<Position>(); var last = new Dictionary<string, Quote>();
        var outcomes = new Dictionary<string, ArmPerformance>();
        var dayCounts = new Dictionary<DateTime, int>(); var weekCounts = new Dictionary<DateTime, int>();
        double balance = cfg.InitialEquity, peak = cfg.InitialEquity, dayStart = cfg.InitialEquity, lastEquity = cfg.InitialEquity;
        DateTime day = DateTime.MinValue; bool dailyPaused = false, ddPaused = false;
        Frame? currentFrame = null; DateTime valuationTime = phase.Start;
        var frames = data.Frames.Where(f => f.Time >= phase.Start && f.Time < phase.End).ToArray();
        string PerformanceKey(Series s, Candidate c) => s.Kind + "|" + c.Strategy;
        ArmPerformance Performance(Series s, Candidate c)
        { var key = PerformanceKey(s, c); if (!outcomes.TryGetValue(key, out var p)) { p = new ArmPerformance { Key = key }; outcomes.Add(key, p); } return p; }
        double Pnl(Position p, double exit, DateTime at)
        {
            int days = Math.Max(0, (at.Date - p.EntryTime.Date).Days);
            return p.Plan.Units * p.Signal.Direction * (exit - p.Entry) * p.Series.Conversion(exit) - p.Fees - p.Series.Carry(p.Plan.Units, exit, profile, days);
        }
        double SideMark(Position p, bool close)
        {
            var q=last[p.Series.Symbol];
            // When this instrument is absent from the current synchronized frame,
            // its preceding candle has already closed. Reusing its old open would
            // discard known information and misstate equity, risk and margin.
            bool useClose=close || currentFrame==null || !currentFrame.Quotes.ContainsKey(p.Series.Symbol);
            return p.Signal.Direction>0 ? (useClose?q.Bid.Close:q.Bid.Open) : (useClose?q.Ask.Close:q.Ask.Open);
        }
        double MidMark(Series s)
        {
            var q=last[s.Symbol];
            bool current=currentFrame!=null && currentFrame.Quotes.ContainsKey(s.Symbol);
            return current?(q.Bid.Open+q.Ask.Open)/2:(q.Bid.Close+q.Ask.Close)/2;
        }
        double Equity(bool close)
        {
            double e = balance;
            foreach (var p in positions)
                e += Pnl(p, SideMark(p,close), close?valuationTime+data.Fast:valuationTime);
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
            double exitBeforeSlip=px, exitSlip=p.Series.Slip(px,profile);
            px -= p.Signal.Direction * exitSlip;
            double conversion=p.Series.Conversion(px), net = Pnl(p, px, at); balance += net;
            double gross=p.Plan.Units*p.Signal.Direction*(px-p.Entry)*conversion;
            double slip=p.Plan.Units*(p.EntrySlip+exitSlip)*conversion;
            double grossBeforeSlip=p.Plan.Units*p.Signal.Direction*(exitBeforeSlip-p.EntryExecutable)*conversion;
            double carry=p.Series.Carry(p.Plan.Units,px,profile,Math.Max(0,(at.Date-p.EntryTime.Date).Days));
            var exitQuote=last[p.Series.Symbol];double halfSpread=p.Plan.Units*(exitQuote.Ask.Open-exitQuote.Bid.Open)/2*conversion;
            var trade = new ClosedTrade { Symbol = p.Series.Symbol, Strategy = p.Signal.Strategy, Regime = p.Signal.Regime,
                Entry = p.EntryTime, Exit = at, Net = net, R = net / p.Plan.Risk, Reason = reason,
                Units=p.Plan.Units,Direction=p.Signal.Direction,InitialPlannedRisk=p.Plan.Risk,InitialMargin=p.Plan.Margin,
                EntryPrice=p.Entry,ExitPrice=px,StopDistance=p.Plan.StopDistance,TargetDistance=p.Plan.TargetDistance,
                ExecutableGross=gross,GrossBeforeModeledSlippage=grossBeforeSlip,ModeledSlippageCost=slip,Commission=p.Fees,Carry=carry,
                EntryHalfSpreadCost=p.Plan.Units*p.EntrySpread/2*conversion,
                ExitHalfSpreadCostIfKnown=reason.StartsWith("GAP_")?halfSpread:null,ExitBarOpenHalfSpreadContext=halfSpread,
                ReconciliationResidual=net-(grossBeforeSlip-slip-p.Fees-carry) };
            r.Trades.Add(trade); positions.Remove(p);
            Performance(p.Series, p.Signal).Observe(trade.R, at);
        }
        foreach (var frame in frames)
        {
            currentFrame=frame;valuationTime=frame.Time;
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
                var scanReason=isV1 && e.V1Reason.Length>0?e.V1Reason:e.Reason;
                Count(r.Funnel, "SCANS"); Count(r.Funnel, "SCAN_" + scanReason);
                SymbolCount(e.Series, "SCANS"); SymbolCount(e.Series, "SCAN_" + scanReason);
                foreach (var c in e.Candidates)
                {
                    Count(r.Funnel, "CANDIDATES_ALL_ARMS");
                    SymbolCount(e.Series, "CANDIDATES_ALL_ARMS");
                    if (!Selects(c)) continue;
                    Count(r.Funnel, "CANDIDATES_SELECTED_ARMS");
                    SymbolCount(e.Series, "CANDIDATES_SELECTED_ARMS");
                    candidates.Add((e, c, c.Score * (adaptive ? Performance(e.Series, c).Weight : 1)));
                }
            }
            (OrderPlan Plan,double Budget,double MarginRoom,double Equity,double UsedMargin)? TryPlan((Evaluation E,Candidate C,double Rank) item,string stage)
            {
                var e = item.E; var c = item.C; var s = e.Series; var q = last[s.Symbol];
                string? blocked = null;
                if (ddPaused) blocked = "MAX_DRAWDOWN_ENTRIES_PAUSED";
                else if (dailyPaused) blocked = "DAILY_LOSS_ENTRIES_PAUSED";
                else if (positions.Any(p => p.Series.Symbol == s.Symbol)) blocked = "SYMBOL_ALREADY_OPEN";
                else if (positions.Count >= cfg.MaximumPositions) blocked = "MAX_POSITIONS";
                else if (dayCounts.GetValueOrDefault(day) >= cfg.DailyEntryCap) blocked = "DAILY_ENTRY_CAP";
                else if (weekCounts.GetValueOrDefault(Week(day)) >= cfg.WeeklyEntryCap) blocked = "WEEKLY_ENTRY_CAP";
                else if (adaptive && Performance(s, c).Weak) blocked = "WEAK_ARM_FROM_PAST_CLOSES";
                else if (Math.Abs(q.Bid.Open - c.ReferencePrice) > .25 * c.Atr) blocked = "SIGNAL_PRICE_DRIFT";
                if (blocked != null) { Count(r.Funnel, stage+blocked); SymbolCount(s, stage+blocked); return null; }
                equity = Equity(false);
                // Runtime conservatively retains original risk and any larger marked
                // distance back to stop, using current conversion and one exit fee.
                double ReservedRisk(Position p)
                {
                    double price = SideMark(p,false);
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
                double usedMargin = positions.Sum(p => p.Series.Margin(p.Plan.Units, MidMark(p.Series), cfg));
                double marginRoom = Math.Min((equity - usedMargin) * .9, riskEquity * cfg.UsedMarginPercent / 100 - usedMargin);
                if (budget <= 0) { Count(r.Funnel, stage+"PORTFOLIO_CLASS_OR_CORRELATION_BUDGET"); SymbolCount(s, stage+"PORTFOLIO_CLASS_OR_CORRELATION_BUDGET"); return null; }
                if (marginRoom <= 0) { Count(r.Funnel, stage+"MARGIN_BUDGET"); SymbolCount(s, stage+"MARGIN_BUDGET"); return null; }
                double mid = (q.Bid.Open + q.Ask.Open) / 2;
                var plan = OrderPlanner.Plan(s.Spec(mid), c, q.Bid.Open, q.Ask.Open, budget, marginRoom,
                    cfg.MinimumNetTarget, cfg.MinimumNetRewardRisk, s.Slip(mid, profile), s.Carry(1, mid, profile, cfg.CarryReserveDays),
                    units => s.Fee(units, mid, profile), units => s.Margin(units, mid, cfg));
                Count(r.Funnel, stage+"PLAN_" + plan.Reason);
                SymbolCount(s, stage+"PLAN_" + plan.Reason);
                if (!plan.Accepted) return null;
                return (plan,budget,marginRoom,equity,usedMargin);
            }
            var ordered=new List<((Evaluation E,Candidate C,double Rank) Item,double Priority)>();
            foreach(var candidate in candidates)
            {
                if(originalPriority) ordered.Add((candidate,candidate.Rank));
                else
                {
                    var ready=TryPlan(candidate,"PREFLIGHT_");
                    if(ready.HasValue)
                    {
                        var x=ready.Value;double priority=OpportunityRanking.Priority(x.Plan,candidate.Rank,x.Budget,x.MarginRoom);
                        if(MathEx.Finite(priority))ordered.Add((candidate,priority));
                    }
                }
            }
            foreach(var ranked in ordered.OrderByDescending(x=>x.Priority).ThenBy(x=>x.Item.E.Series.Symbol).ThenBy(x=>x.Item.C.Strategy))
            {
                var item=ranked.Item;var e=item.E;var c=item.C;var s=e.Series;var q=last[s.Symbol];
                var current=TryPlan(item,"");if(!current.HasValue)continue;
                var plan=current.Value.Plan;double mid=(q.Bid.Open+q.Ask.Open)/2;equity=current.Value.Equity;double usedMargin=current.Value.UsedMargin;
                double entry = (c.Direction > 0 ? q.Ask.Open : q.Bid.Open) + c.Direction * s.Slip(mid, profile);
                positions.Add(new Position { Series = s, Signal = c, Plan = plan, Entry = entry, EntryTime = frame.Time, EntryIndex = e.Index,
                    Stop = entry - c.Direction * plan.StopDistance, Target = entry + c.Direction * plan.TargetDistance, Fees = s.Fee(plan.Units, entry, profile),
                    EntryExecutable=c.Direction>0?q.Ask.Open:q.Bid.Open,EntrySlip=s.Slip(mid,profile),EntrySpread=q.Ask.Open-q.Bid.Open });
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
        r.ExecutableGross=r.Trades.Sum(x=>x.ExecutableGross);r.GrossBeforeModeledSlippage=r.Trades.Sum(x=>x.GrossBeforeModeledSlippage);
        r.ModeledSlippageCost=r.Trades.Sum(x=>x.ModeledSlippageCost);r.Commission=r.Trades.Sum(x=>x.Commission);r.Carry=r.Trades.Sum(x=>x.Carry);
        r.EntryHalfSpreadCost=r.Trades.Sum(x=>x.EntryHalfSpreadCost);r.UnknownIntrabarExitSpreadTrades=r.Trades.Count(x=>!x.ExitHalfSpreadCostIfKnown.HasValue);
        var blocks=new List<double>();for(int i=0;i+10<=r.Trades.Count;i+=10)blocks.Add(r.Trades.Skip(i).Take(10).Average(t=>t.R));
        r.CompleteTradeBlocks=blocks.Count;
        if(blocks.Count>=2){double mean=blocks.Average();r.BlockMeanStandardError=Math.Sqrt(blocks.Sum(x=>Math.Pow(x-mean,2))/(blocks.Count-1)/blocks.Count);r.FamilywiseLowerMeanR=r.MeanR-3.30*r.BlockMeanStandardError;}
        if(adaptive && r.ClosedTrades>=100)r.MonteCarlo=Bootstrap(r.Trades,cfg);
        return r;
    }
    static void Count(Dictionary<DateTime, int> d, DateTime k) { d[k] = d.GetValueOrDefault(k) + 1; }
    public static object Bootstrap(List<ClosedTrade> trades, ResearchConfig cfg)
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
        Check(small.SimulatedFills == 0 && small.Funnel.GetValueOrDefault("PREFLIGHT_PLAN_MIN_VOLUME_EXCEEDS_RISK") > 0, "minimum lot never rounds risk upward");
        var cap = Replay.Run(Scenario((1.1, 1.103, 1.1, 1.102), (1.102, 1.105, 1.102, 1.104)), phase, "base", "TREND", new ResearchConfig { DailyEntryCap = 1 });
        Check(cap.SimulatedFills == 1 && cap.Funnel.GetValueOrDefault("PREFLIGHT_DAILY_ENTRY_CAP") > 0, "daily maximum is an upper bound");
        var noSelection = Replay.Run(Scenario((1.1, 1.103, 1.1, 1.102)), phase, "base", "NO_TRAINING_QUALIFIER", cfg);
        Check(noSelection.SimulatedFills == 0, "no training qualifier does not invent test orders");
        var duplicate = Scenario((1.1, 1.103, 1.1, 1.102));
        var e = duplicate.Frames[0].Evaluations["base"][0]; duplicate.Frames[0].Evaluations["base"].Add(e);
        var duplicated = Replay.Run(duplicate, phase, "base", "TREND", cfg);
        Check(duplicated.SimulatedFills == 1 && duplicated.Funnel.GetValueOrDefault("SYMBOL_ALREADY_OPEN") == 1, "same-bar duplicates cannot compound future realized profits");
        Check(both.BrokerOrders == 0 && target.BrokerOrders == 0, "model fills are explicitly distinct from broker orders");
        Check(target.Trades.All(x=>Math.Abs(x.ReconciliationResidual)<1e-9), "new exact gross-slippage-fee-carry reconciliation");
        Check(target.Trades[0].EntryHalfSpreadCost>0 && target.Trades[0].ExitHalfSpreadCostIfKnown==null,
            "observed entry spread recorded, unknown intrabar exit spread never fabricated");
        Check(gap.Trades.Any(x=>x.Reason=="GAP_STOP" && x.ExitHalfSpreadCostIfKnown>0), "gap-open exit has observed spread telemetry");
        Check(target.Trades[0].Units>=1000 && target.Trades[0].Units%1000==0, "readiness priority preserves unchanged minimum contract grid");
        Check(target.Trades[0].GrossBeforeModeledSlippage>target.Trades[0].ExecutableGross && target.Trades[0].Commission>0,
            "new cost attribution does not relabel net as gross");
        var stale=Scenario((1.1,1.1005,1.0999,1.1002));
        var inactiveFrame=new Frame{Time=t.AddDays(1)};
        inactiveFrame.Evaluations.Add("base",new List<Evaluation>());
        stale.Frames.Add(inactiveFrame);
        var staleResult=Replay.Run(stale,phase,"base","TREND",cfg);
        Check(staleResult.OpenAtEnd==1 && Math.Abs(staleResult.EndEquity-(unresolved.EndEquity-.10))<1e-8,
            "absent-symbol mark retains known close and accrues current-calendar carry");
        Console.WriteLine(JsonSerializer.Serialize(new { status = "PASS", passed, data = "synthetic execution sanity fixtures only", historicalPerformance = false }));
    }
}
