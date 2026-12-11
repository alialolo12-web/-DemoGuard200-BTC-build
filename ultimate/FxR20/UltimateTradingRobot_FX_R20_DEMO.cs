using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using cAlgo.API;
using cAlgo.API.Indicators;
using cAlgo.API.Internals;
namespace cAlgo.Robots
{
    // Separate research pilot. Never execute on a real account. FX only; new frozen research hypothesis, not a profitable release.
    [Robot(TimeZone=TimeZones.UTC,AccessRights=AccessRights.None)]
    public class UltimateTradingRobot_FX_R20_DEMO : Robot
    {
        private const string Label="ULTIMATE_FX_R13_DEMO";
        private sealed class Ctx
        {
            public Symbol S;public Bars M5,M15,H1;public FxSetupPlan Plan;public bool BuyMatch,SellMatch;public DateTime PaperClosedUtc=DateTime.MinValue;public ExponentialMovingAverage Fast,Slow,TrendFast,TrendSlow;
            public AverageTrueRange Atr;public FeedGuard FxFeed=new FeedGuard();
            public DateTime Decision=DateTime.MinValue;public double LastClose=-100;public long Ticks,Signals,Fills,Attempts,Skips;
            public string LastDecision="NO_SIGNAL_YET",Arm="NO_SIGNAL",ScanReason="NOT_SCANNED";
            public DateTime LastScanLog=DateTime.MinValue;public long Evaluated,ContinuationSignals;public double SignalClose,RangeEdge,LastNet;public int LossStreak;public long PullbackSignals,RangeSignals;
            public FxRejectGate RejectGate=new FxRejectGate();
            public DateTime LastEntryUtc=DateTime.MinValue,LastClosedUtc=DateTime.MinValue;
            public long ReclaimSignals,BreakoutSignals;
        }
        private sealed class Paper
        {
            public int Direction;public double Entry,SL,TP,Stop;public DateTime Time;public string Arm;
        }
        private readonly Dictionary<string,Paper> _paper=new Dictionary<string,Paper>();
        private long _paperClosed,_paperWins;private double _paperNetR;
        private readonly Dictionary<string,long> _skipReasons=new Dictionary<string,long>(),_scanReasons=new Dictionary<string,long>(),_paperReasons=new Dictionary<string,long>();
        private static void Count(Dictionary<string,long> map,string reason){map.TryGetValue(reason,out var n);if(n<long.MaxValue)map[reason]=n+1;}
        private static string ReasonSummary(Dictionary<string,long> map)=>string.Join(",",map.OrderByDescending(x=>x.Value).ThenBy(x=>x.Key).Take(8).Select(x=>x.Key+":"+x.Value));
        private sealed class Reservation
        {
            public string Symbol;public bool Buy;public double Units,Risk,Range;
            public double? SL,TP;public string Arm;public double BestNet,WorstNet;
        }
        private readonly Dictionary<int,Reservation> _reserved=new Dictionary<int,Reservation>();
        private readonly Dictionary<string,Ctx> _ctx=new Dictionary<string,Ctx>();
        private readonly HashSet<int> _exit=new HashSet<int>();
        private readonly Dictionary<int,string> _exitReason=new Dictionary<int,string>();
        private readonly Dictionary<string,double[]> _sessionStats=new Dictionary<string,double[]>();
        private void RequestExit(int id,string reason){_exit.Add(id);if(!_exitReason.ContainsKey(id))_exitReason[id]=reason;}
        private readonly Stopwatch _clock=Stopwatch.StartNew();
        private bool _ready,_hard,_sending,_hardReported,_reviewRequired,_accountEmergency;
        private string _hardReason="NONE";
        private double _lastCompact=-100;
        private long _blockedSignals;
        private void LatchHard(string reason)
        {
            if(!_hard){_hard=true;_hardReason=reason;Print("FX_R20_HARD_CAUSE reason={0} utc={1:yyyy-MM-ddTHH:mm:ss}Z",reason,Server.Time);}
        }
        private DateTime _paused=DateTime.MinValue;
        private string _pauseReason="NONE";
        private double _lastReport=-100,_openingBalance;
        private string _baselineSignature=null;
        private CalendarGate _calendar,_compiled;
        [Parameter("Enable diagnostic DEMO orders",DefaultValue=false)]
        public bool EnableOrders {get;set;}
        [Parameter("DEMO execution test mode",DefaultValue=true)]
        public bool ExecutionTest {get;set;}
        [Parameter("Allow unvalidated DEMO experiment",DefaultValue=false)]
        public bool ExperimentalOrders {get;set;}
        [Parameter("Observe paper test (no broker order)",DefaultValue=true)]
        public bool PaperTest {get;set;}
        [Parameter("Total portfolio risk (%) DEMO",DefaultValue=3.0,MinValue=.25,MaxValue=6.0,Step=.25)]
        public double RiskPercent {get;set;}
        [Parameter("Pause and flatten for maintenance",DefaultValue=false)]
        public bool Maintenance {get;set;}
        [Parameter("Reviewed restart",DefaultValue=false)]
        public bool ReviewedRestart {get;set;}
        [Parameter("Clean prior journal UTC date (optional)",DefaultValue="")]
        public string CleanJournalDate {get;set;}
        [Parameter("Reviewed FX calendar payload",DefaultValue="")]
        public string CalendarPayload {get;set;}
        private bool Fresh(Ctx c,double now)=>c.FxFeed.Fresh(now);
        private bool Outage(Ctx c,double now)=>c.FxFeed.Outage(now);
        private bool Ready(Ctx c,double now)=>c.FxFeed.CanEnter(now,out _);
        private string FeedStatus(Ctx c,double now)=>c.FxFeed.CanEnter(now,out var reason)?"READY":reason;
        private double StopFor(Ctx c,double atr)=>FxPortfolioPolicy.FxStop(atr,c.S.PipSize);
        private double RangeFor(Ctx c)=>FxPortfolioPolicy.FxRange(c.S.PipSize,c.S.TickSize);
        private string PriceGate(Ctx c,double bid,double ask,double stop,double range)=>FxPortfolioPolicy.FxPriceBlock(bid,ask,stop,c.S.PipSize,range);
        private double MaxVolume(Ctx c)=>FxPortfolioPolicy.VolumeMax(c.S.Name,c.S.VolumeInUnitsMax);
        private double RiskEquity(Position[] own)=>FxPortfolioPolicy.ConservativeEquity(Account.Balance,Equity,own.Select(x=>x.NetProfit));
        private double Equity=>Account.Equity;
        private Position[] Own()=>Positions.Where(p=>p.Label==Label&&_ctx.ContainsKey(p.SymbolName)).ToArray();
        private bool Isolated(Position[] own)=>FxPortfolioPolicy.Isolated(own.Select(x=>x.SymbolName),Positions.Count,PendingOrders.Count);
        private bool ReservationMatches(Position p,Reservation res)
            =>FxPortfolioPolicy.SameProtection(p.SymbolName,res.Symbol,p.TradeType==TradeType.Buy,res.Buy,p.VolumeInUnits,res.Units,
                p.StopLoss,res.SL,p.TakeProfit,res.TP);
        private string PositionSnapshot(Position[] own)
            =>string.Join("|",own.OrderBy(x=>x.Id).Select(x=>FormattableString.Invariant($"{x.Id}:{x.SymbolName}:{x.TradeType}:{x.VolumeInUnits:R}:{x.StopLoss:R}:{x.TakeProfit:R}")));
        private bool Exposure(Position[] own,out double risk,out double margin)
        {
            risk=0;margin=0;
            if(!Isolated(own))return false;
            foreach(var pos in own)
            {
                if(!_reserved.TryGetValue(pos.Id,out var res)||!ReservationMatches(pos,res)||
                    !FxPortfolioPolicy.Positive(res.Risk)||!FxPortfolioPolicy.Positive(pos.Margin))return false;
                var c=_ctx[pos.SymbolName];var sym=c.S;
                if(!Fresh(c,_clock.Elapsed.TotalSeconds))return false;
                double bid=sym.Bid,ask=sym.Ask;
                if(!FxPortfolioPolicy.Positive(bid)||!FxPortfolioPolicy.Positive(ask)||ask<bid)return false;
                double distance=(res.Buy?bid-pos.StopLoss.Value:pos.StopLoss.Value-ask)/sym.PipSize;
                if(!FxPortfolioPolicy.Positive(distance))return false;
                double estimate=Risk(c,pos.VolumeInUnits,distance,(ask-bid)/sym.PipSize,res.Range);
                if(!FxPortfolioPolicy.Positive(estimate))return false;
                risk+=Math.Max(res.Risk,estimate);margin+=pos.Margin;
            }
            return FxPortfolioPolicy.Finite(risk)&&FxPortfolioPolicy.Finite(margin);
        }
        private bool Available(FxLedger l,out double budget,out double room,out double usedRisk,out double usedMargin)
        {
            budget=room=0;usedRisk=usedMargin=0;
            var own=Own();double eq=RiskEquity(own);
            if(!l.Valid||!FxPortfolioPolicy.Positive(eq)||!Exposure(own,out usedRisk,out usedMargin))return false;
            // Current equity cannot enlarge the risk budget beyond the reconciled cash balance.
            budget=FxPortfolioPolicy.RemainingRisk(FxPortfolioPolicy.Budget(l,eq,RiskPercent/100,ExecutionTest),usedRisk);
            room=FxPortfolioPolicy.MarginRoom(l,eq,Account.FreeMargin,usedMargin);
            return true;
        }
        private bool TrySeed(double closedNet,out double seed,out string identity)
        {
            seed=FxPortfolioPolicy.InferredSeed(Account.Balance,closedNet);identity="inferred-original-seed";
            try
            {
                int count=0;
                foreach(var tx in Transactions)
                {
                    if(++count>1||tx.Type!=TransactionType.Deposit||tx.Id<=0||tx.Time>Server.Time||
                        !FxPortfolioPolicy.Positive(tx.Amount)||!FxPortfolioPolicy.Positive(tx.Balance)||
                        Math.Abs(tx.Balance-tx.Amount)>.02)return false;
                    if(History.Any(x=>x.EntryTime<=tx.Time)||Positions.Any(p=>p.EntryTime<=tx.Time))return false;
                    seed=tx.Amount;identity=FormattableString.Invariant($"{tx.Id}:{tx.Time.Ticks}:{tx.Amount:R}:{tx.Balance:R}");
                }
                return FxPortfolioPolicy.Positive(seed);
            }
            catch{return false;}
        }
        private FxLedger Ledger()
        {
            try
            {
                var all=History.ToArray();
                var h=all.Where(x=>x.Label==Label).ToArray();
                var prior=all.Where(x=>x.Label!=Label).ToArray();
                var own=Own();var now=Server.Time;
                if(prior.Length!=0||!Isolated(own)||h.Any(x=>own.Any(o=>o.Id==x.PositionId))||!TrySeed(all.Sum(x=>x.NetProfit),out var seed,out var seedIdentity)||
                    !FxPortfolioPolicy.TryOpeningBaseline(seed,prior.Select(x=>new FxDeal(x.PositionId,x.SymbolName,x.EntryTime,x.ClosingTime,x.NetProfit,x.VolumeInUnits)),
                    h.Select(x=>x.EntryTime).Concat(own.Select(p=>p.EntryTime)),now,out var opening,out var signature))
                    return new FxLedger{Valid=false};
                var s=FxPortfolioPolicy.Rebuild(h.Select(x=>new FxDeal(x.PositionId,x.SymbolName,x.EntryTime,x.ClosingTime,x.NetProfit,x.VolumeInUnits)),now,opening,ExecutionTest);
                if(!s.Valid||!FxPortfolioPolicy.Reconciled(s.Balance,Account.Balance))
                {s.Valid=false;return s;}
                signature=seedIdentity+"|"+signature;
                if(_baselineSignature==null)
                {
                    _baselineSignature=signature;_openingBalance=opening;
                    Print("FX_R20_BASELINE openingUSD={0:F2} balanceUSD={1:F2} priorClosed={2} ownClosed={3} seedSource={4} | auto actual-balance sizing; foreign trade history prohibited",opening,Account.Balance,prior.Length,h.Length,seedIdentity.StartsWith("inferred")?"inferred":"broker-deposit");
                }
                else if(_baselineSignature!=signature||Math.Abs(opening-_openingBalance)>.000001)s.Valid=false;
                return s;
            }
            catch{return new FxLedger{Valid=false};}
        }
        private bool Open(Ctx c,out double minutes)
        {
            minutes=0;
            try
            {
                if(!c.S.MarketHours.IsOpened())return false;
                minutes=c.S.MarketHours.TimeTillClose().TotalMinutes;return FxPortfolioPolicy.Finite(minutes)&&minutes>0;
            }
            catch{return false;}
        }
        protected override void OnStart()
        {
            if(Account.IsLive||Account.Asset.Name!="USD"||!FxPortfolioPolicy.Finite(RiskPercent)||RiskPercent<.25||RiskPercent>100*FxPortfolioPolicy.RiskLimit(ExecutionTest))
            {Print("FX R20 BLOCK: isolated USD DEMO only; risk max 6% in execution test and 2% otherwise; never live.");Stop();return;}
            _compiled=FxPortfolioPolicy.CreateR19Calendar();_calendar=_compiled;
            if(!string.IsNullOrEmpty(CalendarPayload)&&!ReviewedCalendarPayload.TryParse(CalendarPayload,out _calendar))_calendar=ReviewedCalendarPayload.Invalid();
            if(!_compiled.Valid)_calendar=ReviewedCalendarPayload.Invalid();
            Print("FX_R20_FX_CALENDAR valid={0} expires={1:yyyy-MM-dd HH:mm} UTC; selected scheduled events; selected event coverage only; seven majors; DEMO only",_calendar.Valid,_calendar.ValidUntil);
            foreach(var name in FxPortfolioPolicy.Pairs)
            {
                try
                {
                    var s=Symbols.GetSymbol(name);
                    if(s==null||s.Name!=name||!FxPortfolioPolicy.Positive(s.PipSize)||!FxPortfolioPolicy.Positive(s.TickSize)||
                        !FxPortfolioPolicy.Positive(s.VolumeInUnitsMin)||!FxPortfolioPolicy.Positive(s.VolumeInUnitsStep)||
                        !FxPortfolioPolicy.Positive(s.VolumeInUnitsMax)||s.VolumeInUnitsMax<s.VolumeInUnitsMin||
                        !FxPortfolioPolicy.Contract(name,s.PipSize,s.TickSize,s.VolumeInUnitsMin,s.VolumeInUnitsStep,s.VolumeInUnitsMax))
                        throw new InvalidOperationException("missing or invalid exact contract");
                    var c=new Ctx{S=s,Plan=FxSetupBank.Plan(name),M5=MarketData.GetBars(TimeFrame.Minute5,name),M15=MarketData.GetBars(TimeFrame.Minute15,name),H1=MarketData.GetBars(TimeFrame.Hour,name)};
                    if(c.Plan==null)throw new InvalidOperationException("missing frozen research plan");
                    if(c.M5==null||c.M15==null||c.H1==null||c.H1.SymbolName!=name||c.H1.TimeFrame!=TimeFrame.Hour||!FxPortfolioPolicy.Binding(name,s.Name,c.M5.SymbolName,c.M15.SymbolName,c.M5.TimeFrame==TimeFrame.Minute5&&c.M15.TimeFrame==TimeFrame.Minute15))
                        throw new InvalidOperationException("series identity mismatch");
                    c.Fast=Indicators.ExponentialMovingAverage(c.M5.ClosePrices,9);c.Slow=Indicators.ExponentialMovingAverage(c.M5.ClosePrices,20);
                    c.TrendFast=Indicators.ExponentialMovingAverage(c.M15.ClosePrices,20);c.TrendSlow=Indicators.ExponentialMovingAverage(c.M15.ClosePrices,50);
                    c.Atr=Indicators.AverageTrueRange(c.M15,14,MovingAverageType.WilderSmoothing);
                    _ctx.Add(name,c);
                    Print("FX_R20_SETUP symbol={0} minUnits={1} step={2} maxUnits={3} pip={4} tick={5} m5={6} m15={7}",name,s.VolumeInUnitsMin,s.VolumeInUnitsStep,s.VolumeInUnitsMax,s.PipSize,s.TickSize,c.M5.Count,c.M15.Count);
                }
                catch(Exception ex){Print("FX_R20_UNAVAILABLE symbol={0} reason={1}; no fallback",name,ex.GetType().Name);}
            }
            if(_ctx.Count==0){Print("FX R20 BLOCK: no exact FX contracts available.");Stop();return;}
            Print("FX_R20_UNIVERSE available={0} requested={1} missing={2}",_ctx.Count,FxPortfolioPolicy.Pairs.Length,string.Join(",",FxPortfolioPolicy.Pairs.Where(x=>!_ctx.ContainsKey(x))));
            var own=Own();var ledger=Ledger();
            if(!ledger.Valid||!Isolated(own)){Print("FX R20 BLOCK: USD DEMO baseline/history not reconciled, other positions/pending orders, or cash movements. Check existing closed history and account isolation; no fixed starting balance required.");Stop();return;}
            bool review=FxPortfolioPolicy.CleanUpgrade(Account.IsLive,ReviewedRestart,ledger.Valid,ledger.Hard,ledger.DayBreach,Isolated(own),own.Length,PendingOrders.Count,ledger.Balance,Equity);
            _reviewRequired=FxPortfolioPolicy.PriorReviewRequired(ledger.Total,own.Length,review);
            var hardReason=FxPortfolioPolicy.RuntimeHardReason(ledger,Isolated(own),Equity);
            if(hardReason!="NONE")LatchHard(hardReason);
            Print("FX_R20_STARTUP_REVIEW setting={0} cleanReview={1} required={2} history={3} open={4} pending={5} ledgerValid={6} replayedHard={7} dayBreach={8} equity={9:F2} balance={10:F2} peak={11:F2}",
                ReviewedRestart,review,_reviewRequired,ledger.Total,own.Length,PendingOrders.Count,ledger.Valid,ledger.Hard,ledger.DayBreach,Equity,ledger.Balance,ledger.Peak);
            // Same-day exception only with an explicit complete prior journal review.
            // History cannot prove a past runtime-only hard latch, floating breach, or ambiguous rejection.
            bool handover=review&&FxPortfolioPolicy.ReviewedHandover(Account.IsLive,ExecutionTest,ReviewedRestart,CleanJournalDate,Server.Time,ledger,Equity,own.Length,PendingOrders.Count,Isolated(own));
            Print("FX_R20_HANDOVER priorTrades={0} balance={1:F2} review={2} sameDayAccepted={3} dayBreach={4} hard={5} | original R13 ledger retained; review all prior faults before confirming",ledger.Total,ledger.Balance,review,handover,ledger.DayBreach,_hard);
            if(FxPortfolioPolicy.RestartDayPause(ledger.Today,ledger.DayBreach,own.Length,handover))
                PauseDay(ledger.DayBreach?"REPLAYED_DAILY_LOSS":own.Length>0?"RECOVERED_OPEN_POSITION":"SAME_DAY_RESTART_REVIEW");
            // A restarted instance never liquidates a protected position simply because it was recovered.
            // Original modeled risk cannot be reconstructed reliably; preserve protection and block new
            // orders until flat and an explicitly reviewed restart. Unknown reserve stays unavailable.
            foreach(var p in own)
            {
                bool buy=p.TradeType==TradeType.Buy;
                if(!FxPortfolioPolicy.PositionProtected(buy,p.EntryPrice,p.StopLoss,p.TakeProfit))
                {LatchHard("RECOVERED_PROTECTION_INVALID");RequestExit(p.Id,"RECOVERED_PROTECTION_INVALID");}
                else
                {
                    _reserved[p.Id]=new Reservation{Symbol=p.SymbolName,Buy=buy,Units=p.VolumeInUnits,
                        Risk=double.NaN,Range=double.NaN,SL=p.StopLoss,TP=p.TakeProfit,Arm="RECOVERED_PROTECTED"};
                    Print("FX_R20_RECOVERED_HOLD id={0} symbol={1} sl={2} tp={3}; new orders blocked until flat reviewed restart",p.Id,p.SymbolName,p.StopLoss,p.TakeProfit);
                }
            }
            foreach(var c in _ctx.Values)
            {
                var closed=History.Where(h=>h.Label==Label&&h.SymbolName==c.S.Name).ToArray();
                c.LastEntryUtc=closed.Select(h=>h.EntryTime).Concat(own.Where(p=>p.SymbolName==c.S.Name).Select(p=>p.EntryTime)).DefaultIfEmpty(DateTime.MinValue).Max();
                c.LastClosedUtc=closed.Select(h=>h.ClosingTime).DefaultIfEmpty(DateTime.MinValue).Max();
                var recent=closed.OrderByDescending(h=>h.ClosingTime).ToArray();
                c.LastNet=recent.Length>0?recent[0].NetProfit:0;
                c.LossStreak=recent.TakeWhile(h=>h.NetProfit<0).Take(2).Count();
                c.S.Tick+=OnQuote;
            }
            Positions.Closed+=OnClosed;_ready=true;Timer.Start(1);
            Print("FX R20 DEMO host={0} pairs={1} enabled={2} maintenance={3} | 6 shared positions, 300/day 1500/week; never live.",SymbolName,string.Join(",",_ctx.Keys),EnableOrders,Maintenance);
            Print("FX_R20_PROFILE mode={0} portfolioRiskPct={1:F2} dailyPct={2:F2} hardDrawdownPct=10 | 3% max entry in test, closed bars, no probes or timed exit",ExecutionTest,RiskPercent,100*FxPortfolioPolicy.DailyLossLimit(ExecutionTest));
            Print("FX_R20_EXIT_POLICY broker SL/TP; news, session, UTC day, feed, daily pause and disabled entries do not close protected positions; explicit maintenance and verified emergency/fault exceptions");
            Print("FX_R20_TARGET stopATR=1.5 minStopPips=10 perPairTargetR=1.0/1.5 minEstimatedNetTargetUSD=1 minEstimatedNetRR=.50; no probability gate; targets not guaranteed");
            Print("FX_R20_RESEARCH frozenSetupCatalogue=R20 experiment={0} paper={1} orders={2} preservedLabel={3}; all historical candidates failed acceptance; experiment only",ExperimentalOrders,PaperTest,EnableOrders,Label);
            foreach(var c in _ctx.Values)Print("FX_R20_PLAN symbol={0} arm={1} targetR={2} windowUTC={3} researchGatePassed={4} evidence={5}",c.S.Name,c.Plan.Arm,c.Plan.RR,c.Plan.Window,c.Plan.Qualified,c.Plan.Evidence);
            foreach(var c in _ctx.Values)AuditRecent(c,Server.Time);
            Compact(ledger);
            Report(ledger);
        }
        private void OnQuote(SymbolTickEventArgs e)
        {
            if(!_ready||Account.IsLive||!_ctx.TryGetValue(e.SymbolName,out var c))return;
            bool seen=c.FxFeed.Observe(Server.Time,_clock.Elapsed.TotalSeconds,e.Bid,e.Ask,c.S.PipSize);
            if(seen)
            {if(c.Ticks<long.MaxValue)c.Ticks++;if(c.Ticks==1)Print("FX_R20_FIRST_QUOTE symbol={0} utc={1:yyyy-MM-ddTHH:mm:ss}Z",e.SymbolName,Server.Time);}
            if(seen)ObservePaper(c,e.Bid,e.Ask);
            if(c.FxFeed.ConsumeRecoveryExit())
                Print("FX_R20_FEED_RECOVERY symbol={0}; entry quarantine only, broker protection retained",c.S.Name);
        }
        private void OnClosed(PositionClosedEventArgs e)
        {
            var p=e.Position;if(p.Label!=Label||!_ctx.ContainsKey(p.SymbolName))return;
            _exit.Remove(p.Id);string arm=_reserved.TryGetValue(p.Id,out var res)?res.Arm:"RECOVERED_OR_UNKNOWN";_reserved.Remove(p.Id);
            string requestedExit=_exitReason.TryGetValue(p.Id,out var why)?why:"BROKER_OR_EXTERNAL";_exitReason.Remove(p.Id);
            var ctx=_ctx[p.SymbolName];
            ctx.LastClosedUtc=Server.Time;
            var h=History.FindByPositionId(p.Id).LastOrDefault();
            if(h==null){Print("FX_R20_CLOSE id={0} ledger not visible; check History",p.Id);return;}
            Print("FX_R20_CLOSE id={0} symbol={1} utc={2:yyyy-MM-ddTHH:mm:ss}Z units={3} netUSD={4:F4} grossUSD={5:F4} commissionUSD={6:F4} swapUSD={7:F4} reason={8}",
                p.Id,p.SymbolName,h.ClosingTime,h.VolumeInUnits,h.NetProfit,h.GrossProfit,h.Commissions,h.Swap,e.Reason);
            ctx.LastNet=h.NetProfit;ctx.LossStreak=h.NetProfit<0?Math.Min(2,ctx.LossStreak+1):0;
            Print("FX_R20_TRADE_ARM id={0} symbol={1} kind={2} netUSD={3:F4} exitRequest={4} brokerReason={5} bestObservedNet={6:F4} worstObservedNet={7:F4} cooldownMin={8}",
                p.Id,p.SymbolName,arm,h.NetProfit,requestedExit,e.Reason,res?.BestNet??0,res?.WorstNet??0,FxPortfolioPolicy.CooldownMinutes(ctx.LastNet,ctx.LossStreak));
            if(res!=null)
            {
                var key=p.SymbolName+"|"+arm;
                if(!_sessionStats.TryGetValue(key,out var a))_sessionStats[key]=a=new double[5];
                a[0]++;if(h.NetProfit>0)a[1]++;if(h.NetProfit<0)a[2]++;a[3]+=h.NetProfit;a[4]+=h.Commissions;
            }
        }
        private void Report(FxLedger s)
        {
            _lastReport=_clock.Elapsed.TotalSeconds;
            foreach(var c in _ctx.Values)
            {
                var open=Open(c,out var left);
                Print("FX_R20_STATUS symbol={0} open={1} minutesLeft={2:F1} quoteReady={3} ticks={4} m5={5} m15={6} signals={7} fills={8} spreadBps={9:F2}",
                    c.S.Name,open,left,Ready(c,_lastReport),c.Ticks,c.M5.Count,c.M15.Count,c.Signals,c.Fills,FxPortfolioPolicy.SpreadBps(c.S.Bid,c.S.Ask));
                Print("FX_R20_DIAGNOSTIC symbol={0} quoteState={1} attempts={2} skips={3} lastDecision={4} ordersEnabled={5} dayPaused={6}",
                    c.S.Name,FeedStatus(c,_lastReport),c.Attempts,c.Skips,c.LastDecision,EnableOrders,_paused==Server.Time.Date);
                Print("FX_R20_FX_STATUS symbol={0} calendarGate={1} currentOperationalGate={2} spreadPips={3:F2}",c.S.Name,FxPortfolioPolicy.R19Gate(c.S.Name,Server.Time,_calendar,_compiled),EntryGate(c,s,false),(c.S.Ask-c.S.Bid)/c.S.PipSize);
                Print("FX_R20_SYMBOL_GATE symbol={0} blocked={1} untilUtc={2:yyyy-MM-ddTHH:mm:ss}Z rejectsOnRecordedDay={3} lastError={4}",
                    c.S.Name,c.RejectGate.Blocked(Server.Time),c.RejectGate.Until,c.RejectGate.Count,c.RejectGate.LastError);
                Print("FX_R20_STRATEGY symbol={0} reclaimSignals={1} breakoutSignals={2} lastEntryUtc={3:yyyy-MM-ddTHH:mm:ss}Z lastCloseUtc={4:yyyy-MM-ddTHH:mm:ss}Z",
                    c.S.Name,c.ReclaimSignals,c.BreakoutSignals,c.LastEntryUtc,c.LastClosedUtc);
                Print("FX_R20_SCAN_SUMMARY symbol={0} evaluated={1} lastBarUtc={2:yyyy-MM-ddTHH:mm:ss}Z reason={3} continuationSignals={4}",
                    c.S.Name,c.Evaluated,c.Decision,c.ScanReason,c.ContinuationSignals);
                Print("FX_R20_PATTERNS symbol={0} pullbacks={1} ranges={2} lossStreak={3} cooldownMin={4}",c.S.Name,c.PullbackSignals,c.RangeSignals,c.LossStreak,FxPortfolioPolicy.CooldownMinutes(c.LastNet,c.LossStreak));
                Preflight(c,s);
            }
            foreach(var item in _sessionStats)
                Print("FX_R20_SESSION_ARM key={0} closed={1} wins={2} losses={3} netUSD={4:F4} commissionUSD={5:F4}",item.Key,item.Value[0],item.Value[1],item.Value[2],item.Value[3],item.Value[4]);
            Print("FX_R20_GLOBAL_GATE dayPaused={0} reason={1} hard={2} hardReason={3} priorReviewRequired={4} equityEmergency={5}",_paused==Server.Time.Date,_paused==Server.Time.Date?_pauseReason:"NONE",_hard,_hardReason,_reviewRequired,_accountEmergency);
            foreach(var pos in Own())
                Print("FX_R20_POSITION_POLICY id={0} symbol={1} sl={2} tp={3} netUSD={4:F4} closeRequested={5} requestReason={6}",pos.Id,pos.SymbolName,pos.StopLoss,pos.TakeProfit,pos.NetProfit,_exit.Contains(pos.Id),_exitReason.TryGetValue(pos.Id,out var why)?why:"BROKER_SL_TP_HOLD");
            // Replayed closed trades counted by entry date, plus any currently open own trade.
            // Daily and weekly counts include open trades, not just history.
            var reportUtc=Server.Time;var own=Own();
            int dayUsed=s.Today+own.Count(x=>x.EntryTime.Date==reportUtc.Date);
            int weekUsed=s.Week+own.Count(x=>FxPortfolioPolicy.Monday(x.EntryTime)==FxPortfolioPolicy.Monday(reportUtc));
            int fxUsed=s.FxWeek+own.Count(x=>FxPortfolioPolicy.IsFx(x.SymbolName)&&FxPortfolioPolicy.Monday(x.EntryTime)==FxPortfolioPolicy.Monday(reportUtc));
            Print("FX_R20_FX_LIMITS weekUsed={0} weekMax={1}",fxUsed,FxPortfolioPolicy.MaxFxWeekly);
            foreach(var pair in FxPortfolioPolicy.Pairs)
            {
                var rows=History.Where(h=>h.Label==Label&&h.SymbolName==pair&&FxPortfolioPolicy.Monday(h.ClosingTime)==FxPortfolioPolicy.Monday(reportUtc)).ToArray();
                Print("FX_R20_PAIR_WEEK symbol={0} closed={1} wins={2} losses={3} netUSD={4:F4} grossUSD={5:F4} commissionUSD={6:F4} swapUSD={7:F4}",
                    pair,rows.Length,rows.Count(x=>x.NetProfit>0),rows.Count(x=>x.NetProfit<0),rows.Sum(x=>x.NetProfit),rows.Sum(x=>x.GrossProfit),rows.Sum(x=>x.Commissions),rows.Sum(x=>x.Swap));
            }
            Print("FX_R20_TRADE_LIMITS utc={0:yyyy-MM-ddTHH:mm:ss}Z ledgerValid={1} dayUsed={2} dayMax={3} weekUsed={4} weekMax={5} | ceilings, not quotas",
                reportUtc,s.Valid,dayUsed,FxPortfolioPolicy.MaxDaily,weekUsed,FxPortfolioPolicy.MaxWeekly);
            Print("FX_R20_REPORT utc={0:yyyy-MM-ddTHH:mm:ss}Z valid={1} hard={2} balanceUSD={3:F4} equityUSD={4:F4} weekNet={5:F4} dayNet={6:F4} total={7} open={8} maintenance={9}",
                Server.Time,s.Valid,_hard,s.Balance,Equity,s.WeekNet,s.DayNet,s.Total,Positions.Count,Maintenance);
            bool exposureValid=Available(s,out var budget,out var room,out var usedRisk,out var usedMargin);
            Print("FX_R20_CAPITAL balanceUSD={0:F2} equityUSD={1:F2} freeMarginUSD={2:F2} riskBudgetUSD={3:F3} marginRoomUSD={4:F3}",Account.Balance,Account.Equity,Account.FreeMargin,budget,room);
            Print("FX_R20_PORTFOLIO open={0} maxOpen={1} exposureValid={2} reservedRiskUSD={3:F3} remainingRiskUSD={4:F3} usedMarginUSD={5:F3} remainingMarginUSD={6:F3}",
                own.Length,FxPortfolioPolicy.MaxOpen,exposureValid,usedRisk,budget,usedMargin,room);
        }
        private void PauseDay(string reason)
        {
            // Do not lose the original cause of the day's account-wide pause.
            if(_paused!=Server.Time.Date)
            {
                _paused=Server.Time.Date;_pauseReason=reason;
                Print("FX_R20_DAY_PAUSE utc={0:yyyy-MM-ddTHH:mm:ss}Z reason={1}",Server.Time,reason);
            }
        }
        private void Manage(FxLedger s)
        {
            var own=Own();double eq=Equity,now=_clock.Elapsed.TotalSeconds;
            var hardReason=FxPortfolioPolicy.RuntimeHardReason(s,Isolated(own),eq);
            if(hardReason!="NONE")LatchHard(hardReason);
            if(FxPortfolioPolicy.AccountEmergency(s,eq)&&!_accountEmergency)
            {
                _accountEmergency=true;LatchHard("ACCOUNT_EQUITY_EMERGENCY");
                Print("FX_R20_EQUITY_EMERGENCY equity={0:F4} peak={1:F4} floor={2:F4}; emergency close requested",eq,s.Peak,FxPortfolioPolicy.Floor(s.Peak));
            }
            // The daily loss limit suspends further entries, not normal protected positions.
            if(FxPortfolioPolicy.DailyLossBreach(s,RiskEquity(own),ExecutionTest))PauseDay("DAILY_LOSS_OR_EQUITY");
            foreach(var p in own)
            {
                var c=_ctx[p.SymbolName];bool open=Open(c,out _);
                bool haveReservation=_reserved.TryGetValue(p.Id,out var observed);
                if(haveReservation&&FxPortfolioPolicy.Finite(p.NetProfit))
                {observed.BestNet=Math.Max(observed.BestNet,p.NetProfit);observed.WorstNet=Math.Min(observed.WorstNet,p.NetProfit);}
                bool protectedPosition=FxPortfolioPolicy.PositionProtected(p.TradeType==TradeType.Buy,p.EntryPrice,p.StopLoss,p.TakeProfit);
                bool matches=haveReservation&&ReservationMatches(p,observed);
                if(!protectedPosition||!matches)LatchHard("POSITION_PROTECTION_OR_RESERVATION_FAULT");
                string reason=FxPortfolioPolicy.PositionExitRequest(_accountEmergency,Maintenance,protectedPosition,matches);
                if(reason!="NONE")RequestExit(p.Id,reason);
                // Only an explicit emergency, manual flatten, or the affected invalid position
                // can reach ClosePosition. Clock/news/rollover/day pause/feed do not enqueue exits.
                if(!_exit.Contains(p.Id)||!open||!Fresh(c,now)||now-c.LastClose<10||Account.IsLive)continue;
                c.LastClose=now;
                string requested=_exitReason.TryGetValue(p.Id,out var why)?why:"UNEXPECTED_REQUEST";
                try{var result=ClosePosition(p);Print("FX_R20_EXIT id={0} reason={1} success={2} error={3}",p.Id,requested,result.IsSuccessful,result.Error);}
                catch(Exception ex){LatchHard("EXIT_EXCEPTION");Print("FX_R20_EXIT_EXCEPTION id={0} type={1}",p.Id,ex.GetType().Name);}
            }
            if(_hard&&Own().Length==0&&!_hardReported)
            {_hardReported=true;Print("FX R20 HARD LATCH: no more orders; live signal analysis stays active. Cause={0}. Review before restart.",_hardReason);}
        }
        private int ScanWait(Ctx c,DateTime now,string reason)
        {
            c.ScanReason=reason;
            var slot=now.Date.AddMinutes(Math.Floor(now.TimeOfDay.TotalMinutes/5)*5);
            if(c.LastScanLog!=slot)
            {
                c.LastScanLog=slot;Count(_scanReasons,reason);
                Print("FX_R20_SCAN_WAIT symbol={0} utc={1:yyyy-MM-ddTHH:mm:ss}Z reason={2}",c.S.Name,now,reason);
            }
            return 0;
        }
        private double Mean(Bars bars,int index,int n)
            =>Enumerable.Range(index-n+1,n).Average(k=>bars.ClosePrices[k]);
        private double Atr14(Bars bars,int index)
            =>Enumerable.Range(index-13,14).Average(k=>Math.Max(bars.HighPrices[k]-bars.LowPrices[k],
                Math.Max(Math.Abs(bars.HighPrices[k]-bars.ClosePrices[k-1]),Math.Abs(bars.LowPrices[k]-bars.ClosePrices[k-1]))));
        private int EvaluateBar(Ctx c,int i,int j,out double atr,out double edge,out string arm,out string reason)
        {
            atr=0;edge=double.NaN;arm="NO_SIGNAL";reason="FEATURE_HISTORY_NOT_READY";
            c.BuyMatch=c.SellMatch=false;
            var decision=c.M5.OpenTimes[i].AddMinutes(5);
            int k=c.H1.Count-1;while(k>=0&&c.H1.OpenTimes[k].AddHours(1)>decision)k--;
            if(i<24||j<20||k<20||k+1>=c.H1.Count||c.H1.OpenTimes[k+1]!=c.H1.OpenTimes[k].AddHours(1)||
                decision-c.H1.OpenTimes[k].AddHours(1)>=TimeSpan.FromHours(1)||
                c.H1.OpenTimes[k]-c.H1.OpenTimes[k-1]!=TimeSpan.FromHours(1)||
                c.M5.OpenTimes[i]-c.M5.OpenTimes[i-24]!=TimeSpan.FromMinutes(120))return 0;
            atr=Atr14(c.M15,j);
            if(!FxPortfolioPolicy.Positive(StopFor(c,atr))){reason="STOP_OUTSIDE_RESEARCH_RANGE";return 0;}
            if(!FxSetupSignal.Window(c.Plan.Window,decision)){reason="SETUP_WINDOW_CLOSED";return 0;}
            double hour=decision.TimeOfDay.TotalHours;
            double featureAtr=atr;
            double[] X(int d)=>FxLearnedSignal.Features(d,featureAtr,c.M5.OpenPrices[i],c.M5.HighPrices[i],c.M5.LowPrices[i],c.M5.ClosePrices[i],
                c.M5.ClosePrices[i-1],c.M5.ClosePrices[i-6],c.M5.ClosePrices[i-12],Mean(c.M5,i,5),Mean(c.M5,i,20),
                c.M15.ClosePrices[j],Mean(c.M15,j,5),Mean(c.M15,j,20),c.H1.ClosePrices[k],Mean(c.H1,k,5),Mean(c.H1,k,20),hour);
            var buy=X(1);var sell=X(-1);
            if(buy==null||sell==null){reason="INVALID_FEATURES";return 0;}
            c.BuyMatch=FxSetupSignal.Match(c.Plan.Arm,buy);c.SellMatch=FxSetupSignal.Match(c.Plan.Arm,sell);
            int direction=FxSetupSignal.Direction(c.Plan.Arm,buy,sell);
            if(direction==0){reason=c.BuyMatch&&c.SellMatch?"SETUP_DIRECTION_CONFLICT":"SETUP_NOT_MATCHED";return 0;}
            arm=c.Plan.Arm;reason="SETUP_CANDIDATE";return direction;
        }
        private int SameDollarDirection(string pair,int d)
        {
            int usd=FxLearnedSignal.UsdDirection(pair,d);
            return Own().Count(x=>FxLearnedSignal.UsdDirection(x.SymbolName,x.TradeType==TradeType.Buy?1:-1)==usd);
        }
        private void ObservePaper(Ctx c,double bid,double ask)
        {
            if(!_paper.TryGetValue(c.S.Name,out var p)||!FxPortfolioPolicy.Positive(bid)||!FxPortfolioPolicy.Positive(ask)||ask<bid)return;
            double px=p.Direction>0?bid:ask;
            bool stop=p.Direction*(px-p.SL)<=0,target=p.Direction*(px-p.TP)>=0;
            if(!stop&&!target)return;
            // Model of one exit slip and commission; gap stop uses observed executable-side quote.
            double pip=c.S.PipSize,carry=.5*pip*Math.Max(0,(Server.Time.Date-p.Time.Date).Days);
            double exit=stop?px:p.TP;
            double net=(p.Direction*(exit-p.Entry)-.85*pip-carry)/(p.Stop+.85*pip);
            _paper.Remove(c.S.Name);c.PaperClosedUtc=Server.Time;_paperClosed++;if(net>0)_paperWins++;_paperNetR+=net;
            Print("FX_R20_PAPER_CLOSE symbol={0} result={1} netR={2:F3} arm={3}; hypothetical only",c.S.Name,stop?"STOP":"TARGET",net,p.Arm);
        }
        private void PaperSkip(Ctx c,string why)
        {Count(_paperReasons,why);Print("FX_R20_PAPER_SKIP symbol={0} reason={1}",c.S.Name,why);}
        private void StartPaper(Ctx c,int d,double atr)
        {
            if(!PaperTest)return;
            if(_paper.ContainsKey(c.S.Name)){PaperSkip(c,"PAPER_POSITION_OPEN");return;}
            if(!FxSetupSignal.Cooldown(Server.Time,c.PaperClosedUtc)){PaperSkip(c,"PAPER_COOLDOWN");return;}
            string gate=FxPortfolioPolicy.R19Gate(c.S.Name,Server.Time,_calendar,_compiled);
            if(gate!="CLEAR"){PaperSkip(c,gate);return;}
            if(!FxPortfolioPolicy.R19Runway(c.S.Name,Server.Time,_calendar,_compiled)){PaperSkip(c,"PAPER_NEWS_RUNWAY");return;}
            if(!FxSetupSignal.Window(c.Plan.Window,Server.Time)){PaperSkip(c,"SETUP_WINDOW_CLOSED");return;}
            double stop=StopFor(c,atr),bid=c.S.Bid,ask=c.S.Ask,pip=c.S.PipSize;
            gate=PriceGate(c,bid,ask,stop,RangeFor(c));
            if(gate!="CLEAR"){PaperSkip(c,gate);return;}
            if(!FxPortfolioPolicy.PriceStillNear((bid+ask)/2,c.SignalClose,stop,pip)){PaperSkip(c,"SIGNAL_PRICE_MOVED");return;}
            double riskPips=stop+2*(ask-bid)/pip+2+.60,netPips=c.Plan.RR*stop-(riskPips-stop);
            if(!FxSetupSignal.PaperCostAllows(netPips,riskPips)){PaperSkip(c,"NET_REWARD_RISK_BELOW_HALF");return;}
            double entry=(d>0?ask:bid)+d*.25*pip,dist=stop*pip;
            _paper[c.S.Name]=new Paper{Direction=d,Entry=entry,SL=entry-d*dist,TP=entry+d*c.Plan.RR*dist,Stop=dist,Time=Server.Time,Arm=c.Plan.Arm};
            Print("FX_R20_PAPER_OPEN symbol={0} direction={1} arm={2} targetR={3} sl={4} tp={5}; hypothetical only, no broker order",c.S.Name,d,c.Plan.Arm,c.Plan.RR,entry-d*dist,entry+d*c.Plan.RR*dist);
        }
        // Read-only scan of recent completed bars at startup; never sends an order or simulates P&L.
        private void AuditRecent(Ctx c,DateTime now)
        {
            int evaluated=0,qualified=0,calendarClear=0;
            try
            {
                for(int i=Math.Max(101,c.M5.Count-25);i<c.M5.Count-1;i++)
                {
                    var decision=c.M5.OpenTimes[i].AddMinutes(5);
                    if(decision>now||c.M5.OpenTimes[i+1]!=decision||c.M5.OpenTimes[i]-c.M5.OpenTimes[i-1]!=TimeSpan.FromMinutes(5))continue;
                    int j=c.M15.Count-2;
                    while(j>=100&&c.M15.OpenTimes[j].AddMinutes(15)>decision)j--;
                    if(j<100)continue;
                    var trendClose=c.M15.OpenTimes[j].AddMinutes(15);
                    if(decision-trendClose>=TimeSpan.FromMinutes(15)||c.M15.OpenTimes[j+1]!=trendClose||
                        c.M15.OpenTimes[j]-c.M15.OpenTimes[j-1]!=TimeSpan.FromMinutes(15))continue;
                    evaluated++;
                    int d=EvaluateBar(c,i,j,out _,out _,out _,out _);
                    if(d==0)continue;
                    qualified++;
                    if(FxPortfolioPolicy.R19Gate(c.S.Name,decision,_calendar,_compiled)=="CLEAR")calendarClear++;
                }
                Print("FX_R20_STARTUP_BAR_AUDIT symbol={0} evaluated={1} signalCandidates={2} calendarClearCandidates={3} | historical scan only; no orders, no PnL, no fill or full-gate inference",c.S.Name,evaluated,qualified,calendarClear);
            }
            catch(Exception ex){Print("FX_R20_STARTUP_BAR_AUDIT_FAILED symbol={0} error={1}",c.S.Name,ex.GetType().Name);}
        }
        private void Compact(FxLedger ledger)
        {
            _lastCompact=_clock.Elapsed.TotalSeconds;
            var gates=_ctx.Values.Select(c=>EntryGate(c,ledger,false)).GroupBy(x=>x).Select(g=>g.Key+":"+g.Count());
            Print("FX_R20_PAPER_SUMMARY open={0} closed={1} wins={2} netR={3:F3} | hypothetical only, resets on restart",_paper.Count,_paperClosed,_paperWins,_paperNetR);
            Print("FX_R20_REASON_COUNTS scan={0} brokerEntry={1} paperEntry={2}",ReasonSummary(_scanReasons),ReasonSummary(_skipReasons),ReasonSummary(_paperReasons));
            Print("FX_R20_TEST_SUMMARY bars={0} candidates={1} blockedCandidates={2} attempts={3} fills={4} closedAllVersions={5} reviewRequired={6} hardReason={7} dayPaused={8} gates={9}",
                _ctx.Values.Sum(c=>c.Evaluated),_ctx.Values.Sum(c=>c.Signals),_blockedSignals,_ctx.Values.Sum(c=>c.Attempts),_ctx.Values.Sum(c=>c.Fills),ledger.Total,_reviewRequired,_hardReason,_paused==Server.Time.Date,string.Join(",",gates));
        }
        private int Scan(Ctx c,out double atr)
        {
            atr=0;var now=Server.Time;
            if(!Ready(c,_clock.Elapsed.TotalSeconds))return ScanWait(c,now,"FEED_"+FeedStatus(c,_clock.Elapsed.TotalSeconds));
            if(c.M5.Count<102||c.M15.Count<101)return ScanWait(c,now,"HISTORY_NOT_READY");
            // Resolve the latest completed bar by its end time, not a presumed fixed Count-2.
            // A delayed first tick may leave no forming bar at a boundary.
            int i=c.M5.Count-1;
            while(i>=0&&c.M5.OpenTimes[i].AddMinutes(5)>now)i--;
            if(i<101)return ScanWait(c,now,"M5_NOT_READY");
            var decision=c.M5.OpenTimes[i].AddMinutes(5);
            if(decision<=c.Decision)return 0;
            if(!FxPortfolioPolicy.FreshSignal(now,decision))return ScanWait(c,now,"M5_BAR_EXPIRED");
            if(c.M5.OpenTimes[i]-c.M5.OpenTimes[i-1]!=TimeSpan.FromMinutes(5))return ScanWait(c,now,"M5_GAP");
            // Require an actually opened successor bar so that the indicator sees a final candle.
            if(i+1>=c.M5.Count||c.M5.OpenTimes[i+1]!=decision)return ScanWait(c,now,"M5_WAIT_SUCCESSOR");
            int j=c.M15.Count-1;
            while(j>=0&&c.M15.OpenTimes[j].AddMinutes(15)>decision)j--;
            if(j<100)return ScanWait(c,now,"M15_NOT_READY");
            var trendClose=c.M15.OpenTimes[j].AddMinutes(15);
            if(decision-trendClose>=TimeSpan.FromMinutes(15))return ScanWait(c,now,"M15_STALE");
            if(j+1>=c.M15.Count||c.M15.OpenTimes[j+1]!=trendClose)return ScanWait(c,now,"M15_WAIT_SUCCESSOR");
            if(c.M15.OpenTimes[j]-c.M15.OpenTimes[j-1]!=TimeSpan.FromMinutes(15))return ScanWait(c,now,"M15_GAP");
            // Do not consume the M5 decision while the hourly successor has not yet arrived.
            int k=c.H1.Count-1;
            while(k>=0&&c.H1.OpenTimes[k].AddHours(1)>decision)k--;
            if(k<20||k+1>=c.H1.Count||c.H1.OpenTimes[k+1]!=c.H1.OpenTimes[k].AddHours(1))
                return ScanWait(c,now,"H1_WAIT_SUCCESSOR");
            c.Decision=decision;c.SignalClose=c.M5.ClosePrices[i];
            if(c.Evaluated<long.MaxValue)c.Evaluated++;
            string session=FxPortfolioPolicy.R19Gate(c.S.Name,decision,_calendar,_compiled);
            int d=EvaluateBar(c,i,j,out atr,out c.RangeEdge,out c.Arm,out c.ScanReason);
            Count(_scanReasons,c.ScanReason);
            Print("FX_R20_SCAN symbol={0} barUtc={1:yyyy-MM-ddTHH:mm:ss}Z gate={2} result={3} direction={4} setup={5} buyMatch={6} sellMatch={7}",c.S.Name,decision,session,c.ScanReason,d,c.Plan.Arm,c.BuyMatch,c.SellMatch);
            if(d!=0)
            {
                if(c.Signals<long.MaxValue)c.Signals++;
                if(c.Arm=="trend_reclaim"&&c.ReclaimSignals<long.MaxValue)c.ReclaimSignals++;
                if(c.Arm=="break_followthrough"&&c.BreakoutSignals<long.MaxValue)c.BreakoutSignals++;
                if(c.Arm=="trend_impulse"&&c.ContinuationSignals<long.MaxValue)c.ContinuationSignals++;
                if(c.Arm=="trend_dip"&&c.PullbackSignals<long.MaxValue)c.PullbackSignals++;
                if((c.Arm=="range_rejection"||c.Arm=="exhaustion_reversal")&&c.RangeSignals<long.MaxValue)c.RangeSignals++;
            }
            return d;
        }
        private double Money(Ctx c,double volume,double pips,bool upper)
            =>FxPortfolioPolicy.CheckedValue(c.S.Name,volume,pips,c.S.PipSize,c.S.Bid,c.S.Ask,c.S.AmountRisked(volume,pips),upper);
        private double Risk(Ctx c,double volume,double stop,double spread,double range)
            =>Money(c,volume,stop+2*spread+2*range,true)+FxPortfolioPolicy.Fee(c.S.Name,volume);
        // Read-only estimate: current quote and latest closed ATR, not a signal and never an order.
        private void Preflight(Ctx c,FxLedger l)
        {
            try
            {
                if(c.M15.Count<101){Print("FX_R20_PREFLIGHT symbol={0} reason=HISTORY_NOT_READY",c.S.Name);return;}
                var sym=c.S;double atr=c.Atr.Result[c.M15.Count-2],bid=sym.Bid,ask=sym.Ask;
                double stop=StopFor(c,atr);
                double range=RangeFor(c);
                string gate=PriceGate(c,bid,ask,stop,range);
                if(!Available(l,out var budget,out var room,out _,out _)){Print("FX_R20_PREFLIGHT symbol={0} reason=PORTFOLIO_EXPOSURE_UNAVAILABLE",sym.Name);return;}
                if(gate!="CLEAR"){Print("FX_R20_PREFLIGHT symbol={0} priceGate={1} spreadBps={2:F2} budgetUSD={3:F3} roomUSD={4:F3}",sym.Name,gate,FxPortfolioPolicy.SpreadBps(bid,ask),budget,room);return;}
                double spread=(ask-bid)/sym.PipSize,min=sym.VolumeInUnitsMin,minRisk=Risk(c,min,stop,spread,range);
                double buyMargin=sym.GetEstimatedMargin(TradeType.Buy,min),sellMargin=sym.GetEstimatedMargin(TradeType.Sell,min);
                Print("FX_R20_PREFLIGHT symbol={0} hypotheticalOnly=True minUnits={1} minRiskUSD={2:F4} minBuyMarginUSD={3:F4} minSellMarginUSD={4:F4} budgetUSD={5:F3} roomUSD={6:F3} buyFits={7} sellFits={8}",
                    sym.Name,min,minRisk,buyMargin,sellMargin,budget,room,
                    FxPortfolioPolicy.Fits(min,min,MaxVolume(c),minRisk,buyMargin,budget,room),
                    FxPortfolioPolicy.Fits(min,min,MaxVolume(c),minRisk,sellMargin,budget,room));
            }
            catch(Exception ex){Print("FX_R20_PREFLIGHT symbol={0} estimateUnavailable={1}",c.S.Name,ex.GetType().Name);}
        }
        private void Skip(Ctx c,string reason)
        {
            if(c.Skips<long.MaxValue)c.Skips++;
            c.LastDecision=reason;Count(_skipReasons,reason);
            Print("FX_R20_SKIP symbol={0} signalUtc={1:yyyy-MM-ddTHH:mm:ss}Z reason={2}",c.S.Name,c.Decision,reason);
        }
        private string EntryGate(Ctx c,FxLedger l,bool requireSignal=true)
        {
            bool market=Open(c,out var left)&&FxPortfolioPolicy.SessionAllows(true,left);
            var own=Own();
            string gate=FxPortfolioPolicy.EntryBlock(Account.IsLive,EnableOrders,Maintenance,l.Valid,_hard||l.Hard,_paused==Server.Time.Date||l.DayBreach,
                market&&Isolated(own)&&Ready(c,_clock.Elapsed.TotalSeconds)&&!(Server.Time.Hour==23&&Server.Time.Minute>=50),
                Positions.Count,PendingOrders.Count,l.Today+own.Count(x=>x.EntryTime.Date==Server.Time.Date),
                l.Week+own.Count(x=>FxPortfolioPolicy.Monday(x.EntryTime)==FxPortfolioPolicy.Monday(Server.Time)),own.Any(x=>x.SymbolName==c.S.Name));
            if(gate=="MARKET_OR_FEED_GATE")
            {
                if(!market)return "MARKET_CLOSED_OR_NEAR_CLOSE";
                if(!Isolated(own))return "ACCOUNT_NOT_ISOLATED";
                if(!Ready(c,_clock.Elapsed.TotalSeconds))return FeedStatus(c,_clock.Elapsed.TotalSeconds);
                return "UTC_ROLLOVER";
            }
            if(gate=="HARD_LATCH")return FxPortfolioPolicy.DispatchGate(_reviewRequired,true,_hardReason=="NONE"?"REPLAYED_DRAWDOWN":_hardReason);
            if(gate!="CLEAR")return gate;
            string dispatch=FxPortfolioPolicy.DispatchGate(_reviewRequired,_hard,_hardReason);
            if(dispatch!="CLEAR")return dispatch;
            if(!ExecutionTest)return "DEMO_EXECUTION_TEST_REQUIRED";
            if(!FxSetupSignal.OrderAuthorized(Account.IsLive,ExecutionTest,EnableOrders,ExperimentalOrders,c.Plan.Qualified))return "R20_NOT_QUALIFIED_PAPER_ONLY";
            if(!FxSetupSignal.Window(c.Plan.Window,Server.Time))return "SETUP_WINDOW_CLOSED";
            if(!FxSetupSignal.Cooldown(Server.Time,c.LastClosedUtc)||!FxPortfolioPolicy.ResearchCooldown(Server.Time,c.LastClosedUtc,c.LastNet,c.LossStreak))return "PAIR_CLOSE_COOLDOWN";
            string fxGate=FxPortfolioPolicy.R19Gate(c.S.Name,Server.Time,_calendar,_compiled);
            if(fxGate!="CLEAR")return fxGate;
            if(left<=FxPortfolioPolicy.MinimumRunwayMinutes+2||!FxPortfolioPolicy.R19Runway(c.S.Name,Server.Time,_calendar,_compiled))return "INSUFFICIENT_SESSION_RUNWAY";
            if(!FxPortfolioPolicy.FxWeekAllows(l.FxWeek+own.Count(x=>FxPortfolioPolicy.IsFx(x.SymbolName)&&FxPortfolioPolicy.Monday(x.EntryTime)==FxPortfolioPolicy.Monday(Server.Time))))return "FX_WEEKLY_CAP";
            if(c.RejectGate.Blocked(Server.Time))return "SYMBOL_REJECT_COOLDOWN";
            if(_sending||_exit.Count!=0)return "ORDER_OR_EXIT_IN_PROGRESS";
            if(!requireSignal)
            {
                if(!Available(l,out var budget,out var room,out _,out _))return "PORTFOLIO_EXPOSURE_UNAVAILABLE";
                return budget>FxPortfolioPolicy.FeeReserve&&room>0?"READY_FOR_NEW_SIGNAL":"INSUFFICIENT_CAPITAL_OR_MARGIN";
            }
            if(!FxPortfolioPolicy.FreshSignal(Server.Time,c.Decision))return "SIGNAL_EXPIRED";
            if(FxPortfolioPolicy.R19Gate(c.S.Name,c.Decision,_calendar,_compiled)!="CLEAR")return "SIGNAL_ORIGIN_OUTSIDE_WINDOW";
            return "CLEAR";
        }
        private void Enter(Ctx c,int d,double atr)
        {
            if((d!=1&&d!=-1)||c.Arm!=c.Plan.Arm||!FxSetupSignal.OrderAuthorized(Account.IsLive,ExecutionTest,EnableOrders,ExperimentalOrders,c.Plan.Qualified)){Skip(c,"NO_VALID_SETUP_OR_AUTHORIZATION");return;}
            if(!FxLearnedSignal.DirectionRoom(FxLearnedSignal.UsdDirection(c.S.Name,d),SameDollarDirection(c.S.Name,d))){Skip(c,"USD_DIRECTION_CAP");return;}
            var l=Ledger();string gate=EntryGate(c,l);
            if(gate!="CLEAR"){Skip(c,gate);return;}
            var sym=c.S;var side=d>0?TradeType.Buy:TradeType.Sell;
            double bid=sym.Bid,ask=sym.Ask,stop=StopFor(c,atr);
            double requested=d>0?ask:bid,range=RangeFor(c);
            gate=PriceGate(c,bid,ask,stop,range);
            if(gate!="CLEAR"){Skip(c,gate);return;}
            if(!FxPortfolioPolicy.PriceStillNear((bid+ask)/2,c.SignalClose,stop,sym.PipSize)){Skip(c,"SIGNAL_PRICE_MOVED");return;}
            double spread=(ask-bid)/sym.PipSize;
            if(!Available(l,out var budget,out var room,out _,out _)){Skip(c,"PORTFOLIO_EXPOSURE_UNAVAILABLE");return;}
            if(budget<=FxPortfolioPolicy.FeeReserve||room<=0)
            {Skip(c,"INSUFFICIENT_CAPITAL_OR_MARGIN");Print("FX_R20_COST symbol={0} budgetUSD={1:F4} roomUSD={2:F4}",sym.Name,budget,room);return;}
            try
            {
                double minEstimate=Risk(c,sym.VolumeInUnitsMin,stop,spread,range);
                double allocation=FxPortfolioPolicy.EntryAllocation(budget,minEstimate,Own().Length,RiskEquity(Own()),ExecutionTest);
                double raw=allocation>FxPortfolioPolicy.FeeReserve?sym.VolumeForFixedRisk(allocation-FxPortfolioPolicy.FeeReserve,stop+2*spread+2*range):0;
                double vol=FxPortfolioPolicy.Size(raw,sym.VolumeInUnitsMin,MaxVolume(c),sym.VolumeInUnitsStep,allocation,room,
                    v=>sym.NormalizeVolumeInUnits(v,RoundingMode.Down),v=>Risk(c,v,stop,spread,range),v=>sym.GetEstimatedMargin(side,v));
                if(vol<=0)
                {
                    double min=sym.VolumeInUnitsMin,minRisk=Risk(c,min,stop,spread,range),minMargin=sym.GetEstimatedMargin(side,min);
                    Skip(c,FxPortfolioPolicy.MinimumBlock(raw,min,minRisk,minMargin,budget,room));
                    Print("FX_R20_COST symbol={0} rawUnits={1} minUnits={2} minRiskUSD={3:F4} minMarginUSD={4:F4} budgetUSD={5:F4} roomUSD={6:F4} spreadBps={7:F2}",sym.Name,raw,min,minRisk,minMargin,budget,room,FxPortfolioPolicy.SpreadBps(bid,ask));
                    return;
                }
                l=Ledger();gate=EntryGate(c,l);if(gate!="CLEAR"){Skip(c,"RECHECK_"+gate);return;}
                bid=sym.Bid;ask=sym.Ask;requested=d>0?ask:bid;
                stop=StopFor(c,atr);range=RangeFor(c);
                gate=PriceGate(c,bid,ask,stop,range);
                if(gate!="CLEAR"){Skip(c,"RECHECK_"+gate);return;}
                if(!FxPortfolioPolicy.PriceStillNear((bid+ask)/2,c.SignalClose,stop,sym.PipSize)){Skip(c,"RECHECK_SIGNAL_PRICE_MOVED");return;}
                spread=(ask-bid)/sym.PipSize;
                if(!Available(l,out budget,out room,out _,out _)){Skip(c,"RECHECK_PORTFOLIO_EXPOSURE_UNAVAILABLE");return;}
                gate=EntryGate(c,l);if(gate!="CLEAR"){Skip(c,"RECHECK_"+gate);return;}
                double risk=Risk(c,vol,stop,spread,range),margin=sym.GetEstimatedMargin(side,vol);
                allocation=FxPortfolioPolicy.EntryAllocation(budget,Risk(c,sym.VolumeInUnitsMin,stop,spread,range),Own().Length,RiskEquity(Own()),ExecutionTest);
                if(!FxPortfolioPolicy.Fits(vol,sym.VolumeInUnitsMin,MaxVolume(c),risk,margin,allocation,room)||Account.IsLive||!EnableOrders||Maintenance)
                {Skip(c,"RECHECK_RISK_MARGIN_OR_MODE");Print("FX_R20_COST symbol={0} units={1} riskUSD={2:F4} marginUSD={3:F4} budgetUSD={4:F4} roomUSD={5:F4}",sym.Name,vol,risk,margin,budget,room);return;}
                if(!FxLearnedSignal.DirectionRoom(FxLearnedSignal.UsdDirection(c.S.Name,d),SameDollarDirection(c.S.Name,d))){Skip(c,"RECHECK_USD_DIRECTION_CAP");return;}
                double target=stop*c.Plan.RR;
                double netTarget=FxPortfolioPolicy.NetTarget(Money(c,vol,target,false),risk,Money(c,vol,stop,false));
                if(!FxSetupSignal.TargetAllows(netTarget,risk))
                {Skip(c,"NET_TARGET_TOO_SMALL_OR_REWARD_RISK");Print("FX_R20_TARGET_SKIP symbol={0} estimatedNetUSD={1:F3} estimatedRiskUSD={2:F3}",sym.Name,netTarget,risk);return;}
                Print("FX_R20_TARGET_PLAN symbol={0} estimatedNetUSD={1:F3} estimatedRiskUSD={2:F3} stopPips={3:F2} targetPips={4:F2}",sym.Name,netTarget,risk,stop,target);
                // Snapshot account state immediately before order transmission.
                // An unexpected account change is not a definitive local rejection.
                int closedBefore=History.Count;
                double balanceBefore=Account.Balance;
                string positionsBefore=PositionSnapshot(Own());
                _sending=true;var timer=Stopwatch.StartNew();
                if(c.Attempts<long.MaxValue)c.Attempts++;
                c.LastDecision="ORDER_SENT";
                Print("FX_R20_ATTEMPT symbol={0} side={1} units={2} riskUSD={3:F4} marginUSD={4:F4} kind={5}",sym.Name,side,vol,risk,margin,c.Arm);
                var result=ExecuteMarketRangeOrder(side,sym.Name,vol,range,requested,Label,stop,target,c.Arm);
                if(!result.IsSuccessful||result.Position==null)
                {
                    string error=result.Error?.ToString()??"NO_ERROR_CODE";
                    var rejectedLedger=Ledger();
                    bool noFill=FxPortfolioPolicy.DefinitiveNoFill(result.IsSuccessful,result.Position!=null,result.PendingOrder!=null,
                        Isolated(Own())&&positionsBefore==PositionSnapshot(Own()),rejectedLedger.Valid,closedBefore,History.Count,balanceBefore,Account.Balance);
                    string scope=FxPortfolioPolicy.RejectScope(error,noFill);
                    c.LastDecision="BROKER_REJECT_"+scope;
                    if(scope=="SYMBOL_COOLDOWN"&&c.RejectGate.Record(Server.Time,error,noFill))
                    {
                        Print("FX_R20_REJECT symbol={0} error={1} scope={2} confirmedNoFill={3} untilUtc={4:yyyy-MM-ddTHH:mm:ss}Z rejects={5}",
                            sym.Name,error,scope,noFill,c.RejectGate.Until,c.RejectGate.Count);
                    }
                    else
                    {
                        if(scope=="ACCOUNT_DAY")PauseDay("BROKER_"+error);
                        else{LatchHard("AMBIGUOUS_OR_SYSTEM_REJECT_"+error);PauseDay("AMBIGUOUS_OR_SYSTEM_REJECT_"+error);}
                        Print("FX_R20_REJECT symbol={0} error={1} scope={2} confirmedNoFill={3}",sym.Name,error,_hard?"ACCOUNT_HARD":"ACCOUNT_DAY",noFill);
                    }
                    return;
                }
                var p=result.Position;
                c.LastEntryUtc=p.EntryTime;
                if(c.Fills<long.MaxValue)c.Fills++;
                c.LastDecision="FILLED";
                Print("FX_R20_FILL id={0} symbol={1} utc={2:yyyy-MM-ddTHH:mm:ss}Z side={3} units={4} requested={5} fill={6} stopPips={7} rangePips={8} riskUSD={9:F4} marginUSD={10:F4} spreadPips={11} elapsedMs={12:F1}",
                    p.Id,p.SymbolName,p.EntryTime,p.TradeType,p.VolumeInUnits,requested,p.EntryPrice,stop,range,risk,p.Margin,spread,timer.Elapsed.TotalMilliseconds);
                Print("FX_R20_FILL_ARM id={0} kind={1}",p.Id,c.Arm);
                double actualStop=p.StopLoss.HasValue?Math.Abs(p.EntryPrice-p.StopLoss.Value)/sym.PipSize:0;
                double actualRisk=FxPortfolioPolicy.Positive(actualStop)?Risk(c,p.VolumeInUnits,actualStop,spread,range):double.NaN;
                double reserve=Math.Max(risk,actualRisk);
                _reserved[p.Id]=new Reservation{Symbol=p.SymbolName,Buy=p.TradeType==TradeType.Buy,Units=p.VolumeInUnits,Risk=reserve,Range=range,SL=p.StopLoss,TP=p.TakeProfit,Arm=c.Arm};
                var after=Ledger();
                if(!FxPortfolioPolicy.Positive(reserve)||reserve>allocation+.000001||
                    !FxPortfolioPolicy.TargetMatches(d>0,p.EntryPrice,p.TakeProfit,sym.PipSize,sym.TickSize,target)||!FxPortfolioPolicy.FillSafe(sym.Name,p.SymbolName,p.TradeType==side,p.Label==Label,d>0,requested,p.EntryPrice,p.StopLoss,p.TakeProfit,
                    sym.PipSize,sym.TickSize,stop,range,p.VolumeInUnits,vol,p.Margin,room))
                {LatchHard("FILL_PROTECTION_MISMATCH");RequestExit(p.Id,"FILL_PROTECTION_MISMATCH");c.LastDecision="FILL_PROTECTION_MISMATCH";Print("FX R20 FILL/PROTECTION MISMATCH; inspect affected position.");}
                else
                {
                    Print("FX_R20_RESERVE id={0} symbol={1} riskUSD={2:F4} open={3} maxOpen={4}",p.Id,p.SymbolName,reserve,Positions.Count,FxPortfolioPolicy.MaxOpen);
                    // A calendar or account entry gate changing immediately after a valid fill is
                    // not a protection mismatch. Keep broker SL/TP and block new entries as appropriate.
                    var afterReason=FxPortfolioPolicy.RuntimeHardReason(after,Isolated(Own()),Equity);
                    if(afterReason!="NONE")LatchHard(afterReason);
                    if(FxPortfolioPolicy.AccountEmergency(after,Equity))
                    {
                        _accountEmergency=true;LatchHard("ACCOUNT_EQUITY_EMERGENCY");
                        foreach(var pos in Own())RequestExit(pos.Id,"ACCOUNT_EQUITY_EMERGENCY");
                    }
                    string afterGate=FxPortfolioPolicy.R19Gate(c.S.Name,Server.Time,_calendar,_compiled);
                    if(afterGate!="CLEAR")Print("FX_R20_POST_FILL_ENTRY_GATE symbol={0} gate={1}; valid fill retained with SL/TP",c.S.Name,afterGate);
                }
            }
            catch(Exception ex){LatchHard("ORDER_OR_SIZE_EXCEPTION");c.LastDecision="ORDER_OR_SIZE_EXCEPTION";Print("FX R20 ORDER OR SIZE EXCEPTION {0}; inspect positions",ex.GetType().Name);}
            finally{_sending=false;}
        }
        protected override void OnTimer()
        {
            if(!_ready||_sending)return;
            if(Account.IsLive){Stop();return;}
            var s=Ledger();Manage(s);if(!_ready)return;
            if(_clock.Elapsed.TotalSeconds-_lastReport>=300)Report(s);
            if(_clock.Elapsed.TotalSeconds-_lastCompact>=60)Compact(s);
            // Keep signal analysis independent of execution authorization. All order paths still recheck the complete gate.
            var candidates=new List<(Ctx Context,int Direction,double Atr)>();
            foreach(var c in _ctx.Values)
            {
                var d=Scan(c,out var atr);if(d!=0){StartPaper(c,d,atr);candidates.Add((c,d,atr));}
            }
            foreach(var item in candidates.OrderBy(x=>x.Context.LastEntryUtc).ThenBy(x=>x.Context.S.Name))
            {
                var c=item.Context;int d=item.Direction;
                Print("FX_R20_SIGNAL symbol={0} utc={1:yyyy-MM-ddTHH:mm:ss}Z side={2} setup={3} targetR={4} researchQualified={5}",c.S.Name,c.Decision,d>0?"BUY":"SELL",c.Plan.Arm,c.Plan.RR,c.Plan.Qualified);
                string gate=EntryGate(c,Ledger());
                if(gate!="CLEAR"){if(_blockedSignals<long.MaxValue)_blockedSignals++;Skip(c,gate);continue;}
                Enter(c,d,item.Atr);
            }
        }
        protected override void OnStop()
        {
            if(_ready){_ready=false;Timer.Stop();foreach(var c in _ctx.Values)c.S.Tick-=OnQuote;Positions.Closed-=OnClosed;Report(Ledger());}
            Print("FX R20 STOP: verify flat account; stopping robot does not itself close positions.");
        }
    }
}
