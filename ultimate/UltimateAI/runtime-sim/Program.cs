using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using cAlgo.API;
using cAlgo.API.Internals;
using cAlgo.Robots;
using cAlgo.Robots.UltimateAI;

internal sealed class Harness : Ultimate_AI_Trading_Robot_DEMO
{
    public void StartRuntime() => base.OnStart();
    public void Pulse(DateTime at)
    {
        Server.Time = at;
        foreach (var s in Symbols.Values.Values) s.Quote();
        if (!Stopped) base.OnTimer();
    }
}
internal static partial class Program
{
    private static int _checks;
    private static readonly DateTime Begin = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
    private static void Check(bool value, string label, Harness h = null)
    {
        _checks++;
        if (value) return;
        if (h != null) foreach (string log in h.Logs.TakeLast(35)) Console.WriteLine(log);
        throw new Exception("FAILED: " + label);
    }
    private static Harness Make(string name = "BTCUSD", bool aggressive = false, int? nonFxMinutes = 15, bool v3 = false, bool v6 = false, bool v7 = false)
    {
        var h = new Harness();
        foreach (var p in typeof(Ultimate_AI_Trading_Robot_DEMO).GetProperties())
        {
            var a = p.GetCustomAttribute<ParameterAttribute>();
            if (a != null) p.SetValue(h, Convert.ChangeType(a.DefaultValue, p.PropertyType, CultureInfo.InvariantCulture));
        }
        // Preserve earlier M15/H1 regression fixtures explicitly. null exercises
        // the actual production default for non-FX assets (currently H1/H4).
        h.UseLegacyStrategies = !v3;
        h.IncludeAllCurrencySymbols=v6||v7;h.EnableV6Quality=v6||v7;h.EnableV7Diversification=v7;
        if(!v7){h.EntryRiskPercent=3;h.PortfolioRiskPercent=18;h.ClassRiskPercent=15;h.CorrelationRiskPercent=12;h.MinNetRewardRisk=1;}

        if(!v3)
        {
            h.EnableV3Exploration=false; h.MaxSymbols=96; h.NonFxSignalMinutes=60;
            h.EntryRiskPercent=.75; h.PortfolioRiskPercent=6; h.ClassRiskPercent=4;
            h.CorrelationRiskPercent=3; h.DailyLossPercent=5; h.MaxDrawdownPercent=20;
            h.MaxMarginPercent=40; h.MaxPositions=8;
        } // Historical V1/V2 fixtures retain their exact former defaults.
        if (nonFxMinutes.HasValue) h.NonFxSignalMinutes = nonFxMinutes.Value;
        h.Server.Time = Begin;
        double start = 50000, step = 10, tick = .1, pip = 1, min = .001, max = 10, unitStep = .001, margin = 1000, lot = 1;
        string baseAsset = "BTC";
        switch (name)
        {
            case "EURUSD": start = 1.1; step = .0001; tick = .00001; pip = .0001; min = 1000; max = 100000; unitStep = 1000; margin = .002; lot = 100000; baseAsset = "EUR"; break;
            case "ETHUSD": start = 2500; step = .5; tick = .01; pip = .1; min = .01; max = 100; unitStep = .01; margin = 100; lot = 1; baseAsset = "ETH"; break;
            case "XAUUSD": start = 2500; step = .5; tick = .01; pip = .1; min = 1; max = 100; unitStep = 1; margin = 10; lot = 100; baseAsset = "XAU"; break;
            case "WTI": start = 75; step = .02; tick = .001; pip = .01; min = 1; max = 100; unitStep = 1; margin = 1; lot = 100; baseAsset = "WTI"; break;
            case "US500": start = 5000; step = 1; tick = .1; pip = 1; min = .1; max = 100; unitStep = .1; margin = 10; lot = 1; baseAsset = "US500"; break;
            case "AAPL": start = 150; step = .1; tick = .01; pip = .01; min = 1; max = 100; unitStep = 1; margin = 10; lot = 1; baseAsset = "AAPL"; break;
        }
        var symbol = new Symbol { Name = name, BaseAsset = new Asset(baseAsset), TickSize = tick, PipSize = pip, TickValue = tick, LotSize = lot,
            VolumeInUnitsMin = min, VolumeInUnitsMax = max, VolumeInUnitsStep = unitStep, MarginPerUnit = margin,
            Bid = start + step * 199, Ask = start + step * 199 + tick, MinStopLossDistance = tick / pip, MinTakeProfitDistance = tick / pip };
        h.Symbols.Values.Add(name, symbol);
        var fast = new Bars { SymbolName = name }; var higher = new Bars { SymbolName = name };
        int signalMinutes = name == "EURUSD" ? h.SignalMinutes : (v6||v7)&&AssetClassifier.Classify(name,baseAsset,"USD")==AssetKind.Crypto ? h.CryptoSignalMinutes : h.NonFxSignalMinutes;
        int higherHours = SignalTimeframes.HigherMinutes(signalMinutes) / 60;
        for (int i = 0; i < 200; i++)
        {
            double close = start + step * i;
            fast.Add(Begin.AddMinutes(-signalMinutes * (200 - i)), close - 1.4 * step, close + step, close - 2.4 * step, close, 100);
            double hc = start + 4 * step * i;
            higher.Add(Begin.AddHours(-higherHours * (200 - i)), hc - 3 * step, hc + 2 * step, hc - 5 * step, hc, 1000);
        }
        fast.Add(Begin, symbol.Bid, symbol.Ask, symbol.Bid, symbol.Bid, 1);
        higher.Add(Begin, higher.ClosePrices.Last(), higher.ClosePrices.Last(), higher.ClosePrices.Last(), higher.ClosePrices.Last(), 1);
        h.MarketData.Values[name + "|" + SignalTimeframes.Label(signalMinutes)] = fast;
        h.MarketData.Values[name + "|" + SignalTimeframes.Label(higherHours * 60)] = higher;
        h.Transactions.Add(new AccountTransaction { Type = TransactionType.Deposit, Amount = 200, Balance = 200, Time = Begin.AddYears(-1) });
        if (aggressive) h.EntryRiskPercent = 3;
        return h;
    }
    private static Harness Started(string name = "BTCUSD", bool aggressive = false)
    { var h = Make(name, aggressive); h.StartRuntime(); Check(!h.Stopped, name + " actual OnStart succeeds", h); return h; }
    private static void CheckSent(Harness h, string context)
    {
        Check(h.Submissions.Count == 1 && h.Positions.Count == 1, context + " real Runtime.cs routes to fake ExecuteMarketRangeOrder exactly once", h);
        var o = h.Submissions[0]; var s = h.Symbols.GetSymbol(o.Symbol);
        Check(o.Units >= s.VolumeInUnitsMin && o.Units <= s.VolumeInUnitsMax, context + " order uses real unit grid bounds");
        Check(o.StopPips > 0 && o.TargetPips > 0 && o.RangePips > 0, context + " market-range call includes both SL and TP");
        Check(o.Comment.StartsWith("UAI") && o.Label == "ULTIMATE_AI_DEMO", context + " durable token reaches broker comment");
        Check(h.Logs.Any(x => x.Contains("UAI FILLED") && x.Contains("protectionVerified=True")), context + " broker-result inspection confirms protection", h);
    }
    public static void Main()
    {
        var first = Started(); first.Pulse(Begin.AddSeconds(16)); CheckSent(first, "BTC selected M15");
        first.Pulse(Begin.AddSeconds(18)); Check(first.Submissions.Count == 1, "timer cannot resubmit active signal");
        Check(first.LocalStorage.Values.Count == 1, "runtime persisted account-keyed state");

        foreach (var name in new[] { "EURUSD", "ETHUSD", "XAUUSD", "WTI", "US500", "AAPL" })
        { var h = Started(name, true); h.Pulse(Begin.AddSeconds(16)); CheckSent(h, name + " configurable aggressive"); h.Stop(); }

        var live = Make(); live.Account.IsLive = true; live.StartRuntime();
        Check(live.Stopped && live.Submissions.Count == 0 && live.CloseCalls == 0, "actual OnStart live gate blocks all trading paths");
        Check(live.Logs.Any(x => x.Contains("LIVE_ACCOUNT_BLOCKED")), "live refusal diagnostic explicit");

        // Existing non-UAIDEMO history is legitimate account risk, not a prior journal fault.
        var old = Make(); old.Account.Balance = old.Account.Equity = 187.5;
        old.History.Add(new HistoricalTrade { ClosingDealId = 20, PositionId = 10, SymbolName = "EURUSD", Label = "ULTIMATE_FX_R13_DEMO",
            EntryTime = Begin.AddDays(-2), ClosingTime = Begin.AddDays(-1), NetProfit = -12.5, GrossProfit = -12.5, VolumeInUnits = 1000 });
        old.StartRuntime(); old.Pulse(Begin.AddSeconds(16)); CheckSent(old, "prior R30 history");
        Check(old.Logs.Any(x => x.Contains("peak=200")), "old realized losses retain original 200 peak");

        // Actual runtime rejection path recovers without a daily stop or forced new signal.
        var rejected = Started(); rejected.NextError = ErrorCode.NoMoney; rejected.Pulse(Begin.AddSeconds(16));
        Check(rejected.Submissions.Count == 1 && rejected.Positions.Count == 0, "broker definitive reject reaches actual adapter branch", rejected);
        rejected.Pulse(Begin.AddSeconds(17)); Check(rejected.Submissions.Count == 1, "per-symbol backoff prevents immediate repeat");
        rejected.Pulse(Begin.AddSeconds(47));
        Check(rejected.Submissions.Count == 2 && rejected.Positions.Count == 1, "fresh eligible same-bar signal reaches actual retry after NoMoney recovery", rejected);
        Check(rejected.CloseCalls == 0, "rejection recovery never liquidates a protected position");

        var ambiguous = Started(); ambiguous.NextError = ErrorCode.Timeout; ambiguous.Pulse(Begin.AddSeconds(16));
        ambiguous.Pulse(Begin.AddSeconds(50)); Check(ambiguous.Submissions.Count == 1, "timeout cannot create duplicate unknown order", ambiguous);
        var sent = ambiguous.Submissions[0]; var sym = ambiguous.Symbols.GetSymbol(sent.Symbol);
        var brokerFill = new Position { Id = 9000, SymbolName = sent.Symbol, TradeType = sent.Side, Label = sent.Label, Comment = sent.Comment,
            VolumeInUnits = sent.Units, EntryTime = Begin.AddSeconds(16), EntryPrice = sent.Price,
            StopLoss = sent.Price - sent.StopPips * sym.PipSize, TakeProfit = sent.Price + sent.TargetPips * sym.PipSize, Margin = sym.GetEstimatedMargin(sent.Side, sent.Units) };
        ambiguous.Positions.Add(brokerFill); ambiguous.Account.Margin = brokerFill.Margin;
        ambiguous.Pulse(Begin.AddSeconds(52));
        Check(ambiguous.Logs.Any(x => x.Contains("AMBIGUOUS_FILLED_RESOLVED count=1")), "actual runtime resolves delayed broker token receipt", ambiguous);
        Check(ambiguous.Submissions.Count == 1, "receipt recovery never resubmits already accepted trade");
        ambiguous.CloseAsBroker(brokerFill, PositionCloseReason.TakeProfit, 1.5); ambiguous.Pulse(Begin.AddSeconds(54));
        Check(ambiguous.Submissions.Count == 1 && ambiguous.Positions.Count == 0, "closed broker receipt prevents same-bar resubmission", ambiguous);

        // Crossing hours/days/session closures never produces timed ClosePosition calls.
        first.Symbols.GetSymbol("BTCUSD").MarketHours.Open = false;
        first.Pulse(Begin.AddHours(12)); first.Pulse(Begin.AddDays(2));
        Check(first.CloseCalls == 0 && first.Positions.Count == 1, "protected position retained across long holding time and market closure", first);

        // Restart with actual stored state + broker positions, no journal attestation.
        rejected.Stop(); var restart = Make();
        restart.LocalStorage = rejected.LocalStorage; restart.Account = rejected.Account; restart.History = rejected.History; restart.Positions = rejected.Positions;
        restart.Transactions = rejected.Transactions; restart.Symbols = rejected.Symbols; restart.MarketData = rejected.MarketData; restart.Server.Time = Begin.AddSeconds(50);
        restart.StartRuntime(); restart.Pulse(Begin.AddSeconds(67));
        Check(!restart.Stopped && restart.Submissions.Count == 0 && restart.Positions.Count == 1 && restart.CloseCalls == 0, "actual restart retains existing protected trade and dedup state", restart);

        // A local storage outage before the API is invoked must recover as unsent.
        var disk = Started(); disk.LocalStorage.FailOnWriteNumber = disk.LocalStorage.Writes + 1;
        disk.Pulse(Begin.AddSeconds(16)); Check(disk.Submissions.Count == 0, "pre-send write failure never invokes broker API", disk);
        disk.Pulse(Begin.AddSeconds(31)); disk.Pulse(Begin.AddSeconds(33));
        Check(disk.Submissions.Count == 1 && disk.Positions.Count == 1, "actual adapter resumes after temporary storage failure without false ambiguous latch", disk);

        var improvement = Started(); improvement.FavorablePriceImprovement = 3; improvement.Pulse(Begin.AddSeconds(16));
        Check(improvement.Submissions.Count == 1 && improvement.CloseCalls == 0 && improvement.Positions.Count == 1, "favorable fill beyond negative slippage budget is retained", improvement);

        var missingStop = Started(); missingStop.NextMissingStop = true; missingStop.Pulse(Begin.AddSeconds(16));
        Check(missingStop.Submissions.Count == 1 && missingStop.CloseCalls == 1 && missingStop.Positions.Count == 0, "real missing-protection emergency invokes exactly one close", missingStop);

        // Returned fills may precede Positions collection visibility. Keep account
        // entry risk reserved until the broker collection catches up.
        var deferred = Make(); var extra = Make("ETHUSD");
        foreach (var x in extra.Symbols.Values) deferred.Symbols.Values[x.Key] = x.Value;
        foreach (var x in extra.MarketData.Values) deferred.MarketData.Values[x.Key] = x.Value;
        deferred.MaxPositions = 1; deferred.DeferPositionVisibility = true;
        deferred.StartRuntime(); deferred.Pulse(Begin.AddSeconds(16));
        Check(deferred.Submissions.Count == 1 && deferred.DelayedPositions.Count == 1, "confirmed fill not yet visible cannot permit second asset beyond position cap", deferred);
        deferred.Positions.AddRange(deferred.DelayedPositions); deferred.DelayedPositions.Clear(); deferred.Pulse(Begin.AddSeconds(18));
        Check(deferred.Submissions.Count == 1 && deferred.Positions.Count == 1, "visible confirmed fill retains correct cap");

        var delayedHistory = Make(); delayedHistory.Account.Balance = delayedHistory.Account.Equity = 187.5;
        delayedHistory.StartRuntime(); delayedHistory.Pulse(Begin.AddSeconds(16));
        Check(delayedHistory.Submissions.Count == 0, "missing old history against known deposit waits without rebasing", delayedHistory);
        delayedHistory.History.Add(new HistoricalTrade { ClosingDealId = 25, PositionId = 15, SymbolName = "EURUSD", Label = "OLD_BOT",
            EntryTime = Begin.AddDays(-2), ClosingTime = Begin.AddDays(-1), NetProfit = -12.5, GrossProfit = -12.5, VolumeInUnits = 1000 });
        delayedHistory.Pulse(Begin.AddSeconds(20)); CheckSent(delayedHistory, "late initial history recovery");

        var foreign = Make();
        foreign.Positions.Add(new Position { Id = 77, SymbolName = "BTCUSD", Label = "MANUAL", EntryTime = Begin.AddDays(-1),
            EntryPrice = 50000, StopLoss = 49000, TakeProfit = 55000, VolumeInUnits = .001, TradeType = TradeType.Buy });
        foreign.StartRuntime(); foreign.Pulse(Begin.AddSeconds(16));
        Check(foreign.Submissions.Count == 0 && foreign.CloseCalls == 0 && foreign.Positions.Count == 1, "unmanaged existing position blocks new exposure and is never auto-closed", foreign);

        // Actual non-FX defaults use H1/H4; complete bars must route identically
        // regardless of arbitrary unfinished H1/H4 candle values.
        var defaultCrypto = Make("BTCUSD", false, null);
        Check(defaultCrypto.NonFxSignalMinutes == 60, "default crypto signal timeframe remains H1");
        defaultCrypto.StartRuntime(); defaultCrypto.Pulse(Begin.AddSeconds(16));
        CheckSent(defaultCrypto, "default crypto H1/H4");
        Check(defaultCrypto.Logs.Any(x => x.Contains("TIMEFRAMES Forex=M15/H1 Other=H1/H4")), "actual default H1/H4 binding reported", defaultCrypto);
        var futurePoisoned = Make("BTCUSD", false, null);
        foreach (string key in new[] { "BTCUSD|H1", "BTCUSD|H4" })
        {
            var b = futurePoisoned.MarketData.Values[key]; int last = b.Count - 1;
            b.OpenPrices[last] = 1000000; b.HighPrices[last] = 2000000; b.LowPrices[last] = 1; b.ClosePrices[last] = 1500000; b.TickVolumes[last] = 10000000;
        }
        futurePoisoned.StartRuntime(); futurePoisoned.Pulse(Begin.AddSeconds(16));
        CheckSent(futurePoisoned, "H1/H4 incomplete-candle poison");
        var cleanOrder = defaultCrypto.Submissions[0]; var poisonOrder = futurePoisoned.Submissions[0];
        Check(cleanOrder.Side == poisonOrder.Side && cleanOrder.Units == poisonOrder.Units && cleanOrder.StopPips == poisonOrder.StopPips &&
            cleanOrder.TargetPips == poisonOrder.TargetPips && cleanOrder.Comment == poisonOrder.Comment,
            "unclosed H1/H4 data cannot change actual runtime direction, sizing, protection or signal identity");

        ExecutionV2Checks();
        ExecutionV3Checks();
        ProfitLockV4Checks();
        LedgerRecoveryV5Checks();
        CurrencyQualityV6Checks();
        DiversificationV7Checks();
        Console.WriteLine("Actual Runtime.cs API simulation: " + _checks + " checks passed; production runtime compile-linked, synthetic API and account only, ZERO actual broker trades. V1 baseline fixtures explicitly select legacy strategy.");
    }
}
