using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using cAlgo.API;
using cAlgo.API.Indicators;
using cAlgo.API.Internals;
namespace cAlgo.Robots
{
    // DEMO diagnostic only: the reference entry rule has NOT passed the profitability gate.
    [Robot(TimeZone=TimeZones.UTC,AccessRights=AccessRights.None)]
    public class UltimateTradingRobot_PortfolioPilot : Robot
    {
        private const string Label="ULTIMATE_PORTFOLIO_PILOT_DEMO";
        private sealed class Context
        {
            public Symbol Symbol;
            public Bars M5,M15;
            public ExponentialMovingAverage F,S,TF,TS;
            public AverageTrueRange Atr;
            public FeedGuard Feed=new FeedGuard();
            public DateTime Decision=DateTime.MinValue,LastClose=DateTime.MinValue;
            public long ValidTicks,ScannedBars,Signals,Fills;
            public string LastFeedStatus="";
        }
        private sealed class Candidate
        {
            public Context C;public int D;public double Stop,Spread;public DateTime Time;
        }
        private readonly Dictionary<string,Context> _contexts=new Dictionary<string,Context>();
        private readonly Dictionary<int,double> _planned=new Dictionary<int,double>();
        private readonly HashSet<int> _close=new HashSet<int>();
        private readonly Stopwatch _clock=Stopwatch.StartNew();
        private bool _ready,_hard,_sending;
        private double _lastPairReport=-1;
        private DateTime _paused=DateTime.MinValue,_lastReport=DateTime.MinValue;
        private CalendarGate _calendar,_compiled;
        private double _peakEq,_dd;
        private int _fillCount,_rejectCount;
        private string _initialWithdrawalKey="";
        private bool _fundingReview;
        private readonly WithdrawalFlatClock _withdrawalFlatClock=new WithdrawalFlatClock();
        private double _observedWithdrawn;
        private string _lastWithdrawalState="";
        [Parameter("Enable diagnostic DEMO orders",DefaultValue=false)]
        public bool EnableOrders {get;set;}
        [Parameter("Risk per trade (%) diagnostic",DefaultValue=5.0,MinValue=0.5,MaxValue=10.0,Step=0.5)]
        public double RiskPercent {get;set;}
        [Parameter("Reviewed restart",DefaultValue=false)]
        public bool ReviewedRestart {get;set;}
        [Parameter("Pause for manual withdrawal",DefaultValue=false)]
        public bool WithdrawalMaintenance {get;set;}
        [Parameter("Reviewed withdrawal key (from Journal)",DefaultValue="")]
        public string ReviewedWithdrawalKey {get;set;}
        [Parameter("Reviewed calendar payload",DefaultValue="")]
        public string CalendarPayload {get;set;}
        private double Equity=>PortfolioPolicy.VirtualStart+Account.Equity-PortfolioPolicy.ActualStart;
        private bool PairCalendarAllowed(string pair,int minutes)=>PortfolioPolicy.CalendarScopeAllows(pair,CompiledCalendar.PortfolioSourcesReviewed,
            Server.Time,CompiledCalendar.PortfolioReviewFrom,CompiledCalendar.PortfolioReviewUntil,minutes);
        private bool CalendarBlocked(int minutes)=>ReviewedCalendarPayload.Blocked(_calendar,_compiled,Server.Time,minutes,out _);
        private Position[] Own()=>Positions.Where(p=>p.Label==Label&&_contexts.ContainsKey(p.SymbolName)).ToArray();
        private bool Isolated(Position[] own)=>Positions.Count==own.Length&&PendingOrders.Count==0&&own.Length<=PortfolioPolicy.MaxOpen&&own.Select(p=>p.SymbolName).Distinct().Count()==own.Length;
        private PortfolioLedger Ledger()
        {
            var h=History.Where(x=>x.Label==Label&&PortfolioPolicy.Pairs.Contains(x.SymbolName)).ToArray();
            PortfolioLedger s;
            try
            {
                var movements=new List<CashMovement>();
                foreach(var tx in Transactions)
                {
                    int kind=tx.Type==TransactionType.Deposit?1:tx.Type==TransactionType.Withdrawal?-1:0;
                    movements.Add(new CashMovement(tx.Id,tx.Time,kind,tx.Amount,tx.Balance,tx.Equity));
                }
                s=PortfolioPolicy.Rebuild(h.Select(x=>new PortfolioDeal(x.PositionId,x.SymbolName,x.EntryTime,x.ClosingTime,x.NetProfit,x.VolumeInUnits)),
                    movements,Server.Time,Positions.Select(p=>p.EntryTime));
            }
            catch(Exception){s=new PortfolioLedger{Valid=false};}
            if(h.Length!=History.Count||!PortfolioPolicy.Finite(Account.Balance)||Math.Abs(Account.Balance-(PortfolioPolicy.ActualStart+s.Balance-PortfolioPolicy.VirtualStart))>.02)s.Valid=false;
            return s;
        }
        private bool FundingPaused=>WithdrawalMaintenance||_fundingReview||PortfolioPolicy.WeekendWindow(Server.Time);
        private void ReviewFunding(PortfolioLedger s)
        {
            if(PortfolioPolicy.FundingReviewNeeded(_initialWithdrawalKey,s.WithdrawalReviewKey,ReviewedWithdrawalKey)||Math.Abs(_observedWithdrawn-s.Withdrawn)>.005)
                _fundingReview=true;
        }
        private void WithdrawalStatus(PortfolioLedger s)
        {
            double elapsed=_clock.Elapsed.TotalSeconds;
            bool flat=Positions.Count==0&&PendingOrders.Count==0&&!_sending&&_close.Count==0&&
                s.Valid&&Math.Abs(Account.Balance-Account.Equity)<=.02;
            bool requestWindow=PortfolioPolicy.WithdrawalRequestWindow(Server.Time);
            bool eligible=flat&&WithdrawalMaintenance&&requestWindow&&!_hard&&!_fundingReview&&!Account.IsLive;
            double stable=_withdrawalFlatClock.Observe(elapsed,eligible);
            bool ready=PortfolioPolicy.WithdrawalReady(Account.IsLive,WithdrawalMaintenance,requestWindow,s.Valid,
                _hard||_fundingReview,_sending,Positions.Count,PendingOrders.Count,Account.Balance,Account.Equity,stable);
            string state=ready?"FLAT_READY_FOR_MANUAL_REVIEW":_fundingReview?"SETTLEMENT_REVIEW_REQUIRED":
                PortfolioPolicy.WeekendWindow(Server.Time)&&!WithdrawalMaintenance?"WEEKEND_PAUSE_ENABLE_MAINTENANCE_BEFORE_REQUEST":
                WithdrawalMaintenance&&!requestWindow?"MAINTENANCE_WAITING_FOR_UAE_WEEKEND_OR_CONFIRMED_SETTLEMENT":
                FundingPaused?"WAITING_FOR_FLAT_OR_RECONCILIATION":"NORMAL";
            if(state!=_lastWithdrawalState)
            {
                _lastWithdrawalState=state;
                Print("WITHDRAWAL_STATE {0} virtualBalance={1:F2} cumulativeTradingNet={2:F2} withdrawn={3:F2} profitOnlyAvailable={4:F2} positions={5} pending={6} | NO cash transfer performed",state,s.Balance,s.TradingNet,s.Withdrawn,s.WithdrawableProfit,Positions.Count,PendingOrders.Count);
                if(_fundingReview&&s.Valid&&s.WithdrawalReviewKey.Length>0)
                    Print("WITHDRAWAL_REVIEW_KEY {0} | verify posted settlement and broker statement before reviewed restart",s.WithdrawalReviewKey);
            }
        }
        private double Risk(Context c,double units,double stop,double spread)
            =>c.Symbol.AmountRisked(units,stop+Math.Max(0,spread)+2.0)+.12*units/1000;
        private bool OpenState(Position[] own,out double reserved,out double used,out double floating)
        {
            reserved=used=floating=0;
            foreach(var p in own)
            {
                if(!_contexts.TryGetValue(p.SymbolName,out var c)||!p.StopLoss.HasValue||!p.TakeProfit.HasValue||
                    !PortfolioPolicy.Finite(p.VolumeInUnits)||p.VolumeInUnits<=0||p.VolumeInUnits>PortfolioPolicy.MaxUnits||!PortfolioPolicy.Finite(p.NetProfit)||!PortfolioPolicy.Finite(p.Margin)||p.Margin<=0)return false;
                bool buy=p.TradeType==TradeType.Buy;
                double original=(buy?p.EntryPrice-p.StopLoss.Value:p.StopLoss.Value-p.EntryPrice)/c.Symbol.PipSize;
                double current=(buy?c.Symbol.Bid-p.StopLoss.Value:p.StopLoss.Value-c.Symbol.Ask)/c.Symbol.PipSize;
                double target=(buy?p.TakeProfit.Value-p.EntryPrice:p.EntryPrice-p.TakeProfit.Value)/c.Symbol.PipSize;
                double spread=(c.Symbol.Ask-c.Symbol.Bid)/c.Symbol.PipSize;
                if(!PortfolioPolicy.Finite(original)||original<=0||!PortfolioPolicy.Finite(current)||!PortfolioPolicy.Finite(target)||target<=0||
                    !PortfolioPolicy.Finite(spread)||spread<0||(_planned.TryGetValue(p.Id,out var cap)&&original>cap+.11))return false;
                double risk=Risk(c,p.VolumeInUnits,Math.Max(original,Math.Max(0,current)),spread);
                if(!PortfolioPolicy.Finite(risk)||risk<=0)return false;
                reserved+=risk;used+=p.Margin;floating+=Math.Min(0,p.NetProfit);
            }
            return PortfolioPolicy.Finite(reserved)&&PortfolioPolicy.Finite(used)&&PortfolioPolicy.Finite(floating);
        }
        private void Report(PortfolioLedger s)
        {
            var h=History.Where(x=>x.Label==Label&&PortfolioPolicy.Pairs.Contains(x.SymbolName)).ToArray();
            Print("CAPITAL_REPORT utc={0:yyyy-MM-ddTHH:mm:ss}Z remainingVirtual={1:F4} tradingNet={2:F4} totalWithdrawn={3:F4} adjustedPeak={4:F4} profitOnlyAvailable={5:F2} withdrawalCount={6} reviewRequired={7} reviewKey={8}",Server.Time,s.Balance,s.TradingNet,s.Withdrawn,s.Peak,s.WithdrawableProfit,s.Withdrawals,_fundingReview,s.WithdrawalReviewKey.Length==0?"NONE":s.WithdrawalReviewKey);
            Print("PORTFOLIO_REPORT utc={0:yyyy-MM-ddTHH:mm:ss}Z week={1:yyyy-MM-dd} weekClosed={2} weekWins={3} weekNet={4:F4} dayNet={5:F4} total={6} virtualBalance={7:F4} virtualEquity={8:F4} closedFloor={9:F4} instanceObservedDD={10:F4} valid={11} hard={12} totalNetUSD={13:F4} commissionUSD={14:F4} swapUSD={15:F4} instanceFills={16} instanceRejects={17} open={18}",
                Server.Time,PortfolioPolicy.Monday(Server.Time),s.WeekClosed,s.WeekWins,s.WeekNet,s.DayNet,s.Total,s.Balance,Equity,PortfolioPolicy.Floor(s.Peak),_dd*100,s.Valid,_hard,h.Sum(x=>x.NetProfit),h.Sum(x=>x.Commissions),h.Sum(x=>x.Swap),_fillCount,_rejectCount,Own().Length);
        }
        protected override void OnStart()
        {
            if(Account.IsLive||Account.Asset.Name!="USD"||!PortfolioPolicy.Finite(RiskPercent)||RiskPercent<.5||RiskPercent>10)
            {Print("BLOCKED: USD DEMO only and diagnostic risk 0.5 to 10 percent.");Stop();return;}
            try
            {
                foreach(var n in PortfolioPolicy.Pairs)
                {
                    var sym=Symbols.GetSymbol(n);
                    if(sym==null||sym.Name!=n||!PortfolioPolicy.Finite(sym.PipSize)||Math.Abs(sym.PipSize-.0001)>1e-10||
                        sym.VolumeInUnitsMin<=0||sym.VolumeInUnitsMin>PortfolioPolicy.MaxUnits||sym.VolumeInUnitsStep<1)throw new InvalidOperationException("unsupported exact symbol "+n);
                    var c=new Context{Symbol=sym,M5=MarketData.GetBars(TimeFrame.Minute5,n),M15=MarketData.GetBars(TimeFrame.Minute15,n)};
                    if(c.M5==null||c.M15==null||!PortfolioPolicy.SymbolBindingValid(n,sym.Name,c.M5.SymbolName,c.M15.SymbolName,
                        c.M5.TimeFrame==TimeFrame.Minute5,c.M15.TimeFrame==TimeFrame.Minute15))
                        throw new InvalidOperationException("symbol or timeframe binding mismatch: "+n);
                    Print("PAIR_SETUP symbol={0} m5Symbol={1} m15Symbol={2} m5Bars={3} m15Bars={4} minUnits={5} stepUnits={6}",n,c.M5.SymbolName,c.M15.SymbolName,c.M5.Count,c.M15.Count,sym.VolumeInUnitsMin,sym.VolumeInUnitsStep);
                    c.F=Indicators.ExponentialMovingAverage(c.M5.ClosePrices,9);c.S=Indicators.ExponentialMovingAverage(c.M5.ClosePrices,20);
                    c.TF=Indicators.ExponentialMovingAverage(c.M15.ClosePrices,20);c.TS=Indicators.ExponentialMovingAverage(c.M15.ClosePrices,50);
                    c.Atr=Indicators.AverageTrueRange(c.M15,14,MovingAverageType.WilderSmoothing);
                    _contexts.Add(n,c);
                }
            }
            catch(Exception ex){Print("BLOCKED: market setup failed ({0}): {1}; all three exact pairs required, no orders.",ex.GetType().Name,ex.Message);Stop();return;}
            var own=Own();var s=Ledger();
            if(!s.Valid||!Isolated(own)){Print("BLOCKED: isolated USD 200 demo and own history required. Check existing positions manually.");Stop();return;}
            _compiled=CompiledCalendar.Create();_calendar=_compiled;
            if(!string.IsNullOrEmpty(CalendarPayload)&&!ReviewedCalendarPayload.TryParse(CalendarPayload,out _calendar))
                Print("CALENDAR BLOCK: invalid payload, no fallback.");
            if(!_compiled.Valid)_calendar=ReviewedCalendarPayload.Invalid();
            _hard=s.HardBreach||(s.Total>0&&!ReviewedRestart);
            _initialWithdrawalKey=s.WithdrawalReviewKey;_observedWithdrawn=s.Withdrawn;
            _fundingReview=PortfolioPolicy.FundingReviewNeeded(_initialWithdrawalKey,s.WithdrawalReviewKey,ReviewedWithdrawalKey);
            if(_fundingReview)Print("FUNDING REVIEW: settled withdrawals need explicit review/restart, no automatic resumption.");
            Print("PORTFOLIO CALENDAR SCOPE: selected GBP/AUD sources reviewed={0}, compiled scope expires={1:yyyy-MM-dd HH:mm} UTC; no GBP/AUD entries outside compiled review; no completeness claim.",CompiledCalendar.PortfolioSourcesReviewed,CompiledCalendar.PortfolioReviewUntil);
            if(WithdrawalMaintenance)Print("WITHDRAWAL MAINTENANCE: no entries until operator clears mode after confirmed settlement; no transfer API called.");
            if(s.Today>0||s.DayBreach||own.Length>0||History.Any(x=>x.ClosingTime.Date==Server.Time.Date))_paused=Server.Time.Date;
            foreach(var p in own)_close.Add(p.Id);
            _peakEq=Math.Max(s.Peak,Equity)+s.Withdrawn;
            foreach(var c in _contexts.Values)c.Symbol.Tick+=OnSymbolTick;
            Positions.Closed+=OnClosed;_ready=true;Timer.Start(1);
            Print("PORTFOLIO_MULTI_SYMBOL chart={0} chartFrame={1} managedPairs={2} | one DEMO instance only; chart selection does NOT limit managed pairs.",SymbolName,TimeFrame,string.Join(",",PortfolioPolicy.Pairs));
            ReportPairs(true);
            Print("ULTIMATE PORTFOLIO PILOT | DEMO diagnostic only | enabled={0} | perEntry={1:F1}% shared=15% daily=15% | max 3 concurrent, 20/day, 100/week | reference signal known weak | calendar expiry={2:yyyy-MM-dd HH:mm} UTC",EnableOrders,RiskPercent,_calendar.ValidUntil);
            Print("One isolated instance only. No persistent floating loss latch; recovered own positions are closed when fresh. Risk estimates and gap fills not guaranteed. No verified profitability or full news feed.");
            Report(s);
        }
        private void OnSymbolTick(SymbolTickEventArgs e)
        {
            if(!_ready)return;
            if(Account.IsLive){Stop();return;}
            if(!_contexts.TryGetValue(e.SymbolName,out var c))return;
            if(c.Feed.Observe(Server.Time,_clock.Elapsed.TotalSeconds,e.Bid,e.Ask,c.Symbol.PipSize))
            {
                if(c.ValidTicks<long.MaxValue)c.ValidTicks++;
                if(c.ValidTicks==1)Print("PAIR_FIRST_QUOTE symbol={0} utc={1:yyyy-MM-ddTHH:mm:ss}Z",e.SymbolName,Server.Time);
            }
            if(c.Feed.ConsumeRecoveryExit())
                foreach(var p in Own().Where(p=>p.SymbolName==e.SymbolName))_close.Add(p.Id);
        }
        private void ReportPairs(bool force=false)
        {
            double elapsed=_clock.Elapsed.TotalSeconds;
            bool periodic=force||_lastPairReport<0||elapsed-_lastPairReport>=300;
            if(periodic)_lastPairReport=elapsed;
            int readyCount=0;
            foreach(var pair in PortfolioPolicy.Pairs)
            {
                var c=_contexts[pair];
                bool healthy=c.Feed.CanEnter(elapsed,out var feedReason);
                bool history=PortfolioPolicy.HistoryReady(c.M5.Count,c.M15.Count);
                string state=PortfolioPolicy.PairFeedStatus(c.ValidTicks>0,c.Feed.Fresh(elapsed),history,healthy);
                if(state=="MARKET_DATA_READY")readyCount++;
                if(periodic||state!=c.LastFeedStatus)
                {
                    c.LastFeedStatus=state;
                    Print("PAIR_STATUS symbol={0} state={1} validTicks={2} m5Bars={3} m15Bars={4} scannedBars={5} signals={6} fills={7} | {8}",pair,state,c.ValidTicks,c.M5.Count,c.M15.Count,c.ScannedBars,c.Signals,c.Fills,feedReason);
                }
            }
            if(periodic)
                Print("PORTFOLIO_DATA_STATUS ready={0}/3 ordersEnabled={1} sessionOpen={2} calendarClear={3} fundingPaused={4} hardStop={5} | data readiness is not a trade or profit guarantee.",readyCount,EnableOrders,PortfolioPolicy.EntryWindow(Server.Time),!CalendarBlocked(5),FundingPaused,_hard);
        }
        private void OnClosed(PositionClosedEventArgs e)
        {
            var p=e.Position;if(p.Label!=Label||!_contexts.ContainsKey(p.SymbolName))return;
            _close.Remove(p.Id);_planned.Remove(p.Id);
            var h=History.FindByPositionId(p.Id).LastOrDefault();
            if(h!=null)Print("PORTFOLIO_CLOSE id={0} symbol={1} reason={2} units={3} entry={4:F6} exit={5:F6} netUSD={6:F4} commissionUSD={7:F4} swapUSD={8:F4} utc={9:yyyy-MM-ddTHH:mm:ss}Z grossUSD={10:F4} pips={11:F3}",p.Id,p.SymbolName,e.Reason,h.VolumeInUnits,h.EntryPrice,h.ClosingPrice,h.NetProfit,h.Commissions,h.Swap,h.ClosingTime,h.GrossProfit,h.Pips);
            else Print("PORTFOLIO_CLOSE id={0} ledger not yet visible; inspect broker History.",p.Id);
        }
        private void Manage()
        {
            if(!_ready||_sending)return;
            if(Account.IsLive){Stop();return;}
            var now=Server.Time;var own=Own();var s=Ledger();
            ReviewFunding(s);
            var eq=Equity;
            // Cash-flow-neutral observed wealth; a withdrawal is not a trading drawdown.
            double adjustedEq=eq+s.Withdrawn;
            if(s.Valid&&PortfolioPolicy.Finite(adjustedEq)){_peakEq=Math.Max(_peakEq,adjustedEq);if(_peakEq>0)_dd=Math.Max(_dd,1-adjustedEq/_peakEq);}
            double reserve,used,floating;
            if(!s.Valid||!Isolated(own)||!PortfolioPolicy.Finite(eq)||eq<=PortfolioPolicy.Floor(s.Peak)||s.HardBreach||!OpenState(own,out reserve,out used,out floating))
                _hard=true;
            double negative=own.Sum(p=>Math.Min(0,p.NetProfit));
            if(s.DayBreach||!PortfolioPolicy.Finite(negative)||s.DayNet+negative<=-PortfolioPolicy.DayRisk*s.DayStart)_paused=now.Date;
            foreach(var p in own)
            {
                var c=_contexts[p.SymbolName];
                if(_hard||FundingPaused||_paused==now.Date||!EnableOrders||PortfolioPolicy.ExitWindow(now,p.EntryTime)||CalendarBlocked(0)||!PairCalendarAllowed(p.SymbolName,0)||c.Feed.Outage(_clock.Elapsed.TotalSeconds))_close.Add(p.Id);
                if(!_close.Contains(p.Id)||!c.Feed.Fresh(_clock.Elapsed.TotalSeconds)||(now-c.LastClose).TotalSeconds<10)continue;
                if(Account.IsLive)return;
                c.LastClose=now;
                try{var r=ClosePosition(p);Print("PORTFOLIO_EXIT_REQUEST id={0} success={1} error={2}",p.Id,r.IsSuccessful,r.Error);}
                catch(Exception ex){_hard=true;Print("EXIT_EXCEPTION id={0} type={1}",p.Id,ex.GetType().Name);}
            }
            WithdrawalStatus(s);
            if((now-_lastReport).TotalMinutes>=15){_lastReport=now;Report(s);}
            if(_hard&&Own().Length==0){Print("PORTFOLIO HARD STOP");Stop();}
        }
        private Candidate Scan(Context c,DateTime now)
        {
            if(!c.Feed.CanEnter(_clock.Elapsed.TotalSeconds,out _)||!PortfolioPolicy.HistoryReady(c.M5.Count,c.M15.Count))return null;
            int i=c.M5.Count-2;var decision=c.M5.OpenTimes[i].AddMinutes(5);
            if(decision<=c.Decision||(now-decision).TotalSeconds<0||(now-decision).TotalSeconds>30||c.M5.OpenTimes.LastValue!=decision||
                c.M5.OpenTimes[i]-c.M5.OpenTimes[i-1]!=TimeSpan.FromMinutes(5))return null;
            c.Decision=decision;
            if(c.ScannedBars<long.MaxValue)c.ScannedBars++;
            int j=TrendSignalRules.ClosedTrendIndex(c.M15.Count,k=>c.M15.OpenTimes[k],decision);
            if(j<100||decision-c.M15.OpenTimes[j].AddMinutes(15)>=TimeSpan.FromMinutes(15))return null;
            string why;int d=TrendSignalRules.Direction(c.TF.Result[j],c.TS.Result[j],c.M15.ClosePrices[j],c.F.Result[i],c.S.Result[i],c.F.Result[i-1],
                c.M5.OpenPrices[i],c.M5.ClosePrices[i],c.M5.ClosePrices[i-1],c.M5.HighPrices[i-1],c.M5.LowPrices[i-1],out why);
            double atr=c.Atr.Result[j]/c.Symbol.PipSize,spread=(c.Symbol.Ask-c.Symbol.Bid)/c.Symbol.PipSize;
            if(d==0||!PortfolioPolicy.Finite(atr)||atr<=0||!PortfolioPolicy.Finite(spread)||spread<0)return null;
            if(c.Signals<long.MaxValue)c.Signals++;
            return new Candidate{C=c,D=d,Stop=Math.Max(5,1.5*atr),Spread=spread,Time=decision};
        }
        private void TryEntry(Candidate x)
        {
            if(Account.IsLive||!_ready||_hard||_sending||FundingPaused||CalendarBlocked(5)||!PairCalendarAllowed(x.C.Symbol.Name,5)||!PortfolioPolicy.EntryWindow(Server.Time)||
                (Server.Time-x.Time).TotalSeconds>30||!x.C.Feed.CanEnter(_clock.Elapsed.TotalSeconds,out _))return;
            var s=Ledger();var own=Own();var now=Server.Time;
            ReviewFunding(s);if(FundingPaused||!s.Valid)return;
            int today=s.Today+own.Count(p=>p.EntryTime.Date==now.Date);
            int week=s.Week+own.Count(p=>PortfolioPolicy.Monday(p.EntryTime)==PortfolioPolicy.Monday(now));
            if(!PortfolioPolicy.Permit(Account.IsLive,EnableOrders,_paused==now.Date,_hard,Isolated(own),own.Length,today,week)||own.Any(p=>p.SymbolName==x.C.Symbol.Name)||_close.Count>0)return;
            if(!OpenState(own,out var reserve,out var used,out var floating)||own.Any(p=>!_contexts[p.SymbolName].Feed.Fresh(_clock.Elapsed.TotalSeconds)))return;
            var sym=x.C.Symbol;var side=x.D>0?TradeType.Buy:TradeType.Sell;
            double bid=sym.Bid,ask=sym.Ask,spread=(ask-bid)/sym.PipSize,requested=x.D>0?ask:bid;
            if(!PortfolioPolicy.Finite(spread)||spread<0||spread>Math.Min(1.5,.2*x.Stop)||!PortfolioPolicy.Finite(requested)||requested<=0)return;
            double budget=PortfolioPolicy.Budget(s,Equity,floating,reserve,RiskPercent/100);
            double room=PortfolioPolicy.MarginRoom(s,Equity,used,Account.FreeMargin);
            var a=PortfolioPolicy.Size(sym.VolumeInUnitsMin,sym.VolumeInUnitsMax,sym.VolumeInUnitsStep,budget,room,
                v=>Risk(x.C,v,x.Stop,spread),v=>sym.GetEstimatedMargin(side,v),v=>sym.NormalizeVolumeInUnits(v,RoundingMode.Down));
            if(a.Units<=0){Print("PORTFOLIO_SKIP symbol={0} budget={1:F3} reserved={2:F3} marginRoom={3:F3}",sym.Name,budget,reserve,room);return;}

            // Recheck current broker state and quote after the volume search. Never round up or reuse a stale budget.
            own=Own();s=Ledger();now=Server.Time;
            ReviewFunding(s);if(FundingPaused)return;
            today=s.Today+own.Count(p=>p.EntryTime.Date==now.Date);
            week=s.Week+own.Count(p=>PortfolioPolicy.Monday(p.EntryTime)==PortfolioPolicy.Monday(now));
            if(!s.Valid||!PortfolioPolicy.Permit(Account.IsLive,EnableOrders,_paused==now.Date,_hard,Isolated(own),own.Length,today,week)||
                CalendarBlocked(5)||!PairCalendarAllowed(sym.Name,5)||!PortfolioPolicy.EntryWindow(now)||(now-x.Time).TotalSeconds<0||(now-x.Time).TotalSeconds>30||
                !x.C.Feed.CanEnter(_clock.Elapsed.TotalSeconds,out _)||_close.Count>0||own.Any(p=>p.SymbolName==sym.Name)||
                own.Any(p=>!_contexts[p.SymbolName].Feed.Fresh(_clock.Elapsed.TotalSeconds))||!OpenState(own,out reserve,out used,out floating))return;
            bid=sym.Bid;ask=sym.Ask;spread=(ask-bid)/sym.PipSize;requested=x.D>0?ask:bid;
            if(!PortfolioPolicy.Finite(spread)||spread<0||spread>Math.Min(1.5,.2*x.Stop)||!PortfolioPolicy.Finite(requested)||requested<=0)return;
            budget=PortfolioPolicy.Budget(s,Equity,floating,reserve,RiskPercent/100);
            room=PortfolioPolicy.MarginRoom(s,Equity,used,Account.FreeMargin);
            var freshRisk=Risk(x.C,a.Units,x.Stop,spread);
            var freshMargin=sym.GetEstimatedMargin(side,a.Units);
            if(!PortfolioPolicy.StillFits(a.Units,freshRisk,freshMargin,budget,room))
            {Print("PORTFOLIO_SKIP_RECHECK symbol={0} risk={1:F3} budget={2:F3} margin={3:F3} room={4:F3}",sym.Name,freshRisk,budget,freshMargin,room);return;}
            a=new LotAllocation(a.Units,freshRisk,freshMargin);
            if(Account.IsLive||!EnableOrders||FundingPaused||!PairCalendarAllowed(sym.Name,5))return;
            _sending=true;var sw=Stopwatch.StartNew();
            try
            {
                var result=ExecuteMarketRangeOrder(side,sym.Name,a.Units,1.0,requested,Label,x.Stop,x.Stop*1.5,"Ultimate diagnostic portfolio");
                sw.Stop();
                if(!result.IsSuccessful||result.Position==null){_rejectCount++;_paused=Server.Time.Date;Print("PORTFOLIO_REJECT symbol={0} error={1} elapsedMs={2:F1}; pause day",sym.Name,result.Error,sw.Elapsed.TotalMilliseconds);return;}
                var p=result.Position;_planned[p.Id]=x.Stop;_fillCount++;
                if(!PortfolioPolicy.ExecutionIdentityValid(sym.Name,p.SymbolName,p.TradeType==side,p.Label==Label))
                {
                    _hard=true;_close.Add(p.Id);
                    Print("PORTFOLIO FILL/PROTECTION MISMATCH: requested={0} actual={1}; stop and inspect account positions manually.",sym.Name,p.SymbolName);
                    return;
                }
                if(x.C.Fills<long.MaxValue)x.C.Fills++;
                double signedSlip=(x.D>0?p.EntryPrice-requested:requested-p.EntryPrice)/sym.PipSize;
                Print("PORTFOLIO_FILL id={0} symbol={1} side={2} units={3} ref={4:F6} fill={5:F6} spread={6:F3} estimatedRiskUSD={7:F3} actualMarginUSD={8:F3} elapsedMs={9:F1} utc={10:yyyy-MM-ddTHH:mm:ss}Z slippagePips={11:F3} stopPips={12:F3} budgetUSD={13:F3} marginRoomUSD={14:F3}",p.Id,sym.Name,side,p.VolumeInUnits,requested,p.EntryPrice,spread,a.Risk,p.Margin,sw.Elapsed.TotalMilliseconds,p.EntryTime,signedSlip,x.Stop,budget,room);
                if(!PortfolioPolicy.FillSafe(x.D>0,requested,p.EntryPrice,p.StopLoss,p.TakeProfit,sym.PipSize,x.Stop,p.VolumeInUnits,a.Units,p.Margin,room))
                {_hard=true;_close.Add(p.Id);Print("PORTFOLIO FILL/PROTECTION MISMATCH");}
                // Confirm realized opening exposure against shared risk/margin using the fresh broker position list.
                var after=Own();var afterLedger=Ledger();ReviewFunding(afterLedger);
                if(FundingPaused||!afterLedger.Valid||!Isolated(after)||!OpenState(after,out var afterRisk,out var afterMargin,out var afterFloat)||
                   afterRisk>PortfolioPolicy.SharedRisk*Math.Min(afterLedger.Balance,Equity)+.02||
                   afterMargin>PortfolioPolicy.MarginFraction*Math.Min(afterLedger.Balance,Equity)+.02)
                {
                    // One just-opened position may move the marked equity below the estimated entry cap;
                    // fail closed, do not add more exposure or increase the allowed budget.
                    _hard=true;_close.Add(p.Id);Print("PORTFOLIO POST_FILL RISK/MARGIN MISMATCH");
                }
            }
            catch(Exception ex){_hard=true;Print("PORTFOLIO ORDER EXCEPTION {0}; check own positions",ex.GetType().Name);}
            finally{_sending=false;}
            Manage();
        }
        protected override void OnTimer()
        {
            if(!_ready)return;
            if(Account.IsLive){Stop();return;}
            Manage();if(!_ready)return;
            ReportPairs();
            if(_hard||_sending||FundingPaused||_paused==Server.Time.Date||CalendarBlocked(5)||!PortfolioPolicy.EntryWindow(Server.Time))return;
            var now=Server.Time;var candidates=_contexts.Values.Select(c=>Scan(c,now)).Where(x=>x!=null).OrderBy(x=>x.Spread/x.Stop).ThenBy(x=>x.C.Symbol.Name).ToArray();
            foreach(var x in candidates)
            {
                if(!EnableOrders){Print("PORTFOLIO_OBSERVE symbol={0} side={1} stop={2:F2} spread={3:F2}; diagnostic orders disabled",x.C.Symbol.Name,x.D>0?"BUY":"SELL",x.Stop,x.Spread);continue;}
                TryEntry(x);if(_hard||_paused==Server.Time.Date)break;
            }
        }
        protected override void OnStop()
        {
            if(_ready){_ready=false;Timer.Stop();foreach(var c in _contexts.Values)c.Symbol.Tick-=OnSymbolTick;Positions.Closed-=OnClosed;Report(Ledger());}
            Print("PORTFOLIO STOP: check open positions; stopping instance does not guarantee liquidation. Save Journal.");
        }
    }
}
