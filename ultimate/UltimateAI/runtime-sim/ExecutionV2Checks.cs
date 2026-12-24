// SYNTHETIC EXECUTION TESTS ONLY. Reflection injection is confined to this
// excluded test assembly. Production contains no fixture or bypass hook.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using cAlgo.API;
using cAlgo.Robots;
using cAlgo.Robots.UltimateAI;

internal static partial class Program
{
    private static IEnumerable<JsonElement> Evidence(Harness h) => h.Logs.Where(x => x.StartsWith("UAI_EVIDENCE ", StringComparison.Ordinal))
        .Select(x => JsonDocument.Parse(x.Substring("UAI_EVIDENCE ".Length)).RootElement.Clone());
    private static IEnumerable<JsonElement> Events(Harness h, string type) => Evidence(h).Where(x => x.GetProperty("eventType").GetString() == type);
    private static Candidate FixedSignal(Harness h, string symbol, double score = 1) => new Candidate
    {
        Strategy = "V2_CHANNEL_TREND", Regime = "SYNTHETIC_EXECUTION_FIXTURE", Direction = 1, SignalTime = Begin,
        ReferencePrice = h.Symbols.GetSymbol(symbol).Bid, StopDistance = 10, TargetDistance = 30, Atr = 10, Score = score
    };
    private static void InjectQualified(Harness h, params (string Symbol, Candidate Signal)[] signals)
    {
        var contexts = (IDictionary)typeof(Ultimate_AI_Trading_Robot_DEMO).GetField("_contexts", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(h);
        foreach (var row in signals)
        {
            object c = contexts[row.Symbol]; Type t = c.GetType();
            var period = (TimeSpan)t.GetField("FastPeriod").GetValue(c);
            t.GetField("Candidates").SetValue(c, new[] { row.Signal });
            t.GetField("LastScan").SetValue(c, Begin - period);
            t.GetField("ScanReason").SetValue(c, "SYNTHETIC_QUALIFIED_FIXTURE");
        }
    }
    private static Harness TwoAssets()
    {
        var h = Make(); var other = Make("ETHUSD");
        foreach (var x in other.Symbols.Values) h.Symbols.Values[x.Key] = x.Value;
        foreach (var x in other.MarketData.Values) h.MarketData.Values[x.Key] = x.Value;
        h.UseLegacyStrategies = false; h.MaxPositions = 1; return h;
    }
    private static Harness FromV2Bars(string strategy, int minutes, bool mirror = false)
    {
        var fixture = StrategyFixtures.Create(strategy, minutes);
        if (mirror) fixture = StrategyFixtures.Transform(fixture, 1, true);
        var h = Make("EURUSD"); h.UseLegacyStrategies = false; h.SignalMinutes = minutes;
        var s = h.Symbols.GetSymbol("EURUSD");
        s.TickSize = s.TickValue = .001; s.PipSize = .01; s.LotSize = 1;
        s.VolumeInUnitsMin = s.VolumeInUnitsStep = 1; s.VolumeInUnitsMax = 1000; s.MarginPerUnit = 1;
        s.Commission = .005; s.MinStopLossDistance = s.MinTakeProfitDistance = .1;
        s.Bid = fixture.Fast.Last().Close; s.Ask = s.Bid + fixture.Spread;
        h.MarketData.Values.Clear();
        var fast = new Bars { SymbolName = s.Name }; var higher = new Bars { SymbolName = s.Name };
        TimeSpan shift = Begin - fixture.Now;
        foreach (var b in fixture.Fast) fast.Add(b.Time + shift, b.Open, b.High, b.Low, b.Close, b.Volume);
        foreach (var b in fixture.Higher) higher.Add(b.Time + shift, b.Open, b.High, b.Low, b.Close, b.Volume);
        fast.Add(Begin, s.Bid, s.Ask, s.Bid, s.Bid, 1);
        higher.Add(Begin, s.Bid, s.Ask, s.Bid, s.Bid, 1);
        h.MarketData.Values[s.Name + "|" + SignalTimeframes.Label(minutes)] = fast;
        h.MarketData.Values[s.Name + "|" + SignalTimeframes.Label(SignalTimeframes.HigherMinutes(minutes))] = higher;
        return h;
    }
    private static void ExecutionV2Checks()
    {
        int startChecks = _checks;
        foreach (var fixture in new[] { ("V2_FX_RANGE_FAILURE", 1, false), ("V2_FX_RANGE_FAILURE", 15, true),
            ("V2_CHANNEL_TREND", 60, false), ("V2_CHANNEL_TREND", 240, true) })
        {
            var h = FromV2Bars(fixture.Item1, fixture.Item2, fixture.Item3);
            h.StartRuntime(); h.Pulse(Begin.AddSeconds(16));
            Check(h.Submissions.Count == 1 && h.Submissions[0].Comment.Contains("|" + fixture.Item1 + "|"),
                "production V2 " + fixture.Item1 + " " + SignalTimeframes.Label(fixture.Item2) + " OHLC→signal→preflight→order path", h);
            Check(h.Submissions[0].Side == (fixture.Item3 ? TradeType.Sell : TradeType.Buy) &&
                h.Positions.Single().StopLoss.HasValue && h.Positions.Single().TakeProfit.HasValue,
                "V2 actual evaluated fixture preserves side and broker protection");
        }
        var unaffordable = TwoAssets(); var high = unaffordable.Symbols.GetSymbol("BTCUSD");
        high.VolumeInUnitsMin = high.VolumeInUnitsStep = 1; high.MarginPerUnit = 1;
        unaffordable.StartRuntime();
        InjectQualified(unaffordable, ("BTCUSD", FixedSignal(unaffordable, "BTCUSD", 100)), ("ETHUSD", FixedSignal(unaffordable, "ETHUSD", 1)));
        unaffordable.Pulse(Begin.AddSeconds(16));
        Check(unaffordable.Submissions.Count == 1 && unaffordable.Submissions[0].Symbol == "ETHUSD", "cost preflight removes unaffordable high score before ready-queue selection", unaffordable);
        var rejection = Events(unaffordable, "preflight_rejected").First(x => x.GetProperty("data").GetProperty("reason").GetString() == "MIN_VOLUME_EXCEEDS_RISK").GetProperty("data");
        Check(rejection.GetProperty("plan").GetProperty("MinimumVolumeRisk").GetDouble() > rejection.GetProperty("riskBudget").GetDouble(), "minimum-volume money and budget are exported for unaffordable rejection");
        Check(rejection.GetProperty("signalTargetDistance").GetDouble() == 30 && unaffordable.Submissions.All(x => x.Symbol != "BTCUSD"), "unaffordable contract is neither undersized nor given an inflated target");

        var ranked = TwoAssets();
        foreach (var s in ranked.Symbols.Values.Values)
        { s.TickSize = s.TickValue = .01; s.PipSize = .1; s.VolumeInUnitsMin = s.VolumeInUnitsStep = .001; }
        ranked.Symbols.GetSymbol("BTCUSD").MarginPerUnit = 900;
        ranked.Symbols.GetSymbol("ETHUSD").MarginPerUnit = 100;
        ranked.StartRuntime();
        InjectQualified(ranked, ("BTCUSD", FixedSignal(ranked, "BTCUSD")), ("ETHUSD", FixedSignal(ranked, "ETHUSD")));
        ranked.Pulse(Begin.AddSeconds(16));
        Check(ranked.Submissions.Count == 1 && ranked.Submissions[0].Symbol == "ETHUSD", "equal qualified quality favors lower monetary margin consumption", ranked);
        Check(Events(ranked, "order_attempt").Count() == 1 && Events(ranked, "order_filled").Count() == 1, "one submitted attempt and one receipt export per actual fake API invocation");

        foreach (var mutation in new[] { "nonfinite_margin", "fee_jump", "invalid_quote", "wide_spread", "live_flip" })
        {
            var h = Started(); var s = h.Symbols.GetSymbol("BTCUSD");
            h.LocalStorage.AfterNextWrite = () =>
            {
                if (mutation == "nonfinite_margin") s.MarginPerUnit = double.NaN;
                else if (mutation == "fee_jump") s.MinCommission = 10;
                else if (mutation == "invalid_quote") s.Ask = double.NaN;
                else if (mutation == "wide_spread") s.Ask = s.Bid + 100;
                else h.Account.IsLive = true;
            };
            h.Pulse(Begin.AddSeconds(16));
            Check(h.Submissions.Count == 0 && h.CloseCalls == 0, "post-journal " + mutation + " cannot reach broker send", h);
            Check(Events(h, "order_attempt").Count() == 0, "locally aborted " + mutation + " is not exported as a broker attempt");
            if (mutation == "nonfinite_margin")
            {
                s.MarginPerUnit = 1000; h.Pulse(Begin.AddSeconds(18));
                Check(h.Submissions.Count == 1, "unsubmitted final validation rejection can recover without ambiguous latch", h);
            }
        }

        foreach (int minutes in new[] { 1, 5, 15, 30, 60, 240 })
        {
            var clean = Make("BTCUSD", false, minutes); clean.StartRuntime(); clean.Pulse(Begin.AddSeconds(16));
            var poison = Make("BTCUSD", false, minutes);
            foreach (var bars in poison.MarketData.Values.Values)
            {
                int last = bars.Count - 1;
                bars.OpenPrices[last] = 1000000; bars.HighPrices[last] = 2000000; bars.LowPrices[last] = 1;
                bars.ClosePrices[last] = 1500000; bars.TickVolumes[last] = 100000000;
            }
            poison.StartRuntime(); poison.Pulse(Begin.AddSeconds(16));
            Check(!clean.Stopped && !poison.Stopped, SignalTimeframes.Label(minutes) + " runtime timeframe mapping starts");
            Check(clean.Submissions.Count == 1 && poison.Submissions.Count == 1, SignalTimeframes.Label(minutes) + " completed-bar fixture executes independently of unfinished bars", poison);
            var a = clean.Submissions.Single(); var b = poison.Submissions.Single();
            Check(a.Side == b.Side && a.Units == b.Units && a.StopPips == b.StopPips && a.TargetPips == b.TargetPips && a.Comment == b.Comment,
                SignalTimeframes.Label(minutes) + " unfinished fast/higher bar poison cannot change side, size, protection or identity");
        }
        var badFrame = Make(); badFrame.NonFxSignalMinutes = 7; badFrame.StartRuntime();
        Check(badFrame.Stopped && badFrame.Submissions.Count == 0, "unsupported minute values fail startup explicitly");

        var closed = Started(); closed.Pulse(Begin.AddSeconds(16));
        var p = closed.Positions.Single(); closed.Server.Time = Begin.AddSeconds(20); closed.CloseAsBroker(p, PositionCloseReason.TakeProfit, 2);
        closed.Pulse(Begin.AddSeconds(22)); closed.Pulse(Begin.AddSeconds(24));
        Check(Events(closed, "close_event").Count() == 1 && Events(closed, "closed_deal").Count() == 1, "close event and final broker-history deal are distinct and unchanged rows deduplicated", closed);
        var deal = Events(closed, "closed_deal").Single();
        Check(deal.GetProperty("data").GetProperty("dealId").GetInt32() > 0 && deal.GetProperty("accountKey").GetString().StartsWith("UAI"), "close evidence includes anonymous account and deal identities for cross-session deduplication");
        closed.History.Last().Commissions = -.25; closed.History.Last().NetProfit -= .25;
        closed.Account.Balance -= .25; closed.Account.Equity -= .25;
        closed.Pulse(Begin.AddSeconds(26)); closed.Pulse(Begin.AddSeconds(28));
        Check(Events(closed, "closed_deal_revision").Count() == 1 && Events(closed, "closed_deal_revision").Single().GetProperty("data").GetProperty("net").GetDouble() == 1.75,
            "broker commission correction emits one revised final net record", closed);
        Check(Evidence(closed).All(x => x.GetProperty("source").GetString() == "SYNTHETIC_RUNTIME_TEST"), "fake runtime cannot label its exported orders as actual broker-demo evidence");
        Check(Events(closed, "contract").Any(x => x.GetProperty("data").GetProperty("minUnits").GetDouble() > 0), "contract export records real API binding fields from synthetic contract");

        var nativeMode = Make(); nativeMode.RunningMode = RunningMode.SilentBacktesting; nativeMode.StartRuntime(); nativeMode.Pulse(Begin.AddSeconds(16));
        Check(Evidence(nativeMode).All(x => x.GetProperty("source").GetString() == "SYNTHETIC_RUNTIME_TEST" && x.GetProperty("runningMode").GetString() == "SilentBacktesting"),
            "simulated native backtest remains synthetic, with platform mode separately recorded");

        var rows = new List<string>(); int appends = 0;
        var failing = new EvidenceExport("SYNTHETIC_RUNTIME_TEST", "RealTime", "Desktop", "test", Begin, true, rows.Add,
            (path, line) => { appends++; throw new System.IO.IOException("synthetic unavailable disk"); }, "hash-only");
        failing.Write("preflight_rejected", Begin, new { metric = double.NaN }); failing.Write("order_rejected", Begin, new { error = "NoMoney" });
        Check(appends == 1 && !failing.FileEnabled && rows.Count(x => x.StartsWith("UAI_EVIDENCE ")) == 2, "failed local evidence writer switches once to complete JSONL log fallback");
        Check(JsonDocument.Parse(rows.First(x => x.StartsWith("UAI_EVIDENCE ")).Substring(13)).RootElement.GetProperty("data").GetProperty("metric").GetString() == "NaN", "nonfinite rejected broker data preserves valid JSON evidence");
        int cloudWrites = 0; var cloudRows = new List<string>();
        var cloud = new EvidenceExport("NATIVE_BACKTEST", "SilentBacktesting", "Cloud", "test", Begin, true, cloudRows.Add,
            (path, line) => cloudWrites++);
        cloud.Write("session_start", Begin, new { syntheticSerializerCheckOnly = true });
        Check(cloudWrites == 0 && cloudRows.Count == 1 && !cloud.FileEnabled, "Cloud evidence never claims or attempts persistent file export");
        var files = new Dictionary<string, string>();
        var local = new EvidenceExport("SYNTHETIC_RUNTIME_TEST", "RealTime", "Desktop", "test", Begin, true, _ => { },
            (path, line) => files[path] = files.GetValueOrDefault(path, "") + line + "\n");
        local.Write("contract", Begin, new { symbol = "SYNTHETIC" }); local.Write("order_attempt", Begin.AddSeconds(1), new { units = .001 });
        Check(files.Single().Key.StartsWith("evidence" + System.IO.Path.DirectorySeparatorChar) && files.Single().Value.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length == 2,
            "local writer uses relative algorithm subdirectory and append-only JSONL records");
        Console.WriteLine("Execution V2 targeted checks: " + (_checks - startChecks) + " passed; synthetic execution and serialization only.");
    }
    private static void ExecutionV3Checks()
    {
        int beginChecks=_checks;
        var btc=Make("BTCUSD",false,null,true);
        Check(btc.EnableV3Exploration&&!btc.UseLegacyStrategies&&btc.MaxSymbols==500&&
            btc.EntryRiskPercent==3&&btc.PortfolioRiskPercent==18&&btc.MaxPositions==12&&
            btc.SignalMinutes==15&&btc.NonFxSignalMinutes==15&&btc.DailyGoalUsd==50,
            "V3 production metadata uses the requested aggressive DEMO and reporting defaults");
        var bs=btc.Symbols.GetSymbol("BTCUSD");
        bs.Ask=bs.Bid+5; // Synthetic 0.147 ATR spread: old 0.12 gate rejected it.
        btc.StartRuntime(); btc.Pulse(Begin.AddSeconds(16));
        CheckSent(btc,"V3 BTC momentum with moderately larger spread");
        Check(btc.Submissions.Single().Comment.Contains("|V3_TREND_CONTINUATION|"),
            "V3 new hypothesis actually reached the only protected order call",btc);
        Check(btc.Logs.Any(x=>x.Contains("goalUSD=50.00")&&x.Contains("reportOnly=True")),
            "daily net USD target reported without controlling entries");
        btc.Pulse(Begin.AddSeconds(18));
        Check(btc.Submissions.Count==1,"V3 timer does not duplicate a filled signal");
        foreach(var coin in new[]{"ETH","XRP","SOL","DOGE","ADA","AVAX","LINK","SHIB","SUI","TON","NEAR","PEPE","UNKNOWN_NEW_TOKEN"})
        {
            string name=coin+"USD";
            var h=Make(name,false,null,true);
            var symbol=h.Symbols.GetSymbol(name);
            symbol.BaseAsset=new Asset(coin);
            symbol.Description=coin=="UNKNOWN_NEW_TOKEN"?"Broker cryptocurrency CFD":"";
            h.StartRuntime();h.Pulse(Begin.AddSeconds(16));
            CheckSent(h,"V3 discovered crypto "+coin);
            Check(h.Logs.Any(x=>x.Contains("UAI CONTRACT symbol="+name+" class=Crypto")),"correct crypto contract class "+coin,h);
        }
        var fx=Make("EURUSD",false,null,true);fx.StartRuntime();fx.Pulse(Begin.AddSeconds(16));
        CheckSent(fx,"V3 EURUSD using same production cost and protection pipeline");
        var universe=Make("BTCUSD",false,null,true);
        foreach(var coin in new[]{"ETH","XRP","SOL","DOGE","ADA","AVAX","LINK","SHIB","SUI","TON"})
        {
            var other=Make(coin+"USD",false,null,true);other.Symbols.GetSymbol(coin+"USD").BaseAsset=new Asset(coin);
            foreach(var p in other.Symbols.Values)universe.Symbols.Values[p.Key]=p.Value;
            foreach(var p in other.MarketData.Values)universe.MarketData.Values[p.Key]=p.Value;
        }
        universe.StartRuntime();
        var contexts=(IDictionary)typeof(Ultimate_AI_Trading_Robot_DEMO).GetField("_contexts",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(universe);
        Check(contexts.Count==8&&universe.Logs.Any(x=>x.Contains("cryptoSelected=11/11")&&x.Contains("pending=3")),
            "V3 selects entire recognized crypto universe and loads a bounded first batch",universe);
        universe.Pulse(Begin.AddSeconds(16));
        Check(contexts.Count==11,"V3 loads deferred crypto symbols without restricting discovery to BTC",universe);
        Check(universe.Submissions.Count>0&&universe.Submissions.Count<=universe.MaxPositions,"portfolio limits apply across the broader universe",universe);
        var flat=Make("BTCUSD",false,null,true);
        foreach(var bars in flat.MarketData.Values.Values)
            for(int i=0;i<bars.Count;i++){bars.OpenPrices[i]=bars.ClosePrices[i]=50000;bars.HighPrices[i]=50010;bars.LowPrices[i]=49990;}
        var fs=flat.Symbols.GetSymbol("BTCUSD");fs.Bid=50000;fs.Ask=50000.1;
        flat.StartRuntime();flat.Pulse(Begin.AddSeconds(16));
        Check(flat.Submissions.Count==0,"flat artificial market cannot manufacture trades",flat);
        var wide=Make("BTCUSD",false,null,true);var ws=wide.Symbols.GetSymbol("BTCUSD");ws.Ask=ws.Bid+100;
        wide.StartRuntime();wide.Pulse(Begin.AddSeconds(16));wide.Pulse(Begin.AddSeconds(62));
        Check(wide.Submissions.Count==0&&wide.Logs.Any(x=>x.Contains("SPREAD_TO_VOLATILITY")||x.Contains("scan=SPREAD_TO_VOLATILITY")),
            "V3 still rejects uneconomic excessive spreads",wide);
        var closedMarket=Make("BTCUSD",false,null,true);closedMarket.Symbols.GetSymbol("BTCUSD").MarketHours.Open=false;
        closedMarket.StartRuntime();closedMarket.Pulse(Begin.AddSeconds(16));
        Check(closedMarket.Submissions.Count==0,"V3 respects actual broker market closure",closedMarket);
        var live=Make("BTCUSD",false,null,true);live.Account.IsLive=true;live.StartRuntime();live.Pulse(Begin.AddSeconds(16));
        Check(live.Stopped&&live.Submissions.Count==0,"V3 high-risk profile remains impossible on live account",live);
        Check(AssetClassifier.ClassifyBroker("UNKNOWNUSD","UNKNOWN","USD","Ordinary CFD")==AssetKind.Unknown,
            "unknown USD instrument is not automatically called cryptocurrency");
        Check(AssetClassifier.Classify("ETHBTC","ETH","BTC")==AssetKind.Crypto,"crypto cross pairs supported");
        Console.WriteLine("V3 exploration runtime checks: "+(_checks-beginChecks)+" passed; synthetic execution only.");
    }
    private static void ProfitLockV4Checks()
    {
        int start=_checks;
        Check(ProfitLockPolicy.Activation(6,.5,.35)==6*.35,"activation uses original monetary risk");
        Check(ProfitLockPolicy.Activation(0,.5,.35)==.5,"cash trigger for recovered position");
        Check(Math.Abs(ProfitLockPolicy.Floor(5,.6)-3)<1e-9,"peak net retention math");
        Check(ProfitLockPolicy.TryStop(1,110,5,3,1,.1,.1,95,120,out var buyStop,out var buyNet)&&
            Math.Abs(buyStop-108)<1e-8&&Math.Abs(buyNet-3)<1e-8,"buy stop protects estimated net");
        Check(ProfitLockPolicy.TryStop(-1,90,5,3,1,.1,.1,105,80,out var sellStop,out var sellNet)&&
            Math.Abs(sellStop-92)<1e-8&&Math.Abs(sellNet-3)<1e-8,"sell stop protects estimated net");
        Check(!ProfitLockPolicy.TryStop(1,110,5,3,1,.1,.1,109,120,out _,out _),"cannot loosen an existing buy stop");
        Check(!ProfitLockPolicy.TryStop(-1,90,5,3,1,.1,.1,91,80,out _,out _),"cannot loosen an existing sell stop");
        Check(!ProfitLockPolicy.TryStop(1,110,5,3,1,.1,6,95,120,out _,out _),"broker minimum prevents fictitious positive lock");
        Check(!ProfitLockPolicy.TryStop(1,110,3,3,1,.1,.1,95,120,out _,out _),"breached floor cannot be installed behind current market");

        // Actual production timer, position and API boundary; synthetic P&L/quotes.
        var h=Make("BTCUSD",false,null,true);
        h.StartRuntime();h.Pulse(Begin.AddSeconds(16));CheckSent(h,"V4 profit lock initial protected trade");
        var p=h.Positions.Single();var s=h.Symbols.GetSymbol(p.SymbolName);
        double initialStop=p.StopLoss.Value,tp=p.TakeProfit.Value;
        Check(h.EnableProfitLock&&h.ProfitLockFallbackClose&&h.ProfitLockRetainPercent==60,"V4 enabled default");
        void QuoteProfit(Harness bot,Position position,double net,int second)
        {
            var sy=bot.Symbols.GetSymbol(position.SymbolName);
            position.NetProfit=net;
            double market=position.EntryPrice+(position.TradeType==TradeType.Buy?1:-1)*net/position.VolumeInUnits;
            if(position.TradeType==TradeType.Buy){sy.Bid=market;sy.Ask=market+sy.TickSize;}
            else{sy.Ask=market;sy.Bid=market-sy.TickSize;}
            bot.Pulse(Begin.AddSeconds(second));
        }
        QuoteProfit(h,p,.10,18);
        Check(h.ModifyCalls==0&&h.CloseCalls==0,"small positive profit does not prematurely arm");
        QuoteProfit(h,p,3,20);
        Check(h.ModifyCalls==1&&p.StopLoss.Value>initialStop&&p.TakeProfit.Value==tp&&p.StopLoss.Value>p.EntryPrice,
            "actual timer requests profitable broker stop without changing TP",h);
        double first=p.StopLoss.Value;
        QuoteProfit(h,p,5,24);
        Check(h.ModifyCalls==2&&p.StopLoss.Value>first&&p.TakeProfit.Value==tp,"new peak ratchets stop",h);
        double secondStop=p.StopLoss.Value;
        QuoteProfit(h,p,4,28);
        Check(h.ModifyCalls==2&&p.StopLoss.Value==secondStop&&h.CloseCalls==0,"retracement above floor leaves stop unchanged",h);
        QuoteProfit(h,p,2.5,32);
        Check(h.CloseCalls==1&&h.Positions.Count==0&&h.Logs.Any(x=>x.Contains("UAI PROFIT_LOCK_EXIT")),
            "floor breach triggers explicit close, not a new reverse position",h);
        Check(Events(h,"profit_lock_stop_attempt").Count()==2&&Events(h,"profit_lock_exit_attempt").Count()==1,
            "confirmed stops and fallback exit recorded separately");

        var reject=Make("BTCUSD",false,null,true);reject.StartRuntime();reject.Pulse(Begin.AddSeconds(16));
        var rp=reject.Positions.Single();double old=rp.StopLoss.Value;reject.RejectNextModify=true;
        QuoteProfit(reject,rp,4,20);
        Check(reject.ModifyCalls==1&&rp.StopLoss.Value==old&&reject.CloseCalls==0,
            "broker rejection leaves original protection intact",reject);
        QuoteProfit(reject,rp,1.5,24);
        Check(reject.CloseCalls==1&&reject.Positions.Count==0,"fallback still protects on retracement after rejected modification",reject);

        var off=Make("BTCUSD",false,null,true);off.EnableProfitLock=false;off.StartRuntime();off.Pulse(Begin.AddSeconds(16));
        var op=off.Positions.Single();QuoteProfit(off,op,5,20);QuoteProfit(off,op,1,24);
        Check(off.ModifyCalls==0&&off.CloseCalls==0,"disabled profit lock retains legacy SL/TP behavior",off);

        var live=Make("BTCUSD",false,null,true);live.StartRuntime();live.Pulse(Begin.AddSeconds(16));
        var lp=live.Positions.Single();live.Account.IsLive=true;QuoteProfit(live,lp,5,20);
        Check(live.Stopped&&live.ModifyCalls==0&&live.CloseCalls==0,"live-account switch forbids profit-lock actions",live);

        var shortBot=FromV2Bars("V2_FX_RANGE_FAILURE",15,true);shortBot.EnableProfitLock=true;
        shortBot.ProfitLockRiskFraction=0;shortBot.StartRuntime();shortBot.Pulse(Begin.AddSeconds(16));
        var sp=shortBot.Positions.Single();double oldSell=sp.StopLoss.Value;
        QuoteProfit(shortBot,sp,2,20);
        Check(shortBot.ModifyCalls==1&&sp.StopLoss.Value<oldSell&&sp.StopLoss.Value<sp.EntryPrice,"actual short-side stop ratchet",shortBot);

        Console.WriteLine("V4 profit-lock checks: "+(_checks-start)+" passed; synthetic profit paths and API simulation only.");
    }
    private static void LedgerRecoveryV5Checks()
    {
        int start=_checks;
        var h=TwoAssets();
        h.StartRuntime();
        InjectQualified(h,("BTCUSD",FixedSignal(h,"BTCUSD")));
        h.Pulse(Begin.AddSeconds(16));
        Check(h.Submissions.Count==1&&h.Positions.Count==1,"V5 test has original broker-protected entry",h);
        var closed=h.Positions.Single();
        h.Server.Time=Begin.AddSeconds(20);h.CloseAsBroker(closed,PositionCloseReason.StopLoss,-.5);
        h.Pulse(Begin.AddSeconds(22));
        var state=(Ultimate_AI_Trading_Robot_DEMO.PersistentState)typeof(Ultimate_AI_Trading_Robot_DEMO)
            .GetField("_state",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(h);
        Check(state.Execution.PendingCloses.Count==0&&state.Execution.ClosedFingerprints.Count==1,
            "V5 actual runtime reconciles close normally",h);
        h.Server.Time=Begin.AddSeconds(26);
        h.Positions.RaiseClosed(closed,PositionCloseReason.StopLoss);
        Check(state.Execution.PendingCloses.Single().ExpectedDealId==closed.Id+10000,
            "V5 delayed callback binds already reconciled final deal instead of demanding another",h);
        h.Pulse(Begin.AddSeconds(28));
        Check(state.Execution.PendingCloses.Count==0,"V5 delayed callback clears on valid snapshot",h);
        // Recreate exact V4 orphaned wait marker (no expected deal and all
        // final deals already in baseline), with real original-fill record.
        ExecutionLedger.ExpectClose(state.Execution,closed.Id);
        Check(state.Execution.PendingCloses.Single().PreviouslyKnownDealIds.Count==1,"V5 old persisted pending shape");
        InjectQualified(h,("ETHUSD",FixedSignal(h,"ETHUSD")));
        h.Pulse(Begin.AddSeconds(30));
        Check(state.Execution.PendingCloses.Count==0&&h.Logs.Any(x=>x.Contains("UAI LEDGER_CLOSE_RECOVERED")),
            "V5 actual timer releases proven orphaned close without resetting history",h);
        Check(h.Submissions.Count==2&&h.Positions.Count==1&&h.Submissions.Last().Symbol=="ETHUSD",
            "V5 recovered ledger resumes actual protected order adapter for next eligible asset",h);
        Check(Math.Abs(state.Execution.OriginBalance-200)<1e-8&&state.Execution.ClosedFingerprints.Count==1,
            "V5 recovery retains original balance and closed cash history");
        Console.WriteLine("V5 ledger recovery runtime checks: "+(_checks-start)+" passed; synthetic broker API only.");
    }
    private static void CurrencyQualityV6Checks()
    {
        int before=_checks;
        var aliases=new[]{"AAVUSD","ATMUSD","FLOUSD","NERUSD","ONDUSD","PEPUSD","SHBUSD","BNKUSD","MANUSD","SANUSD","Crypto10","Crypto20","Crypto30"};
        foreach(var name in aliases)
        {
            Check(AssetClassifier.ClassifyV6("Pepperstone Demo",name,name.Replace("USD",""),"USD","")==AssetKind.Crypto,"V6 official broker alias "+name);
            Check(AssetClassifier.ClassifyV6("Pepperstone Demo",name+".a",name.Replace("USD",""),"USD","")==AssetKind.Crypto,"V6 suffix alias "+name);
        }
        Check(AssetClassifier.ClassifyV6("Other","MANUSD","MAN","USD","")==AssetKind.Unknown,"broker aliases scoped to verified broker");
        Check(AssetClassifier.ClassifyV6("Pepperstone","MANUSD","MAN","USD","Common stock CFD")==AssetKind.Equity,"explicit stock metadata prevails");
        Check(AssetClassifier.ClassifyV6("Pepperstone","NEWUSD","NEW","USD","Cryptocurrency CFD")==AssetKind.Crypto,"future broker-described token");
        Check(AssetClassifier.ClassifyV6("Pepperstone","NEWUSD","NEW","USD","Unknown CFD")==AssetKind.Unknown,"unknown symbol not presumed crypto");
        Check(AssetClassifier.ClassifyV6("Pepperstone","USDNGN","USD","NGN","")==AssetKind.Forex,"expanded exotic FX");
        Check(AssetClassifier.ClassifyV6("Pepperstone","BTCEUR","BTC","EUR","")==AssetKind.Crypto,"non-USD crypto pair");
        var perf=new RecentPerformance();
        for(int j=0;j<4;j++)perf.Observe(1,Begin.AddMinutes(j-10));
        perf.Observe(-5,Begin.AddMinutes(-5));
        Check(perf.Wins==4&&perf.Losses==1&&perf.Net==-1&&perf.RiskScale<1,"80 percent winners can still lose money");
        perf.Observe(-1,Begin.AddMinutes(-1));
        Check(perf.CoolingDown(Begin,TimeSpan.FromMinutes(15)),"two consecutive losing closes temporary cooldown");
        Check(!perf.CoolingDown(Begin.AddMinutes(30),TimeSpan.FromMinutes(15)),"automatic resumption after cooldown");
        var winning=new RecentPerformance();winning.Observe(2,Begin);
        Check(winning.Weight>1&&winning.RiskScale==1,"positive evidence ranks higher but never raises risk above configured cap");
        var candles=Enumerable.Range(0,13).Select(j=>new MarketBar(Begin.AddMinutes(j-13),100,101,99,100,1)).ToList();
        candles[12]=new MarketBar(Begin.AddMinutes(-1),101,102,98,99,1);
        var direction=new Candidate{Direction=1,Atr=2,Strategy="V3_TREND_CONTINUATION"};
        Check(EntryQualityPolicy.ReversalRisk(candles,direction),"clear bearish reversal rejects long");
        direction.Direction=-1;Check(!EntryQualityPolicy.ReversalRisk(candles,direction),"same reversal not a short veto");

        var btc=Make("BTCUSD",false,null,true,true);btc.StartRuntime();btc.Pulse(Begin.AddSeconds(16));
        CheckSent(btc,"V6 crypto H1/H4 protected pipeline");
        Check(btc.Logs.Any(x=>x.Contains("UAI V6_CRYPTO_TIMEFRAME signal=H1 higher=H4")),"V6 crypto uses independent timeframe",btc);
        var fx=Make("EURUSD",false,null,true,true);fx.StartRuntime();fx.Pulse(Begin.AddSeconds(16));
        CheckSent(fx,"V6 forex M15/H1 preserved pipeline");
        var universe=Make("BTCUSD",false,null,true,true);universe.Account.BrokerName="Pepperstone Demo";universe.MaxSymbols=1;universe.MaxPositions=1;
        foreach(var name in aliases.Concat(new[]{"EURUSD","ETHUSD"}))
        {
            var other=Make(name,false,null,true,true);
            var sym=other.Symbols.GetSymbol(name);
            if(aliases.Contains(name))sym.BaseAsset=new Asset(name.Replace("USD",""));
            foreach(var kv in other.Symbols.Values)universe.Symbols.Values[kv.Key]=kv.Value;
            foreach(var kv in other.MarketData.Values)universe.MarketData.Values[kv.Key]=kv.Value;
        }
        universe.StartRuntime();universe.Pulse(Begin.AddSeconds(16));universe.Pulse(Begin.AddSeconds(30));
        var contexts=(IDictionary)typeof(Ultimate_AI_Trading_Robot_DEMO).GetField("_contexts",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(universe);
        Check(contexts.Count==16&&aliases.All(x=>contexts.Contains(x))&&contexts.Contains("EURUSD"),"V6 all recognized currencies selected even with supplemental cap=1",universe);
        universe.Pulse(Begin.AddSeconds(62));
        Check(universe.Logs.Any(x=>x.Contains("UAI V6_CURRENCY class=Crypto catalog=15 loaded=15")),"V6 complete crypto coverage reported",universe);

        var recent=Make("BTCUSD",false,null,true,true);
        recent.Account.Balance=recent.Account.Equity=198;
        for(int j=0;j<2;j++)recent.History.Add(new HistoricalTrade{ClosingDealId=700+j,PositionId=70+j,SymbolName="BTCUSD",
            Label="ULTIMATE_AI_DEMO",Comment="UAIOLD"+j+"|V3_TREND_CONTINUATION|"+Begin.AddHours(-2-j).Ticks,
            EntryTime=Begin.AddHours(-2-j),ClosingTime=Begin.AddMinutes(-3+j),NetProfit=-1,GrossProfit=-1,VolumeInUnits=.001});
        recent.StartRuntime();recent.Pulse(Begin.AddSeconds(16));
        Check(recent.Submissions.Count==0&&recent.Logs.Any(x=>x.Contains("V6_SYMBOL_LOSS_COOLDOWN")),"V6 learns actual prior closed positions without previous in-memory risk record",recent);
        Check(recent.Logs.Any(x=>x.Contains("scope=ALL completed=2 wins=0 losses=2")&&x.Contains("net=-2.00")),"V6 actual net outcome report",recent);
        recent.Pulse(Begin.AddHours(2));
        Check(recent.Logs.Any(x=>x.Contains("UAI V6_CURRENCY")),"V6 cooldown is per symbol, not global session stop");
        var high=Make("BTCUSD",false,null,true,true);high.EntryRiskPercent=4;high.PortfolioRiskPercent=20;
        high.StartRuntime();high.Pulse(Begin.AddSeconds(16));CheckSent(high,"V6 optional high-risk DEMO preset");
        var live=Make("BTCUSD",false,null,true,true);live.EntryRiskPercent=4;live.Account.IsLive=true;live.StartRuntime();live.Pulse(Begin.AddSeconds(16));
        Check(live.Stopped&&live.Submissions.Count==0,"V6 high-risk preset cannot trade real account",live);
        Console.WriteLine("V6 currency and recent-net quality checks: "+(_checks-before)+" passed; synthetic fixtures only, not broker trading or profitability.");
    }
    private static void DiversificationV7Checks()
    {
        int begin=_checks;
        var aud=CurrencyFactorPolicy.Keys(AssetKind.Forex,"AUD","USD",1);
        var same=CurrencyFactorPolicy.Keys(AssetKind.Forex,"EUR","AUD",-1);
        var other=CurrencyFactorPolicy.Keys(AssetKind.Forex,"AUD","CHF",1);
        Check(aud.Intersect(same).Contains("FX|AUD|1"),"V7 base and inverse quote encode same AUD directional bet");
        Check(CurrencyFactorPolicy.Blocked(other,new[]{aud,same},Array.Empty<string[]>(),2,3)=="V7_FACTOR_OPEN_CAP:FX|AUD|1","V7 two different open pairs block third same direction");
        Check(CurrencyFactorPolicy.Blocked(other,Array.Empty<string[]>(),new[]{aud,same},2,3)=="V7_FACTOR_RECENT_CAP:FX|AUD|1","V7 sequential closed bets count in rolling window");
        Check(CurrencyFactorPolicy.Blocked(CurrencyFactorPolicy.Keys(AssetKind.Forex,"AUD","CHF",-1),new[]{aud,same},new[]{aud,same},2,3)=="CLEAR","V7 opposite direction is not incorrectly classified as same bet");
        var btc=CurrencyFactorPolicy.Keys(AssetKind.Crypto,"BTC","USD",1);
        var xbt=CurrencyFactorPolicy.Keys(AssetKind.Crypto,"XBT","EUR",1);
        Check(btc.Intersect(xbt).Contains("COIN|BTC|1"),"V7 canonical crypto alias exposure");
        Check(CurrencyFactorPolicy.Blocked(xbt,new[]{btc},Array.Empty<string[]>(),2,3)=="V7_FACTOR_OPEN_CAP:COIN|BTC|1","V7 same cryptocurrency across quote currencies is capped");
        var broad=new[]{"BTC","ETH","SOL"}.Select(x=>CurrencyFactorPolicy.Keys(AssetKind.Crypto,x,"USD",1)).ToArray();
        Check(CurrencyFactorPolicy.Blocked(CurrencyFactorPolicy.Keys(AssetKind.Crypto,"XRP","USD",1),broad,Array.Empty<string[]>(),2,3)=="V7_FACTOR_OPEN_CAP:CRYPTO_MARKET|1","V7 broad crypto exposure cap");
        Check(CurrencyFactorPolicy.Keys(AssetKind.Crypto,"ETH","BTC",1).Contains("COIN|BTC|-1")&&!CurrencyFactorPolicy.Keys(AssetKind.Crypto,"ETH","BTC",1).Any(k=>k.StartsWith("CRYPTO_MARKET")),"V7 relative coin cross not mistaken for outright broad crypto");
        Check(ThesisRiskPolicy.TryTighten(1,100,95,110,2,.1,.1,out var buy)&&Math.Abs(buy-99.4)<1e-8,"V7 tighten long to broker grid");
        Check(ThesisRiskPolicy.TryTighten(-1,100,105,90,2,.1,.1,out var sell)&&Math.Abs(sell-100.6)<1e-8,"V7 tighten short to broker grid");
        Check(!ThesisRiskPolicy.TryTighten(1,100,99.8,110,2,.1,.1,out _),"V7 never loosen existing stop");
        Check(ThesisRiskPolicy.TryTighten(1,100,95,110,2,1,.1,out var constrained)&&constrained<=98.9+1e-8,"V7 respect broker minimum stop distance");
        var bars=Enumerable.Range(0,22).Select(j=>new MarketBar(Begin.AddMinutes(-15*(22-j)),100,101,99,100,1)).ToList();
        bars[21]=new MarketBar(Begin.AddMinutes(-15),100,100.1,97,97.5,1);
        Check(ThesisRiskPolicy.Adverse(bars,Begin.AddHours(-1),Begin,TimeSpan.FromMinutes(15),1,out var a)&&a>0,"V7 confirmed closed bearish thesis break");
        Check(!ThesisRiskPolicy.Adverse(bars,Begin.AddHours(-1),Begin.AddMinutes(-1),TimeSpan.FromMinutes(15),1,out _),"V7 no lookahead at incomplete adverse candle");
        Check(!ThesisRiskPolicy.Adverse(bars,Begin.AddMinutes(-10),Begin,TimeSpan.FromMinutes(15),1,out _),"V7 no invalidation based on candle opened before entry");
        Check(!ThesisRiskPolicy.Adverse(bars,Begin.AddHours(-1),Begin,TimeSpan.FromMinutes(15),-1,out _),"V7 bullish versus bearish thesis distinguished");

        var h=Make("BTCUSD",false,null,true,true,true);
        Check(h.EnableV7Diversification&&h.EnableThesisStop&&h.CryptoFairPriority&&h.EntryRiskPercent==2.5&&h.PortfolioRiskPercent==15&&h.MinNetRewardRisk==1.25,"V7 metadata defaults");
        h.StartRuntime();h.Pulse(Begin.AddSeconds(16));CheckSent(h,"V7 qualified crypto H1 protected order");
        h.Pulse(Begin.AddSeconds(62));
        Check(h.Logs.Any(x=>x.Contains("UAI V7_CRYPTO_FUNNEL")&&x.Contains("fills=1")),"V7 crypto execution funnel");
        var fx=Make("EURUSD",false,null,true,true,true);
        fx.StartRuntime();fx.Pulse(Begin.AddSeconds(16));CheckSent(fx,"V7 qualified FX order");
        var live=Make("BTCUSD",false,null,true,true,true);live.Account.IsLive=true;live.StartRuntime();live.Pulse(Begin.AddSeconds(16));
        Check(live.Stopped&&live.Submissions.Count==0,"V7 real account disabled");
        // Exercise real runtime gate using two historical distinct pairs, both
        // long AUD, one through the inverse quote. Same-currency risk is not
        // merely a symbol-name comparison or a pairwise correlation.
        var gate=Make("EURUSD",false,null,true,true,true);
        var sym=gate.Symbols.GetSymbol("EURUSD");sym.BaseAsset=new Asset("AUD");
        var prev1=Make("AUDCHF",false,null,true,true,true).Symbols.GetSymbol("AUDCHF");prev1.BaseAsset=new Asset("AUD");prev1.QuoteAsset=new Asset("CHF");
        var prev2=Make("GBPAUD",false,null,true,true,true).Symbols.GetSymbol("GBPAUD");prev2.BaseAsset=new Asset("GBP");prev2.QuoteAsset=new Asset("AUD");
        // Historical metadata is available for the factor gate, even when
        // historical symbol bars are unavailable during startup.
        gate.Symbols.Values["AUDCHF"]=prev1;gate.Symbols.Values["GBPAUD"]=prev2;
        gate.Account.Balance=gate.Account.Equity=198;
        for(int j=0;j<2;j++)gate.History.Add(new HistoricalTrade{ClosingDealId=990+j,PositionId=90+j,
            SymbolName=j==0?"AUDCHF":"GBPAUD",TradeType=j==0?TradeType.Buy:TradeType.Sell,
            Label="ULTIMATE_AI_DEMO",Comment="UAIHIST"+j+"|V3_TREND_CONTINUATION|"+Begin.AddMinutes(-20+j).Ticks,
            EntryTime=Begin.AddMinutes(-20+j),ClosingTime=Begin.AddMinutes(-3+j),NetProfit=-1,GrossProfit=-1,VolumeInUnits=1000});
        gate.StartRuntime();gate.Pulse(Begin.AddSeconds(16));
        Check(gate.Submissions.Count==0&&gate.Logs.Any(x=>x.Contains("V7_FACTOR_RECENT_CAP:FX|AUD|1")),"V7 actual runtime rejects third historical AUD-direction entry",gate);
        Console.WriteLine("V7 diversification and thesis risk checks: "+(_checks-begin)+" passed; synthetic API and fixtures only.");
    }
}
