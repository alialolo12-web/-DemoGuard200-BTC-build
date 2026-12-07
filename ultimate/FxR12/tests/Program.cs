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
        T(FxPortfolioPolicy.Pairs.SequenceEqual(new[]{"EURUSD","GBPUSD","AUDUSD"}),"FX only three exact pairs");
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
        foreach(var p in new[]{"BTCUSD","ETHUSD","SOLUSD","USDJPY"})
        {
            T(!FxPortfolioPolicy.Binding(p,p,p,p,true),"unapproved pair blocked "+p);
            T(!FxPortfolioPolicy.Isolated(new[]{p},1,0),"foreign position blocked "+p);
            T(!FxPortfolioPolicy.Rebuild(new[]{new FxDeal(1,p,t.AddMinutes(-10),t,1,1000)},t,200,true).Valid,"foreign history blocked "+p);
        }
        T(FxPortfolioPolicy.Isolated(FxPortfolioPolicy.Pairs,3,0),"three distinct positions");
        T(!FxPortfolioPolicy.Isolated(new[]{"EURUSD","EURUSD"},2,0),"no duplicate");
        T(!FxPortfolioPolicy.Isolated(new[]{"EURUSD"},2,0),"external position rejected");
        T(!FxPortfolioPolicy.Isolated(new[]{"EURUSD"},1,1),"pending rejected");
        T(FxPortfolioPolicy.MaxOpen==3&&FxPortfolioPolicy.MaxDaily==300&&FxPortfolioPolicy.MaxWeekly==1500,"ceilings");
        T(!FxPortfolioPolicy.MayEnter(true,true,false,true,false,false,true,0,0,0,0),"live prohibited");
        T(!FxPortfolioPolicy.MayEnter(false,false,false,true,false,false,true,0,0,0,0),"orders disabled by default");
        T(!FxPortfolioPolicy.MayEnter(false,true,true,true,false,false,true,0,0,0,0),"maintenance blocks");
        T(!FxPortfolioPolicy.MayEnter(false,true,false,true,true,false,true,0,0,0,0),"hard blocks");
        T(!FxPortfolioPolicy.MayEnter(false,true,false,true,false,true,true,0,0,0,0),"daily pause blocks");
        T(!FxPortfolioPolicy.MayEnter(false,true,false,false,false,false,true,0,0,0,0),"invalid ledger blocks");
        T(!FxPortfolioPolicy.MayEnter(false,true,false,true,false,false,false,0,0,0,0),"market/quote gate");
        T(FxPortfolioPolicy.MayEnter(false,true,false,true,false,false,true,2,0,299,1499),"third eligible not mandatory");
        T(!FxPortfolioPolicy.MayEnter(false,true,false,true,false,false,true,3,0,1,1),"fourth blocked");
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
        T(FxPortfolioPolicy.EntryAllocation(10,1.5,2,200,true)==6,"max one trade 3 percent");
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
        var cal=CompiledCalendar.Create();
        foreach(var p in FxPortfolioPolicy.Pairs)
        {
            T(FxPortfolioPolicy.FxEntryGate(p,t,cal,cal)=="FX_CALENDAR_BLOCK","Dec 7 all-day block "+p);
            T(FxPortfolioPolicy.FxEntryGate(p,t.AddDays(1).Date.AddHours(8),cal,cal)=="CLEAR","Dec 8 08 UTC reviewed window "+p);
            T(FxPortfolioPolicy.FxEntryGate(p,t.AddDays(5),cal,cal)=="FX_SESSION_CLOSED","weekend blocked "+p);
            T(FxPortfolioPolicy.FxEntryGate(p,t.AddDays(7),cal,cal)!="CLEAR","expired calendar blocked "+p);
        }
        T(FxResearchSignal.Direction(1.1000,1.0990,1.1005,1.0999,1.1003,1.1000,1.10025,1.1002,1.1008,1.1001,1.1007,1.1002,1.1004,1.1,.001,out var arm)==1&&arm=="TREND_RECLAIM","bullish reclaim");
        T(FxResearchSignal.Direction(1.1000,1.0990,1.1005,1.0999,1.1003,1.1000,1.10025,1.1002,1.1008,1.1001,1.1007,1.1003,1.1004,1.1,.001,out arm)==1&&arm=="TREND_BREAKOUT","bullish breakout");
        T(FxResearchSignal.Direction(1.1,1.101,1.0995,1.1001,1.0997,1.1,1.09975,1.0998,1.0999,1.0992,1.0993,1.0998,1.10,1.0996,.001,out arm)==-1&&arm=="TREND_RECLAIM","bearish reclaim");
        T(FxResearchSignal.Direction(1.1,1.099,1.1005,1.1001,1.1003,1.1,1.10025,1.1002,1.1008,1.1001,1.1007,1.1002,1.1004,1.1,.001,out _)==0,"falling trend rejects buy");
        T(FxResearchSignal.Direction(1.1,1.099,1.1005,1.0999,1.1003,1.1,1.10025,1.1002,1.1008,1.1001,1.10025,1.1002,1.1004,1.1,.001,out _)==0,"weak candle rejected");
        T(FxResearchSignal.Direction(1.1,1.099,1.1005,1.0999,1.1003,1.1,1.10025,1.1002,1.102,1.1001,1.1019,1.1002,1.1004,1.1,.001,out _)==0,"overextended candle rejected");
        T(FxResearchSignal.Direction(1.1,1.099,1.1005,1.0999,1.1003,1.1,1.10025,1.1002,1.1008,1.1001,1.1007,1.1002,1.1004,1.1,double.NaN,out _)==0,"invalid data blocked");
        T(FxPortfolioPolicy.SampleCooldown(t,t.AddMinutes(-15))&&!FxPortfolioPolicy.SampleCooldown(t,t.AddMinutes(-14)),"per-pair cooldown");
        T(FxPortfolioPolicy.RejectScope("BadVolume",true)=="SYMBOL_COOLDOWN"&&FxPortfolioPolicy.RejectScope("Timeout",true)=="ACCOUNT_HARD","rejection scopes");
        Console.WriteLine("ALL "+n+" FX R12 synthetic checks passed; not market profitability or broker execution.");
    }
}