using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using cAlgo.API;
using cAlgo.API.Internals;
using cAlgo.Robots.UltimateAI;

namespace cAlgo.Robots
{
    [Robot(TimeZone = TimeZones.UTC, AccessRights = AccessRights.None)]
    public class Ultimate_AI_Trading_Robot_DEMO : Robot
    {
        private const string Label = "ULTIMATE_AI_DEMO";
        [Parameter("Enable actual DEMO orders", Group = "Execution", DefaultValue = true)] public bool EnableOrders { get; set; }
        [Parameter("Symbols (empty = discover)", Group = "Universe", DefaultValue = "")] public string RequestedSymbols { get; set; }
        [Parameter("Class overrides (symbol=class)", Group = "Universe", DefaultValue = "")] public string ClassOverrides { get; set; }
        [Parameter("Maximum discovered symbols", Group = "Universe", DefaultValue = 500, MinValue = 1, MaxValue = 500)] public int MaxSymbols { get; set; }
        [Parameter("Forex minutes (1,5,15,30,60,240)", Group = "Signals", DefaultValue = 15, MinValue = 1, MaxValue = 240)] public int SignalMinutes { get; set; }
        [Parameter("Other minutes (1,5,15,30,60,240)", Group = "Signals", DefaultValue = 15, MinValue = 1, MaxValue = 240)] public int NonFxSignalMinutes { get; set; }
        [Parameter("Legacy V1 baseline (research only)", Group = "Signals", DefaultValue = false)] public bool UseLegacyStrategies { get; set; }
        [Parameter("V3 extended DEMO strategies", Group = "Signals", DefaultValue = true)] public bool EnableV3Exploration { get; set; }
        [Parameter("Enable scalping hypothesis", Group = "Signals", DefaultValue = false)] public bool EnableScalping { get; set; }
        [Parameter("Excluded strategies (CSV)", Group = "Signals", DefaultValue = "")] public string ExcludedStrategies { get; set; }
        [Parameter("Learn from closed net results", Group = "Signals", DefaultValue = true)] public bool AdaptiveRanking { get; set; }
        [Parameter("V6 currency coverage", Group = "Universe", DefaultValue = true)] public bool IncludeAllCurrencySymbols { get; set; }
        [Parameter("Crypto minutes (1,5,15,30,60,240)", Group = "Signals", DefaultValue = 60, MinValue = 1, MaxValue = 240)] public int CryptoSignalMinutes { get; set; }
        [Parameter("V6 entry quality and recent net adaptation", Group = "Signals", DefaultValue = true)] public bool EnableV6Quality { get; set; }
        [Parameter("Entry risk percent (DEMO)", Group = "Risk", DefaultValue = 2.5, MinValue = .10, MaxValue = 5.0, Step = .05)] public double EntryRiskPercent { get; set; }
        [Parameter("Portfolio risk percent", Group = "Risk", DefaultValue = 15.0, MinValue = .5, MaxValue = 20.0, Step = .5)] public double PortfolioRiskPercent { get; set; }
        [Parameter("Asset class risk percent", Group = "Risk", DefaultValue = 10.0, MinValue = .5, MaxValue = 15.0, Step = .5)] public double ClassRiskPercent { get; set; }
        [Parameter("Correlated risk percent", Group = "Risk", DefaultValue = 8.0, MinValue = .5, MaxValue = 15.0, Step = .5)] public double CorrelationRiskPercent { get; set; }
        [Parameter("Daily loss entry pause percent", Group = "Risk", DefaultValue = 15.0, MinValue = 1.0, MaxValue = 30.0)] public double DailyLossPercent { get; set; }
        [Parameter("Peak drawdown entry pause percent", Group = "Risk", DefaultValue = 40.0, MinValue = 5.0, MaxValue = 70.0)] public double MaxDrawdownPercent { get; set; }
        [Parameter("Maximum used margin percent", Group = "Risk", DefaultValue = 65.0, MinValue = 5.0, MaxValue = 70.0)] public double MaxMarginPercent { get; set; }
        [Parameter("Maximum concurrent positions", Group = "Risk", DefaultValue = 12, MinValue = 1, MaxValue = 30)] public int MaxPositions { get; set; }
        [Parameter("Maximum daily entries", Group = "Limits", DefaultValue = 300, MinValue = 1, MaxValue = 3000)] public int MaxDaily { get; set; }
        [Parameter("Maximum weekly entries", Group = "Limits", DefaultValue = 1500, MinValue = 1, MaxValue = 15000)] public int MaxWeekly { get; set; }
        [Parameter("Minimum net target account currency", Group = "Costs", DefaultValue = .50, MinValue = .10, MaxValue = 100.0)] public double MinNetTarget { get; set; }
        [Parameter("Minimum net reward to risk", Group = "Costs", DefaultValue = 1.25, MinValue = .5, MaxValue = 4.0)] public double MinNetRewardRisk { get; set; }
        [Parameter("Slippage reserve ATR fraction", Group = "Costs", DefaultValue = .025, MinValue = .005, MaxValue = .25)] public double SlippageAtrFraction { get; set; }
        [Parameter("Swap reserve rollover days", Group = "Costs", DefaultValue = 3.0, MinValue = 0, MaxValue = 30.0)] public double SwapReserveDays { get; set; }
        [Parameter("Reviewed news JSON (optional)", Group = "News", DefaultValue = "")] public string ReviewedNewsJson { get; set; }
        [Parameter("Require fresh news coverage", Group = "News", DefaultValue = false)] public bool RequireFreshNews { get; set; }
        [Parameter("Status interval seconds", Group = "Diagnostics", DefaultValue = 60, MinValue = 15, MaxValue = 600)] public int StatusSeconds { get; set; }
        [Parameter("Write local evidence JSONL", Group = "Diagnostics", DefaultValue = true)] public bool ExportEvidenceFiles { get; set; }

        [Parameter("Daily USD goal (report only)", Group = "Diagnostics", DefaultValue = 50.0, MinValue = 1.0, MaxValue = 10000.0)] public double DailyGoalUsd { get; set; }

