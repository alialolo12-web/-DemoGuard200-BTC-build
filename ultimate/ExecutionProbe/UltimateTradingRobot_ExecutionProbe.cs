using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using cAlgo.API;
using cAlgo.API.Indicators;
namespace cAlgo.Robots
{
    // Diagnostic DEMO trades only; known weak reference signal, not a promoted strategy.
    [Robot(TimeZone=TimeZones.UTC,AccessRights=AccessRights.None)]
    public class UltimateTradingRobot_ExecutionProbe : Robot
    {
        private const string Label="ULTIMATE_EXEC_PROBE_1_DEMO";
        private ExponentialMovingAverage _fast,_slow,_tf,_ts;
        private AverageTrueRange _atr;
        private Bars _m15;
        private bool _ready,_hard,_closeRequested,_sending;
        private DateTime _pausedDay=DateTime.MinValue,_lastCloseAttempt=DateTime.MinValue,_lastDecision=DateTime.MinValue;
        private int _rejects,_openAttempts;
        private double _plannedStop,_peakEquity,_dd;
        private readonly FeedGuard _feed=new FeedGuard();
        private readonly Stopwatch _clock=Stopwatch.StartNew();
        private CalendarGate _calendar,_compiledCalendar;
        private string _lastBlock="";
        private bool _outageLogged;
        private bool CalendarBlocked(int minutes,out string why)=>ReviewedCalendarPayload.Blocked(_calendar,_compiledCalendar,Server.Time,minutes,out why);
        private bool EntryHealth()
        {
            string reason;
            bool blocked=CalendarBlocked(5,out reason);
            if(!blocked)blocked=!_feed.CanEnter(_clock.Elapsed.TotalSeconds,out reason);
            if(blocked&&reason!=_lastBlock){_lastBlock=reason;Print("PROBE_ENTRY_PAUSE: {0}",reason);}
            if(!blocked&&_lastBlock!=""){Print("PROBE_ENTRY_HEALTH_CLEAR (not a profit signal)");_lastBlock="";}
            return !blocked;
        }
        [Parameter("Enable diagnostic DEMO orders",DefaultValue=false)]
        public bool EnableOrders {get;set;}
        [Parameter("Reviewed restart (existing probe history)",DefaultValue=false)]
        public bool ReviewedRestart {get;set;}
        [Parameter("Reviewed calendar payload (optional)",DefaultValue="")]
        public string CalendarPayload {get;set;}
        [Parameter("Manual blackout UTC start (optional)",DefaultValue="")]
        public string BlackoutStart {get;set;}
        [Parameter("Manual blackout UTC end (optional)",DefaultValue="")]
        public string BlackoutEnd {get;set;}
        private DateTime _blackoutFrom,_blackoutTo;
        private static bool Valid(double x)=>double.IsFinite(x);
        private double Equity=>ProbePolicy.Start+Account.Equity-ProbePolicy.ActualStart;
        private bool BlackoutValid()
        {
            if(string.IsNullOrWhiteSpace(BlackoutStart)&&string.IsNullOrWhiteSpace(BlackoutEnd)){_blackoutFrom=_blackoutTo=DateTime.MinValue;return true;}
            const string f="yyyy-MM-dd HH:mm";
            return DateTime.TryParseExact(BlackoutStart,f,CultureInfo.InvariantCulture,DateTimeStyles.None,out _blackoutFrom)&&
                DateTime.TryParseExact(BlackoutEnd,f,CultureInfo.InvariantCulture,DateTimeStyles.None,out _blackoutTo)&&_blackoutFrom<_blackoutTo;
        }
        private bool Blackout()=>Server.Time>=_blackoutFrom&&Server.Time<_blackoutTo;
        private ProbeSnapshot Snapshot()
        {
            var h=History.FindAll(Label,SymbolName);
            var s=ProbePolicy.Rebuild(h.Select(x=>new ProbeDeal(x.PositionId,x.EntryTime,x.ClosingTime,x.NetProfit,x.VolumeInUnits)),Server.Time);
            if(h.Length!=History.Count||!Valid(Account.Balance)||Math.Abs(Account.Balance-(ProbePolicy.ActualStart+s.Balance-ProbePolicy.Start))>.02)s.Valid=false;
            return s;
        }
        private bool Isolated()=>Positions.Count==Positions.FindAll(Label,SymbolName).Length&&PendingOrders.Count==0&&Positions.Count<=1;
        private void Report(ProbeSnapshot s)
        {
            var h=History.FindAll(Label,SymbolName);
            double win=h.Where(x=>x.NetProfit>0).Sum(x=>x.NetProfit),loss=-h.Where(x=>x.NetProfit<0).Sum(x=>x.NetProfit);
            Print("PROBE_REPORT closed={0} wins={1} netUSD={2:F2} commissionUSD={3:F4} swapUSD={4:F4} PF={5:F3} virtualEquity={6:F2} floor={7:F2} instanceObservedDD={8:P2} attemptsThisInstance={9} rejectsThisInstance={10} valid={11}",
                h.Length,h.Count(x=>x.NetProfit>0),h.Sum(x=>x.NetProfit),h.Sum(x=>x.Commissions),h.Sum(x=>x.Swap),loss>0?win/loss:win>0?double.PositiveInfinity:0,Equity,s.Floor,_dd,_openAttempts,_rejects,s.Valid);
        }
        protected override void OnStart()
        {
            if(Account.IsLive||Account.Asset.Name!="USD"||SymbolName!="EURUSD"||TimeFrame!=cAlgo.API.TimeFrame.Minute5)
            {Print("BLOCKED: USD DEMO EURUSD M5 only.");Stop();return;}
            if(!BlackoutValid()||!Valid(Symbol.PipSize)||Symbol.PipSize<=0||Symbol.VolumeInUnitsMin<=0||Symbol.VolumeInUnitsMin>ProbePolicy.MaxUnits)
            {Print("BLOCKED: unsupported contract or blackout.");Stop();return;}
            var s=Snapshot();var own=Positions.FindAll(Label,SymbolName);
            if(!s.Valid||!Isolated())
            {Print("BLOCKED: require isolated USD 200 demo, no deposits, no other positions/orders/history; check any open positions manually.");Stop();return;}
            _fast=Indicators.ExponentialMovingAverage(Bars.ClosePrices,9);_slow=Indicators.ExponentialMovingAverage(Bars.ClosePrices,20);
            _m15=MarketData.GetBars(cAlgo.API.TimeFrame.Minute15,SymbolName);
            _tf=Indicators.ExponentialMovingAverage(_m15.ClosePrices,20);_ts=Indicators.ExponentialMovingAverage(_m15.ClosePrices,50);
            _atr=Indicators.AverageTrueRange(_m15,14,MovingAverageType.WilderSmoothing);
            _compiledCalendar=CompiledCalendar.Create();
            _calendar=_compiledCalendar;
            if(!string.IsNullOrEmpty(CalendarPayload))
            {
                if(!ReviewedCalendarPayload.TryParse(CalendarPayload,out _calendar))
                    Print("PROBE_CALENDAR_BLOCK: invalid supplied schedule; no fallback to older calendar; manage only own open positions.");
                else Print("PROBE_CALENDAR: reviewed overlay supplied; original known windows retained.");
            }
            if(!_compiledCalendar.Valid){_calendar=ReviewedCalendarPayload.Invalid();Print("PROBE_CALENDAR_BLOCK: invalid compiled baseline.");}
            _ready=true;_peakEquity=Math.Max(s.Peak,Equity);
            Positions.Closed+=OnClosed;
            // No durable cloud storage: closed ledger is reconstructed, open recovery never resumes entry on same day.
            if(s.HardBreach||(s.Total>0&&!ReviewedRestart))_hard=true;
            if(s.EntriesToday>0||s.DayBreach||own.Length>0||History.FindAll(Label,SymbolName).Any(x=>x.ClosingTime.Date==Server.Time.Date))
                _pausedDay=Server.Time.Date;
            if(own.Length>0){_closeRequested=true;Print("RECOVERY: attempt close only own probe position; no entries today.");}
            Print("ULTIMATE EXECUTION PROBE | diagnostic DEMO only | enabled={0}. Reference signal historically failed profitability. No automatic promotion. Fixed <=1000 units, risk <=1.5 USD/1.5%, daily <=2 USD, 5% peak/floor; max 4/day, 60 total.",EnableOrders);
            Print("No durable floating-loss latch or quote telemetry across cloud restarts. Save Journal. Broker stop/target attached; gap losses may exceed estimates. Reviewed selected-event calendar is not an automatic news feed.");
            Print("PROBE_CALENDAR valid={0} expiryUTC={1:yyyy-MM-dd HH:mm}; supplied payload is not source-authenticated by cBot.",_calendar.Valid,_calendar.ValidUntil);
            Timer.Start(1);
            Report(s);CheckRisk();
        }
        private void OnClosed(PositionClosedEventArgs args)
        {
            if(args.Position.Label!=Label||args.Position.SymbolName!=SymbolName)return;
            var h=History.FindByPositionId(args.Position.Id).LastOrDefault();
            if(h!=null)
                Print("PROBE_CLOSE id={0} reason={1} entry={2:F6} exit={3:F6} pips={4:F3} grossUSD={5:F4} commissionUSD={6:F4} swapUSD={7:F4} netUSD={8:F4}",
                    args.Position.Id,args.Reason,h.EntryPrice,h.ClosingPrice,h.Pips,h.GrossProfit,h.Commissions,h.Swap,h.NetProfit);
            else Print("PROBE_CLOSE id={0} reason={1} ledger not yet visible; inspect History.",args.Position.Id,args.Reason);
        }
        private void CheckRisk()
        {
            if(!_ready||_sending)return;
            if(Account.IsLive){Stop();return;}
            var s=Snapshot();var own=Positions.FindAll(Label,SymbolName);
            if(Valid(Equity)){_peakEquity=Math.Max(_peakEquity,Equity);if(_peakEquity>0)_dd=Math.Max(_dd,1-Equity/_peakEquity);}
            double floating=own.Sum(x=>Math.Min(0,x.NetProfit));
            if(!s.Valid||!Isolated()||!Valid(Equity)||Equity<=s.Floor||s.HardBreach||own.Any(x=>x.VolumeInUnits>ProbePolicy.MaxUnits||!x.StopLoss.HasValue||!x.TakeProfit.HasValue||(_plannedStop>0&&!ProbePolicy.Protection(x.TradeType==TradeType.Buy,x.EntryPrice,x.StopLoss,x.TakeProfit,Symbol.PipSize,_plannedStop))))
                _hard=true;
            if(s.DayBreach||!Valid(floating)||s.DayNet+floating<=-s.DailyLimit){_pausedDay=Server.Time.Date;_closeRequested=true;}
            string calendarReason;
            bool news=CalendarBlocked(0,out calendarReason);
            if(_hard||(!EnableOrders&&own.Length>0)||own.Any(x=>ProbePolicy.ExitWindow(Server.Time,x.EntryTime))||Blackout()||news||_feed.Outage(_clock.Elapsed.TotalSeconds))_closeRequested=true;
            if(own.Length==0){_closeRequested=false;if(_hard){Report(s);Print("PROBE HARD STOP");Stop();}return;}
            if(!_closeRequested||!_feed.Fresh(_clock.Elapsed.TotalSeconds))return;
            if((Server.Time-_lastCloseAttempt).TotalSeconds<10)return;
            _lastCloseAttempt=Server.Time;
            foreach(var pos in own)
            {
                double refPrice=pos.TradeType==TradeType.Buy?Symbol.Bid:Symbol.Ask;
                var clock=Stopwatch.StartNew();var close=ClosePosition(pos);clock.Stop();
                Print("PROBE_CLOSE_REQUEST id={0} refPrice={1:F6} success={2} elapsedMs={3:F1} error={4}",pos.Id,refPrice,close.IsSuccessful,clock.Elapsed.TotalMilliseconds,close.Error);
            }
        }
        protected override void OnTick()
        {
            if(!_ready)return;
            if(Account.IsLive){Stop();return;}
            _feed.Observe(Server.Time,_clock.Elapsed.TotalSeconds,Symbol.Bid,Symbol.Ask,Symbol.PipSize);
            if(_feed.ConsumeRecoveryExit()&&Positions.FindAll(Label,SymbolName).Length>0)
            {_closeRequested=true;Print("PROBE_RECOVERY_EXIT: observed usable-quote gap; close requested even if timer was unavailable.");}
            CheckRisk();
        }
        protected override void OnTimer()
        {
            if(!_ready)return;
            if(Account.IsLive){Stop();return;}
            bool outage=_feed.Outage(_clock.Elapsed.TotalSeconds);
            if(outage&&!_outageLogged)
            {
                _outageLogged=true;Print("PROBE_FEED_OUTAGE: no fresh quotes or clock fault; no new entries; own position close attempt only once quote is fresh.");
                if(Positions.FindAll(Label,SymbolName).Length>0)_closeRequested=true;
            }
            if(!outage&&_outageLogged){_outageLogged=false;Print("PROBE_FEED_RESUMED: quarantine and warmup remain in effect.");}
            CheckRisk();
        }
        protected override void OnBar()
        {
            if(!_ready||Account.IsLive)return;
            CheckRisk();if(_hard||_closeRequested||_sending)return;
            var now=Server.Time;var s=Snapshot();
            if(Bars.Count<102||_m15.Count<101)return;
            int i=Bars.Count-2;DateTime decision=Bars.OpenTimes[i].AddMinutes(5);
            if(decision<=_lastDecision)return;
            _lastDecision=decision;
            if((now-decision).TotalSeconds<0||(now-decision).TotalSeconds>30||Bars.OpenTimes.LastValue!=decision||Bars.OpenTimes[i]-Bars.OpenTimes[i-1]!=TimeSpan.FromMinutes(5))return;
            if(now.Minute%30==0)Report(s);
            if(!ProbePolicy.Permit(Account.IsLive,EnableOrders,true,false,Positions.Count>0,Isolated(),_pausedDay==now.Date,s)||!ProbePolicy.EntryWindow(now)||Blackout()||!EntryHealth())return;
            int j=TrendSignalRules.ClosedTrendIndex(_m15.Count,k=>_m15.OpenTimes[k],decision);
            if(j<100||decision-_m15.OpenTimes[j].AddMinutes(15)>=TimeSpan.FromMinutes(15))return;
            string why;int d=TrendSignalRules.Direction(_tf.Result[j],_ts.Result[j],_m15.ClosePrices[j],_fast.Result[i],_slow.Result[i],_fast.Result[i-1],
                Bars.OpenPrices[i],Bars.ClosePrices[i],Bars.ClosePrices[i-1],Bars.HighPrices[i-1],Bars.LowPrices[i-1],out why);
            if(d==0)return;
            var h=History.FindAll(Label,SymbolName);var last=h.OrderByDescending(x=>x.EntryTime).FirstOrDefault();
            if(last!=null&&(now-last.EntryTime).TotalMinutes<15)return;
            double atr=_atr.Result[j]/Symbol.PipSize;if(!Valid(atr)||atr<=0)return;
            double stop=Math.Max(5,1.5*atr),spread=(Symbol.Ask-Symbol.Bid)/Symbol.PipSize;
            double units=Symbol.VolumeInUnitsMin;
            var side=d>0?TradeType.Buy:TradeType.Sell;
            double budget=s.Budget(Equity,0),risk=Symbol.AmountRisked(units,stop+spread+2)+.12*units/1000;
            double margin=Symbol.GetEstimatedMargin(side,units),cap=Math.Min(Math.Min(s.Balance,Equity)*.10,Account.FreeMargin*.49);
            if(!TrendSignalRules.RiskAllows(budget,risk,margin,cap,spread,stop))
            {Print("PROBE_SKIP signal={0} risk={1:F3} budget={2:F3} margin={3:F3} cap={4:F3} spread={5:F3}",d,risk,budget,margin,cap,spread);return;}
            if(Account.IsLive||!EnableOrders||!Isolated()||Positions.Count>0||Blackout())return;
            double bid=Symbol.Bid,ask=Symbol.Ask;
            double requested=d>0?ask:bid;
            if(!Valid(bid)||!Valid(ask)||bid<=0||ask<bid)return;
            // Refresh costs immediately before sending; do not rely on the earlier bar quote.
            spread=(ask-bid)/Symbol.PipSize;
            s=Snapshot();budget=s.Budget(Equity,0);risk=Symbol.AmountRisked(units,stop+spread+2)+.12*units/1000;
            margin=Symbol.GetEstimatedMargin(side,units);cap=Math.Min(Math.Min(s.Balance,Equity)*.10,Account.FreeMargin*.49);
            if(!ProbePolicy.Permit(Account.IsLive,EnableOrders,true,false,Positions.Count>0,Isolated(),_pausedDay==Server.Time.Date,s)||!ProbePolicy.EntryWindow(Server.Time)||Blackout()||!EntryHealth()||!TrendSignalRules.RiskAllows(budget,risk,margin,cap,spread,stop))return;
            _sending=true;_openAttempts++;_plannedStop=stop;var timer=Stopwatch.StartNew();
            try
            {
                // Explicit 1-pip market-range restriction; actual broker response measured, never retried as unrestricted market order.
                var result=ExecuteMarketRangeOrder(side,SymbolName,units,1.0,requested,Label,stop,stop*1.5,"Ultimate DEMO diagnostic");
                timer.Stop();
                if(!result.IsSuccessful||result.Position==null)
                {
                    _rejects++;_pausedDay=Server.Time.Date;
                    Print("PROBE_REJECT side={0} ref={1:F6} spread={2:F3} elapsedMs={3:F1} error={4}; pause UTC day",side,requested,spread,timer.Elapsed.TotalMilliseconds,result.Error);
                    return;
                }
                var p=result.Position;
                Print("PROBE_FILL id={0} side={1} units={2} quote={3:F6} fill={4:F6} spread={5:F3} entrySlippagePips={6:F3} roundTripRequestMs={7:F1} estimatedRiskUSD={8:F3} estimatedMarginUSD={9:F3} actualMarginUSD={10:F3}",
                    p.Id,side,p.VolumeInUnits,requested,p.EntryPrice,spread,ProbePolicy.EntrySlippage(d>0,requested,p.EntryPrice,Symbol.PipSize),timer.Elapsed.TotalMilliseconds,risk,margin,p.Margin);
                if(!ProbePolicy.Protection(d>0,p.EntryPrice,p.StopLoss,p.TakeProfit,Symbol.PipSize,_plannedStop)||!ProbePolicy.FillWithinLimits(d>0,requested,p.EntryPrice,Symbol.PipSize,p.VolumeInUnits,units,p.Margin,cap))
                {_hard=true;_closeRequested=true;Print("PROBE FILL/PROTECTION MISMATCH: halt and attempt own close.");}
            }
            catch(Exception ex){_hard=true;_closeRequested=true;Print("PROBE EXCEPTION: {0}; halt; check History and Positions.",ex.GetType().Name);}
            finally{_sending=false;CheckRisk();}
        }
        protected override void OnStop()
        {
            if(_ready){Timer.Stop();Positions.Closed-=OnClosed;Report(Snapshot());}
            Print("PROBE STOP: stopping cBot does not guarantee closing positions. Check account Positions; save Journal before restart.");
        }
    }
}
