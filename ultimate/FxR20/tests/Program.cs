using System;
using System.Linq;
using cAlgo.Robots;
class Tests
{
    static int n;
    static void T(bool ok,string message){n++;if(!ok)throw new Exception("FAIL "+message);Console.WriteLine("PASS "+message);}
    static void Main()
    {
        var t=new DateTime(2026,12,7,14,0,0,DateTimeKind.Utc);
        T(FxPortfolioPolicy.Pairs.SequenceEqual(new[]{"EURUSD","GBPUSD","AUDUSD","NZDUSD","USDJPY","USDCAD","USDCHF"}),"FX only seven exact majors");
        foreach(var p in FxPortfolioPolicy.Pairs)
        {
            T(FxPortfolioPolicy.Binding(p,p,p,p,true),"independent series "+p);
            T(FxPortfolioPolicy.Isolated(new[]{p},1,0),"isolated "+p);
            T(FxPortfolioPolicy.VolumeMax(p,100000)==20000,"volume ceiling "+p);
            T(FxPortfolioPolicy.FillSafe(p,p,true,true,true,1.1,1.1,1.099,1.1025,.0001,.00001,10,1,1000,1000,5,10),"protected buy "+p);
            T(FxPortfolioPolicy.FillSafe(p,p,true,true,false,1.1,1.1,1.101,1.0975,.0001,.00001,10,1,1000,1000,5,10),"protected sell "+p);
            T(!FxPortfolioPolicy.FillSafe(p,p,true,true,true,1.1,1.1,null,1.1025,.0001,.00001,10,1,1000,1000,5,10),"missing stop blocked "+p);
            T(!FxPortfolioPolicy.FillSafe(p,"BTCUSD",true,true,true,1.1,1.1,1.099,1.1025,.0001,.00001,10,1,1000,1000,5,10),"wrong filled symbol "+p);
        }
        foreach(var p in new[]{"BTCUSD","ETHUSD","SOLUSD","EURJPY"})
        {
            T(!FxPortfolioPolicy.Binding(p,p,p,p,true),"unapproved pair blocked "+p);
            T(!FxPortfolioPolicy.Isolated(new[]{p},1,0),"foreign position blocked "+p);
            T(!FxPortfolioPolicy.Rebuild(new[]{new FxDeal(1,p,t.AddMinutes(-10),t,1,1000)},t,200,true).Valid,"foreign history blocked "+p);
        }
        T(FxPortfolioPolicy.Isolated(FxPortfolioPolicy.Pairs.Take(6),6,0),"six distinct positions");
        T(!FxPortfolioPolicy.Isolated(FxPortfolioPolicy.Pairs,7,0),"seventh position rejected");
        T(!FxPortfolioPolicy.Isolated(new[]{"EURUSD","EURUSD"},2,0),"no duplicate");
        T(!FxPortfolioPolicy.Isolated(new[]{"EURUSD"},2,0),"external position rejected");
        T(!FxPortfolioPolicy.Isolated(new[]{"EURUSD"},1,1),"pending rejected");
        T(FxPortfolioPolicy.MaxOpen==6&&FxPortfolioPolicy.MaxDaily==300&&FxPortfolioPolicy.MaxWeekly==1500,"ceilings");
        T(!FxPortfolioPolicy.MayEnter(true,true,false,true,false,false,true,0,0,0,0),"live prohibited");
        T(!FxPortfolioPolicy.MayEnter(false,false,false,true,false,false,true,0,0,0,0),"orders disabled by default");
        T(!FxPortfolioPolicy.MayEnter(false,true,true,true,false,false,true,0,0,0,0),"maintenance blocks");
        T(!FxPortfolioPolicy.MayEnter(false,true,false,true,true,false,true,0,0,0,0),"hard blocks");
        T(!FxPortfolioPolicy.MayEnter(false,true,false,true,false,true,true,0,0,0,0),"daily pause blocks");
        T(!FxPortfolioPolicy.MayEnter(false,true,false,false,false,false,true,0,0,0,0),"invalid ledger blocks");
        T(!FxPortfolioPolicy.MayEnter(false,true,false,true,false,false,false,0,0,0,0),"market/quote gate");
        T(FxPortfolioPolicy.MayEnter(false,true,false,true,false,false,true,2,0,299,1499),"third eligible not mandatory");
        T(FxPortfolioPolicy.MayEnter(false,true,false,true,false,false,true,5,0,1,1),"sixth eligible");
        T(!FxPortfolioPolicy.MayEnter(false,true,false,true,false,false,true,6,0,1,1),"seventh blocked");
        T(!FxPortfolioPolicy.MayEnter(false,true,false,true,false,false,true,1,0,1,1,true),"same pair blocked");
        T(!FxPortfolioPolicy.MayEnter(false,true,false,true,false,false,true,0,0,300,300),"daily cap");
        T(!FxPortfolioPolicy.MayEnter(false,true,false,true,false,false,true,0,0,0,1500),"weekly cap");
        var l=FxPortfolioPolicy.Rebuild(Array.Empty<FxDeal>(),t,200,true);
        double budget=FxPortfolioPolicy.Budget(l,200,.06,true);
        T(Math.Abs(budget-12)<1e-8,"shared risk 6 percent");
        T(FxPortfolioPolicy.Budget(l,200,.061,true)==0,"risk max enforced");
        T(FxPortfolioPolicy.Budget(l,200,.06,false)==0,"higher risk diagnostic only");
        T(FxPortfolioPolicy.RemainingRisk(budget,7)==5,"existing exposure deducted");
        T(FxPortfolioPolicy.EntryAllocation(budget,1.5,0,200,true)==4,"first slot 4 USD");
        T(FxPortfolioPolicy.EntryAllocation(10,1.5,5,200,true)==6,"max one trade 3 percent");
        T(FxPortfolioPolicy.EntryAllocation(2,3,1,200,true)==0,"cannot force min size");
        T(FxPortfolioPolicy.MarginRoom(l,200,200)==40,"aggregate margin cap");
        T(FxPortfolioPolicy.MarginRoom(l,200,180,30)==10,"remaining margin");
        T(FxPortfolioPolicy.ConservativeEquity(200,201,new[]{4d,-3d})==197,"no offset credit");
        T(FxPortfolioPolicy.DailyLossBreach(l,187,true),"daily loss protection");
        var loss=FxPortfolioPolicy.Rebuild(new[]{new FxDeal(1,"EURUSD",t.AddMinutes(-20),t.AddMinutes(-5),-21,1000)},t,200,true);
        T(loss.Hard&&loss.DayBreach&&FxPortfolioPolicy.Budget(loss,179,.06,true)==0,"loss latch");
        T(FxPortfolioPolicy.RestartDayPause(1,false,0),"same day restart pause");
        T(!FxPortfolioPolicy.RestartDayPause(0,false,0),"fresh account");
        T(FxPortfolioPolicy.FxStop(.0005,.0001)==10,"minimum 10 pips");
        T(Math.Abs(FxPortfolioPolicy.FxStop(.001,.0001)-15)<1e-8,"ATR stop");
        T(FxPortfolioPolicy.FxStop(.004,.0001)==0,"excessive volatility stop rejected");
        T(FxPortfolioPolicy.FxPriceBlock(1.1,1.1001,10,.0001,1)=="CLEAR","tight spread");
        T(FxPortfolioPolicy.FxPriceBlock(1.1,1.1002,10,.0001,1)=="FX_SPREAD_LIMIT","wide spread blocked");
        T(FxPortfolioPolicy.FxRange(.0001,.00001)==1&&FxPortfolioPolicy.FxRange(.0001,.001)==0,"execution range");
        T(FxPortfolioPolicy.TargetR==2.5,"gross target 2.5R");
        T(FxPortfolioPolicy.NetTarget(10,4,3)==9,"deduct costs");
        T(FxPortfolioPolicy.TargetAllows(3,2)&&!FxPortfolioPolicy.TargetAllows(.99,.2)&&!FxPortfolioPolicy.TargetAllows(2.99,2),"dollar and ratio target floor");
        T(!FxPortfolioPolicy.TargetAllows(double.NaN,2),"invalid target blocked");
        T(FxPortfolioPolicy.TargetMatches(true,1.1,1.1025,.0001,.00001,25),"attached buy target");
        T(FxPortfolioPolicy.TargetMatches(false,1.1,1.0975,.0001,.00001,25),"attached sell target");
        T(!FxPortfolioPolicy.TargetMatches(true,1.1,1.1001,.0001,.00001,25),"tiny target mismatch");
        T(!FxPortfolioPolicy.TargetMatches(true,1.1,null,.0001,.00001,25),"no target rejected");
        var cal=FxPortfolioPolicy.CreateCalendar();
        DateTime D(int day,int hour,int minute=0)=>new DateTime(2026,12,day,hour,minute,0,DateTimeKind.Utc);
        T(cal.Valid,"R15 calendar valid");
        foreach(var p in FxPortfolioPolicy.Pairs)
        {
            T(FxPortfolioPolicy.FxEntryGate(p,t,cal,cal)=="FX_CALENDAR_SCOPE_EXPIRED","before scope "+p);
            T(FxPortfolioPolicy.FxEntryGate(p,D(9,19),cal,cal)!="CLEAR","FOMC blocks "+p);
            T(FxPortfolioPolicy.FxEntryGate(p,D(10,13,30),cal,cal)!="CLEAR","CPI blocks "+p);
            T(FxPortfolioPolicy.FxEntryGate(p,D(12,8),cal,cal)=="FX_SESSION_OR_ROLLOVER_CLOSED","weekend blocked "+p);
            T(FxPortfolioPolicy.FxEntryGate(p,D(14,8),cal,cal)!="CLEAR","expired calendar blocked "+p);
        }
        T(FxPortfolioPolicy.FxEntryGate("USDJPY",D(9,2),cal,cal)=="CLEAR","Asian JPY session");
        T(FxPortfolioPolicy.FxEntryGate("NZDUSD",D(9,2),cal,cal)=="FX_PAIR_NEWS_BLOCK","NZD blackout");
        T(FxPortfolioPolicy.FxEntryGate("EURUSD",D(9,9,10),cal,cal)=="FX_PAIR_NEWS_BLOCK","EUR event blocked");
        T(FxPortfolioPolicy.FxEntryGate("USDCHF",D(9,9,10),cal,cal)=="CLEAR","EUR event not CHF-wide");
        T(FxPortfolioPolicy.FxEntryGate("EURUSD",D(10,8),cal,cal)=="FX_PAIR_NEWS_BLOCK","Eurogroup uncertainty");
        T(FxPortfolioPolicy.FxEntryGate("USDCAD",D(10,8),cal,cal)=="CLEAR","unrelated full-day block not global");
        T(FxPortfolioPolicy.FxEntryGate("USDJPY",D(11,5),cal,cal)=="CLEAR","Friday Asia");
        T(FxPortfolioPolicy.FxEntryGate("GBPUSD",D(11,5),cal,cal)=="FX_PAIR_NEWS_BLOCK","GBP precaution");
        T(FxPortfolioPolicy.FxEntryGate("USDCHF",D(9,21,50),cal,cal)=="FX_SESSION_OR_ROLLOVER_CLOSED","rollover guarded");
        T(FxPortfolioPolicy.FxEntryGate("USDCHF",D(9,22,30),cal,cal)=="CLEAR","after rollover");
        T(!FxPortfolioPolicy.Runway("USDCHF",D(9,21,20),cal,cal),"rollover runway");
        T(!FxPortfolioPolicy.Runway("USDCHF",D(9,23,30),cal,cal),"daily boundary runway");
        T(FxPortfolioPolicy.EntryBoundary(D(10,0),D(9,23)),"daily accounting boundary");
        T(FxPortfolioPolicy.EntryBoundary(D(11,19),D(11,18)),"Friday cutoff");
        T(FxPortfolioPolicy.FxEntryGate("USDCHF",D(9,11),ReviewedCalendarPayload.Invalid(),cal)=="FX_CALENDAR_BLOCK","invalid overlay");
        T(FxResearchSignal.Direction(1.1000,1.0990,1.1005,1.0999,1.1003,1.1000,1.10025,1.1002,1.1008,1.1001,1.1007,1.1002,1.1004,1.1,.001,out var arm)==1&&arm=="TREND_RECLAIM","bullish reclaim");
        T(FxResearchSignal.Direction(1.1000,1.0990,1.1005,1.0999,1.1003,1.1000,1.10025,1.1002,1.1008,1.1001,1.1007,1.1003,1.1004,1.1,.001,out arm)==1&&arm=="TREND_BREAKOUT","bullish breakout");
        T(FxResearchSignal.Direction(1.1,1.101,1.0995,1.1001,1.0997,1.1,1.09975,1.0998,1.0999,1.0992,1.0993,1.0998,1.10,1.0996,.001,out arm)==-1&&arm=="TREND_RECLAIM","bearish reclaim");
        T(FxResearchSignal.Direction(1.1,1.099,1.1005,1.1001,1.1003,1.1,1.10025,1.1002,1.1008,1.1001,1.1007,1.1002,1.1004,1.1,.001,out _)==0,"falling trend rejects buy");
        T(FxResearchSignal.Direction(1.1,1.099,1.1005,1.0999,1.1003,1.1,1.10025,1.1002,1.1008,1.1001,1.10025,1.1002,1.1004,1.1,.001,out _)==0,"weak candle rejected");
        T(FxResearchSignal.Direction(1.1,1.099,1.1005,1.0999,1.1003,1.1,1.10025,1.1002,1.102,1.1001,1.1019,1.1002,1.1004,1.1,.001,out _)==0,"overextended candle rejected");
        T(FxResearchSignal.Direction(1.1,1.099,1.1005,1.0999,1.1003,1.1,1.10025,1.1002,1.1008,1.1001,1.1007,1.1002,1.1004,1.1,double.NaN,out _)==0,"invalid data blocked");
        T(FxPortfolioPolicy.SampleCooldown(t,t.AddMinutes(-15))&&!FxPortfolioPolicy.SampleCooldown(t,t.AddMinutes(-14)),"per-pair cooldown");
        T(FxPortfolioPolicy.RejectScope("BadVolume",true)=="SYMBOL_COOLDOWN"&&FxPortfolioPolicy.RejectScope("Timeout",true)=="ACCOUNT_HARD","rejection scopes");
        foreach(var pair in FxPortfolioPolicy.Pairs)
        {
            double pip=FxPortfolioPolicy.PipFor(pair);
            T(FxPortfolioPolicy.Contract(pair,pip,pip/10,1000,1000,100000),"contract "+pair);
            T(!FxPortfolioPolicy.Contract(pair,pip*10,pip/10,1000,1000,100000),"wrong pip "+pair);
            T(FxPortfolioPolicy.Fee(pair,10000)>=1.2,"fee reserve "+pair);
        }
        T(Math.Abs(FxPortfolioPolicy.UsdValue("NZDUSD",1000,10,.0001,.54,.5401,true)-1)<1e-8,"USD quote direct");
        T(FxPortfolioPolicy.UsdValue("USDJPY",1000,10,.01,150,150.01,true)>100/150.0,"JPY conservative upper");
        T(FxPortfolioPolicy.UsdValue("USDJPY",1000,10,.01,150,150.01,false)<100/150.0,"JPY conservative lower");
        T(FxPortfolioPolicy.UsdValue("USDCAD",1000,10,.0001,1.4,1.4001,true)>1/1.4,"CAD risk conversion");
        T(FxPortfolioPolicy.UsdValue("USDCHF",1000,10,.0001,.85,.8501,true)>1/.85,"CHF risk conversion");
        T(FxPortfolioPolicy.CheckedValue("EURUSD",1000,10,.0001,1.1,1.1001,1.1,true)==1.1,"higher broker risk retained");
        T(FxPortfolioPolicy.CheckedValue("EURUSD",1000,10,.0001,1.1,1.1001,.9,false)==.9,"lower target estimate retained");
        T(double.IsNaN(FxPortfolioPolicy.CheckedValue("USDJPY",1000,10,.0001,150,150.01,1,true)),"wrong pip fails closed");
        T(double.IsNaN(FxPortfolioPolicy.CheckedValue("USDCHF",1000,10,.0001,.85,.8501,double.NaN,true)),"invalid broker estimate fails closed");
        T(FxPortfolioPolicy.FreshSignal(t.AddSeconds(90),t)&&!FxPortfolioPolicy.FreshSignal(t.AddSeconds(91),t)&&!FxPortfolioPolicy.FreshSignal(t.AddSeconds(-1),t),"bounded signal freshness");
        T(FxPortfolioPolicy.PriceStillNear(1.10019,1.1,10,.0001)&&!FxPortfolioPolicy.PriceStillNear(1.10021,1.1,10,.0001),"price drift guard");
        var can=new DateTime(2026,12,9,14,45,0,DateTimeKind.Utc);
        T(FxPortfolioPolicy.AdditionalNews("USDCAD",can,5)&&!FxPortfolioPolicy.AdditionalNews("EURUSD",can,5),"CAD specific central bank window");
        T(FxPortfolioPolicy.AdditionalNews("USDCHF",new DateTime(2026,12,10,8,30,0,DateTimeKind.Utc),5),"CHF central bank window");
        T(FxPortfolioPolicy.AdditionalNews("NZDUSD",new DateTime(2026,12,9,1,0,0,DateTimeKind.Utc),5),"NZ rate window");
        T(FxPortfolioPolicy.AdditionalNews("USDJPY",new DateTime(2026,12,10,0,0,0,DateTimeKind.Utc),5),"Japan release window");
        T(FxResearchSignal.Evaluate(1.1,1.099,1.1005,1.0999,1.1003,1.1,1.10025,1.1003,1.1007,1.1001,1.10055,1.1004,1.1006,1.1002,.001,false,out _,out _)==0,"reference excludes continuation");
        T(FxResearchSignal.Evaluate(1.1,1.099,1.1005,1.0999,1.1003,1.1,1.10025,1.1003,1.1007,1.1001,1.10055,1.1004,1.1006,1.1002,.001,true,out var a13,out var reason13)==1&&a13=="TREND_CONTINUATION"&&reason13=="QUALIFIED","aligned continuation");
        T(FxResearchSignal.Evaluate(1.1,1.101,1.1005,1.0999,1.1003,1.1,1.10025,1.1003,1.1007,1.1001,1.10055,1.1004,1.1006,1.1002,.001,true,out _,out _)==0,"continuation cannot bypass trend");
        T(FxResearchSignal.Evaluate(1.1,1.099,1.1005,1.0999,1.1003,1.1,1.10025,1.1003,1.1007,1.1001,1.10031,1.1004,1.1006,1.1002,.001,true,out _,out _)==0,"weak continuation rejected");
        T(FxPortfolioPolicy.CooldownMinutes(1,0)==5&&FxPortfolioPolicy.CooldownMinutes(.03,0)==15,"fast re-entry only after meaningful win");
        T(FxPortfolioPolicy.CooldownMinutes(-1,1)==15&&FxPortfolioPolicy.CooldownMinutes(-1,2)==30,"loss-sensitive cooldown");
        T(!FxPortfolioPolicy.ResearchCooldown(t,t.AddMinutes(-29),-1,2)&&FxPortfolioPolicy.ResearchCooldown(t,t.AddMinutes(-30),-1,2),"loss streak expiry");
        T(FxPortfolioPolicy.RangeRoom(1,1.1,1.103,10,.0001,1)&&!FxPortfolioPolicy.RangeRoom(1,1.1,1.102,10,.0001,1),"range room target");
        T(FxPortfolioPolicy.RangeRoom(-1,1.1,1.097,10,.0001,1)&&!FxPortfolioPolicy.RangeRoom(0,1.1,1.097,10,.0001,1),"sell range room");
        T(FxPortfolioPolicy.Runway("USDCHF",D(9,9),cal,cal),"clear runway");
        T(!FxPortfolioPolicy.Runway("EURUSD",D(9,12),cal,cal),"upcoming blackout runway");
        T(FxPortfolioPolicy.CleanUpgrade(false,true,true,false,false,true,0,0,198.44,198.44),"same flat account allowed");
        T(!FxPortfolioPolicy.CleanUpgrade(false,false,true,false,false,true,0,0,198.44,198.44),"operator review required");
        T(!FxPortfolioPolicy.CleanUpgrade(false,true,true,true,false,true,0,0,198.44,198.44),"hard latch not bypassed");
        T(!FxPortfolioPolicy.CleanUpgrade(false,true,true,false,true,true,0,0,198.44,198.44),"daily breach not bypassed");
        T(!FxPortfolioPolicy.CleanUpgrade(false,true,true,false,false,true,1,0,198.44,198.44),"open migration blocked");
        T(!FxPortfolioPolicy.CleanUpgrade(false,true,true,false,false,true,0,1,198.44,198.44),"pending migration blocked");
        T(!FxPortfolioPolicy.CleanUpgrade(true,true,true,false,false,true,0,0,198.44,198.44),"live blocked");
        T(!FxPortfolioPolicy.CleanUpgrade(false,true,true,false,false,true,0,0,198.44,197),"balance must reconcile");
        T(FxResearchSignal.EvaluateR14(1.1,1.099,1.1005,1.0999,1.1003,1.1,1.10025,1.10026,1.1007,1.10019,1.10061,1.10053,1.1008,1.1002,.001,1.104,1.096,.0001,true,out var arm14,out _)==1&&arm14=="TREND_PULLBACK_RETEST","new aligned retest");
        T(FxResearchSignal.EvaluateR14(1.1,1.1001,1.1,1.10001,1.0995,1.0998,1.0996,1.0971,1.0977,1.0969,1.09765,1.0972,1.0978,1.097,.001,1.102,1.097,.0001,true,out arm14,out _)==1&&arm14=="RANGE_REJECTION","flat regime rejection");
        T(FxResearchSignal.EvaluateR14(1.1,1.1001,1.1,1.10001,1.0995,1.0998,1.0996,1.0971,1.0977,1.0969,1.09765,1.0972,1.0978,1.097,.001,1.099,1.097,.0001,true,out _,out _)==0,"range target cannot fit");
        T(FxResearchSignal.EvaluateR14(1.1,1.1001,1.1,1.10001,1.0995,1.0998,1.0996,1.0971,1.0977,1.0969,1.09765,1.0972,1.0978,1.097,.001,1.102,1.097,.0001,false,out _,out _)==0,"extra arms opt-in only");
        // Regression for existing DEMO account with 13 closed positions and zero new orders.
        var retained=FxPortfolioPolicy.Rebuild(new[]{new FxDeal(999,"EURUSD",D(8,8),D(8,9),-1.56,1000)},D(10,7,22),200,true);
        T(retained.Valid&&!retained.Hard&&!retained.DayBreach&&FxPortfolioPolicy.Reconciled(retained.Balance,198.44),"prior loss retained in ledger");
        T(FxPortfolioPolicy.RuntimeHardReason(retained,true,198.44)=="NONE","old trade history is not hard fault");
        T(FxPortfolioPolicy.PriorReviewRequired(13,0,false),"missing review still blocks orders");
        T(!FxPortfolioPolicy.PriorReviewRequired(13,0,true),"reviewed flat existing account authorized");
        T(!FxPortfolioPolicy.PriorReviewRequired(0,0,false),"fresh history not required");
        T(FxPortfolioPolicy.PriorReviewRequired(0,1,false),"recovered open requires review");
        T(FxPortfolioPolicy.DispatchGate(true,false,"NONE")=="PRIOR_JOURNAL_REVIEW_REQUIRED","distinct review diagnostic");
        T(FxPortfolioPolicy.DispatchGate(false,true,"RESERVATION_MISMATCH")=="HARD_LATCH_RESERVATION_MISMATCH","runtime fault cannot bypass by review");
        T(FxPortfolioPolicy.DispatchGate(true,true,"REPLAYED_DRAWDOWN")=="HARD_LATCH_REPLAYED_DRAWDOWN","hard takes precedence");
        T(FxPortfolioPolicy.DispatchGate(false,false,"NONE")=="CLEAR","review complete dispatch allowed");
        T(FxPortfolioPolicy.RuntimeHardReason(retained,false,198.44)=="ACCOUNT_NOT_ISOLATED","foreign position hard");
        T(FxPortfolioPolicy.RuntimeHardReason(retained,true,179)=="EQUITY_DRAWDOWN","floating loss hard");
        T(FxPortfolioPolicy.RuntimeHardReason(retained,true,double.NaN)=="INVALID_EQUITY","invalid equity hard");
        T(FxPortfolioPolicy.RuntimeHardReason(new FxLedger{Valid=false},true,198.44)=="LEDGER_INVALID","invalid ledger hard");
        retained.Hard=true;
        T(FxPortfolioPolicy.RuntimeHardReason(retained,true,198.44)=="REPLAYED_DRAWDOWN","realized breach remains latched");
        T(!FxPortfolioPolicy.CleanUpgrade(false,true,true,true,false,true,0,0,198.44,198.44),"cannot review away hard breach");
        // Exit-policy tests: entry-only constraints must not be passed to the close decision.
        T(FxPortfolioPolicy.PositionProtected(true,1.1,1.099,1.1025),"valid buy SL and TP");
        T(FxPortfolioPolicy.PositionProtected(false,1.1,1.101,1.0975),"valid sell SL and TP");
        T(!FxPortfolioPolicy.PositionProtected(true,1.1,null,1.1025),"missing SL");
        T(!FxPortfolioPolicy.PositionProtected(false,1.1,1.101,null),"missing TP");
        T(!FxPortfolioPolicy.PositionProtected(true,1.1,1.101,1.1025),"wrong SL side");
        T(!FxPortfolioPolicy.PositionProtected(false,1.1,1.101,1.1025),"wrong TP side");
        T(!FxPortfolioPolicy.PositionProtected(true,1.1,double.NaN,1.1025),"invalid protection");
        var holdLedger=FxPortfolioPolicy.Rebuild(new[]{new FxDeal(1001,"EURUSD",D(8,8),D(8,9),-1.56,1000)},D(10,7,22),200,true);
        T(!FxPortfolioPolicy.AccountEmergency(holdLedger,198.44),"old loss not emergency");
        T(!FxPortfolioPolicy.AccountEmergency(holdLedger,180.01),"above equity floor");
        T(FxPortfolioPolicy.AccountEmergency(holdLedger,180),"at equity floor");
        T(FxPortfolioPolicy.AccountEmergency(holdLedger,179),"below equity floor");
        T(FxPortfolioPolicy.AccountEmergency(holdLedger,0),"zero equity emergency");
        T(!FxPortfolioPolicy.AccountEmergency(holdLedger,double.NaN),"invalid equity cannot authorize flatten");
        T(!FxPortfolioPolicy.AccountEmergency(new FxLedger{Valid=false,Peak=200},179),"invalid ledger cannot authorize flatten");
        holdLedger.Hard=true;
        T(!FxPortfolioPolicy.AccountEmergency(holdLedger,198.44),"historical hard latch not current equity emergency");
        foreach(var when in new[]{D(9,19),D(9,22),D(10,0),D(11,19),D(12,8),D(14,8)})
        {
            T(FxPortfolioPolicy.FxEntryGate("EURUSD",when,cal,cal)!="CLEAR","new entry blocked "+when);
            T(FxPortfolioPolicy.PositionExitRequest(false,false,true,true)=="NONE","protected hold "+when);
        }
        holdLedger.DayBreach=true;
        T(FxPortfolioPolicy.DailyLossBreach(holdLedger,198.44,true),"daily limit stays active");
        T(FxPortfolioPolicy.PositionExitRequest(false,false,true,true)=="NONE","daily limit entry only");
        T(FxPortfolioPolicy.PositionExitRequest(true,false,true,true)=="ACCOUNT_EQUITY_EMERGENCY","actual equity emergency");
        T(FxPortfolioPolicy.PositionExitRequest(false,true,true,true)=="MANUAL_MAINTENANCE","explicit manual flatten");
        T(FxPortfolioPolicy.PositionExitRequest(false,false,false,true)=="PROTECTION_MISSING_OR_INVALID","missing protection affected position");
        T(FxPortfolioPolicy.PositionExitRequest(false,false,true,false)=="POSITION_RESERVATION_MISMATCH","mismatch affected position");
        T(FxPortfolioPolicy.PositionExitRequest(false,false,true,true)=="NONE","other protected position not closed by mismatch");
        T(FxPortfolioPolicy.PriorReviewRequired(13,1,false)&&FxPortfolioPolicy.PositionExitRequest(false,false,true,true)=="NONE","restart holds protected position but blocks new orders");
        T(FxLearnedSignal.UsdDirection("EURUSD",1)==-1&&FxLearnedSignal.UsdDirection("USDCHF",1)==1,"USD signed exposure");
        T(FxLearnedSignal.DirectionRoom(1,1)&&!FxLearnedSignal.DirectionRoom(1,2),"two maximum same USD direction");
        T(FxLearnedSignal.Select(.55,.47)==1&&FxLearnedSignal.Select(.46,.56)==-1,"direction selection");
        T(FxLearnedSignal.Select(.49,.42)==0&&FxLearnedSignal.Select(.55,.54)==0,"score and ambiguity gate");
        T(FxLearnedSignal.Select(double.NaN,.6)==0,"invalid probability blocked");
        T(FxLearnedSignal.TargetAllows(.60,2.5,2)&&!FxLearnedSignal.TargetAllows(.50,1.1,2),"positive modeled expectation and reward risk");
        T(!FxLearnedSignal.TargetAllows(.99,.9,1),"minimum modeled net target");
        var features19=FxLearnedSignal.Features(1,.001,1.1,1.101,1.099,1.1005,1.1,1.0995,1.099,1.1002,1.0998,1.1005,1.1004,1.0997,1.1006,1.1003,1.0996,12);
        T(features19.Length==13&&Math.Abs(features19[0]-.5)<1e-8&&Math.Abs(features19[9]-2)<1e-8&&Math.Abs(features19[12]+1)<1e-8,"feature schema");
        T(FxLearnedSignal.Probability(features19,new double[14])==.5,"logistic baseline");
        T(double.IsNaN(FxLearnedSignal.Probability(null,new double[14])),"invalid features");
        var cal19=FxPortfolioPolicy.CreateR19Calendar();
        T(cal19.Valid,"new seven-day calendar valid");
        T(FxPortfolioPolicy.R19Gate("USDJPY",D(15,13,30),cal19,cal19)!="CLEAR","PPI all pairs");
        T(FxPortfolioPolicy.R19Gate("GBPUSD",D(15,7),cal19,cal19)=="FX_PAIR_NEWS_BLOCK","UK local release");
        T(FxPortfolioPolicy.R19Gate("USDCHF",D(15,7),cal19,cal19)=="CLEAR","unrelated CHF");
        T(FxPortfolioPolicy.R19Gate("EURUSD",D(17,8),cal19,cal19)=="FX_CALENDAR_SCOPE_EXPIRED","expired calendar no orders");
        var future=new CalendarGate(D(16,0),D(16,0),D(22,0),new[]{new NewsWindow(D(17,12),D(17,16),"reviewed new window")});
        T(FxPortfolioPolicy.R19Gate("USDCHF",D(18,8),future,cal19)=="CLEAR","reviewed renewal without build");
        T(FxPortfolioPolicy.R19Gate("USDJPY",D(18,8),future,cal19)=="FX_PAIR_NEWS_BLOCK","known BOJ event retained under renewal");
        T(FxPortfolioPolicy.R19Gate("EURUSD",D(16,13,30),future,cal19)=="FX_CALENDAR_BLOCK","overlay cannot remove known USD window");
        foreach(var pair in FxPortfolioPolicy.Pairs)
        {
            var plan=FxSetupBank.Plan(pair);
            T(plan!=null&&FxSetupSignal.Arms.Contains(plan.Arm)&&(plan.RR==1||plan.RR==1.5),"frozen selected setup "+pair);
            T(!plan.Qualified&&!string.IsNullOrEmpty(plan.Evidence),"no false acceptance "+pair);
        }
        foreach(var fixture in FxSetupParity.Cases())
            T(FxSetupSignal.Direction(fixture.Arm,fixture.Buy,fixture.Sell)==fixture.Expected,"Python/C# setup parity "+fixture.Id);
        T(FxSetupSignal.Window("all",D(11,20))&&!FxSetupSignal.Window("asia",D(11,8))&&FxSetupSignal.Window("europe_us",D(11,7))&&!FxSetupSignal.Window("europe_us",D(11,19)),"entry window edges");
        T(!FxSetupSignal.Window("invalid",D(11,8)),"unknown entry window blocked");
        T(FxSetupSignal.TargetAllows(1,2)&&!FxSetupSignal.TargetAllows(.99,1)&&!FxSetupSignal.TargetAllows(1,2.01),"net target min USD and half risk");
        T(FxSetupSignal.PaperCostAllows(.5,1)&&!FxSetupSignal.PaperCostAllows(.49,1),"paper cost gate");
        T(!FxSetupSignal.OrderAuthorized(false,true,true,false,false),"unqualified opt-in required");
        T(FxSetupSignal.OrderAuthorized(false,true,true,true,false),"explicit demo research authorization");
        T(!FxSetupSignal.OrderAuthorized(true,true,true,true,true)&&!FxSetupSignal.OrderAuthorized(false,true,false,true,true)&&!FxSetupSignal.OrderAuthorized(false,false,true,true,true),"no live or disabled or non-test orders");
        T(FxSetupSignal.Cooldown(D(11,8,15),D(11,8))&&!FxSetupSignal.Cooldown(D(11,8,14),D(11,8)),"independent 15-minute cooldown");
        T(FxSetupSignal.Direction("trend_impulse",null,new double[13])==0,"invalid input fails closed");
        Console.WriteLine("ALL "+n+" FX R20 synthetic checks passed; no broker execution or profitability certification.");
    }
}
