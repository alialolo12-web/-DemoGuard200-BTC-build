using System;
using cAlgo.Robots;
class Tests
{
    static int n;
    static void T(bool ok,string name){n++;if(!ok)throw new Exception("FAIL "+name);Console.WriteLine("PASS "+name);}
    static void Main()
    {
        var day=new DateTime(2026,12,7,10,0,0,DateTimeKind.Utc);
        ProbeDeal D(int id,double pnl,int offset=0,double units=1000)=>new ProbeDeal(id,day.AddDays(offset).AddMinutes(-2),day.AddDays(offset).AddMinutes(-1),pnl,units);
        var s=ProbePolicy.Rebuild(Array.Empty<ProbeDeal>(),day);
        T(s.Valid&&s.Floor==95&&s.Budget(100,0)==1.5,"fresh fixed risk cap");
        T(!ProbePolicy.Permit(true,true,true,false,false,true,false,s),"live blocked");
        T(!ProbePolicy.Permit(false,false,true,false,false,true,false,s),"orders disabled");
        T(!ProbePolicy.Permit(false,true,false,true,false,true,false,s),"unreviewed restart blocked");
        T(!ProbePolicy.Permit(false,true,true,true,true,true,false,s),"open recovery blocks entry");
        T(!ProbePolicy.Permit(false,true,true,false,false,false,false,s),"foreign state blocked");
        T(!ProbePolicy.Permit(false,true,true,false,false,true,true,s),"same day restart pause");
        T(ProbePolicy.Permit(false,true,true,false,false,true,false,s),"fresh demo diagnostic eligible");
        s=ProbePolicy.Rebuild(new[]{D(1,-1.2)},day);T(Math.Abs(s.Budget(98.8,0)-.8)<1e-8,"remaining daily loss");
        s=ProbePolicy.Rebuild(new[]{D(1,-1),D(2,-1)},day);T(s.DayBreach&&s.Budget(98,0)==0,"day breach");
        s=ProbePolicy.Rebuild(new[]{D(1,-.1),D(2,-.1)},day);T(s.DayBreach,"two losses pause");
        s=ProbePolicy.Rebuild(new[]{D(1,-2,-1),D(2,-3,-1),D(3,4)},day);T(s.HardBreach&&s.Budget(99,0)==0,"prior total breach survives recovery");
        s=ProbePolicy.Rebuild(new[]{D(1,5,-1)},day);T(s.Floor>=102.5&&s.Budget(105,0)<=1.5,"profit floor and cap");
        s=ProbePolicy.Rebuild(new[]{D(1,-2,-1)},day);T(!s.DayBreach&&s.DailyLimit==1.96,"new day cap resets lower");
        T(!ProbePolicy.Rebuild(new[]{D(1,0),D(1,0)},day).Valid,"partial or duplicate position rejected");
        T(!ProbePolicy.Rebuild(new[]{D(1,0,0,2000)},day).Valid,"unexpected volume rejected");
        T(!ProbePolicy.Rebuild(new[]{D(1,double.NaN)},day).Valid,"invalid PnL rejected");
        T(!ProbePolicy.Rebuild(new[]{D(1,0,1)},day).Valid,"future history rejected");
        T(ProbePolicy.Protection(true,1.1,1.099,1.1015,.0001,10),"buy protection");
        T(ProbePolicy.Protection(false,1.1,1.101,1.0985,.0001,10),"sell protection");
        T(!ProbePolicy.Protection(true,1.1,null,1.1015,.0001,10),"missing protection");
        T(!ProbePolicy.Protection(true,1.1,1.098,1.1015,.0001,10),"excess stop");
        T(!ProbePolicy.Protection(false,1.1,1.099,1.101,.0001,10),"wrong direction protection");
        T(Math.Abs(ProbePolicy.EntrySlippage(true,1.1,1.1001,.0001)-1)<1e-8,"buy adverse slip");
        T(Math.Abs(ProbePolicy.EntrySlippage(false,1.1,1.0999,.0001)-1)<1e-8,"sell adverse slip");
        T(!ProbePolicy.EntryWindow(day.AddHours(9))&&!ProbePolicy.EntryWindow(day.AddDays(5)),"cutoff and weekend");
        T(ProbePolicy.ExitWindow(day.AddHours(2),day)&&!ProbePolicy.ExitWindow(day.AddMinutes(119),day),"time exit");
        T(ProbePolicy.FillWithinLimits(true,1.1,1.1001,.0001,1000,1000,5.5,10),"buy fill within range");
        T(!ProbePolicy.FillWithinLimits(true,1.1,1.1002,.0001,1000,1000,5.5,10),"buy fill excessive adverse slip");
        T(!ProbePolicy.FillWithinLimits(false,1.1,1.0998,.0001,1000,1000,5.5,10),"sell fill excessive adverse slip");
        T(ProbePolicy.FillWithinLimits(false,1.1,1.1002,.0001,1000,1000,5.5,10),"favorable slippage allowed");
        T(!ProbePolicy.FillWithinLimits(true,1.1,1.1,.0001,2000,1000,5.5,10),"unexpected fill volume");
        T(!ProbePolicy.FillWithinLimits(true,1.1,1.1,.0001,1000,1000,11,10),"margin mismatch");
        T(!ProbePolicy.FillWithinLimits(true,1.1,1.1,.0001,1000,1000,double.NaN,10),"invalid actual margin");
        Console.WriteLine("ALL "+n+" execution-policy tests passed; synthetic only.");
    }
}
