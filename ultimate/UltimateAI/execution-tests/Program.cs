using System;
using System.Linq;
using System.Text.Json;
using cAlgo.Robots.UltimateAI;

internal static class Program
{
    private static int _checks;
    private static readonly DateTime Now = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
    private static void Check(bool value, string label)
    { _checks++; if (!value) throw new Exception("FAILED: " + label); }
    private static void Equal(double actual, double expected, string label) => Check(Math.Abs(actual - expected) < 1e-8, label);
    private static ClosedDeal D(long deal, long pos, double net, string symbol = "EURUSD", DateTime? entry = null, DateTime? close = null, double units = 1000)
        => new ClosedDeal(deal, pos, symbol, entry ?? Now.AddHours(-2), close ?? Now.AddHours(-1), net, units);
    private static LedgerSnapshot Snapshot(ExecutionState state, double balance, ClosedDeal[] deals = null, OpenExposure[] open = null,
        DateTime? now = null, double? known = null, string identity = "demo-account")
        => ExecutionLedger.Reconcile(state, identity, now ?? Now, balance, balance, balance, deals ?? Array.Empty<ClosedDeal>(), open ?? Array.Empty<OpenExposure>(), known);
    private static ExecutionState RoundTrip(ExecutionState s) => JsonSerializer.Deserialize<ExecutionState>(JsonSerializer.Serialize(s));
    private static ExecutionState Ready() { var s = new ExecutionState(); Snapshot(s, 200); return s; }

