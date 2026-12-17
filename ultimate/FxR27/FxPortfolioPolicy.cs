using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
namespace cAlgo.Robots
{
    public readonly struct FxDeal
    {
        public readonly int Id;
        public readonly string Pair;
        public readonly DateTime Entry,Close;
        public readonly double Net,Units;
        public FxDeal(int id,string pair,DateTime entry,DateTime close,double net,double units)
        {Id=id;Pair=pair;Entry=entry;Close=close;Net=net;Units=units;}
    }
    public sealed class FxLedger
    {
        public double Opening,Balance,Peak,DayStart,DayNet,WeekNet;
        public int Today,Week,Total,FxWeek;
        public bool Valid=true,Hard,DayBreach;
        public string Fault="NONE";
        public bool Retryable;
        public static FxLedger Invalid(string reason,bool retryable=false)
            =>new FxLedger{Valid=false,Fault=reason,Retryable=retryable};
    }
    // Independent per-symbol circuit breaker, only for definitive no-fill contract/session rejections.
    public sealed class FxRejectGate
    {
        public int Count {get;private set;}
        public DateTime Day {get;private set;}=DateTime.MinValue;
        public DateTime Until {get;private set;}=DateTime.MinValue;
        public string LastError {get;private set;}="NONE";
        public bool Blocked(DateTime utc)=>utc<Until;
        public bool Record(DateTime utc,string error,bool confirmedNoFill)
        {
            if(!confirmedNoFill||!FxPortfolioPolicy.LocalReject(error)||utc.Kind==DateTimeKind.Local||utc.Date<Day)return false;
            if(Day!=utc.Date){Day=utc.Date;Count=0;}
            Count=Math.Min(2,Count+1);
            LastError=error;
            var cooldown=utc.AddMinutes(15);
            // At most two definitive rejections per UTC day for the same instrument.
            // Do not shorten an existing cooldown at rollover.
            var next=Count>=2&&utc.Date.AddDays(1)>cooldown?utc.Date.AddDays(1):cooldown;
            if(next>Until)Until=next;
            return true;
        }
    }
    public static class FxPortfolioPolicy
    {
        // Unknown, account-wide and ambiguous execution outcomes are not local.
        public static bool LocalReject(string error)
            =>error=="BadVolume"||error=="InvalidStopLossTakeProfit"||error=="MarketClosed"||error=="UnknownSymbol";
        public static bool DefinitiveNoFill(bool success,bool returnedPosition,bool returnedPending,bool unchangedOwnPositions,bool ledgerValid,
            int closedBefore,int closedAfter,double balanceBefore,double balanceAfter)
            =>!success&&!returnedPosition&&!returnedPending&&unchangedOwnPositions&&ledgerValid&&closedBefore>=0&&closedBefore==closedAfter&&
              Positive(balanceBefore)&&Positive(balanceAfter)&&Math.Abs(balanceBefore-balanceAfter)<=.005;
        public static string RejectScope(string error,bool confirmedNoFill)
            =>!confirmedNoFill?"ACCOUNT_HARD":LocalReject(error)?"SYMBOL_COOLDOWN":
              error=="NoMoney"||error=="NoTradingPermission"?"ACCOUNT_DAY":"ACCOUNT_HARD";
        // A dated operator attestation is only valid for a reconciled, flat DEMO handover.
        // Prior runtime-only faults cannot be reconstructed from history: the operator must
        // inspect the previous instance's journal, including any rejects, cooldowns or hard/day latch.
        public static string HandoverDate(DateTime utc)=>utc.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        public static bool ReviewedHandover(bool live,bool executionTest,bool reviewed,string journalDate,
            DateTime utc,FxLedger s,double equity,int open,int pending,bool isolated)
            =>!live&&executionTest&&reviewed&&utc.Kind!=DateTimeKind.Local&&journalDate==HandoverDate(utc)&&
                s.Valid&&!s.Hard&&!s.DayBreach&&s.Total>0&&s.Today>0&&s.Today<MaxDaily&&s.Week>=s.Today&&s.Week<MaxWeekly&&
                open==0&&pending==0&&isolated&&Reconciled(s.Balance,equity)&&
                !DailyLossBreach(s,equity,executionTest)&&equity>Floor(s.Peak)&&Budget(s,equity,RiskLimit(executionTest),executionTest)>FeeReserve;
        public static bool RestartDayPause(int today,bool dayBreach,int recoveredOpen,bool reviewedHandover=false)
            =>(today!=0&&!reviewedHandover)||dayBreach||recoveredOpen!=0;
        public static bool DailyLossBreach(FxLedger s,double equity,bool executionTest)
            =>s.DayBreach||!Finite(equity)||s.DayNet+Math.Min(0,equity-s.Balance)<=-DailyLossLimit(executionTest)*s.DayStart;
        public static readonly string[] Pairs={"EURUSD","GBPUSD","AUDUSD","NZDUSD","USDJPY","USDCAD","USDCHF"};
        public static bool IsFx(string pair)=>Pairs.Contains(pair);
        public static bool UsdBase(string pair)=>IsFx(pair)&&pair.StartsWith("USD",StringComparison.Ordinal);
        public static double PipFor(string pair)=>!IsFx(pair)?0:pair=="USDJPY"?.01:.0001;
        public static bool Contract(string pair,double pip,double tick,double min,double step,double max)
            =>IsFx(pair)&&Positive(pip)&&Math.Abs(pip-PipFor(pair))<=1e-10&&Positive(tick)&&tick<=pip&&
                Positive(min)&&min<=PortfolioPolicy.MaxUnits&&Positive(step)&&step>=1&&Positive(max)&&max>=min;
        // Direct USD conversion bounds; cross-check broker account-currency estimate.
        // Conservative at the current quote plus/minus modeled movement, not a guarantee on gaps.
        public static double UsdValue(string pair,double units,double pips,double pip,double bid,double ask,bool upper)
        {
            if(!IsFx(pair)||new[]{units,pips,pip,bid,ask}.Any(x=>!Positive(x))||ask<bid||Math.Abs(pip-PipFor(pair))>1e-10)return double.NaN;
            double quote=units*pips*pip;
            if(!UsdBase(pair))return quote;
            double conversion=upper?bid-pips*pip:ask+pips*pip;
            return Positive(conversion)?quote/conversion:double.NaN;
        }
        public static double CheckedValue(string pair,double units,double pips,double pip,double bid,double ask,double broker,bool upper)
        {
            double model=UsdValue(pair,units,pips,pip,bid,ask,upper);
            return Positive(model)&&Positive(broker)?(upper?Math.Max(model,broker):Math.Min(model,broker)):double.NaN;
        }
        public const int MaxSignalAgeSeconds=90;
        public static bool FreshSignal(DateTime now,DateTime close)=>now>=close&&(now-close).TotalSeconds<=MaxSignalAgeSeconds;
        public static bool PriceStillNear(double mid,double close,double stop,double pip)
            =>new[]{mid,close,stop,pip}.All(Positive)&&Math.Abs(mid-close)/pip<=.2*stop+1e-8;
        public const int MaxFxWeekly=1500;
        public static bool FxWeekAllows(int count)=>count>=0&&count<MaxFxWeekly;
        public static double VolumeMax(string pair,double max)
            =>Positive(max)?(IsFx(pair)?Math.Min(max,PortfolioPolicy.MaxUnits):max):0;
        public static double FxStop(double atr,double pip)
            =>Positive(atr)&&Positive(pip)&&1.5*atr/pip<=50?Math.Max(10,1.5*atr/pip):0;
        public static double FxRange(double pip,double tick)
            =>Positive(pip)&&Positive(tick)&&tick<=pip?1:0;
        public static string FxPriceBlock(double bid,double ask,double stop,double pip,double range)
        {
            if(!Positive(bid)||!Positive(ask)||ask<bid||!Positive(pip))return "INVALID_QUOTE";
            if(!Positive(stop))return "STOP_INVALID";
            if((ask-bid)/pip>Math.Min(1.5,.2*stop)+1e-8)return "FX_SPREAD_LIMIT";
            return Positive(range)?"CLEAR":"FX_RANGE_INVALID";
        }
        public const double TargetR=2.5,MinNetTargetUSD=1.0,MinNetRewardRisk=1.5;
        public static double EntryAllocation(double budget,double minRisk,int open,double equity,bool test)
        {
            if(!Positive(equity))return 0;
            double cap=Math.Min(budget,(test?.015:.01)*equity);
            return Positive(cap)?Math.Min(cap,AllocationBudget(budget,minRisk,open)):0;
        }
        public static double NetTarget(double grossTarget,double totalRisk,double rawStopRisk)
            =>Positive(grossTarget)&&Positive(totalRisk)&&Positive(rawStopRisk)&&totalRisk>=rawStopRisk
                ?grossTarget-(totalRisk-rawStopRisk):double.NaN;
        public static bool TargetAllows(double net,double totalRisk)
            =>Finite(net)&&Positive(totalRisk)&&net>=MinNetTargetUSD&&net>=MinNetRewardRisk*totalRisk;
        public static bool TargetMatches(bool buy,double entry,double? tp,double pip,double tick,double target)
            =>tp.HasValue&&Positive(entry)&&Positive(tp.Value)&&Positive(pip)&&Positive(tick)&&Positive(target)&&
               Math.Abs((buy?tp.Value-entry:entry-tp.Value)/pip-target)<=tick/pip+1e-7;
        public static double Fee(string pair,double volume)=>IsFx(pair)?Math.Max(FeeReserve,.12*volume/1000):FeeReserve;
        public static double ConservativeEquity(double balance,double equity,IEnumerable<double> net)
        {
            var rows=net.ToArray();
            if(!Positive(balance)||!Positive(equity)||rows.Any(x=>!Finite(x)))return double.NaN;
            return Math.Min(equity,balance+rows.Sum(x=>Math.Min(0,x)));
        }
        // R15 selected-event calendar: USD events common to all pairs; local events separately scoped.
        public static CalendarGate CreateCalendar()=>new CalendarGate(CalendarGate.Utc("2026-12-09T00:00:00Z"),CalendarGate.Utc("2026-12-09T00:00:00Z"),CalendarGate.Utc("2026-12-12T00:00:00Z"),new[]{
                new NewsWindow(CalendarGate.Utc("2026-12-09T14:15:00Z"),CalendarGate.Utc("2026-12-09T16:00:00Z"),"USD wholesale trade"),
                new NewsWindow(CalendarGate.Utc("2026-12-09T17:15:00Z"),CalendarGate.Utc("2026-12-09T21:00:00Z"),"USD FOMC"),
                new NewsWindow(CalendarGate.Utc("2026-12-10T12:45:00Z"),CalendarGate.Utc("2026-12-10T18:15:00Z"),"USD CPI and Fed/quarterly releases"),
                new NewsWindow(CalendarGate.Utc("2026-12-11T14:15:00Z"),CalendarGate.Utc("2026-12-11T16:00:00Z"),"USD business formation"),
                new NewsWindow(CalendarGate.Utc("2026-12-11T18:15:00Z"),CalendarGate.Utc("2026-12-11T21:00:00Z"),"USD Fed speakers")
            });
        // Selected sources checked Dec 10; max 7-day reviewed validity. Subsequent coverage requires
        // an explicitly reviewed valid UTC payload; never invent a future review or skip known windows.
        public static CalendarGate CreateR19Calendar()=>new CalendarGate(CalendarGate.Utc("2026-12-10T00:00:00Z"),CalendarGate.Utc("2026-12-10T00:00:00Z"),CalendarGate.Utc("2026-12-17T00:00:00Z"),new[]{
            new NewsWindow(CalendarGate.Utc("2026-12-10T12:45:00Z"),CalendarGate.Utc("2026-12-10T18:15:00Z"),"USD CPI and scheduled events"),
            new NewsWindow(CalendarGate.Utc("2026-12-11T14:15:00Z"),CalendarGate.Utc("2026-12-11T16:00:00Z"),"USD business formation"),
            new NewsWindow(CalendarGate.Utc("2026-12-11T18:15:00Z"),CalendarGate.Utc("2026-12-11T21:00:00Z"),"USD Fed speakers"),
            new NewsWindow(CalendarGate.Utc("2026-12-14T12:45:00Z"),CalendarGate.Utc("2026-12-14T15:15:00Z"),"North American releases precaution"),
            new NewsWindow(CalendarGate.Utc("2026-12-15T12:45:00Z"),CalendarGate.Utc("2026-12-15T16:00:00Z"),"USD PPI and regional releases"),
            new NewsWindow(CalendarGate.Utc("2026-12-16T12:45:00Z"),CalendarGate.Utc("2026-12-16T16:30:00Z"),"USD retail sales, production and inventories")
        });
        public static bool R19Local(string pair,DateTime utc,int lookahead)
        {
            // UK GDP on Dec 11 is now confirmed at 07 UTC, replacing its old all-day precaution.
            bool oldUkDay=pair=="GBPUSD"&&utc>=CalendarGate.Utc("2026-12-11T00:00:00Z")&&utc<CalendarGate.Utc("2026-12-12T00:00:00Z");
            if(!oldUkDay&&AdditionalNews(pair,utc,lookahead))return true;
            if(pair=="GBPUSD"&&InWindow(utc,lookahead,"2026-12-11T06:15:00Z","2026-12-11T09:00:00Z"))return true;
            if(pair=="GBPUSD"&&InWindow(utc,lookahead,"2026-12-15T06:15:00Z","2026-12-15T08:45:00Z"))return true;
            if(pair=="GBPUSD"&&InWindow(utc,lookahead,"2026-12-16T06:15:00Z","2026-12-16T08:45:00Z"))return true;
            if(pair=="AUDUSD"&&InWindow(utc,lookahead,"2026-12-15T00:00:00Z","2026-12-15T04:00:00Z"))return true;
            if(pair=="AUDUSD"&&InWindow(utc,lookahead,"2026-12-16T00:00:00Z","2026-12-16T02:00:00Z"))return true;
            if(pair=="EURUSD"&&InWindow(utc,lookahead,"2026-12-14T07:00:00Z","2026-12-14T11:30:00Z"))return true;
            if(pair=="EURUSD"&&InWindow(utc,lookahead,"2026-12-15T07:00:00Z","2026-12-15T11:30:00Z"))return true;
            if(pair=="EURUSD"&&InWindow(utc,lookahead,"2026-12-16T07:00:00Z","2026-12-16T11:30:00Z"))return true;
            if(pair=="USDCAD"&&InWindow(utc,lookahead,"2026-12-14T12:45:00Z","2026-12-14T15:30:00Z"))return true;
            if(pair=="USDCAD"&&InWindow(utc,lookahead,"2026-12-15T12:00:00Z","2026-12-15T18:00:00Z"))return true;
            if(pair=="USDCAD"&&InWindow(utc,lookahead,"2026-12-16T12:45:00Z","2026-12-16T15:30:00Z"))return true;
            if(pair=="USDCHF"&&InWindow(utc,lookahead,"2026-12-16T13:15:00Z","2026-12-16T15:30:00Z"))return true;
            if(pair=="USDJPY"&&InWindow(utc,lookahead,"2026-12-14T00:00:00Z","2026-12-14T06:30:00Z"))return true;
            if(pair=="USDJPY"&&InWindow(utc,lookahead,"2026-12-15T00:00:00Z","2026-12-15T06:30:00Z"))return true;
            if(pair=="USDJPY"&&InWindow(utc,lookahead,"2026-12-16T00:00:00Z","2026-12-16T06:30:00Z"))return true;
            if(pair=="NZDUSD"&&InWindow(utc,lookahead,"2026-12-14T00:00:00Z","2026-12-14T02:00:00Z"))return true;
            if(pair=="NZDUSD"&&InWindow(utc,lookahead,"2026-12-15T20:00:00Z","2026-12-15T23:59:00Z"))return true;
            if(pair=="NZDUSD"&&InWindow(utc,lookahead,"2026-12-16T00:00:00Z","2026-12-16T02:00:00Z"))return true;
            if(pair=="NZDUSD"&&InWindow(utc,lookahead,"2026-12-16T20:00:00Z","2026-12-16T23:59:00Z"))return true;
            // Major central-bank decisions Dec 17/18 and adjacent NZ/AU releases; conservative
            // local precaution where exact time not confirmed; applies also under a future overlay.
            if(pair=="GBPUSD"&&InWindow(utc,lookahead,"2026-12-17T11:00:00Z","2026-12-17T14:30:00Z"))return true;
            if(pair=="EURUSD"&&InWindow(utc,lookahead,"2026-12-17T09:00:00Z","2026-12-17T16:00:00Z"))return true;
            if(pair=="USDJPY"&&InWindow(utc,lookahead,"2026-12-17T00:00:00Z","2026-12-19T00:00:00Z"))return true;
            if(pair=="AUDUSD"&&InWindow(utc,lookahead,"2026-12-17T00:00:00Z","2026-12-17T02:00:00Z"))return true;
            if(pair=="NZDUSD"&&InWindow(utc,lookahead,"2026-12-17T20:00:00Z","2026-12-18T02:00:00Z"))return true;
            return false;
        }
        public static string R19Gate(string pair,DateTime utc,CalendarGate active,CalendarGate compiled,int lookahead=5)
        {
            if(!IsFx(pair))return "UNAPPROVED_PAIR";
            if(!SessionEntry(utc))return "FX_SESSION_OR_ROLLOVER_CLOSED";
            if(active==null||!active.Valid||utc.AddMinutes(lookahead)>=active.ValidUntil)return "FX_CALENDAR_SCOPE_EXPIRED";
            if(R19Local(pair,utc,lookahead))return "FX_PAIR_NEWS_BLOCK";
            if(InWindow(utc,lookahead,"2026-12-17T12:45:00Z","2026-12-17T16:00:00Z")||
                InWindow(utc,lookahead,"2026-12-18T13:00:00Z","2026-12-18T16:30:00Z"))return "FX_CALENDAR_BLOCK";
            return ReviewedCalendarPayload.Blocked(active,compiled,utc,lookahead,out _)?"FX_CALENDAR_BLOCK":"CLEAR";
        }
        // R29: expiry alone cannot disable an explicitly enabled DEMO experiment.
        // Keep known blackout windows and all quote, risk and market checks. Do not claim
        // that a stale list is a current economic calendar. Invalid payloads still fail closed.
        public static bool DemoCalendarFallback(DateTime utc,CalendarGate active,CalendarGate compiled,bool live,bool executionTest,bool requireReviewed,int lookahead=5)
            =>!live&&executionTest&&!requireReviewed&&active!=null&&active.Valid&&compiled!=null&&compiled.Valid&&
              utc.Kind!=DateTimeKind.Local&&lookahead>=0&&lookahead<=120&&utc>=active.ValidUntil.AddMinutes(-lookahead);
        private static bool R29KnownGlobal(DateTime utc,int lookahead)
            =>InWindow(utc,lookahead,"2026-12-17T12:45:00Z","2026-12-17T16:00:00Z")||
              InWindow(utc,lookahead,"2026-12-18T13:00:00Z","2026-12-18T16:30:00Z")||
              // BEA release schedule reviewed 2026-12-16: GDP and PCE at 13:30 UTC Dec 23.
              InWindow(utc,lookahead,"2026-12-23T12:45:00Z","2026-12-23T16:00:00Z");
        public static string R29CalendarGate(string pair,DateTime utc,CalendarGate active,CalendarGate compiled,bool live,bool executionTest,bool requireReviewed,int lookahead=5)
        {
            if(live)return "LIVE_BLOCKED";
            if(!IsFx(pair))return "UNAPPROVED_PAIR";
            if(lookahead<0||lookahead>120||!SessionEntry(utc))return "FX_SESSION_OR_ROLLOVER_CLOSED";
            if(active==null||!active.Valid||compiled==null||!compiled.Valid)return "FX_CALENDAR_INVALID";
            if(R19Local(pair,utc,lookahead))return "FX_PAIR_NEWS_BLOCK";
            if(R29KnownGlobal(utc,lookahead))return "FX_CALENDAR_BLOCK";
            if(active.KnownWindowBlocked(utc,lookahead,out _)||compiled.KnownWindowBlocked(utc,lookahead,out _))return "FX_CALENDAR_BLOCK";
            if(DemoCalendarFallback(utc,active,compiled,live,executionTest,requireReviewed,lookahead))return "CLEAR";
            return R19Gate(pair,utc,active,compiled,lookahead);
        }
        // R30: no fixed clock session, Friday cutoff or rollover clock.
        // MarketHours.IsOpened and TimeTillClose are separately required at runtime.
        public static string R30CalendarGate(string pair,DateTime utc,CalendarGate active,CalendarGate compiled,bool live,bool executionTest,bool requireReviewed,int lookahead=5)
        {
            if(live)return "LIVE_BLOCKED";
            if(!IsFx(pair))return "UNAPPROVED_PAIR";
            if(utc.Kind==DateTimeKind.Local||lookahead<0||lookahead>120)return "INVALID_CLOCK";
            if(active==null||!active.Valid||compiled==null||!compiled.Valid)return "FX_CALENDAR_INVALID";
            if(R19Local(pair,utc,lookahead))return "FX_PAIR_NEWS_BLOCK";
            if(R29KnownGlobal(utc,lookahead)||active.KnownWindowBlocked(utc,lookahead,out _)||compiled.KnownWindowBlocked(utc,lookahead,out _))return "FX_CALENDAR_BLOCK";
            if(DemoCalendarFallback(utc,active,compiled,live,executionTest,requireReviewed,lookahead))return "CLEAR";
            if(utc.AddMinutes(lookahead)>=active.ValidUntil)return "FX_CALENDAR_SCOPE_EXPIRED";
            return ReviewedCalendarPayload.Blocked(active,compiled,utc,lookahead,out _)?"FX_CALENDAR_BLOCK":"CLEAR";
        }
        public static bool R30CalendarRunway(string pair,DateTime utc,CalendarGate active,CalendarGate compiled,bool live,bool executionTest,bool requireReviewed)
        {
            for(int i=0;i<=MinimumRunwayMinutes;i++)
                if(R30CalendarGate(pair,utc.AddMinutes(i),active,compiled,live,executionTest,requireReviewed,0)!="CLEAR")return false;
            return true;
        }
        public static bool R30MarketAllows(bool open,double minutesToClose)=>open&&Finite(minutesToClose)&&minutesToClose>5;
        public static bool R29CalendarRunway(string pair,DateTime utc,CalendarGate active,CalendarGate compiled,bool live,bool executionTest,bool requireReviewed)
        {
            for(int i=0;i<=MinimumRunwayMinutes;i++)
                if(R29CalendarGate(pair,utc.AddMinutes(i),active,compiled,live,executionTest,requireReviewed,0)!="CLEAR")return false;
            return true;
        }
        public static bool R19Runway(string pair,DateTime utc,CalendarGate active,CalendarGate compiled)
        {
            for(int i=0;i<=MinimumRunwayMinutes;i++)
                if(R19Gate(pair,utc.AddMinutes(i),active,compiled,0)!="CLEAR")return false;
            return true;
        }
        public static bool SessionEntry(DateTime utc)
            =>utc.Kind!=DateTimeKind.Local&&utc.DayOfWeek!=DayOfWeek.Saturday&&utc.DayOfWeek!=DayOfWeek.Sunday&&
              (utc.DayOfWeek!=DayOfWeek.Friday||utc.Hour<19)&&utc.TimeOfDay<TimeSpan.FromMinutes(1405)&&
              !(utc.TimeOfDay>=TimeSpan.FromMinutes(1305)&&utc.TimeOfDay<TimeSpan.FromMinutes(1340));
        public static bool EntryBoundary(DateTime utc,DateTime entry)
            =>utc.Kind==DateTimeKind.Local||utc.Date!=entry.Date||utc.DayOfWeek==DayOfWeek.Saturday||utc.DayOfWeek==DayOfWeek.Sunday||
              (utc.DayOfWeek==DayOfWeek.Friday&&utc.Hour>=19)||utc.TimeOfDay>=TimeSpan.FromMinutes(1435)||
              (utc.TimeOfDay>=TimeSpan.FromMinutes(1305)&&utc.TimeOfDay<TimeSpan.FromMinutes(1340));
        public static bool Scope(string pair,DateTime utc,int lookahead)
            =>IsFx(pair)&&utc.Kind!=DateTimeKind.Local&&lookahead>=0&&CompiledCalendar.PortfolioSourcesReviewed&&
              utc>=CalendarGate.Utc("2026-12-09T00:00:00Z")&&utc.AddMinutes(lookahead)<CalendarGate.Utc("2026-12-12T00:00:00Z");
        private static bool InWindow(DateTime utc,int lookahead,string a,string b)
            =>utc<CalendarGate.Utc(b)&&utc.AddMinutes(lookahead)>=CalendarGate.Utc(a);
        public static bool AdditionalNews(string pair,DateTime utc,int lookahead)
        {
            if(pair=="EURUSD"&&(InWindow(utc,lookahead,"2026-12-09T06:15:00Z","2026-12-09T07:45:00Z")||
                InWindow(utc,lookahead,"2026-12-09T08:25:00Z","2026-12-09T10:40:00Z")||
                InWindow(utc,lookahead,"2026-12-09T12:10:00Z","2026-12-09T14:25:00Z")||
                InWindow(utc,lookahead,"2026-12-09T17:15:00Z","2026-12-09T19:30:00Z")||
                InWindow(utc,lookahead,"2026-12-10T00:00:00Z","2026-12-11T00:00:00Z")))return true;
            if(pair=="GBPUSD"&&(InWindow(utc,lookahead,"2026-12-09T08:45:00Z","2026-12-09T11:00:00Z")||
                InWindow(utc,lookahead,"2026-12-09T16:45:00Z","2026-12-09T18:30:00Z")||
                InWindow(utc,lookahead,"2026-12-10T00:00:00Z","2026-12-11T00:00:00Z")||
                InWindow(utc,lookahead,"2026-12-11T00:00:00Z","2026-12-12T00:00:00Z")))return true;
            if(pair=="AUDUSD"&&(InWindow(utc,lookahead,"2026-12-09T00:00:00Z","2026-12-09T01:30:00Z")||
                InWindow(utc,lookahead,"2026-12-10T00:00:00Z","2026-12-11T00:00:00Z")||
                InWindow(utc,lookahead,"2026-12-11T00:00:00Z","2026-12-11T01:30:00Z")))return true;
            if(pair=="USDCAD")
            {
                if(utc>=CalendarGate.Utc("2026-12-08T00:00:00Z")&&utc<CalendarGate.Utc("2026-12-12T00:00:00Z")&&
                    utc.TimeOfDay<TimeSpan.FromHours(14.5)&&utc.AddMinutes(lookahead).TimeOfDay>=TimeSpan.FromHours(12.75))return true;
                if(InWindow(utc,lookahead,"2026-12-09T14:00:00Z","2026-12-09T16:30:00Z"))return true;
            }
            if(pair=="USDCHF"&&(InWindow(utc,lookahead,"2026-12-10T07:45:00Z","2026-12-10T11:00:00Z")||
                InWindow(utc,lookahead,"2026-12-11T07:15:00Z","2026-12-11T10:00:00Z")))return true;
            if(pair=="USDJPY"&&(InWindow(utc,lookahead,"2026-12-07T23:00:00Z","2026-12-08T06:30:00Z")||
                InWindow(utc,lookahead,"2026-12-08T23:00:00Z","2026-12-09T01:00:00Z")||
                InWindow(utc,lookahead,"2026-12-09T23:00:00Z","2026-12-10T09:00:00Z")))return true;
            if(pair=="NZDUSD"&&(InWindow(utc,lookahead,"2026-12-08T23:00:00Z","2026-12-09T03:30:00Z")||
                InWindow(utc,lookahead,"2026-12-09T20:00:00Z","2026-12-10T00:30:00Z")||
                InWindow(utc,lookahead,"2026-12-10T20:00:00Z","2026-12-11T00:30:00Z")))return true;
            return false;
        }
        public static string FxEntryGate(string pair,DateTime utc,CalendarGate active,CalendarGate compiled)
        {
            if(!IsFx(pair))return "UNAPPROVED_PAIR";
            if(!SessionEntry(utc))return "FX_SESSION_OR_ROLLOVER_CLOSED";
            if(!Scope(pair,utc,5))return "FX_CALENDAR_SCOPE_EXPIRED";
            if(AdditionalNews(pair,utc,5))return "FX_PAIR_NEWS_BLOCK";
            return ReviewedCalendarPayload.Blocked(active,compiled,utc,5,out _)?"FX_CALENDAR_BLOCK":"CLEAR";
        }
        public static bool EntryHazard(string pair,DateTime utc,DateTime entry,CalendarGate active,CalendarGate compiled)
            =>!IsFx(pair)||EntryBoundary(utc,entry)||!Scope(pair,utc,0)||AdditionalNews(pair,utc,0)||
              ReviewedCalendarPayload.Blocked(active,compiled,utc,0,out _);
        public const double FeeReserve=.10;
        public static double RiskLimit(bool executionTest)=>executionTest?.03:.02;
        public static double DailyLossLimit(bool executionTest)=>.03;
        public static bool WideSolProbe(string symbol,bool executionTest,bool probe)
            =>symbol=="SOLUSD"&&executionTest&&probe;
        public static double EntrySpreadLimit(bool wideSolProbe)=>wideSolProbe?75:15;
        public static double QuoteSpreadLimit(bool wideSolProbe)=>wideSolProbe?85:25;
        public static bool ProbePending(bool executionTest,bool hasExecuted)=>executionTest&&!hasExecuted;
        // Deterministic execution test, not a validated trading edge: closed M5/M15 trend alignment.
        public static int ProbeDirection(double fast,double slow,double trendFast,double trendSlow,double close)
        {
            if(new[]{fast,slow,trendFast,trendSlow,close}.Any(x=>!Positive(x)))return 0;
            return fast>slow&&trendFast>trendSlow&&close>=fast?1:
                   fast<slow&&trendFast<trendSlow&&close<=fast?-1:0;
        }
        public static bool ProbeTimeExit(DateTime now,DateTime entry,bool probe)
            =>probe&&(now-entry).TotalMinutes>=20;
        public static bool SampleEnabled(bool live,bool executionTest,bool requested)
            =>!live&&executionTest&&requested;
        public static bool SampleCooldown(DateTime decision,DateTime lastClose)
            =>lastClose==DateTime.MinValue||decision>=lastClose.AddMinutes(15);
        public static int CooldownMinutes(double lastNet,int losses)
            =>losses>=2?30:losses==1||!Finite(lastNet)||lastNet<1?15:5;
        public static bool ResearchCooldown(DateTime decision,DateTime lastClose,double lastNet,int losses)
            =>lastClose==DateTime.MinValue||decision>=lastClose.AddMinutes(CooldownMinutes(lastNet,losses));
        public const int MinimumRunwayMinutes=30;
        public static bool Runway(string pair,DateTime utc,CalendarGate active,CalendarGate compiled)
        {
            for(int i=0;i<=MinimumRunwayMinutes;i++)
                if(EntryHazard(pair,utc.AddMinutes(i),utc,active,compiled))return false;
            return true;
        }
        public static bool RangeRoom(int d,double price,double edge,double stop,double pip,double spread)
            =>(d==1||d==-1)&&new[]{price,edge,stop,pip}.All(Positive)&&Finite(spread)&&spread>=0&&
                d*(edge-price)/pip>=TargetR*stop+spread+1;
        // A missing review is an authorization gate, not evidence of a runtime fault.
        public static string RuntimeHardReason(FxLedger ledger,bool isolated,double equity)
        {
            if(!ledger.Valid)return "LEDGER_INVALID";
            if(!isolated)return "ACCOUNT_NOT_ISOLATED";
            if(ledger.Hard)return "REPLAYED_DRAWDOWN";
            if(!Positive(equity))return "INVALID_EQUITY";
            if(equity<=Floor(ledger.Peak))return "EQUITY_DRAWDOWN";
            return "NONE";
        }
        // A transient broker snapshot is an entry hold, not a permission to trade or liquidate.
        // Resume only after a fresh snapshot reconciles with the original baseline.
        public static string LedgerAction(FxLedger s,bool isolated,double equity)
        {
            if(!isolated)return "ACCOUNT_NOT_ISOLATED";
            if(!Positive(equity))return "INVALID_EQUITY";
            if(!s.Valid)return s.Retryable?"LEDGER_WAIT":"LEDGER_"+s.Fault;
            return RuntimeHardReason(s,isolated,equity);
        }
        // Real account-wide emergency, separate from an entry-only latch. A valid replayed
        // peak is necessary; a malformed ledger or unavailable equity cannot authorize mass liquidation.
        public static bool AccountEmergency(FxLedger ledger,double equity)
            =>ledger.Valid&&Positive(ledger.Peak)&&Finite(equity)&&equity<=Floor(ledger.Peak);
        public static bool PositionProtected(bool buy,double entry,double? stop,double? target)
            =>Positive(entry)&&stop.HasValue&&target.HasValue&&Positive(stop.Value)&&Positive(target.Value)&&
                (buy?stop.Value<entry&&target.Value>entry:stop.Value>entry&&target.Value<entry);
        // Deliberately excludes clock, calendar, feed, floating daily stop, entry authorization,
        // and normal market close. Broker-held SL/TP remain in force. Explicit manual maintenance
        // and verified emergencies are the only account-wide close requests.
        public static string PositionExitRequest(bool accountEmergency,bool maintenance,bool protectedPosition,bool reservationMatches)
            =>accountEmergency?"ACCOUNT_EQUITY_EMERGENCY":maintenance?"MANUAL_MAINTENANCE":
                !protectedPosition?"PROTECTION_MISSING_OR_INVALID":!reservationMatches?"POSITION_RESERVATION_MISMATCH":"NONE";
        // R29: prior closed trades do not constitute an integrity fault. Auto-authorize a
        // reconciled, isolated, flat DEMO account only; retain the original ledger and drawdown.
        // A previous run's runtime-only faults cannot be reconstructed by cTrader Cloud.
        public static string DemoRestartGate(bool live,bool executionTest,FxLedger s,bool isolated,int open,int pending,double equity)
        {
            if(live||!executionTest)return "DEMO_EXECUTION_TEST_REQUIRED";
            if(s==null||!s.Valid)return "STARTUP_LEDGER_WAIT";
            if(!isolated||pending!=0)return "ACCOUNT_NOT_ISOLATED";
            if(open!=0)return "RECOVERED_POSITION_WAIT";
            if(s.Hard||!Positive(equity)||equity<=Floor(s.Peak))return "RESTART_RISK_BLOCK";
            if(!Reconciled(s.Balance,equity))return "STARTUP_EQUITY_RECONCILIATION_WAIT";
            if(s.DayBreach||DailyLossBreach(s,equity,executionTest))return "RESTART_DAILY_LOSS";
            return "CLEAR";
        }
        public static bool PriorReviewRequired(int total,int open,bool reviewedClean)
            =>(total>0||open>0)&&!reviewedClean;
        public static string DispatchGate(bool reviewRequired,bool hard,string hardReason)
            =>hard?"HARD_LATCH_"+hardReason:reviewRequired?"PRIOR_JOURNAL_REVIEW_REQUIRED":"CLEAR";
        public static bool CleanUpgrade(bool live,bool reviewed,bool valid,bool hard,bool dayBreach,bool isolated,
            int open,int pending,double balance,double equity)
            =>!live&&reviewed&&valid&&!hard&&!dayBreach&&isolated&&open==0&&pending==0&&Reconciled(balance,equity);
        public static int SampleDirection(double fast,double slow,double trendFast,double trendSlow,
            double close,double open,double previousClose)
        {
            if(!Positive(open)||!Positive(previousClose))return 0;
            int dir=ProbeDirection(fast,slow,trendFast,trendSlow,close);
            return dir>0&&close>open&&close>previousClose?1:
                   dir<0&&close<open&&close<previousClose?-1:0;
        }
        public static bool SampleTimeExit(DateTime now,DateTime entry,bool sample)
            =>sample&&(now-entry).TotalMinutes>=45;
        // Shared portfolio upper bounds, never entry quotas.
        public const int MaxOpen=2,MaxDaily=300,MaxWeekly=1500;
        public static bool Isolated(IEnumerable<string> ownPairs,int allPositions,int pending)
        {
            var pairs=ownPairs.ToArray();
            return pending==0&&pairs.Length==allPositions&&pairs.Length<=MaxOpen&&
                pairs.All(x=>Pairs.Contains(x))&&pairs.Distinct().Count()==pairs.Length;
        }
        public static bool SameProtection(string symbol,string expectedSymbol,bool buy,bool expectedBuy,double volume,double expectedVolume,
            double? sl,double? expectedSl,double? tp,double? expectedTp)
            =>symbol==expectedSymbol&&buy==expectedBuy&&Positive(volume)&&Positive(expectedVolume)&&
                Math.Abs(volume-expectedVolume)<=1e-10*Math.Max(1,expectedVolume)&&
                sl.HasValue&&tp.HasValue&&expectedSl.HasValue&&expectedTp.HasValue&&
                Positive(sl.Value)&&Positive(tp.Value)&&sl.Value==expectedSl.Value&&tp.Value==expectedTp.Value;
        public static double RemainingRisk(double total,double reserved)
            =>Finite(total)&&total>=0&&Finite(reserved)&&reserved>=0?Math.Max(0,total-reserved):0;
        // Do not grant diversification credit to correlated crypto positions.
        // Allocate ordinary entries across remaining slots, but allow a larger minimum if it fits the whole budget.
        public static double AllocationBudget(double remaining,double minimumRisk,int open)
            =>Positive(remaining)&&Positive(minimumRisk)&&open>=0&&open<MaxOpen&&minimumRisk<=remaining
                ?Math.Min(remaining,Math.Max(remaining/Math.Min(3,MaxOpen-open),minimumRisk)):0;
        public static bool Finite(double x)=>double.IsFinite(x);
        public static bool Positive(double x)=>Finite(x)&&x>0;
        public static DateTime Monday(DateTime d)=>d.Date.AddDays(-(((int)d.DayOfWeek+6)%7));
        public static double Floor(double peak)=>Positive(peak)?.90*peak:double.PositiveInfinity;
        // Historical opening baseline: do not erase pilot losses or permit later outside trades.
        public static bool TryOpeningBaseline(double seed,IEnumerable<FxDeal> prior,IEnumerable<DateTime> ownEntries,
            DateTime now,out double balance,out string signature)
        {
            balance=0;signature="";
            if(!Positive(seed))return false;
            var entries=ownEntries.ToArray();
            if(entries.Any(t=>t>now))return false;
            var rows=prior.OrderBy(x=>x.Close).ThenBy(x=>x.Id).ToArray();
            var ids=new HashSet<int>();DateTime boundary=entries.Length==0?now:entries.Min();
            foreach(var d in rows)
                if(d.Id<=0||!ids.Add(d.Id)||string.IsNullOrWhiteSpace(d.Pair)||!Finite(d.Net)||!Positive(d.Units)||
                    d.Entry>d.Close||d.Close>now||(entries.Length>0&&d.Close>=boundary))return false;
            balance=seed+rows.Sum(x=>x.Net);
            if(!Positive(balance))return false;
            string R(double v)=>v.ToString("R",CultureInfo.InvariantCulture);
            var canonical=R(seed)+"|"+string.Join("|",rows.Select(d=>d.Id.ToString(CultureInfo.InvariantCulture)+","+
                d.Pair+","+d.Entry.Ticks.ToString(CultureInfo.InvariantCulture)+","+d.Close.Ticks.ToString(CultureInfo.InvariantCulture)+","+R(d.Net)+","+R(d.Units)));
            signature=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
            return true;
        }
        public static bool Reconciled(double replayedBalance,double actualBalance)
            =>Positive(replayedBalance)&&Positive(actualBalance)&&Math.Abs(actualBalance-replayedBalance)<=.02;
        // When the broker omits its original seed, this inference is not proof of hidden cash flows.
        public static double InferredSeed(double balance,double closedNet)
            =>Positive(balance)&&Finite(closedNet)?Math.Round(balance-closedNet,2,MidpointRounding.AwayFromZero):double.NaN;
        public static bool Binding(string requested,string actual,string m5,string m15,bool frames)
            =>Pairs.Contains(requested)&&requested==actual&&requested==m5&&requested==m15&&frames;
        public static bool SessionAllows(bool open,double minutesToClose)=>open&&Finite(minutesToClose)&&minutesToClose>5;
        public static string EntryBlock(bool live,bool enabled,bool maintenance,bool valid,bool hard,bool paused,bool market,int open,int pending,int daily,int weekly,bool sameSymbol=false)
        {
            if(live)return "LIVE_BLOCKED";
            if(!enabled)return "ORDERS_DISABLED";
            if(maintenance)return "MAINTENANCE";
            if(!valid)return "LEDGER_INVALID";
            if(hard)return "HARD_LATCH";
            if(paused)return "DAY_PAUSED";
            if(!market)return "MARKET_OR_FEED_GATE";
            if(open<0||open>=MaxOpen)return "OPEN_POSITION_CAP";
            if(sameSymbol)return "SYMBOL_ALREADY_OPEN";
            if(pending!=0)return "PENDING_ORDER";
            if(daily<0||daily>=MaxDaily)return "DAILY_CAP";
            if(weekly<0||weekly>=MaxWeekly)return "WEEKLY_CAP";
            return "CLEAR";
        }
        public static bool MayEnter(bool live,bool enabled,bool maintenance,bool valid,bool hard,bool paused,bool market,int open,int pending,int daily,int weekly,bool sameSymbol=false)
            =>EntryBlock(live,enabled,maintenance,valid,hard,paused,market,open,pending,daily,weekly,sameSymbol)=="CLEAR";
        public static string PriceBlock(double bid,double ask,double stop,double pip,double range,bool wideSolProbe=false)
        {
            if(!Positive(bid)||!Positive(ask)||ask<bid||!Positive(pip))return "INVALID_QUOTE";
            if(SpreadBps(bid,ask)>EntrySpreadLimit(wideSolProbe))return wideSolProbe?"SPREAD_OVER_75_BPS":"SPREAD_OVER_15_BPS";
            if(!Positive(stop))return "STOP_INVALID_OR_TOO_WIDE";
            if(!SpreadAllows(bid,ask,stop,pip,wideSolProbe))return "SPREAD_VS_STOP";
            if(!Positive(range))return "RANGE_BELOW_TICK_OR_INVALID";
            return "CLEAR";
        }
        public static string MinimumBlock(double raw,double min,double risk,double margin,double budget,double room)
        {
            if(!Positive(raw)||!Positive(min))return "INVALID_VOLUME_ESTIMATE";
            if(raw<min)return "RAW_VOLUME_BELOW_MINIMUM";
            if(!Positive(risk)||!Positive(margin))return "INVALID_MINIMUM_COST";
            if(risk>budget+1e-8)return "MINIMUM_RISK_EXCEEDS_BUDGET";
            if(margin>room+1e-8)return "MINIMUM_MARGIN_EXCEEDS_ROOM";
            return "NORMALIZATION_OR_VOLUME_SEARCH";
        }
        // No weekday filter: cryptocurrency sessions are queried from broker metadata.
        public static bool TimeExit(DateTime now,DateTime opened,bool market,double minutesToClose)
            =>now<opened||now.Date!=opened.Date||(now-opened).TotalMinutes>=120||
              (now.Hour==23&&now.Minute>=55)||!market||!Finite(minutesToClose)||minutesToClose<=2;
        public static FxLedger Rebuild(IEnumerable<FxDeal> history,DateTime now,double opening,bool executionTest=false)
        {
            var s=new FxLedger{Opening=opening,Balance=opening,Peak=opening,DayStart=opening};
            if(!Positive(opening))return FxLedger.Invalid("OPENING_INVALID");
            var ids=new HashSet<int>();DateTime day=DateTime.MinValue;double daily=0,start=opening;
            foreach(var d in history.OrderBy(x=>x.Close).ThenBy(x=>x.Id))
            {
                if(d.Id<=0||!ids.Add(d.Id)||!Pairs.Contains(d.Pair)||!Finite(d.Net)||!Positive(d.Units)||d.Entry>d.Close)
                    return FxLedger.Invalid("HISTORY_ROW_INVALID");
                if(d.Close>now)return FxLedger.Invalid("HISTORY_CLOCK_AHEAD",true);
                if(d.Close.Date!=day){day=d.Close.Date;daily=0;start=s.Balance;}
                s.Balance+=d.Net;daily+=d.Net;s.Peak=Math.Max(s.Peak,s.Balance);s.Total++;
                if(d.Entry.Date==now.Date)s.Today++;
                if(Monday(d.Entry)==Monday(now)){s.Week++;if(IsFx(d.Pair))s.FxWeek++;}
                if(Monday(d.Close)==Monday(now))s.WeekNet+=d.Net;
                if(s.Balance<=Floor(s.Peak)+1e-8)s.Hard=true;
                if(day==now.Date&&daily<=-DailyLossLimit(executionTest)*start+1e-8)s.DayBreach=true;
            }
            if(day==now.Date){s.DayStart=start;s.DayNet=daily;}else s.DayStart=s.Balance;
            s.Valid=Positive(s.Balance)&&Positive(s.DayStart)&&Finite(s.Peak)&&Finite(s.WeekNet);
            if(!s.Valid)s.Fault="REPLAY_TOTAL_INVALID";
            return s;
        }
        public static double Budget(FxLedger s,double equity,double fraction,bool executionTest=false)
        {
            if(!s.Valid||s.Hard||s.DayBreach||!Positive(equity)||!Positive(fraction)||fraction>RiskLimit(executionTest))return 0;
            double capital=Math.Min(s.Balance,equity);
            return Math.Max(0,Math.Min(fraction*capital,Math.Min(DailyLossLimit(executionTest)*s.DayStart+s.DayNet+Math.Min(0,equity-s.Balance),equity-Floor(s.Peak))));
        }
        public static double MarginRoom(FxLedger s,double equity,double free,double used=0)
            =>s.Valid&&Positive(equity)&&Positive(free)&&Finite(used)&&used>=0
                ?Math.Max(0,Math.Min(.20*Math.Min(s.Balance,equity)-used,.40*free)):0;
        public static double SpreadBps(double bid,double ask)
            =>Positive(bid)&&Positive(ask)&&ask>=bid?10000*(ask-bid)/(bid+(ask-bid)/2):double.PositiveInfinity;
        public static double StopPips(double bid,double ask,double atr,double pip,bool wideSolProbe=false)
        {
            if(!Positive(bid)||!Positive(ask)||ask<bid||!Positive(atr)||!Positive(pip))return 0;
            double mid=bid+(ask-bid)/2,span=Math.Max(Math.Max(1.8*atr,5*(ask-bid)),.001*mid);
            return Positive(span)&&span<=(wideSolProbe?.04:.03)*mid?span/pip:0;
        }
        public static bool SpreadAllows(double bid,double ask,double stop,double pip,bool wideSolProbe=false)
            =>Positive(stop)&&Positive(pip)&&SpreadBps(bid,ask)<=EntrySpreadLimit(wideSolProbe)&&(ask-bid)/pip<=.20*stop+1e-8;
        public static double RangePips(double price,double stop,double pip,double tick)
        {
            if(!Positive(price)||!Positive(stop)||!Positive(pip)||!Positive(tick))return 0;
            double range=Math.Min(.1*stop,.0003*price/pip);
            return Positive(range)&&range>=tick/pip?range:0;
        }
        public static bool Fits(double v,double min,double max,double risk,double margin,double budget,double room)
            =>Positive(v)&&Positive(min)&&Positive(max)&&v>=min-1e-10*Math.Max(min,1)&&v<=max+1e-10*Math.Max(max,1)&&
              Positive(risk)&&Positive(margin)&&Positive(budget)&&Positive(room)&&risk<=budget+1e-8&&margin<=room+1e-8;
        // Fractional crypto units are supported. No FX lot assumptions or rounding up.
        // Bounded decreasing probes plus explicit minimum; not a promise of maximal allocation.
        public static double Size(double raw,double min,double max,double step,double budget,double room,
            Func<double,double> normalize,Func<double,double> risk,Func<double,double> margin)
        {
            if(!Positive(raw)||!Positive(min)||!Positive(max)||!Positive(step)||!Positive(budget)||!Positive(room)||min>max||raw<min)return 0;
            double cap=Math.Min(raw,max),candidate=cap;
            for(int i=0;i<32;i++)
            {
                double v=normalize(candidate),eps=1e-10*Math.Max(1,candidate);
                if(Positive(v)&&v<=candidate+eps&&v<=cap+eps&&Fits(v,min,max,risk(v),margin(v),budget,room))return v;
                if(candidate<=min)break;
                candidate=Math.Max(min,candidate*.75);
            }
            double last=normalize(min);
            return Positive(last)&&last<=min+1e-10*Math.Max(1,min)&&last<=cap+1e-10*Math.Max(1,cap)&&Fits(last,min,max,risk(last),margin(last),budget,room)?last:0;
        }
        public static bool FillSafe(string expected,string actual,bool sideMatches,bool labelMatches,bool buy,double requested,double entry,double? sl,double? tp,
            double pip,double tick,double stop,double range,double units,double planned,double margin,double room)
        {
            if(!Pairs.Contains(expected)||expected!=actual||!sideMatches||!labelMatches||!sl.HasValue||!tp.HasValue||
                new[]{requested,entry,sl.Value,tp.Value,pip,tick,stop,range,units,planned,margin,room}.Any(x=>!Positive(x)))return false;
            double loss=(buy?entry-sl.Value:sl.Value-entry)/pip,profit=(buy?tp.Value-entry:entry-tp.Value)/pip;
            double slip=(buy?entry-requested:requested-entry)/pip;
            return loss>0&&loss<=stop+tick/pip+1e-7&&profit>0&&slip<=range+tick/pip+1e-7&&
                Math.Abs(units-planned)<=1e-10*Math.Max(1,planned)&&margin<=room+.01;
        }
    }
    // Relative price thresholds instead of forex-specific pip cutoffs.
    public sealed class CryptoQuoteGuard
    {
        private double _last=-1,_since=-1,_until=-1,_mid;
        private int _ticks;
        private DateTime _utc=DateTime.MinValue;
        private bool _valid,_fault;
        public bool Observe(DateTime utc,double elapsed,double bid,double ask,bool wideSolProbe=false)
        {
            if(_fault||!FxPortfolioPolicy.Finite(elapsed)||elapsed<0||elapsed<_last||utc<_utc||utc.Kind==DateTimeKind.Local)
            {_fault=true;_valid=false;return false;}
            bool gap=_last>=0&&elapsed-_last>30;
            _last=elapsed;_utc=utc;
            if(!FxPortfolioPolicy.Positive(bid)||!FxPortfolioPolicy.Positive(ask)||ask<bid)
            {_valid=false;_mid=0;Reset(elapsed);return false;}
            double mid=bid+(ask-bid)/2;
            bool shock=FxPortfolioPolicy.SpreadBps(bid,ask)>FxPortfolioPolicy.QuoteSpreadLimit(wideSolProbe)||(_mid>0&&10000*Math.Abs(mid-_mid)/_mid>50);
            _valid=true;_mid=mid;
            if(gap||shock){Reset(elapsed);return true;}
            if(elapsed<_until)return true;
            if(_since<0)_since=elapsed;
            if(_ticks<int.MaxValue)_ticks++;
            return true;
        }
        private void Reset(double now){_since=-1;_ticks=0;_until=Math.Max(_until,now+300);}
        public bool Fresh(double now)=>!_fault&&_valid&&FxPortfolioPolicy.Finite(now)&&now>=_last&&now-_last<=5;
        public bool Outage(double now)=>_fault||!FxPortfolioPolicy.Finite(now)||now<_last||now-(_last>=0?_last:0)>30;
        public bool Ready(double now)=>Fresh(now)&&now>=_until&&_since>=0&&now-_since>=60&&_ticks>=20;
        public string Status(double now)
        {
            if(_fault)return "CLOCK_FAULT";
            if(_last<0)return "WAITING_QUOTES";
            if(!Fresh(now))return "STALE_OR_INVALID_QUOTE";
            if(now<_until)return "QUOTE_QUARANTINE";
            if(!Ready(now))return "QUOTE_WARMUP";
            return "READY";
        }
    }
}
