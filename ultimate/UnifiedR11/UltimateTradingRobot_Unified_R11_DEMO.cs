using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using cAlgo.API;
using cAlgo.API.Indicators;
using cAlgo.API.Internals;
namespace cAlgo.Robots
{
    // Separate research pilot. Never execute on a real account. No claim of profitable crypto strategy.
    [Robot(TimeZone=TimeZones.UTC,AccessRights=AccessRights.None)]
    public class UltimateTradingRobot_Unified_R11_DEMO : Robot
    {
        private const string Label="ULTIMATE_UNIFIED_R11_DEMO";
        private sealed class Ctx
        {
            public Symbol S;public Bars M5,M15;public ExponentialMovingAverage Fast,Slow,TrendFast,TrendSlow;
            public AverageTrueRange Atr;public CryptoQuoteGuard Feed=new CryptoQuoteGuard();public FeedGuard FxFeed=new FeedGuard();
            public DateTime Decision=DateTime.MinValue;public double LastClose=-100;public long Ticks,Signals,Fills,Attempts,Skips;
            public string LastDecision="NO_SIGNAL_YET";public bool HasExecuted;
            public CryptoRejectGate RejectGate=new CryptoRejectGate();
            public DateTime LastEntryUtc=DateTime.MinValue,LastClosedUtc=DateTime.MinValue;
            public long SampleSignals,SampleFills;
        }
        private sealed class Reservation
        {
            public string Symbol;public bool Buy;public double Units,Risk,Range;
            public double? SL,TP;
        }
        private readonly Dictionary<int,Reservation> _reserved=new Dictionary<int,Reservation>();
        private readonly Dictionary<string,Ctx> _ctx=new Dictionary<string,Ctx>();
        private readonly HashSet<int> _exit=new HashSet<int>(),_probePositions=new HashSet<int>(),_samplePositions=new HashSet<int>();
        private readonly Stopwatch _clock=Stopwatch.StartNew();
        private bool _ready,_hard,_sending,_hardReported;
        private DateTime _paused=DateTime.MinValue;
        private string _pauseReason="NONE";
        private double _lastReport=-100,_openingBalance;
        private string _baselineSignature=null;
        private CalendarGate _calendar,_compiled;
        [Parameter("Enable diagnostic DEMO orders",DefaultValue=false)]
        public bool EnableOrders {get;set;}
        [Parameter("DEMO execution test mode",DefaultValue=true)]
        public bool ExecutionTest {get;set;}
        [Parameter("DEMO expanded sample mode",DefaultValue=false)]
        public bool ExpandedSample {get;set;}
        [Parameter("Total portfolio risk (%) DEMO",DefaultValue=5.0,MinValue=.25,MaxValue=5.0,Step=.25)]
        public double RiskPercent {get;set;}
        [Parameter("Pause and flatten for maintenance",DefaultValue=false)]
        public bool Maintenance {get;set;}
        [Parameter("Reviewed restart",DefaultValue=false)]
        public bool ReviewedRestart {get;set;}
        [Parameter("Clean prior journal UTC date (DEMO handover)",DefaultValue="")]
        public string CleanJournalDate {get;set;}
        [Parameter("Reviewed FX calendar payload",DefaultValue="")]
        public string CalendarPayload {get;set;}
        private bool Fx(Ctx c)=>CryptoPolicy.IsFx(c.S.Name);
        private bool Fresh(Ctx c,double now)=>Fx(c)?c.FxFeed.Fresh(now):c.Feed.Fresh(now);
        private bool Outage(Ctx c,double now)=>Fx(c)?c.FxFeed.Outage(now):c.Feed.Outage(now);
        private bool Ready(Ctx c,double now)=>Fx(c)?c.FxFeed.CanEnter(now,out _):c.Feed.Ready(now);
        private string FeedStatus(Ctx c,double now)=>Fx(c)?(c.FxFeed.CanEnter(now,out var reason)?"READY":reason):c.Feed.Status(now);
        private double StopFor(Ctx c,double bid,double ask,double atr,bool wide)=>Fx(c)?CryptoPolicy.FxStop(atr,c.S.PipSize):CryptoPolicy.StopPips(bid,ask,atr,c.S.PipSize,wide);
        private double RangeFor(Ctx c,double price,double stop)=>Fx(c)?CryptoPolicy.FxRange(c.S.PipSize,c.S.TickSize):CryptoPolicy.RangePips(price,stop,c.S.PipSize,c.S.TickSize);
        private string PriceGate(Ctx c,double bid,double ask,double stop,double range,bool wide)=>Fx(c)?CryptoPolicy.FxPriceBlock(bid,ask,stop,c.S.PipSize,range):CryptoPolicy.PriceBlock(bid,ask,stop,c.S.PipSize,range,wide);
        private double MaxVolume(Ctx c)=>CryptoPolicy.VolumeMax(c.S.Name,c.S.VolumeInUnitsMax);
        private double RiskEquity(Position[] own)=>CryptoPolicy.ConservativeEquity(Account.Balance,Equity,own.Select(x=>x.NetProfit));
        private double Equity=>Account.Equity;
        private bool SampleMode=>CryptoPolicy.SampleEnabled(Account.IsLive,ExecutionTest,ExpandedSample);
        private string SignalKind(bool probe,bool sample)=>probe?"EXECUTION_PROBE":sample?"EXPANDED_SAMPLE":"REFERENCE_SIGNAL";
        private bool ProbePending(Ctx c)=>!Fx(c)&&CryptoPolicy.ProbePending(ExecutionTest,c.HasExecuted);
        private bool Wide(Ctx c,bool probe)=>CryptoPolicy.WideSolProbe(c.S.Name,ExecutionTest,probe);
        private Position[] Own()=>Positions.Where(p=>p.Label==Label&&_ctx.ContainsKey(p.SymbolName)).ToArray();
        private bool Isolated(Position[] own)=>CryptoPolicy.Isolated(own.Select(x=>x.SymbolName),Positions.Count,PendingOrders.Count);
        private bool ReservationMatches(Position p,Reservation res)
            =>CryptoPolicy.SameProtection(p.SymbolName,res.Symbol,p.TradeType==TradeType.Buy,res.Buy,p.VolumeInUnits,res.Units,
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
                    !CryptoPolicy.Positive(res.Risk)||!CryptoPolicy.Positive(pos.Margin))return false;
                var c=_ctx[pos.SymbolName];var sym=c.S;
                if(!Fresh(c,_clock.Elapsed.TotalSeconds))return false;
                double bid=sym.Bid,ask=sym.Ask;
                if(!CryptoPolicy.Positive(bid)||!CryptoPolicy.Positive(ask)||ask<bid)return false;
                double distance=(res.Buy?bid-pos.StopLoss.Value:pos.StopLoss.Value-ask)/sym.PipSize;
                if(!CryptoPolicy.Positive(distance))return false;
                double estimate=Risk(c,pos.VolumeInUnits,distance,(ask-bid)/sym.PipSize,res.Range);
                if(!CryptoPolicy.Positive(estimate))return false;
                risk+=Math.Max(res.Risk,estimate);margin+=pos.Margin;
            }
            return CryptoPolicy.Finite(risk)&&CryptoPolicy.Finite(margin);
        }
        private bool Available(CryptoLedger l,out double budget,out double room,out double usedRisk,out double usedMargin)
        {
            budget=room=0;usedRisk=usedMargin=0;
            var own=Own();double eq=RiskEquity(own);
            if(!l.Valid||!CryptoPolicy.Positive(eq)||!Exposure(own,out usedRisk,out usedMargin))return false;
            // Current equity cannot enlarge the risk budget beyond the reconciled cash balance.
            budget=CryptoPolicy.RemainingRisk(CryptoPolicy.Budget(l,eq,RiskPercent/100,ExecutionTest),usedRisk);
            room=CryptoPolicy.MarginRoom(l,eq,Account.FreeMargin,usedMargin);
            return true;
        }
        private bool TrySeed(double closedNet,out double seed,out string identity)
        {
            seed=CryptoPolicy.InferredSeed(Account.Balance,closedNet);identity="inferred-original-seed";
            try
            {
                int count=0;
                foreach(var tx in Transactions)
                {
                    if(++count>1||tx.Type!=TransactionType.Deposit||tx.Id<=0||tx.Time>Server.Time||
                        !CryptoPolicy.Positive(tx.Amount)||!CryptoPolicy.Positive(tx.Balance)||
                        Math.Abs(tx.Balance-tx.Amount)>.02)return false;
                    if(History.Any(x=>x.EntryTime<=tx.Time)||Positions.Any(p=>p.EntryTime<=tx.Time))return false;
                    seed=tx.Amount;identity=FormattableString.Invariant($"{tx.Id}:{tx.Time.Ticks}:{tx.Amount:R}:{tx.Balance:R}");
                }
                return CryptoPolicy.Positive(seed);
            }
            catch{return false;}
        }
        private CryptoLedger Ledger()
        {
            try
            {
                var all=History.ToArray();
                var h=all.Where(x=>x.Label==Label).ToArray();
                var prior=all.Where(x=>x.Label!=Label).ToArray();
                var own=Own();var now=Server.Time;
                if(prior.Length!=0||!Isolated(own)||h.Any(x=>own.Any(o=>o.Id==x.PositionId))||!TrySeed(all.Sum(x=>x.NetProfit),out var seed,out var seedIdentity)||
                    !CryptoPolicy.TryOpeningBaseline(seed,prior.Select(x=>new CryptoDeal(x.PositionId,x.SymbolName,x.EntryTime,x.ClosingTime,x.NetProfit,x.VolumeInUnits)),
                    h.Select(x=>x.EntryTime).Concat(own.Select(p=>p.EntryTime)),now,out var opening,out var signature))
                    return new CryptoLedger{Valid=false};
                var s=CryptoPolicy.Rebuild(h.Select(x=>new CryptoDeal(x.PositionId,x.SymbolName,x.EntryTime,x.ClosingTime,x.NetProfit,x.VolumeInUnits)),now,opening,ExecutionTest);
                if(!s.Valid||!CryptoPolicy.Reconciled(s.Balance,Account.Balance))
                {s.Valid=false;return s;}
                signature=seedIdentity+"|"+signature;
                if(_baselineSignature==null)
                {
                    _baselineSignature=signature;_openingBalance=opening;
                    Print("UNIFIED_BASELINE openingUSD={0:F2} balanceUSD={1:F2} priorClosed={2} ownClosed={3} seedSource={4} | auto actual-balance sizing; foreign trade history prohibited",opening,Account.Balance,prior.Length,h.Length,seedIdentity.StartsWith("inferred")?"inferred":"broker-deposit");
                }
                else if(_baselineSignature!=signature||Math.Abs(opening-_openingBalance)>.000001)s.Valid=false;
                return s;
            }
            catch{return new CryptoLedger{Valid=false};}
        }
        private bool Open(Ctx c,out double minutes)
        {
            minutes=0;
            try
            {
                if(!c.S.MarketHours.IsOpened())return false;
                minutes=c.S.MarketHours.TimeTillClose().TotalMinutes;return CryptoPolicy.Finite(minutes)&&minutes>0;
            }
            catch{return false;}
        }
        protected override void OnStart()
        {
            if(Account.IsLive||Account.Asset.Name!="USD"||!CryptoPolicy.Finite(RiskPercent)||RiskPercent<.25||RiskPercent>100*CryptoPolicy.RiskLimit(ExecutionTest))
            {Print("UNIFIED BLOCK: isolated USD DEMO only; risk max 5% in execution test and 2% otherwise; never live.");Stop();return;}
            _compiled=CompiledCalendar.Create();_calendar=_compiled;
            if(!string.IsNullOrEmpty(CalendarPayload)&&!ReviewedCalendarPayload.TryParse(CalendarPayload,out _calendar))_calendar=ReviewedCalendarPayload.Invalid();
            if(!_compiled.Valid)_calendar=ReviewedCalendarPayload.Invalid();
            Print("UNIFIED_FX_CALENDAR valid={0} expires={1:yyyy-MM-dd HH:mm} UTC; selected scheduled events; crypto independent",_calendar.Valid,_calendar.ValidUntil);
            foreach(var name in CryptoPolicy.Pairs)
            {
                try
                {
                    var s=Symbols.GetSymbol(name);
                    if(s==null||s.Name!=name||!CryptoPolicy.Positive(s.PipSize)||!CryptoPolicy.Positive(s.TickSize)||
                        !CryptoPolicy.Positive(s.VolumeInUnitsMin)||!CryptoPolicy.Positive(s.VolumeInUnitsStep)||
                        !CryptoPolicy.Positive(s.VolumeInUnitsMax)||s.VolumeInUnitsMax<s.VolumeInUnitsMin||
                        (CryptoPolicy.IsFx(name)&&(Math.Abs(s.PipSize-.0001)>1e-10||s.VolumeInUnitsMin>PortfolioPolicy.MaxUnits||s.VolumeInUnitsStep<1)))
                        throw new InvalidOperationException("missing or invalid exact contract");
                    var c=new Ctx{S=s,M5=MarketData.GetBars(TimeFrame.Minute5,name),M15=MarketData.GetBars(TimeFrame.Minute15,name)};
                    if(c.M5==null||c.M15==null||!CryptoPolicy.Binding(name,s.Name,c.M5.SymbolName,c.M15.SymbolName,c.M5.TimeFrame==TimeFrame.Minute5&&c.M15.TimeFrame==TimeFrame.Minute15))
                        throw new InvalidOperationException("series identity mismatch");
                    c.Fast=Indicators.ExponentialMovingAverage(c.M5.ClosePrices,9);c.Slow=Indicators.ExponentialMovingAverage(c.M5.ClosePrices,20);
                    c.TrendFast=Indicators.ExponentialMovingAverage(c.M15.ClosePrices,20);c.TrendSlow=Indicators.ExponentialMovingAverage(c.M15.ClosePrices,50);
                    c.Atr=Indicators.AverageTrueRange(c.M15,14,MovingAverageType.WilderSmoothing);
                    _ctx.Add(name,c);
                    Print("UNIFIED_SETUP symbol={0} minUnits={1} step={2} maxUnits={3} pip={4} tick={5} m5={6} m15={7}",name,s.VolumeInUnitsMin,s.VolumeInUnitsStep,s.VolumeInUnitsMax,s.PipSize,s.TickSize,c.M5.Count,c.M15.Count);
                }
                catch(Exception ex){Print("UNIFIED_UNAVAILABLE symbol={0} reason={1}; no fallback",name,ex.GetType().Name);}
            }
            if(_ctx.Count!=CryptoPolicy.Pairs.Length){Print("UNIFIED BLOCK: all six exact contracts and independent series required; inspect setup logs.");Stop();return;}
            var own=Own();var ledger=Ledger();
            if(!ledger.Valid||!Isolated(own)){Print("UNIFIED BLOCK: USD DEMO baseline/history not reconciled, other positions/pending orders, or cash movements. Check existing closed history and account isolation; no fixed starting balance required.");Stop();return;}
            _hard=ledger.Hard||(ledger.Total>0&&!ReviewedRestart);
            bool handover=CryptoPolicy.ReviewedHandover(Account.IsLive,ExecutionTest,ReviewedRestart,CleanJournalDate,
                Server.Time,ledger,Equity,own.Length,PendingOrders.Count,Isolated(own));
            if(ledger.Today>0)
            {
                Print("UNIFIED_HANDOVER accepted={0} utcDate={1} today={2} week={3} closedTotal={4} balanceUSD={5:F2} equityUSD={6:F2} open={7} replayHard={8} replayDayBreach={9} | operator must review ALL previous journal faults/cooldowns; history cannot prove prior runtime state",
                    handover,CryptoPolicy.HandoverDate(Server.Time),ledger.Today,ledger.Week,ledger.Total,ledger.Balance,Equity,own.Length,ledger.Hard,ledger.DayBreach);
            }
            if(CryptoPolicy.RestartDayPause(ledger.Today,ledger.DayBreach,own.Length,handover))
                PauseDay(ledger.DayBreach?"REPLAYED_DAILY_LOSS":own.Length>0?"RECOVERED_OPEN_POSITION":"SAME_DAY_RESTART_REVIEW");
            foreach(var p in own)_exit.Add(p.Id);
            foreach(var c in _ctx.Values)
            {
                var closed=History.Where(h=>h.Label==Label&&h.SymbolName==c.S.Name).ToArray();
                c.HasExecuted=closed.Length!=0||own.Any(p=>p.SymbolName==c.S.Name);
                c.LastEntryUtc=closed.Select(h=>h.EntryTime).Concat(own.Where(p=>p.SymbolName==c.S.Name).Select(p=>p.EntryTime)).DefaultIfEmpty(DateTime.MinValue).Max();
                c.LastClosedUtc=closed.Select(h=>h.ClosingTime).DefaultIfEmpty(DateTime.MinValue).Max();
                c.S.Tick+=OnQuote;
            }
            Positions.Closed+=OnClosed;_ready=true;Timer.Start(1);
            Print("UNIFIED R11 DEMO host={0} pairs={1} enabled={2} maintenance={3} | 6 shared positions, 300/day 2100/week total (FX<=1500); never live.",SymbolName,string.Join(",",_ctx.Keys),EnableOrders,Maintenance);
            Print("UNIFIED_R11_TEST mode={0} portfolioRiskPct={1:F2} dailyPct={2:F2} hardDrawdownPct=10 | first execution probe per pair, aligned closed bars, min volume, no live trading.",ExecutionTest,RiskPercent,100*CryptoPolicy.DailyLossLimit(ExecutionTest));
            Print("UNIFIED_SAMPLE_MODE enabled={0} | optional DEMO continuation arm, minimum volume, 15m per-symbol cooldown, 45m exit request; reference crossover unchanged",SampleMode);
            Report(ledger);
        }
        private void OnQuote(SymbolTickEventArgs e)
        {
            if(!_ready||Account.IsLive||!_ctx.TryGetValue(e.SymbolName,out var c))return;
            bool seen=Fx(c)?c.FxFeed.Observe(Server.Time,_clock.Elapsed.TotalSeconds,e.Bid,e.Ask,c.S.PipSize):
                c.Feed.Observe(Server.Time,_clock.Elapsed.TotalSeconds,e.Bid,e.Ask,Wide(c,ProbePending(c)));
            if(seen)
            {if(c.Ticks<long.MaxValue)c.Ticks++;if(c.Ticks==1)Print("UNIFIED_FIRST_QUOTE symbol={0} utc={1:yyyy-MM-ddTHH:mm:ss}Z",e.SymbolName,Server.Time);}
            if(Fx(c)&&c.FxFeed.ConsumeRecoveryExit())
                foreach(var pos in Own().Where(x=>x.SymbolName==c.S.Name))_exit.Add(pos.Id);
        }
        private void OnClosed(PositionClosedEventArgs e)
        {
            var p=e.Position;if(p.Label!=Label||!_ctx.ContainsKey(p.SymbolName))return;
            _exit.Remove(p.Id);_reserved.Remove(p.Id);
            var ctx=_ctx[p.SymbolName];
            ctx.LastClosedUtc=Server.Time;
            bool probe=_probePositions.Remove(p.Id),sample=_samplePositions.Remove(p.Id);
            if(probe)Print("UNIFIED_EXECUTION_PROBE_CLOSED id={0} symbol={1} | execution evidence only",p.Id,p.SymbolName);
            var h=History.FindByPositionId(p.Id).LastOrDefault();
            if(h==null){Print("UNIFIED_CLOSE id={0} ledger not visible; check History",p.Id);return;}
            Print("UNIFIED_CLOSE id={0} symbol={1} utc={2:yyyy-MM-ddTHH:mm:ss}Z units={3} netUSD={4:F4} grossUSD={5:F4} commissionUSD={6:F4} swapUSD={7:F4} reason={8}",
                p.Id,p.SymbolName,h.ClosingTime,h.VolumeInUnits,h.NetProfit,h.GrossProfit,h.Commissions,h.Swap,e.Reason);
            Print("UNIFIED_TRADE_ARM id={0} symbol={1} kind={2} netUSD={3:F4}",p.Id,p.SymbolName,probe||sample?SignalKind(probe,sample):"REFERENCE_OR_RECOVERED",h.NetProfit);
        }
        private void Report(CryptoLedger s)
        {
            _lastReport=_clock.Elapsed.TotalSeconds;
            foreach(var c in _ctx.Values)
            {
                var open=Open(c,out var left);
                Print("UNIFIED_STATUS symbol={0} open={1} minutesLeft={2:F1} quoteReady={3} ticks={4} m5={5} m15={6} signals={7} fills={8} spreadBps={9:F2}",
                    c.S.Name,open,left,Ready(c,_lastReport),c.Ticks,c.M5.Count,c.M15.Count,c.Signals,c.Fills,CryptoPolicy.SpreadBps(c.S.Bid,c.S.Ask));
                Print("UNIFIED_DIAGNOSTIC symbol={0} quoteState={1} attempts={2} skips={3} lastDecision={4} ordersEnabled={5} dayPaused={6}",
                    c.S.Name,FeedStatus(c,_lastReport),c.Attempts,c.Skips,c.LastDecision,EnableOrders,_paused==Server.Time.Date);
                Print("UNIFIED_TEST_STATUS symbol={0} probePending={1} hasExecuted={2} spreadLimitBps={3} probeVolume=MINIMUM",c.S.Name,ProbePending(c),c.HasExecuted,Fx(c)?0:CryptoPolicy.EntrySpreadLimit(Wide(c,ProbePending(c))));
                if(Fx(c))Print("UNIFIED_FX_STATUS symbol={0} gate={1} spreadPips={2:F2}",c.S.Name,CryptoPolicy.FxEntryGate(c.S.Name,Server.Time,_calendar,_compiled),(c.S.Ask-c.S.Bid)/c.S.PipSize);
                Print("UNIFIED_SYMBOL_GATE symbol={0} blocked={1} untilUtc={2:yyyy-MM-ddTHH:mm:ss}Z rejectsOnRecordedDay={3} lastError={4}",
                    c.S.Name,c.RejectGate.Blocked(Server.Time),c.RejectGate.Until,c.RejectGate.Count,c.RejectGate.LastError);
                Print("UNIFIED_SAMPLE_STATUS symbol={0} enabled={1} continuationSignals={2} continuationFills={3} lastEntryUtc={4:yyyy-MM-ddTHH:mm:ss}Z lastCloseUtc={5:yyyy-MM-ddTHH:mm:ss}Z",
                    c.S.Name,SampleMode,c.SampleSignals,c.SampleFills,c.LastEntryUtc,c.LastClosedUtc);
                Preflight(c,s);
            }
            Print("UNIFIED_GLOBAL_GATE dayPaused={0} reason={1} hard={2}",_paused==Server.Time.Date,_paused==Server.Time.Date?_pauseReason:"NONE",_hard);
            // Replayed closed trades counted by entry date, plus any currently open own trade.
            // Daily and weekly counts include open trades, not just history.
            var reportUtc=Server.Time;var own=Own();
            int dayUsed=s.Today+own.Count(x=>x.EntryTime.Date==reportUtc.Date);
            int weekUsed=s.Week+own.Count(x=>CryptoPolicy.Monday(x.EntryTime)==CryptoPolicy.Monday(reportUtc));
            int fxUsed=s.FxWeek+own.Count(x=>CryptoPolicy.IsFx(x.SymbolName)&&CryptoPolicy.Monday(x.EntryTime)==CryptoPolicy.Monday(reportUtc));
            Print("UNIFIED_FX_LIMITS weekUsed={0} weekMax={1}",fxUsed,CryptoPolicy.MaxFxWeekly);
            foreach(var pair in CryptoPolicy.Pairs)
            {
                var rows=History.Where(h=>h.Label==Label&&h.SymbolName==pair&&CryptoPolicy.Monday(h.ClosingTime)==CryptoPolicy.Monday(reportUtc)).ToArray();
                Print("UNIFIED_PAIR_WEEK symbol={0} closed={1} wins={2} losses={3} netUSD={4:F4} grossUSD={5:F4} commissionUSD={6:F4} swapUSD={7:F4}",
                    pair,rows.Length,rows.Count(x=>x.NetProfit>0),rows.Count(x=>x.NetProfit<0),rows.Sum(x=>x.NetProfit),rows.Sum(x=>x.GrossProfit),rows.Sum(x=>x.Commissions),rows.Sum(x=>x.Swap));
            }
            Print("UNIFIED_TRADE_LIMITS utc={0:yyyy-MM-ddTHH:mm:ss}Z ledgerValid={1} dayUsed={2} dayMax={3} weekUsed={4} weekMax={5} | ceilings, not quotas",
                reportUtc,s.Valid,dayUsed,CryptoPolicy.MaxDaily,weekUsed,CryptoPolicy.MaxWeekly);
            Print("UNIFIED_REPORT utc={0:yyyy-MM-ddTHH:mm:ss}Z valid={1} hard={2} balanceUSD={3:F4} equityUSD={4:F4} weekNet={5:F4} dayNet={6:F4} total={7} open={8} maintenance={9}",
                Server.Time,s.Valid,_hard,s.Balance,Equity,s.WeekNet,s.DayNet,s.Total,Positions.Count,Maintenance);
            bool exposureValid=Available(s,out var budget,out var room,out var usedRisk,out var usedMargin);
            Print("UNIFIED_CAPITAL balanceUSD={0:F2} equityUSD={1:F2} freeMarginUSD={2:F2} riskBudgetUSD={3:F3} marginRoomUSD={4:F3}",Account.Balance,Account.Equity,Account.FreeMargin,budget,room);
            Print("UNIFIED_PORTFOLIO open={0} maxOpen={1} exposureValid={2} reservedRiskUSD={3:F3} remainingRiskUSD={4:F3} usedMarginUSD={5:F3} remainingMarginUSD={6:F3}",
                own.Length,CryptoPolicy.MaxOpen,exposureValid,usedRisk,budget,usedMargin,room);
        }
        private void PauseDay(string reason)
        {
            // Do not lose the original cause of the day's account-wide pause.
            if(_paused!=Server.Time.Date)
            {
                _paused=Server.Time.Date;_pauseReason=reason;
                Print("UNIFIED_DAY_PAUSE utc={0:yyyy-MM-ddTHH:mm:ss}Z reason={1}",Server.Time,reason);
            }
        }
        private void Manage(CryptoLedger s)
        {
            var own=Own();double eq=Equity,now=_clock.Elapsed.TotalSeconds;
            if(!s.Valid||!Isolated(own)||s.Hard||!CryptoPolicy.Positive(eq)||eq<=CryptoPolicy.Floor(s.Peak))_hard=true;
            if(CryptoPolicy.DailyLossBreach(s,RiskEquity(own),ExecutionTest))PauseDay("DAILY_LOSS_OR_EQUITY");
            foreach(var p in own)
                if(!_exit.Contains(p.Id)&&(!_reserved.TryGetValue(p.Id,out var res)||!ReservationMatches(p,res)))
                {_hard=true;_exit.Add(p.Id);Print("UNIFIED_RESERVATION_MISMATCH id={0}; no new orders",p.Id);}
            foreach(var p in own)
            {
                var c=_ctx[p.SymbolName];bool open=Open(c,out var left);
                if(_hard||_paused==Server.Time.Date||Maintenance||!EnableOrders||!p.StopLoss.HasValue||!p.TakeProfit.HasValue||
                    Outage(c,now)||CryptoPolicy.FxExit(p.SymbolName,Server.Time,p.EntryTime,_calendar,_compiled)||CryptoPolicy.TimeExit(Server.Time,p.EntryTime,open,left)||CryptoPolicy.ProbeTimeExit(Server.Time,p.EntryTime,_probePositions.Contains(p.Id))||
                    CryptoPolicy.SampleTimeExit(Server.Time,p.EntryTime,_samplePositions.Contains(p.Id)))_exit.Add(p.Id);
                if(!_exit.Contains(p.Id)||!open||!Fresh(c,now)||now-c.LastClose<10||Account.IsLive)continue;
                c.LastClose=now;
                try{var r=ClosePosition(p);Print("UNIFIED_EXIT id={0} success={1} error={2}",p.Id,r.IsSuccessful,r.Error);}
                catch(Exception ex){_hard=true;Print("UNIFIED_EXIT_EXCEPTION id={0} type={1}",p.Id,ex.GetType().Name);}
            }
            if(_hard&&Own().Length==0&&!_hardReported)
            {_hardReported=true;Print("UNIFIED HARD LATCH: no more orders; monitoring stays active. Review before any restart.");}
        }
        private int Scan(Ctx c,out double atr,out bool probe,out bool sample)
        {
            atr=0;probe=false;sample=false;var now=Server.Time;
            if(!Ready(c,_clock.Elapsed.TotalSeconds)||c.M5.Count<102||c.M15.Count<101)return 0;
            int i=c.M5.Count-2,j=c.M15.Count-2;
            var decision=c.M5.OpenTimes[i].AddMinutes(5);
            if(decision<=c.Decision||now<decision||(now-decision).TotalSeconds>30||c.M5.OpenTimes[i+1]!=decision||
                c.M5.OpenTimes[i]-c.M5.OpenTimes[i-1]!=TimeSpan.FromMinutes(5))return 0;
            var trendClose=c.M15.OpenTimes[j].AddMinutes(15);
            if(trendClose>decision||decision-trendClose>=TimeSpan.FromMinutes(15)||c.M15.OpenTimes[j+1]!=trendClose||
                c.M15.OpenTimes[j]-c.M15.OpenTimes[j-1]!=TimeSpan.FromMinutes(15))return 0;
            c.Decision=decision;
            double f=c.Fast.Result[i],oldF=c.Fast.Result[i-1],s=c.Slow.Result[i],oldS=c.Slow.Result[i-1],tf=c.TrendFast.Result[j],ts=c.TrendSlow.Result[j];
            atr=c.Atr.Result[j];
            if(new[]{f,oldF,s,oldS,tf,ts,atr}.Any(v=>!CryptoPolicy.Positive(v)))return 0;
            if(Fx(c))
            {
                int fx=TrendSignalRules.Direction(tf,ts,c.M15.ClosePrices[j],f,s,oldF,
                    c.M5.OpenPrices[i],c.M5.ClosePrices[i],c.M5.ClosePrices[i-1],c.M5.HighPrices[i-1],c.M5.LowPrices[i-1],out _);
                if(fx==0&&SampleMode&&CryptoPolicy.SampleCooldown(decision,c.LastClosedUtc))
                {
                    fx=CryptoPolicy.SampleDirection(f,s,tf,ts,c.M5.ClosePrices[i],c.M5.OpenPrices[i],c.M5.ClosePrices[i-1]);
                    sample=fx!=0;
                    if(sample&&c.SampleSignals<long.MaxValue)c.SampleSignals++;
                }
                if(fx!=0&&c.Signals<long.MaxValue)c.Signals++;
                return fx;
            }
            // Fixed reference EMA crossover, not an optimized or profitable strategy.
            probe=ProbePending(c);
            int d=probe?CryptoPolicy.ProbeDirection(f,s,tf,ts,c.M5.ClosePrices[i]):
                oldF<=oldS&&f>s&&tf>ts?1:oldF>=oldS&&f<s&&tf<ts?-1:0;
            if(d==0&&!probe&&SampleMode&&CryptoPolicy.SampleCooldown(decision,c.LastClosedUtc))
            {
                d=CryptoPolicy.SampleDirection(f,s,tf,ts,c.M5.ClosePrices[i],c.M5.OpenPrices[i],c.M5.ClosePrices[i-1]);
                sample=d!=0;
                if(sample&&c.SampleSignals<long.MaxValue)c.SampleSignals++;
            }
            if(d!=0&&c.Signals<long.MaxValue)c.Signals++;
            return d;
        }
        private double Risk(Ctx c,double volume,double stop,double spread,double range)
            =>c.S.AmountRisked(volume,stop+2*spread+2*range)+CryptoPolicy.Fee(c.S.Name,volume);
        // Read-only estimate: current quote and latest closed ATR, not a signal and never an order.
        private void Preflight(Ctx c,CryptoLedger l)
        {
            try
            {
                if(c.M15.Count<101){Print("UNIFIED_PREFLIGHT symbol={0} reason=HISTORY_NOT_READY",c.S.Name);return;}
                var sym=c.S;bool wide=Wide(c,ProbePending(c));double atr=c.Atr.Result[c.M15.Count-2],bid=sym.Bid,ask=sym.Ask;
                double stop=StopFor(c,bid,ask,atr,wide);
                double range=RangeFor(c,ask,stop);
                string gate=PriceGate(c,bid,ask,stop,range,wide);
                if(!Available(l,out var budget,out var room,out _,out _)){Print("UNIFIED_PREFLIGHT symbol={0} reason=PORTFOLIO_EXPOSURE_UNAVAILABLE",sym.Name);return;}
                if(gate!="CLEAR"){Print("UNIFIED_PREFLIGHT symbol={0} priceGate={1} spreadBps={2:F2} budgetUSD={3:F3} roomUSD={4:F3}",sym.Name,gate,CryptoPolicy.SpreadBps(bid,ask),budget,room);return;}
                double spread=(ask-bid)/sym.PipSize,min=sym.VolumeInUnitsMin,minRisk=Risk(c,min,stop,spread,range);
                double buyMargin=sym.GetEstimatedMargin(TradeType.Buy,min),sellMargin=sym.GetEstimatedMargin(TradeType.Sell,min);
                Print("UNIFIED_PREFLIGHT symbol={0} hypotheticalOnly=True minUnits={1} minRiskUSD={2:F4} minBuyMarginUSD={3:F4} minSellMarginUSD={4:F4} budgetUSD={5:F3} roomUSD={6:F3} buyFits={7} sellFits={8}",
                    sym.Name,min,minRisk,buyMargin,sellMargin,budget,room,
                    CryptoPolicy.Fits(min,min,MaxVolume(c),minRisk,buyMargin,budget,room),
                    CryptoPolicy.Fits(min,min,MaxVolume(c),minRisk,sellMargin,budget,room));
            }
            catch(Exception ex){Print("UNIFIED_PREFLIGHT symbol={0} estimateUnavailable={1}",c.S.Name,ex.GetType().Name);}
        }
        private void Skip(Ctx c,string reason)
        {
            if(c.Skips<long.MaxValue)c.Skips++;
            c.LastDecision=reason;
            Print("UNIFIED_SKIP symbol={0} signalUtc={1:yyyy-MM-ddTHH:mm:ss}Z reason={2}",c.S.Name,c.Decision,reason);
        }
        private string EntryGate(Ctx c,CryptoLedger l)
        {
            bool market=Open(c,out var left)&&CryptoPolicy.SessionAllows(true,left);
            var own=Own();
            string gate=CryptoPolicy.EntryBlock(Account.IsLive,EnableOrders,Maintenance,l.Valid,_hard||l.Hard,_paused==Server.Time.Date||l.DayBreach,
                market&&Isolated(own)&&Ready(c,_clock.Elapsed.TotalSeconds)&&!(Server.Time.Hour==23&&Server.Time.Minute>=50),
                Positions.Count,PendingOrders.Count,l.Today+own.Count(x=>x.EntryTime.Date==Server.Time.Date),
                l.Week+own.Count(x=>CryptoPolicy.Monday(x.EntryTime)==CryptoPolicy.Monday(Server.Time)),own.Any(x=>x.SymbolName==c.S.Name));
            if(gate=="MARKET_OR_FEED_GATE")
            {
                if(!market)return "MARKET_CLOSED_OR_NEAR_CLOSE";
                if(!Isolated(own))return "ACCOUNT_NOT_ISOLATED";
                if(!Ready(c,_clock.Elapsed.TotalSeconds))return FeedStatus(c,_clock.Elapsed.TotalSeconds);
                return "UTC_ROLLOVER";
            }
            if(gate!="CLEAR")return gate;
            string fxGate=CryptoPolicy.FxEntryGate(c.S.Name,Server.Time,_calendar,_compiled);
            if(fxGate!="CLEAR")return fxGate;
            if(Fx(c)&&!CryptoPolicy.FxWeekAllows(l.FxWeek+own.Count(x=>CryptoPolicy.IsFx(x.SymbolName)&&CryptoPolicy.Monday(x.EntryTime)==CryptoPolicy.Monday(Server.Time))))return "FX_WEEKLY_CAP";
            if(c.RejectGate.Blocked(Server.Time))return "SYMBOL_REJECT_COOLDOWN";
            if(_sending||_exit.Count!=0)return "ORDER_OR_EXIT_IN_PROGRESS";
            if(Server.Time<c.Decision||(Server.Time-c.Decision).TotalSeconds>30)return "SIGNAL_EXPIRED";
            return "CLEAR";
        }
        private void Enter(Ctx c,int d,double atr,bool probe,bool sample)
        {
            bool wide=Wide(c,probe);
            if(probe&&!ProbePending(c)){Skip(c,"PROBE_ALREADY_EXECUTED");return;}
            if(sample&&(!SampleMode||probe||!CryptoPolicy.SampleCooldown(c.Decision,c.LastClosedUtc))){Skip(c,"SAMPLE_MODE_OR_COOLDOWN");return;}
            var l=Ledger();string gate=EntryGate(c,l);
            if(gate!="CLEAR"){Skip(c,gate);return;}
            var sym=c.S;var side=d>0?TradeType.Buy:TradeType.Sell;
            double bid=sym.Bid,ask=sym.Ask,stop=StopFor(c,bid,ask,atr,wide);
            double requested=d>0?ask:bid,range=RangeFor(c,requested,stop);
            gate=PriceGate(c,bid,ask,stop,range,wide);
            if(gate!="CLEAR"){Skip(c,gate);return;}
            double spread=(ask-bid)/sym.PipSize;
            if(!Available(l,out var budget,out var room,out _,out _)){Skip(c,"PORTFOLIO_EXPOSURE_UNAVAILABLE");return;}
            if(budget<=CryptoPolicy.FeeReserve||room<=0)
            {Skip(c,"INSUFFICIENT_CAPITAL_OR_MARGIN");Print("UNIFIED_COST symbol={0} budgetUSD={1:F4} roomUSD={2:F4}",sym.Name,budget,room);return;}
            try
            {
                double minEstimate=Risk(c,sym.VolumeInUnitsMin,stop,spread,range);
                double allocation=probe||sample?budget:CryptoPolicy.AllocationBudget(budget,minEstimate,Own().Length);
                double raw=allocation>CryptoPolicy.FeeReserve?sym.VolumeForFixedRisk(allocation-CryptoPolicy.FeeReserve,stop+2*spread+2*range):0;
                double vol=CryptoPolicy.Size(probe||sample?Math.Min(raw,sym.VolumeInUnitsMin):raw,sym.VolumeInUnitsMin,MaxVolume(c),sym.VolumeInUnitsStep,allocation,room,
                    v=>sym.NormalizeVolumeInUnits(v,RoundingMode.Down),v=>Risk(c,v,stop,spread,range),v=>sym.GetEstimatedMargin(side,v));
                if(vol<=0)
                {
                    double min=sym.VolumeInUnitsMin,minRisk=Risk(c,min,stop,spread,range),minMargin=sym.GetEstimatedMargin(side,min);
                    Skip(c,CryptoPolicy.MinimumBlock(raw,min,minRisk,minMargin,budget,room));
                    Print("UNIFIED_COST symbol={0} rawUnits={1} minUnits={2} minRiskUSD={3:F4} minMarginUSD={4:F4} budgetUSD={5:F4} roomUSD={6:F4} spreadBps={7:F2}",sym.Name,raw,min,minRisk,minMargin,budget,room,CryptoPolicy.SpreadBps(bid,ask));
                    return;
                }
                l=Ledger();gate=EntryGate(c,l);if(gate!="CLEAR"){Skip(c,"RECHECK_"+gate);return;}
                bid=sym.Bid;ask=sym.Ask;requested=d>0?ask:bid;
                stop=StopFor(c,bid,ask,atr,wide);range=RangeFor(c,requested,stop);
                gate=PriceGate(c,bid,ask,stop,range,wide);
                if(gate!="CLEAR"){Skip(c,"RECHECK_"+gate);return;}
                spread=(ask-bid)/sym.PipSize;
                if(!Available(l,out budget,out room,out _,out _)){Skip(c,"RECHECK_PORTFOLIO_EXPOSURE_UNAVAILABLE");return;}
                gate=EntryGate(c,l);if(gate!="CLEAR"){Skip(c,"RECHECK_"+gate);return;}
                double risk=Risk(c,vol,stop,spread,range),margin=sym.GetEstimatedMargin(side,vol);
                if(!CryptoPolicy.Fits(vol,sym.VolumeInUnitsMin,MaxVolume(c),risk,margin,budget,room)||Account.IsLive||!EnableOrders||Maintenance)
                {Skip(c,"RECHECK_RISK_MARGIN_OR_MODE");Print("UNIFIED_COST symbol={0} units={1} riskUSD={2:F4} marginUSD={3:F4} budgetUSD={4:F4} roomUSD={5:F4}",sym.Name,vol,risk,margin,budget,room);return;}
                // Snapshot account state immediately before order transmission.
                // An unexpected account change is not a definitive local rejection.
                int closedBefore=History.Count;
                double balanceBefore=Account.Balance;
                string positionsBefore=PositionSnapshot(Own());
                _sending=true;var timer=Stopwatch.StartNew();
                if(c.Attempts<long.MaxValue)c.Attempts++;
                c.LastDecision="ORDER_SENT";
                Print("UNIFIED_ATTEMPT symbol={0} side={1} units={2} riskUSD={3:F4} marginUSD={4:F4} kind={5}",sym.Name,side,vol,risk,margin,SignalKind(probe,sample));
                var result=ExecuteMarketRangeOrder(side,sym.Name,vol,range,requested,Label,stop,stop*1.5,SignalKind(probe,sample));
                if(!result.IsSuccessful||result.Position==null)
                {
                    string error=result.Error?.ToString()??"NO_ERROR_CODE";
                    var rejectedLedger=Ledger();
                    bool noFill=CryptoPolicy.DefinitiveNoFill(result.IsSuccessful,result.Position!=null,result.PendingOrder!=null,
                        Isolated(Own())&&positionsBefore==PositionSnapshot(Own()),rejectedLedger.Valid,closedBefore,History.Count,balanceBefore,Account.Balance);
                    string scope=CryptoPolicy.RejectScope(error,noFill);
                    c.LastDecision="BROKER_REJECT_"+scope;
                    if(scope=="SYMBOL_COOLDOWN"&&c.RejectGate.Record(Server.Time,error,noFill))
                    {
                        Print("UNIFIED_REJECT symbol={0} error={1} scope={2} confirmedNoFill={3} untilUtc={4:yyyy-MM-ddTHH:mm:ss}Z rejects={5}",
                            sym.Name,error,scope,noFill,c.RejectGate.Until,c.RejectGate.Count);
                    }
                    else
                    {
                        if(scope=="ACCOUNT_DAY")PauseDay("BROKER_"+error);
                        else{_hard=true;PauseDay("AMBIGUOUS_OR_SYSTEM_REJECT_"+error);}
                        Print("UNIFIED_REJECT symbol={0} error={1} scope={2} confirmedNoFill={3}",sym.Name,error,_hard?"ACCOUNT_HARD":"ACCOUNT_DAY",noFill);
                    }
                    return;
                }
                var p=result.Position;
                c.HasExecuted=true;c.LastEntryUtc=p.EntryTime;
                if(sample){_samplePositions.Add(p.Id);if(c.SampleFills<long.MaxValue)c.SampleFills++;Print("UNIFIED_SAMPLE_FILLED id={0} symbol={1} | experimental continuation minimum volume",p.Id,p.SymbolName);}
                if(probe){_probePositions.Add(p.Id);Print("UNIFIED_EXECUTION_PROBE_FILLED id={0} symbol={1} | minimum volume, not strategy validation",p.Id,p.SymbolName);}
                if(c.Fills<long.MaxValue)c.Fills++;
                c.LastDecision="FILLED";
                Print("UNIFIED_FILL id={0} symbol={1} utc={2:yyyy-MM-ddTHH:mm:ss}Z side={3} units={4} requested={5} fill={6} stopPips={7} rangePips={8} riskUSD={9:F4} marginUSD={10:F4} spreadPips={11} elapsedMs={12:F1}",
                    p.Id,p.SymbolName,p.EntryTime,p.TradeType,p.VolumeInUnits,requested,p.EntryPrice,stop,range,risk,p.Margin,spread,timer.Elapsed.TotalMilliseconds);
                Print("UNIFIED_FILL_ARM id={0} kind={1}",p.Id,SignalKind(probe,sample));
                double actualStop=p.StopLoss.HasValue?Math.Abs(p.EntryPrice-p.StopLoss.Value)/sym.PipSize:0;
                double actualRisk=CryptoPolicy.Positive(actualStop)?Risk(c,p.VolumeInUnits,actualStop,spread,range):double.NaN;
                double reserve=Math.Max(risk,actualRisk);
                _reserved[p.Id]=new Reservation{Symbol=p.SymbolName,Buy=p.TradeType==TradeType.Buy,Units=p.VolumeInUnits,Risk=reserve,Range=range,SL=p.StopLoss,TP=p.TakeProfit};
                var after=Ledger();
                if(!CryptoPolicy.Positive(reserve)||reserve>budget+.000001||!CryptoPolicy.FillSafe(sym.Name,p.SymbolName,p.TradeType==side,p.Label==Label,d>0,requested,p.EntryPrice,p.StopLoss,p.TakeProfit,
                    sym.PipSize,sym.TickSize,stop,range,p.VolumeInUnits,vol,p.Margin,room)||!after.Valid||!Isolated(Own())||
                    !CryptoPolicy.Positive(Equity)||Equity<=CryptoPolicy.Floor(after.Peak)||
                    CryptoPolicy.FxEntryGate(c.S.Name,Server.Time,_calendar,_compiled)!="CLEAR")
                {_hard=true;_exit.Add(p.Id);c.LastDecision="FILL_PROTECTION_MISMATCH";Print("UNIFIED FILL/PROTECTION MISMATCH; inspect positions.");}
                else Print("UNIFIED_RESERVE id={0} symbol={1} riskUSD={2:F4} open={3} maxOpen={4}",p.Id,p.SymbolName,reserve,Positions.Count,CryptoPolicy.MaxOpen);
            }
            catch(Exception ex){_hard=true;c.LastDecision="ORDER_OR_SIZE_EXCEPTION";Print("UNIFIED ORDER OR SIZE EXCEPTION {0}; inspect positions",ex.GetType().Name);}
            finally{_sending=false;}
        }
        protected override void OnTimer()
        {
            if(!_ready||_sending)return;
            if(Account.IsLive){Stop();return;}
            var s=Ledger();Manage(s);if(!_ready)return;
            if(_clock.Elapsed.TotalSeconds-_lastReport>=300)Report(s);
            if(_hard)return;
            foreach(var c in _ctx.Values.OrderBy(x=>!ProbePending(x)).ThenBy(x=>SampleMode?x.LastEntryUtc:DateTime.MinValue).ThenBy(x=>x.S.Name))
            {
                var d=Scan(c,out var atr,out var probe,out var sample);if(d==0)continue;
                Print("UNIFIED_SIGNAL symbol={0} utc={1:yyyy-MM-ddTHH:mm:ss}Z side={2} demoOrdersEnabled={3} kind={4}",c.S.Name,c.Decision,d>0?"BUY":"SELL",EnableOrders,SignalKind(probe,sample));
                Enter(c,d,atr,probe,sample);
                // Local rejects must not terminate the scan for other instruments.
                if(_hard||_paused==Server.Time.Date)break;
            }
        }
        protected override void OnStop()
        {
            if(_ready){_ready=false;Timer.Stop();foreach(var c in _ctx.Values)c.S.Tick-=OnQuote;Positions.Closed-=OnClosed;Report(Ledger());}
            Print("UNIFIED STOP: verify flat account; stopping robot does not itself close positions.");
        }
    }
}