    public static void Main()
    {
        // Old account history, losses and profitable high water survive restarts.
        var state = new ExecutionState();
        var history = new[] { D(1, 10, -7.5, "BTCUSD", Now.AddDays(-2), Now.AddDays(-1)), D(2, 11, -5) };
        var ledger = Snapshot(state, 187.5, history);
        Check(ledger.Valid, "existing R27/manual history accepted regardless of symbol/label");
        Equal(ledger.OriginBalance, 200, "original 200 balance inferred from complete realized history");
        Equal(ledger.Peak, 200, "loss history peak retained");
        Equal(ledger.DayStart, 192.5, "day cash start from realized PnL");
        Equal(ledger.DayNet, -5, "day PnL retained");
        Check(ledger.DayEntries == 1 && ledger.WeekEntries == 2 && ledger.TotalPositions == 2, "entry counts use entry times");
        state = RoundTrip(state);
        Check(Snapshot(state, 187.5, history).Valid, "restarted account with historical trades stays eligible");
        Check(Snapshot(state, 187.5, history, identity: "different").Reason == "ACCOUNT_IDENTITY_CHANGED", "state cannot migrate accounts");
        Equal(state.OriginBalance, 200, "identity refusal cannot reset baseline");
        Check(Snapshot(state, 187.5, history.Take(1).ToArray()).Transient, "temporarily missing accepted history waits");
        Check(state.ClosedFingerprints.Count == 2, "missing snapshot does not replace accepted history");
        Check(Snapshot(state, 190, history).Reason == "BALANCE_HISTORY_OR_CASH_RECONCILIATION_PENDING", "cash mismatch does not fabricate deposits");
        Equal(state.OriginBalance, 200, "mismatch preserves original baseline");
        Check(Snapshot(state, 187.5, new[] { history[0], D(2, 11, -4) }).Transient, "net correction waits for matching account cash");
        Check(Snapshot(state, 187.5, new[] { history[0], D(2, 12, -5) }).Reason == "ACCEPTED_DEAL_IDENTITY_MUTATED", "immutable deal identity mutation is real integrity fault");
        Check(Snapshot(state, 187.5, history, now: Now.AddSeconds(-1)).Transient, "out-of-order server snapshot waits");
        Check(Snapshot(state, 187.5, history, known: 187.5).Reason == "CASH_BASELINE_CHANGED", "current balance cannot become replacement origin");
        Check(Snapshot(new ExecutionState(), 187.5, history, known: 200).Valid, "known broker opening deposit accepted");
        Check(Snapshot(new ExecutionState(), 187.5, history, known: 199).Transient, "inconsistent deposit rejected");

        var profit = new ExecutionState();
        var profitDeals = new[] { D(3, 12, 20, close: Now.AddMinutes(-30)), D(4, 13, -10, close: Now.AddMinutes(-10)) };
        var ps = Snapshot(profit, 210, profitDeals);
        Equal(ps.Peak, 220, "replay retains prior realized high water after losing close");
        Equal(Snapshot(RoundTrip(profit), 210, profitDeals).Peak, 220, "restart cannot reset peak");
        var adjusted = new[] { D(3, 12, 19, close: Now.AddMinutes(-30)), profitDeals[1] };
        var correction = Snapshot(profit, 209, adjusted);
        Check(correction.Valid && correction.Reason == "RECONCILED_CASH_ADJUSTMENT", "broker fee correction accepted when frozen cash origin reconciles");
        Equal(correction.Peak, 220, "commission correction cannot reduce preserved high water");

        // Closing deal IDs, not position IDs, are the cash row identity.
        var partial = new ExecutionState();
        var partialDeals = new[] { D(5, 14, 2, units: 200), D(6, 14, 3, units: 300, close: Now.AddMinutes(-30)) };
        var remainder = new[] { new OpenExposure(14, "EURUSD", Now.AddHours(-2)) };
        var pl = Snapshot(partial, 205, partialDeals, remainder);
        Check(pl.Valid && pl.DayEntries == 1 && pl.TotalPositions == 1, "partial cash closes plus open remainder count one entry");
        Equal(pl.DayNet, 5, "partial closes both contribute net cash");
        Check(Snapshot(new ExecutionState(), 205, new[] { partialDeals[0], partialDeals[0] }).Transient, "duplicate snapshot is not double-counted");
        Check(Snapshot(new ExecutionState(), 205, new[] { partialDeals[0], D(5, 15, 3) }).Reason == "DEAL_ID_COLLISION", "conflicting close deal ID rejected");
        Check(Snapshot(new ExecutionState(), 205, partialDeals, new[] { new OpenExposure(14, "XAUUSD", Now.AddHours(-2)) }).Reason == "POSITION_IDENTITY_CONFLICT", "position symbol conflict rejected");
        ExecutionLedger.ExpectClose(partial, 14);
        Check(Snapshot(partial, 205, partialDeals).Reason == "CLOSE_HISTORY_PENDING", "old partial close cannot satisfy pending final close");
        var finalDeals = partialDeals.Concat(new[] { D(7, 14, -1, close: Now.AddSeconds(-1), units: 500) }).ToArray();
        Check(Snapshot(partial, 204, finalDeals).Valid, "later final close automatically reconciles");
        Check(partial.PendingCloses.Count == 0, "reconciled final close hold released");
        ExecutionLedger.ExpectClose(partial, 14, 7);
        Check(Snapshot(partial, 204, finalDeals).Valid, "explicit already-visible closing deal can satisfy delayed event");
        Check(Snapshot(new ExecutionState(), 200, new[] { D(8, 15, 0, close: Now.AddSeconds(1)) }).Transient, "future close clock is retryable");
        Check(Snapshot(new ExecutionState(), 200, new[] { D(8, 15, double.NaN) }).Reason == "CLOSED_DEAL_INVALID", "NaN cash never enters baseline");
        Check(ExecutionLedger.Reconcile(new ExecutionState(), "demo", Now, 200, 199, 199,
            Array.Empty<ClosedDeal>(), Array.Empty<OpenExposure>()).Transient, "balance changes during read are retryable");

        // V5 reproduces the delayed callback race: accepted final history, then
        // a pending-close notification whose baseline already contains that deal.
        var late=new ExecutionState();
        var fullOpen=new[]{new OpenExposure(80,"EURUSD",Now.AddHours(-2),1000)};
        Check(Snapshot(late,200,open:fullOpen).Valid,"V5 records verified opening quantity");
        var fullClosed=new[]{D(800,80,-3.32,units:1000)};
        Check(Snapshot(late,196.68,fullClosed).Valid,"V5 accepts broker final deal before close callback");
        late=RoundTrip(late);ExecutionLedger.ExpectClose(late,80);
        Check(late.PendingCloses.Single().PreviouslyKnownDealIds.Contains("800"),"V5 reproduces old endless wait input");
        Check(Snapshot(late,197,fullClosed).Reason=="BALANCE_HISTORY_OR_CASH_RECONCILIATION_PENDING"&&late.PendingCloses.Count==1,
            "V5 refuses recovery until original cash reconciles");
        var recovered=Snapshot(late,196.68,fullClosed);
        Check(recovered.Valid&&recovered.RecoveredAlreadyRecordedCloses==1&&late.PendingCloses.Count==0,
            "V5 recovers full volume already recorded without another deal");
        Equal(recovered.OriginBalance,200,"V5 preserves original seed");
        Equal(recovered.Peak,200,"V5 preserves high water after loss");
        Equal(recovered.DayNet,-3.32,"V5 preserves realized loss");
        Check(recovered.DayEntries==1&&late.ClosedFingerprints.Count==1,"V5 preserves history and entry count");

        var incomplete=new ExecutionState();
        Check(Snapshot(incomplete,200,open:fullOpen).Valid,"V5 known volume before partial");
        var onlyPartial=new[]{D(801,80,-2,units:500)};
        ExecutionLedger.ExpectClose(incomplete,80);
        Check(Snapshot(incomplete,198,onlyPartial).Reason=="CLOSE_HISTORY_PENDING",
            "V5 newly visible partial is insufficient even if cash reconciles");
        Check(Snapshot(incomplete,198,onlyPartial,open:new[]{new OpenExposure(80,"EURUSD",Now.AddHours(-2),500)}).Reason=="CLOSE_HISTORY_PENDING",
            "V5 open remainder retains wait");
        var complete=onlyPartial.Concat(new[]{D(802,80,-1.32,units:500,close:Now.AddSeconds(-1))}).ToArray();
        Check(Snapshot(incomplete,196.68,complete).Valid,"V5 split final fills release only with full closing volume");
        var legacy=new ExecutionState();
        Check(Snapshot(legacy,196.68,fullClosed).Valid,"V5 legacy accepted closed history");
        ExecutionLedger.ExpectClose(legacy,80);
        Check(Snapshot(legacy,196.68,fullClosed).Reason=="CLOSE_HISTORY_PENDING","V5 unknown original quantity cannot fabricate proof");
        var originalFill=new[]{new PositionVolumeProof{PositionId=80,Symbol="EURUSD",EntryUtc=Now.AddHours(-2),TotalUnits=1000}};
        var migrated=ExecutionLedger.Reconcile(legacy,"demo-account",Now,196.68,196.68,196.68,fullClosed,Array.Empty<OpenExposure>(),confirmedFillVolumes:originalFill);
        Check(migrated.Valid&&migrated.RecoveredAlreadyRecordedCloses==1,"V5 migrates legacy pending close using original confirmed fill");

        // Entries are ceilings, never quotas; ISO-style weeks start Monday UTC.
        var countState = new ExecutionState();
        DateTime sunday = new DateTime(2026, 12, 20, 23, 59, 0, DateTimeKind.Utc);
        DateTime monday = sunday.AddMinutes(2);
        var weekDeals = new[] { D(9, 20, 0, entry: sunday, close: sunday.AddSeconds(20)) };
        Check(Snapshot(countState, 200, weekDeals, now: sunday.AddSeconds(30)).WeekEntries == 1, "Sunday in current UTC week");
        Check(Snapshot(countState, 200, weekDeals, now: monday).WeekEntries == 0, "Monday new week count without state reset");
        Check(Snapshot(new ExecutionState(), 200, open: new[] { new OpenExposure(21, "AAPL", Now) }).DayEntries == 1, "open stock entry counted");

        // A durable prepared intent exists BEFORE invoking any broker API.
        var execState = Ready(); var coordinator = new ExecutionCoordinator(execState);
        Check(coordinator.Gate(true, Now, "BTCUSD", "s1", 0, 0, 300, 1500) == "LIVE_ACCOUNT_BLOCKED", "live gate cannot be configured off");
        Check(!coordinator.TryBegin(true, Now, "BTCUSD", "s1", 0, 0, 300, 1500, out _, out _), "live account never reserves send");
        Check(coordinator.TryBegin(false, Now, "BTCUSD", "s1", 299, 1499, 300, 1500, out var first, out _), "last permitted daily/weekly entry can reach send reservation");
        Check(first.Status == IntentStatus.Prepared && first.Token.Length == 27, "compact unique prepared token");
        Check(coordinator.Gate(false, Now, "EURUSD", "s2", 0, 0, 300, 1500) == "EXECUTION_RECONCILIATION_WAIT", "unresolved send blocks simultaneous portfolio entries");
        execState = RoundTrip(execState); coordinator = new ExecutionCoordinator(execState);
        Check(coordinator.UnresolvedCount == 1, "pending intent survives process restart");
        Check(coordinator.MarkRejected(first.Token, "Timeout", true, Now.AddSeconds(1)), "timeout state recorded");
        Check(execState.Intents[0].Status == IntentStatus.Ambiguous, "unchanged snapshot cannot prove timeout no-fill");
        Check(coordinator.ReconcileReceipts(Array.Empty<OrderReceipt>(), Now.AddMinutes(1)) == 0, "empty broker snapshot does not authorize retry");
        Check(coordinator.UnresolvedCount == 1, "ambiguous send not cleared just by time");
        Check(coordinator.ReconcileReceipts(new[] { new OrderReceipt(first.Token, 100), new OrderReceipt(first.Token, 100) }, Now.AddMinutes(2)) == 1, "matching receipt automatically resolves timeout even duplicate row for same position");
        Check(coordinator.UnresolvedCount == 0, "fill reconciled hold cleared");
        Check(coordinator.Gate(false, Now.AddMinutes(2), "BTCUSD", "s1", 1, 1, 300, 1500) == "SIGNAL_ALREADY_FILLED", "same closed-bar signal cannot fill twice");
        Check(coordinator.Gate(false, Now.AddMinutes(2), "EURUSD", "s2", 300, 300, 300, 1500) == "DAILY_ENTRY_CAP", "300 cap includes actual accepted entry count");
        Check(coordinator.Gate(false, Now.AddMinutes(2), "EURUSD", "s2", 0, 1500, 300, 1500) == "WEEKLY_ENTRY_CAP", "1500 weekly ceiling enforced");
        var cloudRestart = Ready(); var reconstructed = new ExecutionCoordinator(cloudRestart);
        reconstructed.ReconcileReceipts(new[] { new OrderReceipt(first.Token, 100) }, Now.AddMinutes(2));
        Check(reconstructed.Gate(false, Now.AddMinutes(2), "BTCUSD", "s1", 1, 1, 300, 1500) == "SIGNAL_PREVIOUSLY_OBSERVED_IN_BROKER", "unknown broker receipt prevents duplicate deterministic signal after missing local state");

        // Contract/session/no-money rejects are local bounded backoff, not all-day latch.
        var rejectState = Ready(); var reject = new ExecutionCoordinator(rejectState);
        Check(reject.TryBegin(false, Now, "ETHUSD", "eth-signal", 0, 0, 300, 1500, out var r1, out _), "first eligible ETH order reaches preparation");
        Check(reject.MarkRejected(r1.Token, "MarketClosed", true, Now.AddSeconds(1)), "definitive closed-market response processed");
        Check(reject.UnresolvedCount == 0, "definitive no-fill releases global hold");
        Check(reject.Gate(false, Now.AddSeconds(2), "EURUSD", "eur-signal", 0, 0, 300, 1500) == "CLEAR", "one symbol rejection does not disable other assets");
        Check(reject.Gate(false, Now.AddSeconds(2), "ETHUSD", "eth-signal", 0, 0, 300, 1500) == "SYMBOL_RETRY_BACKOFF", "symbol backoff enforced");
        Check(reject.TryBegin(false, Now.AddSeconds(62), "ETHUSD", "eth-signal", 0, 0, 300, 1500, out var r2, out _), "eligible same signal may retry only after definitive rejection and backoff");
        Check(r1.Token != r2.Token && r2.Attempt == 2, "retry receives distinct durable attempt token");
        reject.MarkRejected(r2.Token, "MarketClosed", true, Now.AddSeconds(63));
        Check(rejectState.Backoffs[0].UntilUtc == Now.AddSeconds(183), "second rejection backoff doubles, no until-midnight pause");
        Check(reject.Gate(false, Now.AddMinutes(4), "ETHUSD", "new-signal", 0, 0, 300, 1500) == "CLEAR", "second rejection does not permanently disable symbol");
        Check(reject.TryBegin(false, Now.AddMinutes(4), "ETHUSD", "new-signal", 0, 0, 300, 1500, out var r3, out _), "new valid opportunity reaches send after recovery");
        Check(reject.MarkFilled(r3.Token, 102, Now.AddMinutes(4)), "verified fill accepted");
        Check(rejectState.Backoffs.Count == 0, "confirmed fill clears local failure streak");
        Check(!reject.MarkFilled(r3.Token, 103, Now.AddMinutes(4)), "same token cannot resolve to second position");
        Check(rejectState.IntegrityFault == "DUPLICATE_BROKER_FILL_FOR_TOKEN", "actual duplicate fill retains hard integrity protection");

        var multiState = Ready(); var multi = new ExecutionCoordinator(multiState);
        multi.TryBegin(false, Now, "XAUUSD", "gold", 0, 0, 300, 1500, out var m, out _);
        multi.ReconcileReceipts(new[] { new OrderReceipt(m.Token, 201), new OrderReceipt(m.Token, 202) }, Now);
        Check(multiState.IntegrityFault == "DUPLICATE_BROKER_FILL_FOR_TOKEN", "duplicate receipt group blocks future entries");
        foreach (string error in new[] { "TechnicalError", "Disconnected", "Timeout", "Exception", "UNKNOWN" })
            Check(!ExecutionCoordinator.KnownNoFillError(error), "ambiguous classification " + error);
        foreach (string error in new[] { "BadVolume", "InvalidStopLossTakeProfit", "NoMoney", "NoTradingPermission", "MarketClosed" })
            Check(ExecutionCoordinator.KnownNoFillError(error), "definitive server rejection classification " + error);

        // Shared-component route: closed-bar signal -> cost-aware sizing -> durable
        // reservation -> fake broker transport -> reconciled receipt. This is a
        // constructed contract test, NEVER a claim of actual broker execution.
        var fast = Enumerable.Range(0, 100).Select(i => new MarketBar(Now.AddMinutes(-5 * (100 - i)),
            50000 + 10 * i - 14, 50000 + 10 * i + 10, 50000 + 10 * i - 24, 50000 + 10 * i, 100)).ToArray();
        var higher = Enumerable.Range(0, 70).Select(i => new MarketBar(Now.AddHours(-(70 - i)),
            46000 + 40 * i - 30, 46000 + 40 * i + 20, 46000 + 40 * i - 50, 46000 + 40 * i, 1000)).ToArray();
        var candidates = StrategyEngine.Evaluate(fast, higher, AssetKind.Crypto, Now, TimeSpan.FromMinutes(5), TimeSpan.FromHours(1), 1, out var signalReason);
        Check(candidates.Count > 0 && signalReason == "CANDIDATE", "closed historical bars produce a qualified crypto candidate");
        var candidate = candidates[0];
        var spec = new InstrumentSpec { Symbol = "BTCUSD", Kind = AssetKind.Crypto, TickSize = .1, PipSize = 1,
            MinUnits = .001, StepUnits = .001, MaxUnits = 10, MoneyPerPriceUnit = 1, MinStopDistance = 1, MinTargetDistance = 1 };
        var plan = OrderPlanner.Plan(spec, candidate, fast.Last().Close, fast.Last().Close + 1, 3, 60, .50, 1.2,
            1, 0, u => .1 + .01 * u, u => 1000 * u);
        Check(plan.Accepted && plan.Units >= .001 && plan.Risk <= 3 && plan.Margin <= 60, "fractional crypto contract reaches economic/margin-approved plan");
        var pipelineState = Ready(); var pipeline = new ExecutionCoordinator(pipelineState);
        Check(pipeline.TryBegin(false, Now, "BTCUSD", candidate.Key("BTCUSD"), 0, 0, 300, 1500, out var submission, out _), "qualified sized candidate reaches executable reservation");
        string persistedBeforeSend = JsonSerializer.Serialize(pipelineState);
        Check(JsonSerializer.Deserialize<ExecutionState>(persistedBeforeSend).Intents[0].Status == IntentStatus.Prepared, "prepared request persisted before fake broker transport");
        int fakeBrokerCalls = 0;
        OrderReceipt FakeBrokerSubmit(string token, double units, double stop, double target)
        {
            fakeBrokerCalls++;
            Check(token == submission.Token && units > 0 && stop > 0 && target > 0, "fake broker receives identity, actual units and both protections");
            return new OrderReceipt(token, 999);
        }
        var receipt = FakeBrokerSubmit(submission.Token, plan.Units, plan.StopDistance, plan.TargetDistance);
        Check(pipeline.ReconcileReceipts(new[] { receipt }, Now) == 1 && fakeBrokerCalls == 1, "one executable qualified candidate produces exactly one fake transport call");
        Check(!pipeline.TryBegin(false, Now, "BTCUSD", candidate.Key("BTCUSD"), 1, 1, 300, 1500, out _, out _), "same signal never produces a second simulated submission");

        foreach (var asset in new[] {
            (AssetKind.Forex, "EURUSD", 1.1, .0001, .00001, .0001, 1000.0, 1000.0, 100000.0, .00007, .002),
            (AssetKind.Crypto, "BTCUSD", 50000.0, 10.0, .1, 1.0, .001, .001, 10.0, .01, 1000.0),
            (AssetKind.Metal, "XAUUSD", 2500.0, .5, .01, .1, 1.0, 1.0, 100.0, .02, 10.0),
            (AssetKind.Energy, "WTI", 75.0, .02, .001, .01, 1.0, 1.0, 100.0, .002, 1.0),
            (AssetKind.Index, "US500", 5000.0, 1.0, .1, 1.0, .1, .1, 100.0, .02, 10.0),
            (AssetKind.Equity, "AAPL", 150.0, .1, .01, .01, 1.0, 1.0, 100.0, .01, 10.0) })
        {
            var bars = Enumerable.Range(0, 100).Select(i => new MarketBar(Now.AddMinutes(-15 * (100 - i)),
                asset.Item3 + asset.Item4 * i - 1.4 * asset.Item4, asset.Item3 + asset.Item4 * i + asset.Item4,
                asset.Item3 + asset.Item4 * i - 2.4 * asset.Item4, asset.Item3 + asset.Item4 * i, 100)).ToArray();
            var higherBars = Enumerable.Range(0, 70).Select(i => new MarketBar(Now.AddHours(-(70 - i)),
                asset.Item3 + 4 * asset.Item4 * i - 3 * asset.Item4, asset.Item3 + 4 * asset.Item4 * i + 2 * asset.Item4,
                asset.Item3 + 4 * asset.Item4 * i - 5 * asset.Item4, asset.Item3 + 4 * asset.Item4 * i, 1000)).ToArray();
            var signals = StrategyEngine.Evaluate(bars, higherBars, asset.Item1, Now, TimeSpan.FromMinutes(15), TimeSpan.FromHours(1), asset.Item5);
            Check(signals.Count > 0, asset.Item2 + " fixture has qualified nonfuture candidate");
            var instrument = new InstrumentSpec { Symbol = asset.Item2, Kind = asset.Item1, TickSize = asset.Item5, PipSize = asset.Item6,
                MinUnits = asset.Item7, StepUnits = asset.Item8, MaxUnits = asset.Item9, MoneyPerPriceUnit = 1,
                MinStopDistance = asset.Item5, MinTargetDistance = asset.Item5 };
            var approved = OrderPlanner.Plan(instrument, signals[0], bars.Last().Close, bars.Last().Close + asset.Item5, 4, 60,
                .30, 1, asset.Item5, 0, u => asset.Item10 * u, u => asset.Item11 * u);
            Check(approved.Accepted, asset.Item2 + " fractional/integer broker-grid sizing succeeds");
            Check(approved.Units >= instrument.MinUnits && approved.Units <= instrument.MaxUnits && approved.Risk <= 4 + 1e-8 && approved.Margin <= 60 + 1e-8,
                asset.Item2 + " plan respects unit/risk/margin bounds");
            var tooSmall = OrderPlanner.Plan(instrument, signals[0], bars.Last().Close, bars.Last().Close + asset.Item5,
                .5 * approved.MinimumVolumeRisk, 60, .30, 1, asset.Item5, 0, u => asset.Item10 * u, u => asset.Item11 * u);
            Check(!tooSmall.Accepted && tooSmall.Reason == "MIN_VOLUME_EXCEEDS_RISK", asset.Item2 + " cannot round up to oversize broker minimum");
            var marginFail = OrderPlanner.Plan(instrument, signals[0], bars.Last().Close, bars.Last().Close + asset.Item5,
                4, .5 * approved.MinimumVolumeMargin, .30, 1, asset.Item5, 0, u => asset.Item10 * u, u => asset.Item11 * u);
            Check(!marginFail.Accepted && marginFail.Reason == "MIN_VOLUME_EXCEEDS_MARGIN", asset.Item2 + " cannot violate broker minimum margin");
        }
        var negativeState = Ready(); var negative = new ExecutionCoordinator(negativeState);
        Check(negative.TryBegin(false, Now, "BTCUSD", candidate.Key("BTCUSD"), 0, 0, 300, 1500, out var rejectedSend, out _), "negative broker-route fixture prepares once");
        fakeBrokerCalls++;
        negative.MarkRejected(rejectedSend.Token, "NoMoney", true, Now);
        Check(!negative.TryBegin(false, Now.AddSeconds(1), "BTCUSD", candidate.Key("BTCUSD"), 0, 0, 300, 1500, out _, out _), "NoMoney path cannot immediately hammer broker");
        Check(negative.TryBegin(false, Now.AddSeconds(31), "BTCUSD", candidate.Key("BTCUSD"), 0, 0, 300, 1500, out var retrySend, out _), "NoMoney returns to eligible route after recoverable backoff");
        fakeBrokerCalls++;
        negative.MarkRejected(retrySend.Token, "TechnicalError", false, Now.AddSeconds(31));
        Check(!negative.TryBegin(false, Now.AddHours(1), "BTCUSD", candidate.Key("BTCUSD"), 0, 0, 300, 1500, out _, out _), "ambiguous technical failure never resubmits on elapsed time alone");
        Check(fakeBrokerCalls == 3, "negative and positive routes have exact fake submission counts");
        var storageState = Ready(); var storage = new ExecutionCoordinator(storageState);
        storage.TryBegin(false, Now, "EURUSD", "storage-recovery", 0, 0, 300, 1500, out var unsent, out _);
        Check(storage.AbortBeforeSend(unsent.Token, Now), "failed pre-send persistence can cancel locally unsent reservation");
        Check(storage.TryBegin(false, Now, "EURUSD", "storage-recovery", 0, 0, 300, 1500, out var afterStorage, out _), "temporary storage recovery does not leave false ambiguous broker hold");
        storage.MarkRejected(afterStorage.Token, "Timeout", false, Now);
        Check(!storage.AbortBeforeSend(afterStorage.Token, Now), "local abort cannot clear an ambiguous broker submission");

        Console.WriteLine("UltimateAI execution/ledger regression: " + _checks + " checks passed. Synthetic software checks only; no broker trades executed.");
    }
}
