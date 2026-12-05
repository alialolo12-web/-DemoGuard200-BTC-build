using System;
using cAlgo.Robots;
class Tests
{
    static int n;
    static void T(bool x,string msg){n++;if(!x)throw new Exception("FAIL "+msg);Console.WriteLine("PASS "+msg);}
    static void Main()
    {
        var t=new DateTime(2026,12,7,10,0,0,DateTimeKind.Utc);
        PortfolioDeal D(int id,double pnl,int day=0,double u=1000)=>new PortfolioDeal(id,"EURUSD",t.AddDays(day).AddMinutes(-2),t.AddDays(day).AddMinutes(-1),pnl,u);
        var s=PortfolioPolicy.Rebuild(Array.Empty<PortfolioDeal>(),t);
        T(s.Valid&&s.Balance==100&&s.Peak==100,"fresh ledger");
        T(PortfolioPolicy.Budget(s,100,0,0,.10)==10,"10 USD budget");
        T(PortfolioPolicy.Budget(s,100,0,0,.05)==5,"split budget");
        T(PortfolioPolicy.Budget(s,100,0,10,.10)==5,"shared reserve");
        T(PortfolioPolicy.Budget(s,100,0,15,.10)==0,"shared cap");
        T(PortfolioPolicy.Budget(s,90,-10,0,.10)==5,"daily floating headroom");
        T(PortfolioPolicy.Budget(s,76,-24,0,.10)==0,"loss budget blocked");
        T(PortfolioPolicy.Budget(s,100,0,0,.11)==0,"invalid risk percent");
        T(PortfolioPolicy.MarginRoom(s,100,0,200)==60,"margin cap");
        T(PortfolioPolicy.MarginRoom(s,100,59,100)==1,"remaining margin");
        T(PortfolioPolicy.MarginRoom(s,100,0,2)==.98,"free margin buffer");
        LotAllocation A(double b,double m)=>PortfolioPolicy.Size(1000,20000,1000,b,m,v=>.00113*v,v=>1.1*v/200,v=>Math.Floor(v/1000)*1000);
        T(A(10,60).Units==8000,"larger lot 0.08");
        T(A(5,60).Units==4000,"split lot 0.04");
        T(A(100,60).Units==10000,"margin-limited lot 0.10");
        T(A(1,60).Units==0,"do not round up");
        T(A(10,1).Units==0,"insufficient margin");
        T(PortfolioPolicy.Floor(104.999)<PortfolioPolicy.Floor(105)&&PortfolioPolicy.Floor(105)==78.75,"continuous stress floor");
        T(!PortfolioPolicy.Permit(true,true,false,false,true,0,0,0),"live forbidden");
        T(!PortfolioPolicy.Permit(false,false,false,false,true,0,0,0),"disabled by default");
        T(!PortfolioPolicy.Permit(false,true,false,false,true,3,0,0),"max 3 concurrent");
        T(!PortfolioPolicy.Permit(false,true,false,false,true,0,20,0),"daily 20");
        T(!PortfolioPolicy.Permit(false,true,false,false,true,0,0,100),"weekly 100");
        T(!PortfolioPolicy.Permit(false,true,false,false,false,0,0,0),"foreign state blocked");
        T(PortfolioPolicy.Permit(false,true,false,false,true,2,19,99),"within caps");
        s=PortfolioPolicy.Rebuild(new[]{D(1,-15)},t);T(s.DayBreach&&s.Today==1&&s.Week==1&&s.WeekClosed==1,"day breach reconstructed");
        s=PortfolioPolicy.Rebuild(new[]{D(1,-25,-1),D(2,20)},t);T(s.HardBreach&&s.Balance==95,"past floor breach remains");
        s=PortfolioPolicy.Rebuild(new[]{D(1,10,-3),D(2,2)},t);T(s.Peak==112&&s.DayStart==110&&s.WeekNet==2&&s.WeekWins==1,"week/day ledger");
        T(!PortfolioPolicy.Rebuild(new[]{D(1,0),D(1,0)},t).Valid,"duplicate partial deal blocked");
        T(!PortfolioPolicy.Rebuild(new[]{D(1,0,0,21000)},t).Valid,"unexpected volume blocked");
        T(PortfolioPolicy.FillSafe(true,1.1,1.1001,1.0991,1.1016,.0001,10,8000,8000,44,60),"valid buy fill");
        T(!PortfolioPolicy.FillSafe(true,1.1,1.1002,1.0992,1.1017,.0001,10,8000,8000,44,60),"excess adverse slippage");
        T(!PortfolioPolicy.FillSafe(false,1.1,1.1,null,1.0985,.0001,10,8000,8000,44,60),"missing broker stop");
        T(!PortfolioPolicy.FillSafe(true,1.1,1.1,1.098,1.1015,.0001,10,8000,8000,44,60),"stop widened");
        T(!PortfolioPolicy.FillSafe(true,1.1,1.1,1.099,1.1015,.0001,10,9000,8000,44,60),"unexpected units");
        T(!PortfolioPolicy.FillSafe(true,1.1,1.1,1.099,1.1015,.0001,10,8000,8000,61,60),"margin overrun");
        T(!PortfolioPolicy.EntryWindow(t.AddDays(5))&&!PortfolioPolicy.EntryWindow(t.AddHours(9)),"weekend and entry cutoff");
        T(PortfolioPolicy.ExitWindow(t.AddHours(10),t),"daily exit");
        T(PortfolioPolicy.Size(1000,5000,1000,4.9,100,v=>v*.001,v=>v*.001,v=>v+1000).Units==0,"reject upward normalization");
        T(PortfolioPolicy.StillFits(8000,9.5,44,10,60),"fresh budget and margin valid");
        T(!PortfolioPolicy.StillFits(8000,10.1,44,10,60),"fresh quote exceeds budget");
        T(!PortfolioPolicy.StillFits(8000,9.5,61,10,60),"fresh margin exceeds room");
        T(!PortfolioPolicy.StillFits(8000,double.NaN,44,10,60),"invalid fresh risk");
        Console.WriteLine("ALL "+n+" portfolio-policy synthetic tests passed. Not execution or profit verification.");
    }
}
