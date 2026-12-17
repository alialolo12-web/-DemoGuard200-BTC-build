using System.Globalization;
using cAlgo.Robots;
static class Program
{
    static int n;
    static void T(bool ok,string name){if(!ok)throw new Exception(name);n++;}
    static DateTime D(int i)=>new DateTime(2026,12,7,8,0,0,DateTimeKind.Utc).AddMinutes(15*(i-32));
    static RecoveryBar[] Synthetic(bool buy)
    {
        var x=new RecoveryBar[33];
        for(int i=0;i<33;i++)
        {
            double o=1.1+.0001*i,c=o+.00005;
            if(i==32){o=1.1032;c=1.10340;}
            var b=new RecoveryBar(D(i),o,Math.Max(o,c)+.00008,Math.Min(o,c)-.00008,c);
            x[i]=buy?b:new RecoveryBar(b.Time,2.2-b.O,2.2-b.L,2.2-b.H,2.2-b.C);
        }
        return x;
    }
    static void SelfTest()
    {
        var b=Synthetic(true);var s=Synthetic(false);
        T(RecoverySignal.Evaluate(b,.0001,out var atr,out var pat,out var why)==1,"synthetic buy "+pat+" "+why);
        T(RecoverySignal.Evaluate(s,.0001,out _,out _,out _)==-1,"synthetic sell");
        T(RecoverySignal.Stop(atr,.0001)>=12&&RecoverySignal.Stop(atr,.0001)<=25,"bounded stop");
        T(RecoverySignal.Stop(.004,.0001)==0,"wide stop blocked");
        T(RecoverySignal.Evaluate(null,.0001,out _,out _,out _)==0,"missing data");
        b[31]=new RecoveryBar(b[31].Time.AddMinutes(-1),b[31].O,b[31].H,b[31].L,b[31].C);
        T(RecoverySignal.Evaluate(b,.0001,out _,out _,out _)==0,"recent gap");
        T(RecoverySignal.DirectionRoom(1,0)&&!RecoverySignal.DirectionRoom(1,1)&&!RecoverySignal.DirectionRoom(0,0),"one USD direction");
        T(RecoverySignal.DayAllows(299,0)&&!RecoverySignal.DayAllows(300,0)&&RecoverySignal.DayAllows(2,2)&&!RecoverySignal.DayAllows(-1,0)&&!RecoverySignal.DayAllows(0,-1),"day limits");
        T(FxPortfolioPolicy.MaxOpen==2&&FxPortfolioPolicy.MaxDaily==300&&FxPortfolioPolicy.MaxWeekly==1500,"caps");
        T(FxPortfolioPolicy.MayEnter(false,true,false,true,false,false,true,0,0,299,1499),"entry below caps");
        T(!FxPortfolioPolicy.MayEnter(false,true,false,true,false,false,true,0,0,300,1499),"day ceiling");
        T(!FxPortfolioPolicy.MayEnter(false,true,false,true,false,false,true,0,0,299,1500),"week ceiling");
        T(!FxPortfolioPolicy.MayEnter(false,true,false,false,false,false,true,0,0,0,0),"invalid ledger never authorizes entry");
        var stamp=D(32);
        var clean=FxPortfolioPolicy.Rebuild(Array.Empty<FxDeal>(),stamp,200,true);
        T(FxPortfolioPolicy.LedgerAction(clean,true,200)=="NONE","healthy ledger");
        foreach(var why2 in new[]{"CLOSE_HISTORY_PENDING","BALANCE_HISTORY_MISMATCH","BALANCE_CHANGED_DURING_READ","HISTORY_POSITION_OVERLAP","HISTORY_CLOCK_AHEAD","READ_EXCEPTION"})
        {
            var wait=FxLedger.Invalid(why2,true);
            T(FxPortfolioPolicy.LedgerAction(wait,true,200)=="LEDGER_WAIT","retryable "+why2);
            T(!FxPortfolioPolicy.AccountEmergency(wait,170),"no emergency close from invalid snapshot "+why2);
            T(FxPortfolioPolicy.LedgerAction(clean,true,200)=="NONE","reconciled after "+why2);
        }
        T(FxPortfolioPolicy.LedgerAction(FxLedger.Invalid("BASELINE_CHANGED"),true,200)=="LEDGER_BASELINE_CHANGED","baseline change hard fault");
        T(FxPortfolioPolicy.LedgerAction(FxLedger.Invalid("FOREIGN_HISTORY"),true,200)=="LEDGER_FOREIGN_HISTORY","foreign history hard fault");
        T(FxPortfolioPolicy.LedgerAction(FxLedger.Invalid("CLOSE_HISTORY_PENDING",true),false,200)=="ACCOUNT_NOT_ISOLATED","isolation overrides sync wait");
        T(FxPortfolioPolicy.LedgerAction(clean,true,double.NaN)=="INVALID_EQUITY","invalid equity remains blocked");
        T(FxPortfolioPolicy.LedgerAction(clean,true,179)=="EQUITY_DRAWDOWN","genuine drawdown still hard");
        T(FxPortfolioPolicy.AccountEmergency(clean,179),"genuine account emergency retained");
        var future=FxPortfolioPolicy.Rebuild(new[]{new FxDeal(1,"EURUSD",stamp.AddMinutes(-5),stamp.AddSeconds(1),-1,1000)},stamp,200,true);
        T(!future.Valid&&future.Retryable&&future.Fault=="HISTORY_CLOCK_AHEAD","future close snapshot waits");
        var settled=FxPortfolioPolicy.Rebuild(new[]{new FxDeal(1,"EURUSD",stamp.AddMinutes(-5),stamp.AddSeconds(1),-1,1000)},stamp.AddSeconds(2),200,true);
        T(settled.Valid&&settled.Total==1&&FxPortfolioPolicy.Reconciled(settled.Balance,199),"same close reconciles when clock catches up");
        T(FxPortfolioPolicy.LedgerAction(settled,true,199)=="NONE","reconciled close resumes");
        var duplicate=FxPortfolioPolicy.Rebuild(new[]{new FxDeal(1,"EURUSD",stamp.AddMinutes(-5),stamp,-1,1000),new FxDeal(1,"EURUSD",stamp.AddMinutes(-5),stamp,-1,1000)},stamp,200,true);
        T(!duplicate.Valid&&!duplicate.Retryable&&duplicate.Fault=="HISTORY_ROW_INVALID","duplicate IDs cannot pass reconciliation");
        var loss=FxPortfolioPolicy.Rebuild(new[]{new FxDeal(2,"EURUSD",stamp.AddMinutes(-5),stamp,-7,1000)},stamp,200,true);
        T(loss.Valid&&loss.DayBreach&&FxPortfolioPolicy.DailyLossBreach(loss,193,true),"daily loss protection retained");
        T(FxPortfolioPolicy.DailyLossLimit(true)==.03&&FxPortfolioPolicy.RiskLimit(true)==.03,"risk limits");
        T(FxPortfolioPolicy.EntryAllocation(10,1.0,0,188.95,true)<=.015*188.95,"single risk cap");
        T(FxPortfolioPolicy.Floor(200)==180,"original floor");
        T(!FxSetupSignal.OrderAuthorized(true,true,true,true,false),"never live");
        T(!FxSetupSignal.OrderAuthorized(false,true,false,true,false),"explicit opt-in");
        T(FxSetupSignal.OrderAuthorized(false,true,true,true,false),"demo experiment authorized");
        T(FxPortfolioPolicy.CreateR19Calendar().Valid,"retained calendar");
        foreach(var p in FxPortfolioPolicy.Pairs)T(FxSetupBank.Plan(p)!=null&&!FxSetupBank.Plan(p).Qualified,"no fake qualification "+p);
        // Reproduce the observed R28 state: 19 historical closes and $187.50 of $200.
        var observed=new DateTime(2026,12,16,18,7,23,DateTimeKind.Utc);
        var priorDeals=Enumerable.Range(1,19).Select(i=>new FxDeal(i,"EURUSD",observed.AddDays(-i).AddMinutes(-10),observed.AddDays(-i),-12.5/19.0,1000)).ToArray();
        var observedLedger=FxPortfolioPolicy.Rebuild(priorDeals,observed,200,true);
        T(observedLedger.Valid&&observedLedger.Total==19&&FxPortfolioPolicy.Reconciled(observedLedger.Balance,187.5)&&observedLedger.Peak==200,"observed prior-trade ledger retained");
        T(FxPortfolioPolicy.DemoRestartGate(false,true,observedLedger,true,0,0,187.5)=="CLEAR","19 previous trades no longer block reconciled DEMO");
        T(FxPortfolioPolicy.DemoRestartGate(false,true,observedLedger,true,1,0,187.5)=="RECOVERED_POSITION_WAIT","recovered position waits");
        T(FxPortfolioPolicy.DemoRestartGate(false,true,observedLedger,false,0,1,187.5)=="ACCOUNT_NOT_ISOLATED","foreign orders block restart");
        T(FxPortfolioPolicy.DemoRestartGate(false,true,observedLedger,true,0,0,186)=="STARTUP_EQUITY_RECONCILIATION_WAIT","unreconciled equity blocks");
        T(FxPortfolioPolicy.DemoRestartGate(true,true,observedLedger,true,0,0,187.5)!="CLEAR","real account never restarts");
        T(FxPortfolioPolicy.DemoRestartGate(false,false,observedLedger,true,0,0,187.5)!="CLEAR","non-test never auto authorizes");
        T(FxPortfolioPolicy.DemoRestartGate(false,true,FxLedger.Invalid("CLOSE_HISTORY_PENDING",true),true,0,0,187.5)=="STARTUP_LEDGER_WAIT","wait for missing close");
        T(FxPortfolioPolicy.DemoRestartGate(false,true,observedLedger,true,0,0,179)=="RESTART_RISK_BLOCK","original peak floor retained");
        var sameDay=FxPortfolioPolicy.Rebuild(new[]{new FxDeal(91,"EURUSD",observed.AddMinutes(-30),observed.AddMinutes(-10),-1,1000)},observed,200,true);
        T(sameDay.Today==1&&FxPortfolioPolicy.DemoRestartGate(false,true,sameDay,true,0,0,199)=="CLEAR","same-day clean restart no arbitrary pause");
        T(FxPortfolioPolicy.DemoRestartGate(false,true,loss,true,0,0,193)=="RESTART_DAILY_LOSS","daily loss still blocks");
        var cal=FxPortfolioPolicy.CreateR19Calendar();
        var afterExpiry=CalendarGate.Utc("2026-12-21T09:00:00Z");
        T(FxPortfolioPolicy.R29CalendarGate("EURUSD",afterExpiry,cal,cal,false,true,false)=="CLEAR","expired calendar no blanket DEMO stop");
        T(FxPortfolioPolicy.R29CalendarGate("EURUSD",afterExpiry,cal,cal,false,true,true)=="FX_CALENDAR_SCOPE_EXPIRED","strict calendar still blocks");
        T(FxPortfolioPolicy.R29CalendarGate("EURUSD",afterExpiry,cal,cal,true,true,false)=="LIVE_BLOCKED","live cannot use fallback");
        T(FxPortfolioPolicy.R29CalendarGate("EURUSD",afterExpiry,cal,cal,false,false,false)=="FX_CALENDAR_SCOPE_EXPIRED","non-test cannot use fallback");
        T(FxPortfolioPolicy.R29CalendarGate("EURUSD",afterExpiry,ReviewedCalendarPayload.Invalid(),cal,false,true,false)=="FX_CALENDAR_INVALID","invalid payload never bypassed");
        T(FxPortfolioPolicy.R29CalendarGate("EURUSD",CalendarGate.Utc("2026-12-17T13:30:00Z"),cal,cal,false,true,false)!="CLEAR","ECB known event retained");
        T(FxPortfolioPolicy.R29CalendarGate("USDJPY",CalendarGate.Utc("2026-12-18T09:00:00Z"),cal,cal,false,true,false)!="CLEAR","BOJ known event retained");
        T(FxPortfolioPolicy.R29CalendarGate("EURUSD",CalendarGate.Utc("2026-12-23T13:30:00Z"),cal,cal,false,true,false)=="FX_CALENDAR_BLOCK","BEA GDP PCE known event retained");
        T(FxPortfolioPolicy.R29CalendarGate("EURUSD",CalendarGate.Utc("2026-12-19T09:00:00Z"),cal,cal,false,true,false)!="CLEAR","weekend stays closed");
        T(FxPortfolioPolicy.R29CalendarRunway("EURUSD",afterExpiry,cal,cal,false,true,false),"runway works after calendar expiry");
        T(!FxPortfolioPolicy.R29CalendarRunway("EURUSD",CalendarGate.Utc("2026-12-23T12:45:00Z"),cal,cal,false,true,false),"runway does not bypass news");
        // No local artificial hour cutoff: real market availability is a separate required check.
        foreach(var hour in new[]{0,1,6,7,18,19,21,22,23})
        {
            var when=CalendarGate.Utc("2026-12-21T00:00:00Z").AddHours(hour);
            T(RecoverySignal.Session(when),"signal analysis at UTC hour "+hour);
            T(FxPortfolioPolicy.R30CalendarGate("EURUSD",when,cal,cal,false,true,false)=="CLEAR","no artificial calendar-hour cutoff "+hour);
        }
        T(RecoverySignal.Session(CalendarGate.Utc("2026-12-20T23:00:00Z")),"Sunday broker session can be analyzed");
        T(FxPortfolioPolicy.R30MarketAllows(true,60),"open broker market permits entry regardless of clock");
        T(!FxPortfolioPolicy.R30MarketAllows(false,60),"closed broker market blocks");
        T(!FxPortfolioPolicy.R30MarketAllows(true,5),"actual imminent broker close blocks");
        T(!FxPortfolioPolicy.R30MarketAllows(true,double.NaN),"invalid broker hours block");
        T(FxPortfolioPolicy.R30CalendarGate("EURUSD",afterExpiry,cal,cal,true,true,false)=="LIVE_BLOCKED","never real orders");
        T(FxPortfolioPolicy.R30CalendarGate("EURUSD",afterExpiry,cal,cal,false,true,true)=="FX_CALENDAR_SCOPE_EXPIRED","strict calendar still respected");
        T(FxPortfolioPolicy.R30CalendarGate("EURUSD",CalendarGate.Utc("2026-12-23T13:30:00Z"),cal,cal,false,true,false)=="FX_CALENDAR_BLOCK","known news blackout retained");
        T(FxPortfolioPolicy.R30CalendarGate("USDJPY",CalendarGate.Utc("2026-12-18T09:00:00Z"),cal,cal,false,true,false)=="FX_PAIR_NEWS_BLOCK","pair news retained");
        T(FxPortfolioPolicy.R30CalendarRunway("EURUSD",CalendarGate.Utc("2026-12-21T23:50:00Z"),cal,cal,false,true,false),"midnight is not an artificial cutoff");
        T(!FxSetupSignal.TargetAllows(.55,1.25),"old fixed target too small");
        T(FxSetupSignal.TryAdaptiveTarget(12,.1,1.5,1.25,.8,p=>p*.055,out var adaptive,out var adaptiveNet),"small-account target can be recovered without enlarging lot or stop");
        T(adaptive>18&&adaptive<=30&&adaptiveNet>=1&&adaptiveNet>=.625,"bounded adaptive target meets previous floors");
        T(!FxSetupSignal.TargetAllows(FxPortfolioPolicy.NetTarget((adaptive-.1)*.055,1.25,.8),1.25),"smallest tick-aligned acceptable target");
        T(FxSetupSignal.TryAdaptiveTarget(12,.1,1.5,1.5,1.2,p=>p*.1,out var normal,out var normalNet)&&Math.Abs(normal-18)<1e-8&&normalNet>=1,"preserve base target if adequate");
        T(!FxSetupSignal.TryAdaptiveTarget(12,.1,1.5,1.25,.8,p=>p*.02,out _,out _),"unachievable target still rejected");
        T(!FxSetupSignal.TryAdaptiveTarget(12,.1,1.5,.5,.8,p=>p*.1,out _,out _),"invalid risk model rejected");
        T(!FxSetupSignal.TryAdaptiveTarget(12,.1,1.5,1.25,.8,p=>double.NaN,out _,out _),"invalid price estimate rejected");
        Console.WriteLine("R30_CHECKS "+n+" passed");
    }
    static DateTime Parse(string s)=>long.TryParse(s,NumberStyles.Integer,CultureInfo.InvariantCulture,out long z)?DateTimeOffset.FromUnixTimeMilliseconds(z).UtcDateTime:DateTimeOffset.Parse(s,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal).UtcDateTime;
    static double Num(string s)=>double.Parse(s,CultureInfo.InvariantCulture);
    static void Export(string folder,string output)
    {
        using var w=new StreamWriter(output);w.WriteLine("utc,pair,direction,stop,pattern");
        foreach(var pair in FxPortfolioPolicy.Pairs)
        {
            string path=Path.Combine(folder,pair.ToLowerInvariant()+"-bid.csv");
            using var rd=new StreamReader(path);
            var header=(rd.ReadLine()??throw new Exception("missing header")).Trim().TrimStart('\uFEFF').Split(',');
            int Col(params string[] names){for(int k=0;k<header.Length;k++)if(names.Contains(header[k].Trim(),StringComparer.OrdinalIgnoreCase))return k;throw new Exception("missing column");}
            int ti=Col("timestamp","time","datetime","date"),oi=Col("open"),hi=Col("high"),li=Col("low"),ci=Col("close");
            var history=new Queue<RecoveryBar>();int count=0,signals=0;DateTime last=DateTime.MinValue;string line;
            while((line=rd.ReadLine())!=null)
            {
                if(string.IsNullOrWhiteSpace(line))continue;
                var z=line.Split(',');var t=Parse(z[ti]);var b=new RecoveryBar(t,Num(z[oi]),Num(z[hi]),Num(z[li]),Num(z[ci]));
                if(!b.Valid||t<=last||t.Minute%15!=0||t.Second!=0)throw new Exception("bad bar "+pair);
                // Only at an actual successor open, using the previous closed 33 bars.
                if(history.Count==RecoverySignal.Length&&t==last.AddMinutes(15))
                {
                    int d=RecoverySignal.Evaluate(history.ToArray(),FxPortfolioPolicy.PipFor(pair),out var atr,out var pattern,out _);
                    if(d!=0){signals++;w.WriteLine(FormattableString.Invariant($"{t:O},{pair},{d},{RecoverySignal.Stop(atr,FxPortfolioPolicy.PipFor(pair)):R},{pattern}"));}
                }
                history.Enqueue(b);if(history.Count>RecoverySignal.Length)history.Dequeue();last=t;count++;
            }
            if(count<22000)throw new Exception("short history "+pair);
            Console.WriteLine("R27_SIGNAL_COUNT "+pair+" bars="+count+" signals="+signals);
        }
    }
    static void Main(string[] args){SelfTest();if(args.Length==3&&args[0]=="export")Export(args[1],args[2]);}
}