        [Parameter("Enable trailing net profit lock", Group = "Profit protection", DefaultValue = true)] public bool EnableProfitLock { get; set; }
        [Parameter("Activate at net amount (account currency)", Group = "Profit protection", DefaultValue = .50, MinValue = .10, MaxValue = 1000)] public double ProfitLockMinNet { get; set; }
        [Parameter("Activate at fraction of initial risk", Group = "Profit protection", DefaultValue = .35, MinValue = 0, MaxValue = 2)] public double ProfitLockRiskFraction { get; set; }
        [Parameter("Retain percent of peak net profit", Group = "Profit protection", DefaultValue = 60.0, MinValue = 10, MaxValue = 90)] public double ProfitLockRetainPercent { get; set; }
        [Parameter("Close if profit floor breached before broker stop", Group = "Profit protection", DefaultValue = true)] public bool ProfitLockFallbackClose { get; set; }
        [Parameter("V7 directional currency diversification", Group = "Risk", DefaultValue = true)] public bool EnableV7Diversification { get; set; }
        [Parameter("Same FX currency direction cap", Group = "Risk", DefaultValue = 2, MinValue = 1, MaxValue = 6)] public int FxDirectionCap { get; set; }
        [Parameter("Same crypto market direction cap", Group = "Risk", DefaultValue = 3, MinValue = 1, MaxValue = 6)] public int CryptoDirectionCap { get; set; }
        [Parameter("Currency repeat window minutes", Group = "Risk", DefaultValue = 30, MinValue = 5, MaxValue = 120)] public int FactorWindowMinutes { get; set; }
        [Parameter("Tighten stop on confirmed adverse thesis", Group = "Profit protection", DefaultValue = true)] public bool EnableThesisStop { get; set; }
        [Parameter("Fair crypto priority (qualified only)", Group = "Universe", DefaultValue = true)] public bool CryptoFairPriority { get; set; }
        private readonly Dictionary<long,DateTime> _profitRetry = new Dictionary<long,DateTime>();
        private readonly Queue<(Symbol Symbol, AssetKind Kind)> _pendingUniverse = new Queue<(Symbol Symbol, AssetKind Kind)>();
        private DateTime _lastUniverseBatch = DateTime.MinValue;
        private int _catalogCrypto, _catalogForex, _catalogEligible, _catalogUnknown, _selectedCrypto, _selectedForex;
        private readonly Dictionary<string,(AssetKind Kind,string Reason)> _currencyCatalog =
            new Dictionary<string,(AssetKind Kind,string Reason)>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string,RecentPerformance> _recentPerformance =
            new Dictionary<string,RecentPerformance>(StringComparer.OrdinalIgnoreCase);
        private sealed class RecentClosedPosition
        {
            public long Id; public string Symbol,Strategy; public AssetKind Kind;
            public DateTime EntryUtc,CloseUtc; public int Direction; public double Net;
        }
        private List<RecentClosedPosition> _recentClosedPositions=new List<RecentClosedPosition>();
        private string _recentHistorySignature="";
        private DateTime _lastCurrencyReport=DateTime.MinValue;
        private sealed class Context
        {
            public Symbol Symbol; public AssetKind Kind; public Bars Fast, Higher;
            public TimeSpan FastPeriod, HigherPeriod;
            public double QuoteMultiplier; public double InitialQuoteConversion;
            public DateTime LastQuote = DateTime.MinValue, LastScan = DateTime.MinValue;
            public IReadOnlyList<MarketBar> FastClosed = Array.Empty<MarketBar>(), HigherClosed = Array.Empty<MarketBar>();
            public IReadOnlyList<Candidate> Candidates = Array.Empty<Candidate>();
            public string ScanReason = "WARMUP", LastGate = "STARTING", LastLoggedGate = "";
            public DateTime LastGateLog = DateTime.MinValue, RetryDataAfter = DateTime.MinValue;
            public readonly HashSet<string> EvidenceBlocks = new HashSet<string>();
            public long Scans, Signals, Attempts, Fills, Rejects, Blocks;
        }
        private sealed class Preflight
        {
            public OrderPlan Plan;
            public double Bid, Ask, Price, Budget, MarginRoom, Range, CarryPerUnit, Priority, MoneyPerPriceUnit;
        }
        public sealed class TradeRecord
        {
            public long PositionId { get; set; } public string Token { get; set; } = "";
            public string Symbol { get; set; } = ""; public string Strategy { get; set; } = "RECOVERED"; public string Kind { get; set; } = "Unknown";
            public double InitialRisk { get; set; } public double InitialUnits { get; set; }
            public double StopLoss { get; set; } public double TakeProfit { get; set; }
            public DateTime EntryUtc { get; set; } public bool Learned { get; set; } public bool ApproximateRisk { get; set; }
            public bool ProfitObserved { get; set; }
            public double ProfitObservedUnits { get; set; }
            public double PeakObservedNet { get; set; }
            public double WorstObservedNet { get; set; }
            public double PeakAdjustedNet { get; set; }
            public double ProfitLockFloor { get; set; }
            public DateTime LastThesisStopBarUtc { get; set; }
        }
        public sealed class PersistentState
        {
            public ExecutionState Execution { get; set; } = new ExecutionState();
            public List<TradeRecord> Trades { get; set; } = new List<TradeRecord>();
            public List<ArmPerformance> Arms { get; set; } = new List<ArmPerformance>();
            public DateTime DayPausedUtc { get; set; } = DateTime.MinValue;
            public double EquityPeak { get; set; }
            public string EmergencyReason { get; set; } = "";
        }
        public sealed class NewsWindowRecord
        {
            public DateTime StartUtc { get; set; } public DateTime EndUtc { get; set; }
            public string Assets { get; set; } = ""; public string Source { get; set; } = "";
        }
        public sealed class NewsDocument
        {
            public DateTime ReviewedUtc { get; set; } public DateTime ValidUntilUtc { get; set; }
            public List<NewsWindowRecord> Windows { get; set; } = new List<NewsWindowRecord>();
        }
        private readonly Dictionary<string, Context> _contexts = new Dictionary<string, Context>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, long> _blocks = new Dictionary<string, long>();
        private readonly Dictionary<long, DateTime> _closeRetry = new Dictionary<long, DateTime>();
        private readonly Dictionary<long, string> _exportedDeals = new Dictionary<long, string>();
        private Dictionary<string, AssetKind> _overrides;
        private HashSet<string> _excluded;
        private PersistentState _state;
        private ExecutionCoordinator _execution;
        private EvidenceExport _evidence;
        private NewsDocument _news;
        private string _newsError = "", _identity, _storageKey, _lastGlobal = "";
        private DateTime _lastDiscovery = DateTime.MinValue;
        private DateTime _started, _lastReport = DateTime.MinValue, _lastSaved = DateTime.MinValue;
        private bool _running, _sending, _storageHealthy = true;
        private long _attempts, _fills, _signals;
        private readonly JsonSerializerOptions _json = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        private DateTime Now => DateTime.SpecifyKind(Server.Time, DateTimeKind.Utc);
        private string Identity() => Account.BrokerName + "|" + Account.Number.ToString(CultureInfo.InvariantCulture) + "|" + Account.Asset.Name + "|" + Account.IsLive;
        private bool Backtest => RunningMode != RunningMode.RealTime;
        private bool Cloud => Application.EnvironmentType == EnvironmentType.Cloud;
        private bool V3 => !UseLegacyStrategies && EnableV3Exploration;
        private bool CurrencyCoverage => V3 && IncludeAllCurrencySymbols;
        private bool V6Quality => V3 && EnableV6Quality;
        private bool V7 => V3 && EnableV7Diversification;
        private AssetKind ClassifySymbol(Symbol s) => CurrencyCoverage
            ? AssetClassifier.ClassifyV6(Account.BrokerName,s.Name,s.BaseAsset?.Name,s.QuoteAsset?.Name,s.Description,_overrides)
            : V3 ? AssetClassifier.ClassifyBroker(s.Name,s.BaseAsset?.Name,s.QuoteAsset?.Name,s.Description,_overrides)
            : AssetClassifier.Classify(s.Name,s.BaseAsset?.Name,s.QuoteAsset?.Name,_overrides);
        private static bool IsCurrency(AssetKind kind)=>kind==AssetKind.Forex||kind==AssetKind.Crypto;
        private void CurrencyStatus(string name,AssetKind kind,string reason)
        {
            if(CurrencyCoverage&&IsCurrency(kind))_currencyCatalog[name]=(kind,reason);
        }
        private string StrategyVersion => UseLegacyStrategies ? StrategyEngine.Version : V3 ? (V7 ? "UAI-7.0-diversified-DEMO" : (CurrencyCoverage||V6Quality) ? "UAI-6.0-currency-quality-DEMO" : (EnableProfitLock ? "UAI-5.0-ledger-recovery-profit-lock" : "UAI-5.0-ledger-recovery")) : StrategiesV2.Version;
        private string[] EnabledStrategies => UseLegacyStrategies ? StrategyEngine.Strategies : V3 ? StrategiesV3.Strategies : StrategiesV2.Strategies;
        private string EvidenceSource
        {
            get
            {
#if UAI_RUNTIME_SIM
                return "SYNTHETIC_RUNTIME_TEST";
#else
                return Backtest ? "NATIVE_BACKTEST" : "BROKER_DEMO_RUNTIME";
#endif
            }
        }
        private string _learningSignature = "";
        private string _startupHistorySignature = "";
        private DateTime _startupHistoryStableSince = DateTime.MinValue;
        protected override void OnStart()
        {
            // Immutable safety boundary: no real account path exists, even if parameters are altered.
            if (Account.IsLive) { Print("UAI LIVE_ACCOUNT_BLOCKED: this build is DEMO only."); Stop(); return; }
            _identity = Identity(); _started = Now;
            if (!SignalTimeframes.Supported(SignalMinutes) || !SignalTimeframes.Supported(NonFxSignalMinutes) || (CurrencyCoverage&&!SignalTimeframes.Supported(CryptoSignalMinutes)) || !MathEx.Positive(EntryRiskPercent) || EntryRiskPercent>5 || EntryRiskPercent > PortfolioRiskPercent || MaxDrawdownPercent >= 100 || DailyLossPercent >= 100)
            { Print("UAI INVALID_PARAMETERS"); Stop(); return; }
            using (var sha = SHA256.Create()) _storageKey = "UAI" + Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(_identity))).Substring(0, 40);
            try
            {
                _overrides = AssetClassifier.ParseOverrides(ClassOverrides);
                _excluded = new HashSet<string>((ExcludedStrategies ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim().ToUpperInvariant()));
                if (_excluded.Any(x => !EnabledStrategies.Contains(x))) throw new ArgumentException("Unknown excluded strategy for selected strategy set");
                string saved = Backtest ? "" : LocalStorage.GetString(_storageKey, LocalStorageScope.Type);
                _state = string.IsNullOrWhiteSpace(saved) ? new PersistentState() : JsonSerializer.Deserialize<PersistentState>(saved, _json);
                if (_state == null || _state.Execution == null || _state.Trades == null || _state.Arms == null) throw new InvalidOperationException("Invalid persistent state");
                _execution = new ExecutionCoordinator(_state.Execution);
                _evidence = new EvidenceExport(EvidenceSource, RunningMode.ToString(), Application.EnvironmentType.ToString(), StrategyVersion,
                    Now, ExportEvidenceFiles && !Cloud && EvidenceSource != "SYNTHETIC_RUNTIME_TEST", line => Print(line), accountKey: _storageKey);
                _evidence.Write("session_start", Now, new { broker = Account.BrokerName, currency = Account.Asset.Name,
                    isDemo = !Account.IsLive, ordersEnabled = EnableOrders, legacyBaseline = UseLegacyStrategies,
                    forexMinutes = SignalMinutes, forexHigherMinutes = SignalTimeframes.HigherMinutes(SignalMinutes),
                    otherMinutes = NonFxSignalMinutes, otherHigherMinutes = SignalTimeframes.HigherMinutes(NonFxSignalMinutes),
                    entryRiskPercent = EntryRiskPercent, maxMarginPercent = MaxMarginPercent, minNetTarget = MinNetTarget,
                    minNetRewardRisk = MinNetRewardRisk, filePath = _evidence.RelativePath,
                    evidenceScope = "Observed broker contract and receipts; plans are estimates; no profitability certification" });
                ParseNews(); BuildUniverse();
            }
            catch (Exception ex) { Print("UAI STARTUP_ERROR type={0} detail={1}", ex.GetType().Name, ex.Message); Stop(); return; }
            if (_contexts.Count == 0) Print("UAI WAITING_FOR_BROKER_SYMBOLS; discovery/data will retry. Unknown classes require exact class overrides.");
            Positions.Closed += OnPositionClosed;
            _running = true;
            var ledger = ReadLedger(); RecoverTrades(); LearnClosed(ledger); Save();
            if (Cloud) Print("UAI CLOUD: local state is memory-only; broker history/tokens reconstruct restart state. Demo cloud lifetime is subject to platform limits.");
            Timer.Start(TimeSpan.FromSeconds(2));
            Print("UAI START version={0} demo=True accountCurrency={1} symbols={2} forexSignalMinutes={3} entryRisk={4}% portfolioRisk={5}% maxPositions={6} caps={7}/{8} orders={9}",
                StrategyVersion, Account.Asset.Name, _contexts.Count, SignalMinutes, EntryRiskPercent, PortfolioRiskPercent, MaxPositions, MaxDaily, MaxWeekly, EnableOrders);
            Print("UAI TIMEFRAMES Forex={0}/{1} Other={2}/{3}", SignalTimeframes.Label(SignalMinutes), SignalTimeframes.Label(SignalTimeframes.HigherMinutes(SignalMinutes)),
                SignalTimeframes.Label(NonFxSignalMinutes), SignalTimeframes.Label(SignalTimeframes.HigherMinutes(NonFxSignalMinutes)));
            Print("UAI EVIDENCE mode={0} destination={1}; research candidate; no profitability certification. Cloud exports use logs only. Single instance per account required.", EvidenceSource, _evidence.FileEnabled ? "algo-directory/" + _evidence.RelativePath : "structured-logs");
            Print("UAI NEWS status={0}; optional supplied calendar, no automatic news feed; expired coverage does not stop default DEMO entries.", NewsStatus());
            if(CurrencyCoverage)Print("UAI V6_CRYPTO_TIMEFRAME signal={0} higher={1}; all recognized enabled currency pairs selected",SignalTimeframes.Label(CryptoSignalMinutes),SignalTimeframes.Label(SignalTimeframes.HigherMinutes(CryptoSignalMinutes)));
            if(V7)Print("UAI V7_PROFILE FX direction cap={0} crypto direction cap={1} repeatWindowMinutes={2} thesisStop={3}; no forced orders",FxDirectionCap,CryptoDirectionCap,FactorWindowMinutes,EnableThesisStop);
            if(V6Quality)Print("UAI V6_QUALITY targetWinPct=80 researchOnly=True; recent completed position net adaptation, temporary symbol/strategy cooldown, reversal guard; no guaranteed profit");
            Print("UAI PROFIT_LOCK enabled={0} minNet={1:F2} riskFraction={2:F2} retainPct={3:F1} fallbackClose={4}; observed net estimates, not guaranteed execution",EnableProfitLock,ProfitLockMinNet,ProfitLockRiskFraction,ProfitLockRetainPercent,ProfitLockFallbackClose);
            Report(ledger);
        }
        private void BuildUniverse()
        {
            _lastDiscovery = Now;
            if(CurrencyCoverage)_currencyCatalog.Clear();
            var requested = (RequestedSymbols ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var selected = new List<(Symbol Symbol, AssetKind Kind)>();
            var unknown = new List<string>();
            foreach (var name in requested.Length > 0 ? requested : Symbols.ToArray())
            {
                try
                {
                    var s = Symbols.GetSymbol(name); if (s == null) continue;
                    var kind = ClassifySymbol(s);
                    if (kind == AssetKind.Unknown) { unknown.Add(name); if (requested.Length > 0) Print("UAI UNKNOWN_CLASS symbol={0}; provide exact class override", name); continue; }
                    if (!s.IsTradingEnabled || s.TradingMode != SymbolTradingMode.FullAccess) { CurrencyStatus(s.Name,kind,"BROKER_TRADING_DISABLED"); if (requested.Length > 0) Print("UAI SYMBOL_TRADING_DISABLED symbol={0}", name); continue; }
                    if (s.FuturesSettings != null && s.FuturesSettings.LastTradeTime <= Now) {CurrencyStatus(s.Name,kind,"CONTRACT_EXPIRED");continue;}
                    CurrencyStatus(s.Name,kind,_contexts.ContainsKey(s.Name)?"LOADED":"PENDING_DATA");
                    selected.Add((s, kind));
                }
                catch (Exception ex) { Print("UAI DISCOVERY symbol={0} error={1}", name, ex.GetType().Name); }
            }
            // V3 reserves discovery slots for every recognized crypto and FX instrument
            // before allocating remaining slots fairly across the other asset classes.
            _catalogEligible=selected.Count; _catalogCrypto=selected.Count(x=>x.Kind==AssetKind.Crypto);
            _catalogForex=selected.Count(x=>x.Kind==AssetKind.Forex); _catalogUnknown=unknown.Count;
            var chosen = new List<(Symbol Symbol, AssetKind Kind)>();
            if(V3)
            {
                var primary=selected.Where(x=>x.Kind==AssetKind.Crypto||x.Kind==AssetKind.Forex)
                    .GroupBy(x=>x.Kind).OrderByDescending(g=>g.Key==AssetKind.Crypto)
                    .Select(g=>new Queue<(Symbol Symbol, AssetKind Kind)>(g.OrderBy(x=>x.Symbol.Name,StringComparer.Ordinal))).ToArray();
                while((CurrencyCoverage||chosen.Count<MaxSymbols)&&primary.Any(q=>q.Count>0))foreach(var q in primary)if(q.Count>0&&(CurrencyCoverage||chosen.Count<MaxSymbols))chosen.Add(q.Dequeue());
            }
            var queues = selected.Where(x=>!chosen.Any(y=>y.Symbol.Name==x.Symbol.Name)).GroupBy(x => x.Kind).OrderBy(g => g.Key)
                .Select(g => new Queue<(Symbol Symbol, AssetKind Kind)>(g.OrderBy(x => x.Symbol.Name, StringComparer.Ordinal))).ToArray();
            while (chosen.Count < MaxSymbols && queues.Any(q => q.Count > 0)) foreach (var q in queues) if (q.Count > 0 && chosen.Count < MaxSymbols) chosen.Add(q.Dequeue());
            foreach (var p in Positions.Where(p => p.Label == Label))
                if (!chosen.Any(x => x.Symbol.Name == p.SymbolName))
                {
                    var s = Symbols.GetSymbol(p.SymbolName);
                    if(s==null)continue;
                    var kind=ClassifySymbol(s);
                    chosen.Add((s,kind));
                }
            _selectedCrypto=chosen.Count(x=>x.Kind==AssetKind.Crypto); _selectedForex=chosen.Count(x=>x.Kind==AssetKind.Forex);
            if(V3)
            {
                _pendingUniverse.Clear();
                // Open robot-owned positions receive context first, before deferred discovery.
                var owned=new HashSet<string>(Positions.Where(p=>p.Label==Label).Select(p=>p.SymbolName),StringComparer.OrdinalIgnoreCase);
                foreach(var item in chosen.Where(x=>owned.Contains(x.Symbol.Name)))AddContext(item.Symbol,item.Kind);
                foreach(var item in chosen.Where(x=>!_contexts.ContainsKey(x.Symbol.Name)))_pendingUniverse.Enqueue(item);
                LoadUniverseBatch();
                Print("UAI V3_UNIVERSE eligible={0} cryptoSelected={1}/{2} forexSelected={3}/{4} loaded={5} pending={6} unknown={7} unknownSample={8}",
                    _catalogEligible,_selectedCrypto,_catalogCrypto,_selectedForex,_catalogForex,_contexts.Count,_pendingUniverse.Count,_catalogUnknown,string.Join(",",unknown.Take(12)));
            }
            else foreach (var item in chosen) AddContext(item.Symbol, item.Kind);
            Print("UAI UNIVERSE supportedCatalog={0} selected={1} discoveryLimit={2} omittedByLimit={3}", selected.Count, chosen.Count, MaxSymbols, Math.Max(0, selected.Count - chosen.Count));
        }
        private void LoadUniverseBatch()
        {
            _lastUniverseBatch=Now;
            for(int i=0;i<8&&_pendingUniverse.Count>0;i++)
            {var item=_pendingUniverse.Dequeue();AddContext(item.Symbol,item.Kind);}
        }
        private void AddContext(Symbol s, AssetKind kind)
        {
            try
            {
                if (_contexts.ContainsKey(s.Name)) {CurrencyStatus(s.Name,kind,"LOADED");return;}
                if (kind == AssetKind.Unknown || !new[] { s.TickSize, s.PipSize, s.TickValue, s.LotSize, s.VolumeInUnitsMin, s.VolumeInUnitsStep, s.VolumeInUnitsMax }.All(MathEx.Positive)) throw new InvalidOperationException("Invalid contract metadata");
                double conversion = AssetConverter.Convert(1, s.QuoteAsset, Account.Asset);
                double multiplier = s.TickValue / (s.TickSize * conversion);
                if (!MathEx.Positive(conversion) || !MathEx.Positive(multiplier)) throw new InvalidOperationException("Quote conversion unavailable");
                double apiRisk = s.AmountRisked(s.VolumeInUnitsMin, 10), tickRisk = 10 * s.PipSize * multiplier * conversion * s.VolumeInUnitsMin;
                if (!MathEx.Positive(apiRisk) || Math.Abs(apiRisk - tickRisk) > Math.Max(.02, .10 * apiRisk)) throw new InvalidOperationException("Unsupported payoff or risk metadata mismatch");
                int minutes = kind == AssetKind.Forex ? SignalMinutes : CurrencyCoverage&&kind==AssetKind.Crypto ? CryptoSignalMinutes : NonFxSignalMinutes;
                int higherMinutes = SignalTimeframes.HigherMinutes(minutes);
                var fastFrame = Frame(minutes); var higherFrame = Frame(higherMinutes);
                var c = new Context { Symbol = s, Kind = kind, QuoteMultiplier = multiplier, InitialQuoteConversion = conversion,
                    FastPeriod = TimeSpan.FromMinutes(minutes), HigherPeriod = TimeSpan.FromMinutes(higherMinutes),
                    Fast = MarketData.GetBars(fastFrame, s.Name), Higher = MarketData.GetBars(higherFrame, s.Name) };
                if (c.Fast.SymbolName != s.Name || c.Higher.SymbolName != s.Name) throw new InvalidOperationException("Bar symbol binding mismatch");
                for (int i = 0; c.Fast.Count < 180 && i < 10; i++) if (c.Fast.LoadMoreHistory() == 0) break;
                for (int i = 0; c.Higher.Count < 180 && i < 10; i++) if (c.Higher.LoadMoreHistory() == 0) break;
                _contexts.Add(s.Name, c); s.Tick += OnQuote; CurrencyStatus(s.Name,kind,"LOADED");
                Print("UAI CONTRACT symbol={0} class={1} base={2} quote={3} lot={4} min={5} step={6} tick={7} pip={8} commission={9}/{10} minFee={11}/{12} swap={13}/{14}/{15}",
                    s.Name, kind, s.BaseAsset.Name, s.QuoteAsset.Name, s.LotSize, s.VolumeInUnitsMin, s.VolumeInUnitsStep, s.TickSize, s.PipSize,
                    s.Commission, s.CommissionType, s.MinCommission, s.MinCommissionType, s.SwapLong, s.SwapShort, s.SwapCalculationType);
                _evidence?.Write("contract", Now, new { symbol = s.Name, assetClass = kind.ToString(), broker = Account.BrokerName,
                    accountCurrency = Account.Asset.Name, baseAsset = s.BaseAsset.Name, quoteAsset = s.QuoteAsset.Name,
                    lotSize = s.LotSize, minUnits = s.VolumeInUnitsMin, maxUnits = s.VolumeInUnitsMax, stepUnits = s.VolumeInUnitsStep,
                    tickSize = s.TickSize, pipSize = s.PipSize, tickValueAtStart = s.TickValue, quoteConversion = conversion,
                    moneyPerPriceUnit = multiplier * conversion, commission = s.Commission, commissionType = s.CommissionType.ToString(),
                    minCommission = s.MinCommission, minCommissionType = s.MinCommissionType.ToString(), minCommissionAsset = s.MinCommissionAsset?.Name,
                    swapLong = s.SwapLong, swapShort = s.SwapShort, swapCalculationType = s.SwapCalculationType.ToString(),
                    administrativeCharge = s.AdministrativeCharge, pnlConversionFeeRate = s.PnLConversionFeeRate,
                    minStopDistance = s.MinStopLossDistance, minTargetDistance = s.MinTakeProfitDistance, minDistanceType = s.MinDistanceType.ToString(),
                    signalMinutes = minutes, higherMinutes, bid = s.Bid, ask = s.Ask, tradingMode = s.TradingMode.ToString() });
            }
            catch (Exception ex) { CurrencyStatus(s.Name,kind,"CONTRACT_UNAVAILABLE:"+ex.Message); Print("UAI CONTRACT_UNAVAILABLE symbol={0} reason={1}", s.Name, ex.Message); _evidence?.Write("contract_rejected", Now, new { symbol = s.Name, reason = ex.Message }); }
        }
        private static TimeFrame Frame(int minutes) => minutes switch
        { 1 => TimeFrame.Minute, 5 => TimeFrame.Minute5, 15 => TimeFrame.Minute15, 30 => TimeFrame.Minute30,
            60 => TimeFrame.Hour, 240 => TimeFrame.Hour4, 1440 => TimeFrame.Daily, _ => throw new ArgumentOutOfRangeException(nameof(minutes)) };
        private void OnQuote(SymbolTickEventArgs e)
        {
            if (!_contexts.TryGetValue(e.SymbolName, out var c)) return;
            if (MathEx.Positive(e.Bid) && MathEx.Positive(e.Ask) && e.Ask >= e.Bid) c.LastQuote = Now;
            else c.LastQuote = DateTime.MinValue;
        }
        private bool Save()
        {
            if (Backtest) return true;
            try
            {
                string value = JsonSerializer.Serialize(_state, _json);
                LocalStorage.SetString(_storageKey, value, LocalStorageScope.Type); LocalStorage.Flush(LocalStorageScope.Type);
                _storageHealthy = LocalStorage.GetString(_storageKey, LocalStorageScope.Type) == value;
                _lastSaved = Now;
                if (!_storageHealthy) Print("UAI STORAGE_WRITE_NOT_CONFIRMED");
                return _storageHealthy;
            }
            catch (Exception ex) { _storageHealthy = false; Print("UAI STORAGE_ERROR type={0}; entry waits for persistence", ex.GetType().Name); return false; }
        }
        private LedgerSnapshot ReadLedger()
        {
            try
            {
                double before = Account.Balance; var history = History.ToArray(); var open = Positions.ToArray();
                var receipts = open.Where(p => p.Label == Label).Select(p => new OrderReceipt(Token(p.Comment), p.Id))
                    .Concat(history.Where(p => p.Label == Label).Select(p => new OrderReceipt(Token(p.Comment), p.PositionId)));
                int recovered = _execution.ReconcileReceipts(receipts, Now);
                if (recovered > 0) { Print("UAI AMBIGUOUS_FILLED_RESOLVED count={0}", recovered); Save(); }
                // A synchronous fill receipt can precede collection visibility. Preserve the confirmed
                // reservation until either the open position or ALL closing units are observable.
                foreach (var record in _state.Trades)
                {
                    if (open.Any(p => p.Id == record.PositionId)) continue;
                    double closedUnits = history.Where(h => h.PositionId == record.PositionId).Sum(h => h.VolumeInUnits);
                    if (MathEx.Positive(record.InitialUnits) && closedUnits + 1e-8 < record.InitialUnits)
                        return LedgerSnapshot.Wait("FILLED_POSITION_RECONCILIATION_WAIT");
                }
                double? origin = null;
                // Preserve original deposited cash when the broker exposes an unambiguous initial deposit.
                var tx = Transactions.ToArray();
                if (tx.Length == 1 && tx[0].Type == TransactionType.Deposit && MathEx.Positive(tx[0].Amount) &&
                    Math.Abs(tx[0].Amount - tx[0].Balance) < .02 && history.All(h => h.EntryTime >= tx[0].Time) && open.All(p => p.EntryTime >= tx[0].Time)) origin = tx[0].Amount;
                // A first inferred baseline waits for stable history instead of freezing a transient empty snapshot.
                if (string.IsNullOrEmpty(_state.Execution.AccountIdentity) && !origin.HasValue)
                {
                    string signature = before.ToString("R", CultureInfo.InvariantCulture) + "|" + history.Length + "|" +
                        history.Sum(h => h.NetProfit).ToString("R", CultureInfo.InvariantCulture);
                    if (signature != _startupHistorySignature) { _startupHistorySignature = signature; _startupHistoryStableSince = Now; }
                    if (Now - _startupHistoryStableSince < TimeSpan.FromSeconds(15)) return LedgerSnapshot.Wait("INITIAL_HISTORY_STABILIZING");
                }
                var ledger = ExecutionLedger.Reconcile(_state.Execution, _identity, Now, before, Account.Balance, Account.Equity,
                    history.Select(h => new ClosedDeal(h.ClosingDealId, h.PositionId, h.SymbolName, MathEx.Utc(h.EntryTime), MathEx.Utc(h.ClosingTime), h.NetProfit, h.VolumeInUnits)),
                    open.Select(p => new OpenExposure(p.Id, p.SymbolName, MathEx.Utc(p.EntryTime), p.VolumeInUnits)), origin,
                    confirmedFillVolumes: _state.Trades.Where(t => !t.ApproximateRisk && MathEx.Positive(t.InitialUnits)).Select(t => new PositionVolumeProof
                    { PositionId=t.PositionId, Symbol=t.Symbol, EntryUtc=t.EntryUtc, TotalUnits=t.InitialUnits }));
                if (ledger.Valid)
                {
                    _state.EquityPeak = Math.Max(Math.Max(_state.EquityPeak, ledger.Peak), Account.Equity);
                    if(ledger.RecoveredAlreadyRecordedCloses>0)
                    {
                        Print("UAI LEDGER_CLOSE_RECOVERED count={0} origin={1:F2} balance={2:F2} peak={3:F2}; full position volume and cash reconciled",ledger.RecoveredAlreadyRecordedCloses,ledger.OriginBalance,ledger.Balance,ledger.Peak);
                        Save();
                    }
                }
                return ledger;
            }
            catch (Exception ex) { return LedgerSnapshot.Wait("BROKER_SNAPSHOT_" + ex.GetType().Name); }
        }
        private static string Token(string comment) => (comment ?? "").Split('|')[0];
        private void OnPositionClosed(PositionClosedEventArgs e)
        {
            if (!_running || e.Position.Label != Label) return;
            // A broker close event can arrive AFTER a valid ledger snapshot already
            // included its final deal. Never demand a second deal in that case.
            int id=0;
            try
            {
                var rows=History.FindByPositionId(e.Position.Id).OrderBy(x=>x.ClosingTime).ThenBy(x=>x.ClosingDealId).ToArray();
                var last=rows.LastOrDefault();
                if(last!=null&&last.SymbolName==e.Position.SymbolName&&MathEx.Utc(last.EntryTime)==MathEx.Utc(e.Position.EntryTime)&&
                    last.ClosingTime>=e.Position.EntryTime&&last.ClosingTime<=Server.Time&&MathEx.Positive(e.Position.VolumeInUnits)&&
                    Math.Abs(last.VolumeInUnits-e.Position.VolumeInUnits)<=Math.Max(1e-10,e.Position.VolumeInUnits*1e-9))
                {
                    bool recentlyClosed=(Server.Time-last.ClosingTime).TotalSeconds<2;
                    var accepted=_state.Execution.LastReconciledOpenIds;
                    bool alreadyAccepted=accepted!=null&&!accepted.Contains(e.Position.Id)&&
                        rows.All(x=>_state.Execution.ClosedFingerprints.ContainsKey(x.ClosingDealId.ToString(CultureInfo.InvariantCulture)))&&
                        !Positions.Any(x=>x.Id==e.Position.Id);
                    if(recentlyClosed||alreadyAccepted)id=last.ClosingDealId;
                }
            }
            catch(Exception ex){Print("UAI CLOSE_HISTORY_READ_RETRY position={0} type={1}",e.Position.Id,ex.GetType().Name);}
            ExecutionLedger.ExpectClose(_state.Execution, e.Position.Id, id); _profitRetry.Remove(e.Position.Id); Save();
            Print("UAI CLOSE_EVENT position={0} symbol={1} brokerReason={2} pendingHistory=True", e.Position.Id, e.Position.SymbolName, e.Reason);
            if (e.Position.Label == Label) _evidence?.Write("close_event", Now, new { positionId = e.Position.Id,
                symbol = e.Position.SymbolName, token = Token(e.Position.Comment), brokerReason = e.Reason.ToString(),
                units = e.Position.VolumeInUnits, stopLoss = e.Position.StopLoss, takeProfit = e.Position.TakeProfit,
                brokerHistoryPending = true, expectedClosingDealId = id });
        }
        private void RecoverTrades()
        {
            foreach (var p in Positions.Where(p => p.Label == Label))
            {
                if (_state.Trades.Any(x => x.PositionId == p.Id)) continue;
                if (!_contexts.TryGetValue(p.SymbolName, out var c) || !p.StopLoss.HasValue || !p.TakeProfit.HasValue) continue;
                double value = PriceValue(c), distance = Math.Abs(p.EntryPrice - p.StopLoss.Value);
                _state.Trades.Add(new TradeRecord { PositionId = p.Id, Token = Token(p.Comment), Symbol = p.SymbolName, Kind = c.Kind.ToString(),
                    Strategy = (p.Comment ?? "").Split('|').Skip(1).FirstOrDefault() ?? "RECOVERED", InitialRisk = distance * p.VolumeInUnits * value,
                    InitialUnits = p.VolumeInUnits, EntryUtc = MathEx.Utc(p.EntryTime), StopLoss = p.StopLoss.Value, TakeProfit = p.TakeProfit.Value, ApproximateRisk = true });
                Print("UAI RECOVER_PROTECTED position={0} symbol={1}; broker SL/TP retained", p.Id, p.SymbolName);
                _evidence?.Write("recovered_position", Now, new { positionId = p.Id, token = Token(p.Comment), symbol = p.SymbolName,
                    side = p.TradeType.ToString(), units = p.VolumeInUnits, entryUtc = MathEx.Utc(p.EntryTime), entryPrice = p.EntryPrice,
                    stopLoss = p.StopLoss, takeProfit = p.TakeProfit, margin = p.Margin, approximateRecoveredRisk = true,
                    observedVia = "broker_positions_collection" });
            }
        }
        private void LearnClosed(LedgerSnapshot ledger)
        {
            if (!ledger.Valid) return;
            ExportClosedDeals();
            var grouped = History.Where(h => h.Label == Label).GroupBy(h => h.PositionId).ToDictionary(g => g.Key, g => g.ToArray());
            if(V6Quality||V7)UpdateRecentResults(grouped.Values.SelectMany(x=>x));
            var completed = _state.Trades.Where(t => !t.ApproximateRisk && MathEx.Positive(t.InitialRisk) && !Positions.Any(p => p.Id == t.PositionId) && grouped.ContainsKey((int)t.PositionId))
                .Select(t => new { Record = t, Rows = grouped[(int)t.PositionId] }).OrderBy(x => x.Rows.Max(h => h.ClosingTime)).ThenBy(x => x.Record.PositionId).ToArray();
            string signature = string.Join(";", completed.Select(x => x.Record.PositionId + ":" + x.Rows.Sum(h => h.NetProfit).ToString("R", CultureInfo.InvariantCulture)));
            if (signature == _learningSignature) return;
            // Rebuild chronological outcomes so late history and legitimate broker fee corrections
            // cannot silently drop a loss or double-learn a position. Approximate recovered risks are excluded.
            _state.Arms.Clear();
            foreach (var item in completed)
            {
                var record = item.Record; var rows = item.Rows;
                double net = rows.Sum(x => x.NetProfit); DateTime close = MathEx.Utc(rows.Max(x => x.ClosingTime));
                var key = record.Kind + "|" + record.Strategy;
                var arm = _state.Arms.FirstOrDefault(x => x.Key == key); if (arm == null) { arm = new ArmPerformance { Key = key }; _state.Arms.Add(arm); }
                arm.Observe(net / record.InitialRisk, close);
                if (!record.Learned) Print("UAI CLOSED position={0} symbol={1} strategy={2} net={3:F4} gross={4:F4} commission={5:F4} swap={6:F4} netR={7:F4} armCount={8} weak={9}",
                    record.PositionId, record.Symbol, record.Strategy, net, rows.Sum(x => x.GrossProfit), rows.Sum(x => x.Commissions), rows.Sum(x => x.Swap), net / record.InitialRisk, arm.Count, arm.Weak);
                record.Learned = true;
            }
            _learningSignature = signature;
        }
        private void UpdateRecentResults(IEnumerable<HistoricalTrade> history)
        {
            // Use broker history including earlier versions and cloud restarts.
            // Group position net, never count an open remainder or each partial deal as a win.
            var open=new HashSet<long>(Positions.Select(p=>(long)p.Id));
            var rows=history.GroupBy(h=>h.PositionId).Where(g=>!open.Contains(g.Key)).Select(g=>
            {
                var last=g.OrderBy(h=>h.ClosingTime).ThenBy(h=>h.ClosingDealId).Last();
                var record=_state.Trades.FirstOrDefault(t=>t.PositionId==g.Key);
                return new RecentClosedPosition{Id=g.Key,Symbol=last.SymbolName,
                    Strategy=record?.Strategy??(last.Comment??"").Split('|').Skip(1).FirstOrDefault()??"",
                    Net=g.Sum(h=>h.NetProfit),EntryUtc=MathEx.Utc(last.EntryTime),Direction=last.TradeType==TradeType.Buy?1:-1,CloseUtc=MathEx.Utc(last.ClosingTime)};
            }).Where(x=>MathEx.Finite(x.Net)&&x.CloseUtc<=Now).OrderBy(x=>x.CloseUtc).ThenBy(x=>x.Id).ToList();
            string signature=string.Join(";",rows.Select(x=>x.Id+":"+x.CloseUtc.Ticks+":"+x.Net.ToString("R",CultureInfo.InvariantCulture)+":"+x.Strategy+":"+x.EntryUtc.Ticks+":"+x.Direction));
            if(signature==_recentHistorySignature)return;
            _recentHistorySignature=signature;_recentPerformance.Clear();
            foreach(var row in rows)
            {
                if(_contexts.TryGetValue(row.Symbol,out var context))row.Kind=context.Kind;
                else try {var sy=Symbols.GetSymbol(row.Symbol);row.Kind=sy==null?AssetKind.Unknown:ClassifySymbol(sy);}
                catch {row.Kind=AssetKind.Unknown;}
                ObserveRecent("S|"+row.Symbol,row);
                if(EnabledStrategies.Contains(row.Strategy))ObserveRecent("A|"+row.Symbol+"|"+row.Strategy,row);
            }
            _recentClosedPositions=rows;
        }
        private void ObserveRecent(string key,RecentClosedPosition row)
        {
            if(!_recentPerformance.TryGetValue(key,out var perf))_recentPerformance[key]=perf=new RecentPerformance();
            perf.Observe(row.Net,row.CloseUtc);
        }
        private RecentPerformance SymbolPerformance(Context c)=>_recentPerformance.TryGetValue("S|"+c.Symbol.Name,out var p)?p:null;
        private RecentPerformance StrategyPerformance(Context c,Candidate x)=>_recentPerformance.TryGetValue("A|"+c.Symbol.Name+"|"+x.Strategy,out var p)?p:null;
        private string V6EntryGate(Context c,Candidate x)
        {
            if(!V6Quality)return "CLEAR";
            if(EntryQualityPolicy.ReversalRisk(c.FastClosed,x))return "V6_REVERSAL_RISK";
            if(AdaptiveRanking)
            {
                if(SymbolPerformance(c)?.CoolingDown(Now,c.FastPeriod)==true)return "V6_SYMBOL_LOSS_COOLDOWN";
                if(StrategyPerformance(c,x)?.CoolingDown(Now,c.FastPeriod)==true)return "V6_STRATEGY_LOSS_COOLDOWN";
            }
            return "CLEAR";
        }
        private string[] FactorKeys(string symbol,int direction)
        {
            try
            {
                var sy=Symbols.GetSymbol(symbol);
                if(sy==null)return Array.Empty<string>();
                var kind=_contexts.TryGetValue(symbol,out var c)?c.Kind:ClassifySymbol(sy);
                return CurrencyFactorPolicy.Keys(kind,sy.BaseAsset?.Name,sy.QuoteAsset?.Name,direction);
            }
            catch{return Array.Empty<string>();}
        }
        private string V7FactorGate(Context c,Candidate signal)
        {
            if(!V7||!IsCurrency(c.Kind))return "CLEAR";
            var keys=CurrencyFactorPolicy.Keys(c.Kind,c.Symbol.BaseAsset?.Name,c.Symbol.QuoteAsset?.Name,signal.Direction);
            if(keys.Length==0)return "V7_CURRENCY_FACTOR_METADATA_UNAVAILABLE";
            var positions=Positions.Where(p=>p.Label==Label).ToArray();
            var opened=positions.Select(p=>FactorKeys(p.SymbolName,p.TradeType==TradeType.Buy?1:-1)).ToArray();
            var cutoff=Now.AddMinutes(-FactorWindowMinutes);
            var recent=positions.Where(p=>MathEx.Utc(p.EntryTime)>=cutoff).Select(p=>FactorKeys(p.SymbolName,p.TradeType==TradeType.Buy?1:-1))
                .Concat(_recentClosedPositions.Where(p=>p.EntryUtc>=cutoff&&p.EntryUtc<=Now&&!positions.Any(o=>o.Id==p.Id))
                    .Select(p=>FactorKeys(p.Symbol,p.Direction))).ToArray();
            return CurrencyFactorPolicy.Blocked(keys,opened,recent,FxDirectionCap,CryptoDirectionCap);
        }
        private double V6RiskScale(Context c,Candidate x)
        {
            if(!V6Quality||!AdaptiveRanking)return 1;
            return Math.Min(SymbolPerformance(c)?.RiskScale??1,StrategyPerformance(c,x)?.RiskScale??1);
        }
        private void ExportClosedDeals()
        {
            // Deal IDs, rather than position IDs, preserve partial closes and
            // fee corrections. Replay is session-scoped and explicitly labelled.
            foreach (var h in History.Where(x => x.Label == Label).OrderBy(x => x.ClosingTime).ThenBy(x => x.ClosingDealId))
            {
                string fingerprint = string.Join("|", new[] { h.NetProfit, h.GrossProfit, h.Commissions, h.Swap, h.VolumeInUnits, h.ClosingPrice }
                    .Select(x => x.ToString("R", CultureInfo.InvariantCulture)));
                bool seen = _exportedDeals.TryGetValue(h.ClosingDealId, out var prior);
                if (seen && prior == fingerprint) continue;
                var record = _state.Trades.FirstOrDefault(x => x.PositionId == h.PositionId);
                _evidence?.Write(seen ? "closed_deal_revision" : "closed_deal", Now, new { positionId = h.PositionId, dealId = h.ClosingDealId,
                    token = Token(h.Comment), symbol = h.SymbolName, side = h.TradeType.ToString(), units = h.VolumeInUnits,
                    strategy = record?.Strategy ?? (h.Comment ?? "").Split('|').Skip(1).FirstOrDefault(),
                    entryUtc = MathEx.Utc(h.EntryTime), closeUtc = MathEx.Utc(h.ClosingTime), entryPrice = h.EntryPrice, closePrice = h.ClosingPrice,
                    gross = h.GrossProfit, commission = h.Commissions, swap = h.Swap, net = h.NetProfit, currency = Account.Asset.Name,
                    initialRisk = record?.InitialRisk, approximateInitialRisk = record == null || record.ApproximateRisk,
                    peakObservedNet = record != null && record.ProfitObserved ? (double?)record.PeakObservedNet : null,
                    worstObservedNet = record != null && record.ProfitObserved ? (double?)record.WorstObservedNet : null,
                    peakAdjustedNet = record != null && record.ProfitObserved ? (double?)record.PeakAdjustedNet : null,
                    requestedProfitFloor = record?.ProfitLockFloor,
                    profitObservationUnits = record?.ProfitObservedUnits,
                    positionStillOpen = Positions.Any(x => x.Id == h.PositionId), historicalAtSessionStart = h.ClosingTime < _started,
                    observedVia = "broker_history" });
                _exportedDeals[h.ClosingDealId] = fingerprint;
            }
        }
        private double PriceValue(Context c)
        { double rate = AssetConverter.Convert(1, c.Symbol.QuoteAsset, Account.Asset); return MathEx.Positive(rate) ? c.QuoteMultiplier * rate : double.NaN; }
        private double CommissionOneSide(Context c, double units, double price)
        {
            var s = c.Symbol; double charge = s.Commission, fee;
            if (!MathEx.Finite(charge) || charge < 0 || !MathEx.Finite(s.MinCommission) || s.MinCommission < 0) return double.NaN;
            switch (s.CommissionType)
            {
                case SymbolCommissionType.UsdPerMillionUsdVolume:
                    double usdNotional = AssetConverter.Convert(units * price * c.QuoteMultiplier, s.QuoteAsset, "USD");
                    fee = AssetConverter.Convert(charge * usdNotional / 1000000.0, "USD", Account.Asset); break;
                case SymbolCommissionType.UsdPerOneLot: fee = AssetConverter.Convert(charge * units / s.LotSize, "USD", Account.Asset); break;
                case SymbolCommissionType.PercentageOfTradingVolume: fee = AssetConverter.Convert(charge / 100 * units * price * c.QuoteMultiplier, s.QuoteAsset, Account.Asset); break;
                case SymbolCommissionType.QuoteCurrencyPerOneLot: fee = AssetConverter.Convert(charge * units / s.LotSize, s.QuoteAsset, Account.Asset); break;
                default: return double.NaN;
            }
            double minimum = s.MinCommission == 0 ? 0 : s.MinCommissionType == SymbolMinCommissionType.Asset ?
                AssetConverter.Convert(s.MinCommission, s.MinCommissionAsset, Account.Asset) : s.MinCommissionType == SymbolMinCommissionType.QuoteAsset ?
                AssetConverter.Convert(s.MinCommission, s.QuoteAsset, Account.Asset) : double.NaN;
            return MathEx.Finite(fee) && fee >= 0 && MathEx.Finite(minimum) && minimum >= 0 ? Math.Max(fee, minimum) : double.NaN;
        }
        private double CarryPerUnit(Context c, int direction, double price)
        {
            var s = c.Symbol; double swap = direction > 0 ? s.SwapLong : s.SwapShort, value = PriceValue(c);
            if (!MathEx.Finite(swap) || !MathEx.Positive(value)) return double.NaN;
            // Credit is never needed to make an entry economical. Reserve debit, including triple-rollover budget.
            double debit = Math.Max(0, -swap), day;
            switch (s.SwapCalculationType)
            {
                case SymbolSwapCalculationType.Pips: day = debit * s.PipSize * value; break;
                case SymbolSwapCalculationType.Points: day = debit * Math.Pow(10, -s.Digits) * value; break;
                case SymbolSwapCalculationType.Percentage: day = debit / 100 / 365 * price * value; break;
                default: return double.NaN;
            }
            // No max holding period: this is a planning reserve, not a cap on eventual carry.
            // The cBot API does not expose account swap-free status. Reserve the greater of
            // standard swap debit and published USD/lot administration charge, without grace credit.
            double admin = s.AdministrativeCharge;
            if (!MathEx.Finite(admin) || admin < 0) return double.NaN;
            double adminPerUnit = admin == 0 ? 0 : AssetConverter.Convert(admin / s.LotSize, "USD", Account.Asset);
            if (!MathEx.Finite(adminPerUnit) || adminPerUnit < 0) return double.NaN;
            return SwapReserveDays * Math.Max(day, adminPerUnit);
        }
        private double PnlConversionReserve(Context c, double units, double distance)
        {
            if (c.Symbol.QuoteAsset.Name == Account.Asset.Name) return 0;
            double rate = c.Symbol.PnLConversionFeeRate;
            // Treat the Automate double as a rate (official example 0.0005). This is conservative
            // if a broker supplies percentage notation; implausible >=1 values require metadata review.
            if (!MathEx.Finite(rate) || rate < 0 || rate >= 1) return double.NaN;
            return units * distance * PriceValue(c) * rate;
        }
        private double MinDistance(Symbol s, double value, double price)
            => s.MinDistanceType == SymbolMinDistanceType.Pips ? value * s.PipSize : s.MinDistanceType == SymbolMinDistanceType.Percentage ? value / 100 * price : double.NaN;
        private InstrumentSpec Spec(Context c, double price)
        {
            var s = c.Symbol;
            return new InstrumentSpec { Symbol = s.Name, Kind = c.Kind, TickSize = s.TickSize, PipSize = s.PipSize,
                MinUnits = s.VolumeInUnitsMin, MaxUnits = s.VolumeInUnitsMax, StepUnits = s.VolumeInUnitsStep, MoneyPerPriceUnit = PriceValue(c),
                MinStopDistance = MinDistance(s, s.MinStopLossDistance, price), MinTargetDistance = MinDistance(s, s.MinTakeProfitDistance, price) };
        }
        private void ParseNews()
        {
            if (string.IsNullOrWhiteSpace(ReviewedNewsJson)) return;
            try
            {
                _news = JsonSerializer.Deserialize<NewsDocument>(ReviewedNewsJson, _json);
                if (_news == null || _news.Windows == null || _news.Windows.Count > 1000 || _news.ReviewedUtc.Kind != DateTimeKind.Utc ||
                    _news.ValidUntilUtc.Kind != DateTimeKind.Utc || _news.ValidUntilUtc <= _news.ReviewedUtc || _news.ReviewedUtc > Now ||
                    _news.Windows.Any(w => w.StartUtc.Kind != DateTimeKind.Utc || w.EndUtc.Kind != DateTimeKind.Utc || w.EndUtc <= w.StartUtc ||
                        string.IsNullOrWhiteSpace(w.Assets) || !Uri.TryCreate(w.Source, UriKind.Absolute, out var uri) || (uri.Scheme != "https" && uri.Scheme != "http")))
                    throw new ArgumentException("Malformed reviewed news data");
            }
            catch (Exception ex) { _newsError = "NEWS_PAYLOAD_INVALID_" + ex.GetType().Name; _news = null; }
        }
        private string NewsStatus() => _newsError != "" ? _newsError : _news == null ? "NO_FEED" : Now >= _news.ValidUntilUtc ? "STALE_KNOWN_WINDOWS_ONLY" : "SUPPLIED_REVIEWED_WINDOWS";
        private string NewsGate(Context c)
        {
            if (_newsError != "") return _newsError;
            if (_news != null)
            {
                foreach (var w in _news.Windows)
                {
                    var tags = w.Assets.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    bool applies = tags.Any(t => t == "*" || string.Equals(t, c.Symbol.Name, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(t, c.Symbol.BaseAsset.Name, StringComparison.OrdinalIgnoreCase) || string.Equals(t, c.Symbol.QuoteAsset.Name, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(t, c.Kind.ToString(), StringComparison.OrdinalIgnoreCase));
                    if (applies && Now >= w.StartUtc.AddMinutes(-5) && Now < w.EndUtc) return "KNOWN_NEWS_WINDOW";
                }
            }
            if (RequireFreshNews && (_news == null || Now >= _news.ValidUntilUtc)) return "NEWS_COVERAGE_REQUIRED";
            return "CLEAR";
        }
        private static IReadOnlyList<MarketBar> Closed(Bars bars, DateTime now, TimeSpan period, int take)
        {
            var result = new List<MarketBar>();
            for (int i = Math.Max(0, bars.Count - take - 2); i < bars.Count; i++)
            {
                var time = MathEx.Utc(bars.OpenTimes[i]);
                if (time + period > now) continue;
                result.Add(new MarketBar(time, bars.OpenPrices[i], bars.HighPrices[i], bars.LowPrices[i], bars.ClosePrices[i], bars.TickVolumes[i]));
            }
            return result;
        }
        private void Scan(Context c)
        {
            if (Now < c.RetryDataAfter) return;
            try
            {
                if ((c.Fast.Count < (UseLegacyStrategies ? StrategyEngine.FastWarmup : StrategiesV2.FastWarmup) + 1 ||
                    c.Higher.Count < (UseLegacyStrategies ? StrategyEngine.HigherWarmup : StrategiesV2.HigherWarmup) + 1))
                {
                    c.Fast.LoadMoreHistory(); c.Higher.LoadMoreHistory(); c.RetryDataAfter = Now.AddSeconds(30);
                }
                var fast = Closed(c.Fast, Now, c.FastPeriod, 200);
                if (fast.Count == 0) { c.ScanReason = "NO_CLOSED_BARS"; return; }
                var stamp = fast[fast.Count - 1].Time;
                bool retryEvaluation = c.Candidates.Count == 0 && (c.ScanReason == "HISTORY_WARMUP_OR_INVALID" || c.ScanReason == "SPREAD_TO_VOLATILITY" || c.ScanReason == "STALE_BAR");
                if (stamp == c.LastScan && (!retryEvaluation || Now - (stamp + c.FastPeriod) > TimeSpan.FromSeconds(120))) return;
                c.FastClosed = fast; c.HigherClosed = Closed(c.Higher, Now, c.HigherPeriod, 200);
                if (stamp != c.LastScan) c.EvidenceBlocks.Clear();
                c.LastScan = stamp; c.Scans++;
                string reason;
                double bid=c.Symbol.Bid,ask=c.Symbol.Ask;
                double spread=MathEx.Positive(bid)&&MathEx.Positive(ask)&&ask>=bid?ask-bid:double.NaN;
                c.Candidates = UseLegacyStrategies ?
                    StrategyEngine.Evaluate(c.FastClosed, c.HigherClosed, c.Kind, Now, c.FastPeriod, c.HigherPeriod, spread, out reason) :
                    V3 ? StrategiesV3.Evaluate(c.FastClosed,c.HigherClosed,c.Kind,Now,c.FastPeriod,c.HigherPeriod,spread,out reason) :
                    StrategiesV2.Evaluate(c.FastClosed, c.HigherClosed, c.Kind, Now, c.FastPeriod, c.HigherPeriod, spread, out reason);
                c.ScanReason = reason;
                c.Signals += c.Candidates.Count; _signals += c.Candidates.Count;
                foreach (var candidate in c.Candidates)
                    Print("UAI SIGNAL symbol={0} strategy={1} regime={2} side={3} closeUtc={4:O} atr={5:R} stop={6:R} target={7:R} score={8:F3}",
                        c.Symbol.Name, candidate.Strategy, candidate.Regime, candidate.Direction, candidate.SignalTime, candidate.Atr, candidate.StopDistance, candidate.TargetDistance, candidate.Score);
            }
            catch (Exception ex) { c.ScanReason = "BAR_READ_" + ex.GetType().Name; c.RetryDataAfter = Now.AddSeconds(15); c.Candidates = Array.Empty<Candidate>(); }
        }
        private string GlobalGate(LedgerSnapshot ledger)
        {
            if (Account.IsLive) return "LIVE_ACCOUNT_BLOCKED";
            if (Identity() != _identity) return "ACCOUNT_IDENTITY_CHANGED";
            if (!EnableOrders) return "DEMO_ORDERS_DISABLED";
            if (!_storageHealthy) return "PERSISTENCE_WAIT";
            if (!ledger.Valid) return (ledger.Transient ? "LEDGER_WAIT_" : "LEDGER_FAULT_") + ledger.Reason;
            if (!string.IsNullOrEmpty(_state.EmergencyReason)) return "EMERGENCY_" + _state.EmergencyReason;
            if (Positions.Any(p => p.Label != Label)) return "OTHER_OPEN_POSITIONS_RETAINED";
            if (PendingOrders.Count > 0) return "EXTERNAL_PENDING_ORDER_EXPOSURE";
            if (Positions.Count >= MaxPositions) return "MAX_POSITIONS";
            if (Now < _started.AddSeconds(15)) return "STARTUP_RECONCILIATION_WARMUP";
            if (_state.DayPausedUtc.Date == Now.Date) return "DAILY_LOSS_PAUSE";
            string risk = PortfolioMath.RiskGate(Account.Equity, Math.Max(ledger.Peak, _state.EquityPeak), ledger.DayStart, DailyLossPercent, MaxDrawdownPercent);
            if (risk == "DAILY_LOSS") { _state.DayPausedUtc = Now.Date; Save(); }
            return risk;
        }
        private string EntryGate(Context c, Candidate signal, LedgerSnapshot ledger, OrderIntent prepared = null)
        {
            string global = GlobalGate(ledger); if (global != "CLEAR") return global;
            if (_sending) return "SEND_IN_PROGRESS";
            if (!c.Symbol.IsTradingEnabled || c.Symbol.TradingMode != SymbolTradingMode.FullAccess) return "BROKER_TRADING_MODE";
            if (!c.Symbol.MarketHours.IsOpened()) return "BROKER_MARKET_CLOSED";
            if (c.Symbol.FuturesSettings != null && c.Symbol.FuturesSettings.LastTradeTime <= Now.AddMinutes(5)) return "CONTRACT_EXPIRY";
            if (c.LastQuote == DateTime.MinValue || Now < c.LastQuote || (Now - c.LastQuote).TotalSeconds > 15) return "FRESH_QUOTE_REQUIRED";
            if (Positions.Any(p => p.SymbolName == c.Symbol.Name)) return "SYMBOL_ALREADY_OPEN";
            if (Now < signal.SignalTime || Now - signal.SignalTime > TimeSpan.FromSeconds(120)) return "SIGNAL_EXPIRED";
            if (_excluded.Contains(signal.Strategy) || (signal.Strategy == "SCALP" && !EnableScalping)) return "STRATEGY_NOT_ENABLED";
            var arm = _state.Arms.FirstOrDefault(a => a.Key == c.Kind + "|" + signal.Strategy);
            if (AdaptiveRanking && arm != null && arm.Weak) return "NEGATIVE_ARM_EVIDENCE";
            string quality=V6EntryGate(c,signal); if(quality!="CLEAR")return quality;
            string factor=V7FactorGate(c,signal); if(factor!="CLEAR")return factor;
            string stampPrefix = c.Symbol.Name + "|" + signal.SignalTime.Ticks + "|";
            if (_state.Execution.Intents.Any(x => x.Status == IntentStatus.Filled && x.SignalKey.StartsWith(stampPrefix, StringComparison.Ordinal))) return "SYMBOL_BAR_ALREADY_FILLED";
            // Reconstruct same-bar suppression from comments if the local journal is unavailable on restart.
            if (Positions.Any(p => p.Label == Label && p.SymbolName == c.Symbol.Name && (p.Comment ?? "").EndsWith("|" + signal.SignalTime.Ticks, StringComparison.Ordinal)) ||
                History.Any(p => p.Label == Label && p.SymbolName == c.Symbol.Name && (p.Comment ?? "").EndsWith("|" + signal.SignalTime.Ticks, StringComparison.Ordinal))) return "SYMBOL_BAR_ALREADY_FILLED";
            string news = NewsGate(c); if (news != "CLEAR") return news;
            if (prepared != null)
            {
                if (prepared.Status != IntentStatus.Prepared || _execution.UnresolvedCount != 1) return "PREPARED_INTENT_STATE_CHANGED";
                if (ledger.DayEntries >= MaxDaily) return "DAILY_ENTRY_CAP";
                if (ledger.WeekEntries >= MaxWeekly) return "WEEKLY_ENTRY_CAP";
                return "CLEAR";
            }
            return _execution.Gate(Account.IsLive, Now, c.Symbol.Name, signal.Key(c.Symbol.Name), ledger.DayEntries, ledger.WeekEntries, MaxDaily, MaxWeekly);
        }
        private bool Exposure(Context candidate, Candidate signal, out double budget, out double marginRoom, out string reason)
        {
            budget = marginRoom = 0; reason = "EXPOSURE_UNAVAILABLE";
            double eq = Math.Min(Account.Balance, Account.Equity), total = 0, sameClass = 0, correlated = 0;
            if (!MathEx.Positive(eq)) return false;
            foreach (var p in Positions)
            {
                if (p.Label != Label || !_contexts.TryGetValue(p.SymbolName, out var c) || !ProtectionValid(p)) return false;
                double value = PriceValue(c), market = p.TradeType == TradeType.Buy ? c.Symbol.Bid : c.Symbol.Ask;
                double dist = p.TradeType == TradeType.Buy ? market - p.StopLoss.Value : p.StopLoss.Value - market;
                if (!MathEx.Positive(value) || !MathEx.Positive(dist)) return false;
                var record = _state.Trades.FirstOrDefault(t => t.PositionId == p.Id);
                double reserved = record != null && MathEx.Positive(record.InitialUnits) ? record.InitialRisk * p.VolumeInUnits / record.InitialUnits : 0;
                double fees = CommissionOneSide(c, p.VolumeInUnits, market);
                if (!MathEx.Finite(fees) || fees < 0) return false;
                double risk = Math.Max(reserved, p.VolumeInUnits * dist * value + fees);
                total += risk; if (candidate.Kind == c.Kind) sameClass += risk;
                double corr = PortfolioMath.SignedCorrelation(candidate.HigherClosed, c.HigherClosed, signal.Direction, p.TradeType == TradeType.Buy ? 1 : -1, out int count);
                // Unknown correlation cannot manufacture diversification. Reserve conservatively.
                if (!MathEx.Finite(corr) || corr >= .70) correlated += risk;
            }
            double allocation = eq * EntryRiskPercent / 100 * AssetProfile.For(candidate.Kind).RiskScale * V6RiskScale(candidate,signal);
            var ledger = ReadLedger();
            if (!ledger.Valid) { reason = "LEDGER_WAIT_FOR_RISK_BUDGET"; return false; }
            double lossHeadroom = Math.Min(Account.Equity - ledger.DayStart * (1 - DailyLossPercent / 100),
                Account.Equity - Math.Max(ledger.Peak, _state.EquityPeak) * (1 - MaxDrawdownPercent / 100));
            allocation = Math.Min(allocation, lossHeadroom - total);
            budget = Math.Min(allocation, Math.Min(eq * PortfolioRiskPercent / 100 - total,
                Math.Min(eq * ClassRiskPercent / 100 - sameClass, eq * CorrelationRiskPercent / 100 - correlated)));
            marginRoom = Math.Min(Account.FreeMargin * .90, eq * MaxMarginPercent / 100 - Account.Margin);
            reason = !MathEx.Finite(budget) || !MathEx.Finite(marginRoom) ? "NONFINITE_RISK_OR_MARGIN_BUDGET" :
                budget <= 0 ? "PORTFOLIO_OR_CORRELATION_RISK_CAP" : marginRoom <= 0 ? "MARGIN_RESERVE" : "CLEAR";
            return MathEx.Positive(budget) && MathEx.Positive(marginRoom);
        }
        private void Block(Context c, string reason, Candidate signal = null, Preflight check = null)
        {
            c.LastGate = reason;
            // Count a reason once per signal/bar transition, not once every timer tick.
            string key = c.LastScan.Ticks + "|" + reason;
            if (c.LastLoggedGate != key) { c.Blocks++; _blocks.TryGetValue(reason, out var count); _blocks[reason] = count + 1; }
            if (c.LastLoggedGate != key || Now - c.LastGateLog >= TimeSpan.FromMinutes(1))
            { Print("UAI BLOCK symbol={0} signalUtc={1:O} reason={2}", c.Symbol.Name, (c.LastScan + c.FastPeriod), reason); c.LastLoggedGate = key; c.LastGateLog = Now; }
            string evidenceKey = (signal?.Key(c.Symbol.Name) ?? c.LastScan.Ticks.ToString(CultureInfo.InvariantCulture)) + "|" + reason;
            if (c.EvidenceBlocks.Add(evidenceKey))
            {
                _evidence?.Write(signal == null ? "entry_blocked" : "preflight_rejected", Now,PlanEvidence(c, signal, check, reason));
                if(V7&&c.Kind==AssetKind.Crypto&&check?.Plan!=null)
                    Print("UAI V7_CRYPTO_COST symbol={0} gate={1} minUnits={2:R} minimumRisk={3:F2} riskBudget={4:F2} minimumMargin={5:F2} marginRoom={6:F2}",
                        c.Symbol.Name,reason,c.Symbol.VolumeInUnitsMin,check.Plan.MinimumVolumeRisk,check.Budget,check.Plan.MinimumVolumeMargin,check.MarginRoom);
            }
        }
        private double Rank(Context c, Candidate x)
        {
            var arm = _state.Arms.FirstOrDefault(a => a.Key == c.Kind + "|" + x.Strategy);
            double weight=AdaptiveRanking&&arm!=null?arm.Weight:1;
            if(V6Quality&&AdaptiveRanking)weight*=Math.Sqrt((SymbolPerformance(c)?.Weight??1)*(StrategyPerformance(c,x)?.Weight??1));
            return x.Score*weight;
        }
        private object PlanEvidence(Context c, Candidate signal, Preflight check, string reason, string token = "")
            => new { symbol = c.Symbol.Name, assetClass = c.Kind.ToString(), currency = Account.Asset.Name, reason, token,
                strategy = signal?.Strategy, signalKey = signal?.Key(c.Symbol.Name), signalUtc = signal?.SignalTime,
                direction = signal?.Direction, quality = signal?.Score, atr = signal?.Atr,
                signalStopDistance = signal?.StopDistance, signalTargetDistance = signal?.TargetDistance,
                signalMinutes = c.FastPeriod.TotalMinutes, higherMinutes = c.HigherPeriod.TotalMinutes,
                bid = check?.Bid, ask = check?.Ask, orderReferencePrice = check?.Price, marketRange = check?.Range,
                riskBudget = check?.Budget, marginRoom = check?.MarginRoom, carryReservePerUnit = check?.CarryPerUnit,
                moneyPerPriceUnit = check?.MoneyPerPriceUnit, priority = check?.Priority,
                minimumUnits = c.Symbol.VolumeInUnitsMin, maximumUnits = c.Symbol.VolumeInUnitsMax, stepUnits = c.Symbol.VolumeInUnitsStep,
                plan = check?.Plan, costBasis = "Current broker contract/conversion; commission, slippage and carry planning reserves; final costs observed at close" };
        private bool TryPlan(Context c, Candidate signal, out Preflight check, out string reason)
        {
            var s = c.Symbol; var side = signal.Direction > 0 ? TradeType.Buy : TradeType.Sell;
            check = new Preflight { Bid = s.Bid, Ask = s.Ask, Priority = double.NegativeInfinity };
            check.Price = signal.Direction > 0 ? check.Ask : check.Bid;
            reason = "INVALID_QUOTE_OR_SIGNAL";
            if (!MathEx.Positive(check.Bid) || !MathEx.Positive(check.Ask) || check.Ask < check.Bid ||
                !MathEx.Positive(signal.Atr) || !MathEx.Positive(signal.ReferencePrice)) return false;
            if (!StrategiesV3.SpreadAllows(c.Kind,signal,check.Ask-check.Bid)) { reason = "SPREAD_TO_VOLATILITY"; return false; }
            // Signal OHLC is bid based. Ask is used only for executable buy cost.
            if (Math.Abs(check.Bid - signal.ReferencePrice) > .25 * signal.Atr) { reason = "SIGNAL_PRICE_DRIFT"; return false; }
            if (!Exposure(c, signal, out check.Budget, out check.MarginRoom, out reason)) return false;
            check.Range = MathEx.Up(Math.Max(s.TickSize * 2, signal.Atr * SlippageAtrFraction), s.TickSize);
            check.CarryPerUnit = CarryPerUnit(c, signal.Direction, check.Price);
            var spec = Spec(c, check.Price); check.MoneyPerPriceUnit = spec.MoneyPerPriceUnit;
            double price = check.Price, worstFeePrice = price + Math.Max(signal.StopDistance, signal.TargetDistance);
            check.Plan = OrderPlanner.Plan(spec, signal, check.Bid, check.Ask, check.Budget, check.MarginRoom, MinNetTarget, MinNetRewardRisk,
                check.Range, check.CarryPerUnit,
                u => CommissionOneSide(c, u, price) + CommissionOneSide(c, u, worstFeePrice) + PnlConversionReserve(c, u, Math.Max(signal.StopDistance, signal.TargetDistance)),
                u => s.GetEstimatedMargin(side, u));
            reason = check.Plan.Reason;
            if (!check.Plan.Accepted) return false;
            double normalized = s.NormalizeVolumeInUnits(check.Plan.Units, RoundingMode.Down);
            if (!MathEx.Positive(normalized) || Math.Abs(normalized - check.Plan.Units) > Math.Max(1e-8, s.VolumeInUnitsStep * 1e-6))
            { reason = "BROKER_VOLUME_GRID_MISMATCH"; return false; }
            check.Priority = OpportunityRanking.Priority(check.Plan, Rank(c, signal), check.Budget, check.MarginRoom);
            if (!MathEx.Positive(check.Priority)) { reason = "NONFINITE_PLAN_PRIORITY"; return false; }
            reason = "READY"; return true;
        }
        private void Enter(Context c, Candidate signal, Preflight ranked)
        {
            OrderIntent intent = null; bool submitted = false; Preflight check = ranked;
            try
            {
                var ledger = ReadLedger(); string gate = EntryGate(c, signal, ledger);
                if (gate != "CLEAR") { Block(c, gate, signal, check); return; }
                var s = c.Symbol; var side = signal.Direction > 0 ? TradeType.Buy : TradeType.Sell;
                // Ranking is advisory. Rebuild every monetary plan after earlier
                // entries may have consumed budget or changed FX/cost metadata.
                if (!TryPlan(c, signal, out check, out gate)) { Block(c, gate, signal, check); return; }
                ledger = ReadLedger(); gate = EntryGate(c, signal, ledger);
                if (gate != "CLEAR") { Block(c, "FINAL_" + gate, signal, check); return; }
                if (!_execution.TryBegin(Account.IsLive, Now, s.Name, signal.Key(s.Name), ledger.DayEntries, ledger.WeekEntries, MaxDaily, MaxWeekly, out intent, out gate))
                { Block(c, gate, signal, check); return; }
                if (!Save()) { _execution.AbortBeforeSend(intent.Token, Now); Block(c, "PRE_SEND_PERSISTENCE_WAIT", signal, check); return; }
                // The durable journal write can take time. Re-evaluate quote,
                // fees, conversion, minimum units and margin after that write.
                gate = EntryGate(c, signal, ReadLedger(), intent);
                if (gate != "CLEAR" || !TryPlan(c, signal, out check, out gate))
                { _execution.AbortBeforeSend(intent.Token, Now); Save(); Block(c, "FINAL_" + gate, signal, check); return; }
                var plan = check.Plan; double price = check.Price, range = check.Range, finalRoom = check.MarginRoom;
                double lastBid = s.Bid, lastAsk = s.Ask, lastMargin = s.GetEstimatedMargin(side, plan.Units);
                if (!MathEx.Positive(lastBid) || !MathEx.Positive(lastAsk) || lastAsk < lastBid || !MathEx.Finite(lastMargin) || lastMargin < 0 ||
                    lastMargin > finalRoom + 1e-8 || Math.Abs(lastBid - check.Bid) > range || Math.Abs(lastAsk - check.Ask) > range ||
                    !StrategiesV3.SpreadAllows(c.Kind,signal,lastAsk-lastBid) || Math.Abs(lastBid - signal.ReferencePrice) > .25 * signal.Atr)
                { _execution.AbortBeforeSend(intent.Token, Now); Save(); Block(c, "FINAL_QUOTE_RISK_OR_MARGIN_CHANGED", signal, check); return; }
                plan.Margin = lastMargin;
                // Every path reaches this immutable demo/identity boundary immediately before the ONLY order call.
                if (Account.IsLive || Identity() != _identity || !EnableOrders) { _execution.AbortBeforeSend(intent.Token, Now); Save(); Block(c, "FINAL_DEMO_IDENTITY_BLOCK", signal, check); return; }
                _sending = true; c.Attempts++; _attempts++;
                Print("UAI ORDER_ATTEMPT token={0} symbol={1} strategy={2} side={3} units={4:R} stopPips={5:R} targetPips={6:R} estimatedRisk={7:F4} estimatedNetTarget={8:F4} margin={9:F4}",
                    intent.Token, s.Name, signal.Strategy, side, plan.Units, plan.StopDistance / s.PipSize, plan.TargetDistance / s.PipSize, plan.Risk, plan.ExpectedNetTarget, plan.Margin);
                DateTime attemptUtc = Now; submitted = true;
                TradeResult result;
                // Do not put file I/O between the final market validation and
                // the broker call. Even an exception receives an attempt row.
                try { result = ExecuteMarketRangeOrder(side, s.Name, plan.Units, range / s.PipSize, price, Label,
                    plan.StopDistance / s.PipSize, plan.TargetDistance / s.PipSize, intent.Token + "|" + signal.Strategy + "|" + signal.SignalTime.Ticks); }
                finally { _evidence?.Write("order_attempt", attemptUtc, PlanEvidence(c, signal, check, "BROKER_API_INVOKED", intent.Token)); }
                if (result == null || !result.IsSuccessful || result.Position == null)
                {
                    string error = result?.Error?.ToString() ?? "MISSING_ACKNOWLEDGEMENT";
                    bool definitive = result != null && !result.IsSuccessful && result.Position == null && result.PendingOrder == null && ExecutionCoordinator.KnownNoFillError(error);
                    _execution.MarkRejected(intent.Token, error, definitive, Now); c.Rejects++; Save();
                    Print("UAI ORDER_REJECT token={0} symbol={1} error={2} definitiveNoFill={3} action={4}", intent.Token, s.Name, error, definitive, definitive ? "SYMBOL_BACKOFF" : "RECONCILE_RECEIPT_NO_DUPLICATE_RETRY");
                    _evidence?.Write("order_rejected", Now, new { token = intent.Token, symbol = s.Name, error,
                        definitiveNoFill = definitive, executionStatus = intent.Status.ToString(),
                        context = PlanEvidence(c, signal, check, error, intent.Token) });
                    return;
                }
                var p = result.Position; _execution.MarkFilled(intent.Token, p.Id, Now);
                c.Fills++; _fills++;
                _state.Trades.Add(new TradeRecord { PositionId = p.Id, Token = intent.Token, Symbol = p.SymbolName, Strategy = signal.Strategy, Kind = c.Kind.ToString(),
                    InitialRisk = plan.Risk, InitialUnits = plan.Units, StopLoss = p.StopLoss ?? 0, TakeProfit = p.TakeProfit ?? 0, EntryUtc = MathEx.Utc(p.EntryTime) });
                bool matches = MathEx.Finite(p.Margin) && p.Margin >= 0 && p.Margin <= finalRoom + .01 && p.Label == Label && p.SymbolName == s.Name && p.TradeType == side && Math.Abs(p.VolumeInUnits - plan.Units) <= s.VolumeInUnitsStep * 1e-6 &&
                    ProtectionValid(p) && (p.TradeType == TradeType.Buy ? p.EntryPrice - price : price - p.EntryPrice) <= range + s.TickSize * 2 &&
                    Math.Abs(Math.Abs(p.EntryPrice - p.StopLoss.Value) - plan.StopDistance) <= s.TickSize * 2 &&
                    Math.Abs(Math.Abs(p.TakeProfit.Value - p.EntryPrice) - plan.TargetDistance) <= s.TickSize * 2;
                Print("UAI FILLED position={0} token={1} symbol={2} units={3:R} entry={4:R} sl={5} tp={6} brokerMargin={7:F4} protectionVerified={8}",
                    p.Id, intent.Token, p.SymbolName, p.VolumeInUnits, p.EntryPrice, p.StopLoss, p.TakeProfit, p.Margin, matches);
                _evidence?.Write("order_filled", Now, new { positionId = p.Id, token = intent.Token, symbol = p.SymbolName,
                    strategy = signal.Strategy, side = p.TradeType.ToString(), units = p.VolumeInUnits, entryUtc = MathEx.Utc(p.EntryTime),
                    entryPrice = p.EntryPrice, stopLoss = p.StopLoss, takeProfit = p.TakeProfit, brokerMargin = p.Margin,
                    adverseSlippagePrice = signal.Direction * (p.EntryPrice - price), protectionVerified = matches,
                    context = PlanEvidence(c, signal, check, "BROKER_ACKNOWLEDGED", intent.Token) });
                if (!matches) { _state.EmergencyReason = "BROKER_FILL_PROTECTION_MISMATCH"; EmergencyClose(p, _state.EmergencyReason); }
                Save();
            }
            catch (Exception ex)
            {
                if (intent != null)
                { if (submitted) _execution.MarkRejected(intent.Token, "EXCEPTION_" + ex.GetType().Name, false, Now); else _execution.AbortBeforeSend(intent.Token, Now); Save(); }
                string reason = (submitted ? "ORDER_ACKNOWLEDGEMENT_UNKNOWN_" : "TRANSIENT_PREFLIGHT_") + ex.GetType().Name;
                Block(c, reason, signal, check);
                _evidence?.Write(submitted ? "order_acknowledgement_unknown" : "preflight_exception", Now,
                    PlanEvidence(c, signal, check, reason, intent?.Token ?? ""));
            }
            finally { _sending = false; }
        }
        private bool ProtectionValid(Position p)
            => MathEx.Positive(p.EntryPrice) && MathEx.Positive(p.VolumeInUnits) && p.StopLoss.HasValue && p.TakeProfit.HasValue &&
                MathEx.Positive(p.StopLoss.Value) && MathEx.Positive(p.TakeProfit.Value) &&
                (p.TradeType == TradeType.Buy ? p.StopLoss.Value < p.TakeProfit.Value && p.TakeProfit.Value > p.EntryPrice : p.StopLoss.Value > p.TakeProfit.Value && p.TakeProfit.Value < p.EntryPrice);
        private void EmergencyClose(Position p, string reason)
        {
            if (Account.IsLive || Identity() != _identity || p.Label != Label) return;
            if (_closeRetry.TryGetValue(p.Id, out var until) && Now < until) return;
            _closeRetry[p.Id] = Now.AddSeconds(10);
            try
            {
                var result = ClosePosition(p); Print("UAI EMERGENCY_CLOSE position={0} reason={1} successful={2} error={3}", p.Id, reason, result.IsSuccessful, result.Error);
                _evidence?.Write("emergency_close_attempt", Now, new { positionId = p.Id, symbol = p.SymbolName, token = Token(p.Comment),
                    reason, successful = result.IsSuccessful, error = result.Error?.ToString() });
            }
            catch (Exception ex) { Print("UAI EMERGENCY_CLOSE_WAIT position={0} reason={1} error={2}", p.Id, reason, ex.GetType().Name); }
        }
        // Only existing robot-owned positions may be modified or closed by this path.
        // Broker NetProfit is observed; reserve an additional close fee and two
        // ticks conservatively because the broker may not yet include exit costs.
        private void ManageProfitLock(Position p)
        {
            if(Account.IsLive||Identity()!=_identity||p.Label!=Label||!ProtectionValid(p)||
                !_contexts.TryGetValue(p.SymbolName,out var c))return;
            var record=_state.Trades.FirstOrDefault(x=>x.PositionId==p.Id);
            if(record==null)return;
            var s=c.Symbol;
            double net=p.NetProfit, units=p.VolumeInUnits;
            if(!MathEx.Finite(net)||!MathEx.Positive(units))return;
            // Reset observation only when the volume changes (partial close);
            // never loosen the broker SL or infer unobserved peaks.
            if(!record.ProfitObserved||Math.Abs(record.ProfitObservedUnits-units)>Math.Max(1e-8,s.VolumeInUnitsStep*1e-6))
            {
                record.ProfitObserved=true;record.ProfitObservedUnits=units;
                record.PeakObservedNet=record.WorstObservedNet=net;
                record.PeakAdjustedNet=0;record.ProfitLockFloor=0;
            }
            else
            {
                record.PeakObservedNet=Math.Max(record.PeakObservedNet,net);
                record.WorstObservedNet=Math.Min(record.WorstObservedNet,net);
            }
            if(!EnableProfitLock||!s.MarketHours.IsOpened()||
                c.LastQuote==DateTime.MinValue||Now<c.LastQuote||(Now-c.LastQuote).TotalSeconds>15)return;
            double bid=s.Bid,ask=s.Ask;
            if(!MathEx.Positive(bid)||!MathEx.Positive(ask)||ask<bid)return;
            int direction=p.TradeType==TradeType.Buy?1:-1;
            double market=direction>0?bid:ask;
            double value=PriceValue(c)*units, tick=s.TickSize;
            if(!MathEx.Positive(value)||!MathEx.Positive(tick))return;
            double closeFee=CommissionOneSide(c,units,market);
            double conversionFee=PnlConversionReserve(c,units,Math.Abs(market-p.EntryPrice));
            if(!MathEx.Finite(closeFee)||closeFee<0||!MathEx.Finite(conversionFee)||conversionFee<0)return;
            double adjusted=net-closeFee-conversionFee-2*tick*value;
            if(!MathEx.Finite(adjusted))return;
            record.PeakAdjustedNet=Math.Max(record.PeakAdjustedNet,adjusted);
            // Recovered risk is approximate, so use only the cash trigger when
            // the original unmodified SL/entry budget is not available.
            double risk=record.ApproximateRisk||!MathEx.Positive(record.InitialUnits)?0:
                Math.Max(0,record.InitialRisk*units/record.InitialUnits);
            double activate=ProfitLockPolicy.Activation(risk,ProfitLockMinNet,ProfitLockRiskFraction);
            if(!MathEx.Positive(activate))return;
            if(record.PeakAdjustedNet>=activate)
            {
                double proposed=ProfitLockPolicy.Floor(record.PeakAdjustedNet,ProfitLockRetainPercent/100);
                if(!MathEx.Positive(proposed))return;
                record.ProfitLockFloor=Math.Max(record.ProfitLockFloor,proposed);
            }
            if(!MathEx.Positive(record.ProfitLockFloor))return;
            if(_profitRetry.TryGetValue(p.Id,out var retry)&&Now<retry)return;
            double floor=record.ProfitLockFloor;
            if(adjusted<=floor&&ProfitLockFallbackClose)
            {
                // A gap, broker minimum or failed modification can overrun
                // the desired floor. Close only the same existing position,
                // never open an opposite order or latch an account emergency.
                if(!Positions.Any(x=>x.Id==p.Id&&x.Label==Label)||Account.IsLive||Identity()!=_identity)return;
                _profitRetry[p.Id]=Now.AddSeconds(10);
                try
                {
                    var result=ClosePosition(p);
                    Print("UAI PROFIT_LOCK_EXIT position={0} peakNet={1:F4} requestedFloor={2:F4} adjustedNet={3:F4} successful={4} error={5}",
                        p.Id,record.PeakObservedNet,floor,adjusted,result!=null&&result.IsSuccessful,result?.Error);
                    _evidence?.Write("profit_lock_exit_attempt",Now,new{positionId=p.Id,symbol=p.SymbolName,
                        peakObservedNet=record.PeakObservedNet,requestedFloor=floor,adjustedNet=adjusted,observedNet=net,
                        successful=result!=null&&result.IsSuccessful,error=result?.Error?.ToString()});
                }
                catch(Exception ex){Print("UAI PROFIT_LOCK_EXIT_WAIT position={0} type={1}",p.Id,ex.GetType().Name);}
                return;
            }
            double minDistance=MinDistance(s,s.MinStopLossDistance,market);
            double oldStop=p.StopLoss.Value,target=p.TakeProfit.Value;
            if(!ProfitLockPolicy.TryStop(direction,market,adjusted,floor,value,tick,minDistance,oldStop,target,out var newStop,out var estimate))return;
            // Avoid sub-ten-cent updates while already on the profitable side.
            if(direction*(oldStop-p.EntryPrice)>0&&direction*(newStop-oldStop)*value<.10)return;
            if(!Positions.Any(x=>x.Id==p.Id&&x.Label==Label)||Account.IsLive||Identity()!=_identity)return;
            _profitRetry[p.Id]=Now.AddSeconds(2);
            try
            {
                var result=ModifyPosition(p,newStop,target,ProtectionType.Absolute);
                bool accepted=result!=null&&result.IsSuccessful&&result.Position!=null&&
                    result.Position.Id==p.Id&&result.Position.StopLoss.HasValue&&result.Position.TakeProfit.HasValue&&
                    direction*(result.Position.StopLoss.Value-oldStop)>=0&&
                    direction*(result.Position.StopLoss.Value-newStop)>=-tick*.5&&
                    Math.Abs(result.Position.TakeProfit.Value-target)<=tick*.5;
                Print("UAI PROFIT_LOCK_STOP position={0} observedNet={1:F4} peakNet={2:F4} requestedFloor={3:F4} estimatedStopNet={4:F4} oldSL={5:R} requestedSL={6:R} confirmed={7} error={8}",
                    p.Id,net,record.PeakObservedNet,floor,estimate,oldStop,newStop,accepted,result?.Error);
                _evidence?.Write("profit_lock_stop_attempt",Now,new{positionId=p.Id,symbol=p.SymbolName,observedNet=net,
                    peakObservedNet=record.PeakObservedNet,peakAdjustedNet=record.PeakAdjustedNet,requestedFloor=floor,
                    estimatedStopNet=estimate,oldStop,requestedStop=newStop,takeProfit=target,confirmed=accepted,error=result?.Error?.ToString()});
                // A confirmed broker SL survives client shutdown; local state
                // additionally preserves the observed peak where storage exists.
                Save();
            }
            catch(Exception ex){Print("UAI PROFIT_LOCK_STOP_WAIT position={0} type={1}",p.Id,ex.GetType().Name);}
        }
        private void ManageThesisRisk(Position p)
        {
            if(!V7||!EnableThesisStop||Account.IsLive||Identity()!=_identity||p.Label!=Label||
                !Positions.Any(x=>x.Id==p.Id)||!ProtectionValid(p)||!_contexts.TryGetValue(p.SymbolName,out var c))return;
            var record=_state.Trades.FirstOrDefault(x=>x.PositionId==p.Id);
            if(record==null||record.ApproximateRisk||!MathEx.Positive(record.InitialRisk)||!MathEx.Positive(record.InitialUnits)||
                !MathEx.Finite(p.NetProfit)||p.NetProfit>=-.35*record.InitialRisk*p.VolumeInUnits/record.InitialUnits)return;
            if(_profitRetry.TryGetValue(p.Id,out var until)&&Now<until)return;
            var s=c.Symbol;
            if(!s.MarketHours.IsOpened()||c.LastQuote==DateTime.MinValue||Now<c.LastQuote||(Now-c.LastQuote).TotalSeconds>15||
                !MathEx.Positive(s.Bid)||!MathEx.Positive(s.Ask)||s.Ask<s.Bid)return;
            int direction=p.TradeType==TradeType.Buy?1:-1;
            double market=direction>0?s.Bid:s.Ask,oldStop=p.StopLoss.Value,target=p.TakeProfit.Value;
            if(!ThesisRiskPolicy.Adverse(c.FastClosed,MathEx.Utc(p.EntryTime),Now,c.FastPeriod,direction,out var atr))return;
            var stamp=c.FastClosed.Last().Time;
            if(stamp<=record.LastThesisStopBarUtc||direction*(oldStop-p.EntryPrice)>=0)return;
            if(!ThesisRiskPolicy.TryTighten(direction,market,oldStop,target,atr,MinDistance(s,s.MinStopLossDistance,market),s.TickSize,out var stop))return;
            _profitRetry[p.Id]=Now.AddSeconds(10);
            try
            {
                var result=ModifyPosition(p,stop,target,ProtectionType.Absolute);
                bool accepted=result!=null&&result.IsSuccessful&&result.Position!=null&&result.Position.Id==p.Id&&
                    result.Position.StopLoss.HasValue&&result.Position.TakeProfit.HasValue&&
                    direction*(result.Position.StopLoss.Value-oldStop)>=0&&direction*(result.Position.StopLoss.Value-stop)>=-s.TickSize*.5&&
                    Math.Abs(result.Position.TakeProfit.Value-target)<=s.TickSize*.5;
                if(accepted)record.LastThesisStopBarUtc=stamp;
                Print("UAI V7_THESIS_STOP position={0} symbol={1} net={2:F2} initialSL={3:R} tightenedSL={4:R} confirmed={5} error={6}",
                    p.Id,p.SymbolName,p.NetProfit,oldStop,stop,accepted,result?.Error);
                _evidence?.Write("thesis_stop_attempt",Now,new{positionId=p.Id,symbol=p.SymbolName,observedNet=p.NetProfit,oldStop,requestedStop=stop,
                    takeProfit=target,signalBarUtc=stamp,confirmed=accepted,error=result?.Error?.ToString()});
                Save();
            }
            catch(Exception ex){Print("UAI V7_THESIS_STOP_RETRY position={0} type={1}",p.Id,ex.GetType().Name);}
        }
        private void ManageProtection()
        {
            // V4 tightens broker SL and may close on an observed profit-floor breach.
            // No time-based/session-based liquidation, no widening of an accepted stop.
            double emergencyLevel = Math.Max(125, Account.StopOutLevel + 25);
            bool marginEmergency = Account.Margin > 0 && Account.MarginLevel.HasValue && MathEx.Finite(emergencyLevel) && Account.MarginLevel.Value < emergencyLevel;
            if (marginEmergency) _state.EmergencyReason = "MARGIN_LEVEL_NEAR_BROKER_STOPOUT";
            foreach (var p in Positions.Where(x => x.Label == Label).ToArray())
            {
                if (!ProtectionValid(p)) { _state.EmergencyReason = "MISSING_OR_INVALID_BROKER_PROTECTION"; EmergencyClose(p, _state.EmergencyReason); }
                else if (marginEmergency) EmergencyClose(p, _state.EmergencyReason);
                else try { ManageProfitLock(p); ManageThesisRisk(p); } catch(Exception ex) { Print("UAI PROTECTION_RETRY position={0} type={1}",p.Id,ex.GetType().Name); }
            }
        }
        protected override void OnTimer()
        {
            if (!_running || _sending) return;
            if (Account.IsLive || Identity() != _identity) { Print("UAI ACCOUNT_CHANGED_OR_LIVE_BLOCKED"); Stop(); return; }
            try
            {
                ManageProtection(); var ledger = ReadLedger(); RecoverTrades(); LearnClosed(ledger);
                if (Now - _lastDiscovery >= TimeSpan.FromMinutes(5) && _pendingUniverse.Count==0) BuildUniverse();
                if(V3&&_pendingUniverse.Count>0&&Now-_lastUniverseBatch>=TimeSpan.FromSeconds(10))LoadUniverseBatch();
                foreach (var c in _contexts.Values) Scan(c);
                var queue = new List<(Context Context, Candidate Signal, Preflight Check)>();
                string global = GlobalGate(ledger);
                foreach (var c in _contexts.Values)
                {
                    if (global != "CLEAR") { if (c.Candidates.Count > 0) Block(c, global); continue; }
                    var eligible = c.Candidates.Where(x => Now >= x.SignalTime && Now - x.SignalTime <= TimeSpan.FromSeconds(120) &&
                        !_excluded.Contains(x.Strategy) && (x.Strategy != "SCALP" || EnableScalping));
                    foreach (var signal in eligible.OrderByDescending(x => Rank(c, x)).ThenBy(x => x.Strategy, StringComparer.Ordinal))
                    {
                        var arm = _state.Arms.FirstOrDefault(a => a.Key == c.Kind + "|" + signal.Strategy);
                        if (AdaptiveRanking && arm != null && arm.Weak) { Block(c, "NEGATIVE_ARM_EVIDENCE", signal); continue; }
                        string gate = EntryGate(c, signal, ledger);
                        if (gate != "CLEAR") { Block(c, gate, signal); continue; }
                        try
                        {
                            if (!TryPlan(c, signal, out var check, out gate)) { Block(c, gate, signal, check); continue; }
                            queue.Add((c, signal, check));
                        }
                        catch (Exception ex) { Block(c, "TRANSIENT_PREFLIGHT_" + ex.GetType().Name, signal); }
                    }
                }
                // Unaffordable high scores never enter the order queue. All
                // candidates are costed after their volatility-based thesis.
                var ranked=queue.OrderByDescending(x => x.Check.Priority).ThenBy(x => x.Check.Plan.Margin)
                    .ThenBy(x => x.Context.Symbol.Name, StringComparer.Ordinal).ThenBy(x => x.Signal.Strategy, StringComparer.Ordinal).ToList();
                if(V7&&CryptoFairPriority&&!Positions.Any(p=>_contexts.TryGetValue(p.SymbolName,out var context)&&context.Kind==AssetKind.Crypto))
                {
                    int first=ranked.FindIndex(x=>x.Context.Kind==AssetKind.Crypto);
                    if(first>0)
                    {
                        var qualified=ranked[first];ranked.RemoveAt(first);ranked.Insert(0,qualified);
                        Print("UAI V7_CRYPTO_PRIORITY symbol={0}; fully costed qualified opportunity, all final gates still apply",qualified.Context.Symbol.Name);
                    }
                }
                foreach(var entry in ranked)Enter(entry.Context,entry.Signal,entry.Check);
                if (Now - _lastSaved >= TimeSpan.FromSeconds(30)) Save();
                if (Now - _lastReport >= TimeSpan.FromSeconds(StatusSeconds)) Report(ReadLedger());
            }
            catch (Exception ex) { Print("UAI TIMER_RETRY type={0}; broker protections retained", ex.GetType().Name); }
        }
        private void ReportCurrencyAndQuality(LedgerSnapshot ledger)
        {
            if(CurrencyCoverage)
            {
                foreach(var kind in new[]{AssetKind.Forex,AssetKind.Crypto})
                {
                    var listed=_currencyCatalog.Where(x=>x.Value.Kind==kind).ToArray();
                    var loaded=listed.Where(x=>x.Value.Reason=="LOADED"&&_contexts.ContainsKey(x.Key)).Select(x=>_contexts[x.Key]).ToArray();
                    Print("UAI V6_CURRENCY class={0} catalog={1} loaded={2} unavailable={3} marketOpen={4} signals={5} attempts={6} fills={7}",
                        kind,listed.Length,loaded.Length,listed.Count(x=>x.Value.Reason!="LOADED"&&x.Value.Reason!="PENDING_DATA"),
                        loaded.Count(c=>c.Symbol.MarketHours.IsOpened()),loaded.Sum(c=>c.Signals),loaded.Sum(c=>c.Attempts),loaded.Sum(c=>c.Fills));
                }
                if(Now-_lastCurrencyReport>=TimeSpan.FromMinutes(5))
                {
                    _lastCurrencyReport=Now;
                    foreach(var row in _currencyCatalog.OrderBy(x=>x.Key,StringComparer.OrdinalIgnoreCase))
                    {
                        _contexts.TryGetValue(row.Key,out var c);
                        Print("UAI CURRENCY_STATUS symbol={0} class={1} coverage={2} marketOpen={3} scan={4} gate={5} signals={6} attempts={7} fills={8}",
                            row.Key,row.Value.Kind,row.Value.Reason,c?.Symbol.MarketHours.IsOpened()??false,
                            c?.ScanReason??"NO_CONTEXT",c?.LastGate??"NO_CONTEXT",c?.Signals??0,c?.Attempts??0,c?.Fills??0);
                    }
                }
            }
            if(V6Quality&&ledger.Valid)
            {
                var today=_recentClosedPositions.Where(x=>x.CloseUtc.Date==Now.Date).ToArray();
                foreach(var group in today.GroupBy(x=>x.Kind))
                    ReportNetQuality(group.Key.ToString(),group);
                ReportNetQuality("ALL",today);
            }
        }
        private void ReportNetQuality(string scope,IEnumerable<RecentClosedPosition> values)
        {
            var rows=values.ToArray();int win=rows.Count(x=>x.Net>0),loss=rows.Count(x=>x.Net<0);
            double gain=rows.Where(x=>x.Net>0).Sum(x=>x.Net),cost=-rows.Where(x=>x.Net<0).Sum(x=>x.Net);
            Print("UAI V6_NET utcDay={0:yyyy-MM-dd} scope={1} completed={2} wins={3} losses={4} flat={5} winPct={6:F2} net={7:F2} avgWin={8:F2} avgLoss={9:F2} profitFactor={10} researchTargetWinPct=80",
                Now,scope,rows.Length,win,loss,rows.Length-win-loss,rows.Length>0?100.0*win/rows.Length:0,gain-cost,
                win>0?gain/win:0,loss>0?cost/loss:0,cost>0?(gain/cost).ToString("F2",CultureInfo.InvariantCulture):"NA");
        }
        private void Report(LedgerSnapshot ledger)
        {
            _lastReport = Now; string gate = GlobalGate(ledger);
            if (gate != _lastGlobal) { Print("UAI GLOBAL_GATE from={0} to={1}", _lastGlobal, gate); _lastGlobal = gate; }
            Print("UAI STATUS utc={0:O} state={1} ledger={2} balance={3:F2} equity={4:F2} peak={5:F2} open={6}/{7} daily={8}/{9} weekly={10}/{11} signals={12} attempts={13} fills={14} unresolved={15} news={16}",
                Now, gate, ledger.Reason, Account.Balance, Account.Equity, _state.EquityPeak, Positions.Count, MaxPositions, ledger.DayEntries, MaxDaily,
                ledger.WeekEntries, MaxWeekly, _signals, _attempts, _fills, _execution.UnresolvedCount, NewsStatus());
            if(!ledger.Valid&&_state.Execution.PendingCloses.Count>0)
                Print("UAI CLOSE_PENDING count={0} details={1}",_state.Execution.PendingCloses.Count,string.Join(",",_state.Execution.PendingCloses.Take(8).Select(x=>x.PositionId+":"+x.ExpectedDealId+":"+x.PreviouslyKnownDealIds.Count)));
            if(V3)
            {
                Print("UAI COVERAGE cryptoLoaded={0}/{1} forexLoaded={2}/{3} contexts={4} pending={5} unknown={6}",
                    _contexts.Values.Count(c=>c.Kind==AssetKind.Crypto),_catalogCrypto,_contexts.Values.Count(c=>c.Kind==AssetKind.Forex),_catalogForex,_contexts.Count,_pendingUniverse.Count,_catalogUnknown);
                Print("UAI SCAN_FUNNEL {0}",string.Join(",",_contexts.Values.GroupBy(c=>c.Kind+":"+c.ScanReason).OrderByDescending(g=>g.Count()).Select(g=>g.Key+"="+g.Count())));
                if(ledger.Valid&&Account.Asset.Name=="USD")
                {
                    double net=History.Where(h=>h.Label==Label&&MathEx.Utc(h.ClosingTime).Date==Now.Date).Sum(h=>h.NetProfit);
                    Print("UAI DAILY_GOAL utcDay={0:yyyy-MM-dd} goalUSD={1:F2} realizedBotNetUSD={2:F2} remainingUSD={3:F2} reportOnly=True",
                        Now,DailyGoalUsd,net,Math.Max(0,DailyGoalUsd-net));
                }
            }
            ReportCurrencyAndQuality(ledger);
            if(V7)
            {
                var crypto=_contexts.Values.Where(x=>x.Kind==AssetKind.Crypto).ToArray();
                Print("UAI V7_CRYPTO_FUNNEL global={0} loaded={1} openMarkets={2} freshQuotes={3} freshCandidates={4} attempts={5} fills={6} scans={7} gates={8}",
                    gate,crypto.Length,crypto.Count(c=>c.Symbol.MarketHours.IsOpened()),crypto.Count(c=>c.LastQuote!=DateTime.MinValue&&Now>=c.LastQuote&&(Now-c.LastQuote).TotalSeconds<=15),
                    crypto.Sum(c=>c.Candidates.Count(x=>Now>=x.SignalTime&&Now-x.SignalTime<=TimeSpan.FromSeconds(120))),crypto.Sum(c=>c.Attempts),crypto.Sum(c=>c.Fills),
                    string.Join(",",crypto.GroupBy(c=>c.ScanReason).Select(g=>g.Key+":"+g.Count())),string.Join(",",crypto.GroupBy(c=>c.LastGate).Select(g=>g.Key+":"+g.Count())));
            }
            var statusRows=V3?_contexts.Values.OrderByDescending(c=>c.Attempts>0||c.Signals>0).ThenBy(c=>c.Symbol.Name,StringComparer.Ordinal).Take(24):_contexts.Values.AsEnumerable();
            foreach (var c in statusRows)
                Print("UAI SYMBOL_STATUS symbol={0} class={1} marketOpen={2} closedBars={3}/{4} scan={5} signals={6} attempts={7} fills={8} lastGate={9}",
                    c.Symbol.Name, c.Kind, c.Symbol.MarketHours.IsOpened(), c.FastClosed.Count, c.HigherClosed.Count, c.ScanReason, c.Signals, c.Attempts, c.Fills, c.LastGate);
            Print("UAI BLOCK_FUNNEL {0}", string.Join(",", _blocks.OrderByDescending(x => x.Value).Take(20).Select(x => x.Key + ":" + x.Value)));
        }
        protected override void OnStop()
        {
            if (!_running) return; _running = false; Timer.Stop();
            foreach (var c in _contexts.Values) c.Symbol.Tick -= OnQuote;
            Positions.Closed -= OnPositionClosed; Save();
            _evidence?.Write("session_stop", Now, new { attempts = _attempts, fills = _fills,
                openBotPositions = Positions.Count(x => x.Label == Label), normalExitPolicy = "Broker SL/TP; optional V4 trailing net profit floor fallback; no timed liquidation" });
            Print("UAI STOP: existing broker SL/TP remain. No time-based liquidation performed. attempts={0} fills={1}", _attempts, _fills);
        }
    }
}
