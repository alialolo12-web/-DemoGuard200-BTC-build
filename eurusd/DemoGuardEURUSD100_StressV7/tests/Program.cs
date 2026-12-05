using System;
using cAlgo.Robots;
class Tests
{
    static int n;
    static void Check(bool ok, string name) { n++; if (!ok) throw new Exception("FAIL: "+name); Console.WriteLine("PASS: "+name); }
    static int Signal(double tf,double ts,double tc,double f,double s,double pf,double o,double c,double pc,double ph,double pl)
    { string reason; return TrendSignalRules.Direction(tf,ts,tc,f,s,pf,o,c,pc,ph,pl,out reason); }
    static void Main()
    {
        Check(Signal(1.11,1.10,1.12,1.112,1.11,1.112,1.111,1.114,1.111,1.115,1.109)==1,"bullish EMA reclaim");
        Check(Signal(1.11,1.10,1.12,1.112,1.11,1.112,1.113,1.116,1.114,1.115,1.109)==1,"bullish continuation");
        Check(Signal(1.10,1.11,1.09,1.098,1.10,1.098,1.099,1.096,1.099,1.101,1.095)==-1,"bearish EMA rejection");
        Check(Signal(1.10,1.11,1.09,1.098,1.10,1.098,1.097,1.094,1.096,1.101,1.095)==-1,"bearish continuation");
        Check(Signal(1.11,1.11,1.12,1.112,1.11,1.112,1.111,1.114,1.111,1.115,1.109)==0,"flat M15 blocks");
        Check(Signal(1.11,1.10,1.12,1.112,1.113,1.112,1.111,1.114,1.111,1.115,1.109)==0,"opposing M5 blocks");
        Check(Signal(1.11,1.10,1.12,1.112,1.11,1.112,1.113,1.114,1.113,1.115,1.109)==0,"no trigger blocks");
        Check(Signal(double.NaN,1.10,1.12,1.112,1.11,1.112,1.111,1.114,1.111,1.115,1.109)==0,"invalid prices block");
        Check(Signal(1.11,1.10,1.12,1.112,1.11,1.112,1.111,1.114,1.120,1.115,1.109)==0,"invalid candle blocks");
        var start=new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc);
        DateTime Open(int i) => start.AddMinutes(15*i);
        Check(TrendSignalRules.ClosedTrendIndex(3,Open,start.AddMinutes(14))==-1,"unfinished first M15 excluded");
        Check(TrendSignalRules.ClosedTrendIndex(3,Open,start.AddMinutes(15))==0,"exact close boundary allowed");
        Check(TrendSignalRules.ClosedTrendIndex(3,Open,start.AddMinutes(29))==0,"unfinished next M15 excluded");
        Check(TrendSignalRules.ClosedTrendIndex(3,Open,start.AddMinutes(30))==1,"next closed candle allowed");
        Check(TrendSignalRules.ClosedTrendIndex(0,Open,start)==-1,"empty history");
        Check(TrendSignalRules.RiskAllows(1.50,1.20,5.46,10,0,9.97),"screenshot-equivalent estimates pass");
        Check(!TrendSignalRules.RiskAllows(1.50,1.51,5.46,10,0,9.97),"over budget blocked");
        Check(!TrendSignalRules.RiskAllows(1.50,1.20,10.01,10,0,9.97),"over margin blocked");
        Check(!TrendSignalRules.RiskAllows(1.50,1.20,5.46,10,1.51,9.97),"wide spread blocked");
        Check(!TrendSignalRules.RiskAllows(1.50,1.20,5.46,10,-0.1,9.97),"invalid spread blocked");
        Check(!TrendSignalRules.RiskAllows(0,1.20,5.46,10,0,9.97),"no remaining budget blocked");
        Check(!TrendSignalRules.RiskAllows(1.50,double.NaN,5.46,10,0,9.97),"invalid risk blocked");
        Check(!TrendSignalRules.RiskAllows(1.50,1.20,5.46,10,0,0),"invalid stop blocked");
        bool Quality(int d,double hf=1.12,double hs=1.10,double hc=1.13,double tf=1.112,double ts=1.110,double a=.005,double m=.005,double o=1.111,double c=1.114,double h=1.115,double l=1.110,double f=1.112)
        { string why; return SmartRules.QualityAllows(d,hf,hs,hc,tf,ts,a,m,o,c,h,l,f,out why); }
        Check(Quality(1),"V4 bullish quality pass");
        Check(!Quality(1,hf:1.10,hs:1.12),"V4 opposing H1");
        Check(!Quality(1,tf:1.1101),"V4 weak M15");
        Check(!Quality(1,m:.002),"V4 elevated volatility");
        Check(!Quality(1,m:.010),"V4 low volatility");
        Check(!Quality(1,h:1.120),"V4 shock candle");
        Check(!Quality(1,c:1.1111),"V4 weak body");
        Check(!Quality(1,f:1.109),"V4 overextended");
        Check(!Quality(1,m:double.NaN),"V4 invalid indicator");
        Check(Quality(-1,hf:1.10,hs:1.12,hc:1.09,tf:1.110,ts:1.112,o:1.114,c:1.111,h:1.115,l:1.110,f:1.113),"V4 bearish quality pass");
        Check(SmartRules.ClosedIndex(3,i=>start.AddHours(i),start.AddMinutes(59),60)==-1,"V4 unfinished H1 excluded");
        Check(SmartRules.ClosedIndex(3,i=>start.AddHours(i),start.AddHours(1),60)==0,"V4 H1 close boundary");
        Check(SmartRules.Median(new[]{5.0,1,3,2})==2.5,"median");
        Check(double.IsNaN(SmartRules.Median(new[]{0.0,1})),"invalid median");
        Check(SmartRules.Size(1000,100000,1000,1.5,10,v=>v*.001,v=>v*.005)==1000,"100-dollar budget size");
        Check(SmartRules.Size(1000,100000,1000,3,20,v=>v*.001,v=>v*.005)==3000,"size grows with budget");
        Check(SmartRules.Size(1000,100000,1000,1.5,4,v=>v*.001,v=>v*.005)==0,"margin blocks minimum");
        Check(SmartRules.Size(1000,100000,1000,.5,10,v=>v*.001,v=>v*.005)==0,"risk blocks minimum");
        Check(SmartRules.Size(1000,100000,1000,10,14,v=>v*.001,v=>v*.005)==2000,"margin cap rounds down");
        Check(SmartRules.Size(1000,100000,1000,10,100,v=>v*.001,v=>double.NaN)==0,"invalid margin blocked");
        DateTime from,to;
        Check(SmartRules.ParseBlackout("","",out from,out to),"blank blackout");
        Check(SmartRules.ParseBlackout("2026-12-01 12:00","2026-12-01 14:00",out from,out to),"valid UTC blackout");
        Check(!SmartRules.ParseBlackout("2026-12-01 14:00","2026-12-01 12:00",out from,out to),"reversed blackout blocked");
        ResearchBar B(int i,double o,double h,double l,double c,int v3=0,int v4=0,double stop=10)=>new ResearchBar(start.AddMinutes(5*i),o,h,l,c,v3,v4,stop);
        var both=SmartRules.Replay(new[]{B(0,1.1000,1.1002,1.0998,1.1000,1,1),B(1,1.1000,1.1020,1.0980,1.1010)},.0001,true);
        Check(both.Length==1&&Math.Abs(both[0]+1)<1e-8,"ambiguous bar stop first");
        var win=SmartRules.Replay(new[]{B(0,1.1000,1.1002,1.0998,1.1000,1,1),B(1,1.1000,1.1020,1.0998,1.1010)},.0001,true);
        Check(win.Length==1&&win[0]>1,"win after assumed costs");
        var gap=SmartRules.Replay(new[]{B(0,1.1000,1.1002,1.0998,1.1000,1,1),B(1,1.1000,1.1002,1.0998,1.1000),B(2,1.0970,1.0980,1.0960,1.0975)},.0001,true);
        Check(gap.Length==1&&gap[0]<-2,"adverse gap not capped at stop");
        Check(SmartRules.Replay(new[]{B(0,1.1000,1.1002,1.0998,1.1000,1,0),B(1,1.1000,1.1020,1.0998,1.1010)},.0001,true).Length==0,"V4 no signal no entry");
        Check(SmartRules.Replay(new[]{B(0,1.1000,1.1002,1.0998,1.1000,1,1),B(2,1.1000,1.1020,1.0998,1.1010)},.0001,true).Length==0,"stale signal not traded");
        Check(Math.Abs(SmartRules.Stress(new[]{-1.0,-1.0},2).End-81)<1e-8,"10 percent loss compounding");
        Check(SmartRules.Stress(new[]{-1.0,-1.0},2).Drawdown>.18,"stress drawdown tracked");
        Check(SmartRules.Fraction(1000,3)==.4,"aggressive profile simulation");
        Check(SmartRules.Stress(new[]{-12.0},2).End==0,"stress ruin recorded");
        Check(V7RiskPolicy.DailyLimit(100,10)==10,"V7 daily $10 at start");
        Check(V7RiskPolicy.DailyLimit(200,10)==20,"V7 daily limit scales with day-start capital");
        Check(V7RiskPolicy.DailyLimit(80,10)==8,"V7 daily limit falls with capital");
        Check(V7RiskPolicy.DailyLimit(100,11)==0,"V7 daily ceiling enforced");
        Check(V7RiskPolicy.EquityFloor(100,25)==75,"V7 original $75 floor");
        Check(V7RiskPolicy.EquityFloor(105,25)==102.5,"V7 protects half of closed profit after $5");
        Check(V7RiskPolicy.EquityFloor(200,25)==150,"V7 peak drawdown floor");
        Check(V7RiskPolicy.ClosedBreach(new[]{-10.0,-15.0,2.0},25),"V7 historical breach cannot reset");
        Check(!V7RiskPolicy.ClosedBreach(new[]{2.0,-1.0},25),"V7 no false historical breach");
        Check(Math.Abs(V7RiskPolicy.Budget(100,5,100,75,10,0)-5)<1e-8,"V7 five percent budget");
        Check(Math.Abs(V7RiskPolicy.Budget(94,5,94,75,10,-6)-4)<1e-8,"V7 respects remaining daily room");
        Check(V7RiskPolicy.Budget(100,5,75,75,10,0)==0,"V7 exhausted equity room");
        Check(V7RiskPolicy.Budget(100,6,100,75,10,0)==0,"V7 higher-than-approved risk rejected");
        Check(V7RiskPolicy.VolumeCap(100000,true,1000)==1000,"V7 no volume increase immediately after a loss");
        Check(V7RiskPolicy.VolumeCap(100000,false,1000)==100000,"V7 normal bounded sizing");
        Check(SmartRules.Size(1000,100000,1000,5,30,v=>v*.001,v=>v*.0055)==5000,"V7 up to five steps if both caps allow");
        Check(SmartRules.Size(1000,100000,1000,5,15,v=>v*.001,v=>v*.0055)==2000,"V7 margin cap still respected");
        Check(V7RiskPolicy.SessionClosed(new DateTime(2026,12,4,20,0,0)),"V7 Friday cutoff");
        Check(!V7RiskPolicy.SessionClosed(new DateTime(2026,12,4,19,59,0)),"V7 before Friday cutoff");
        Check(V7RiskPolicy.SessionClosed(new DateTime(2026,12,5)),"V7 Saturday closed");
        Check(V7RiskPolicy.SessionClosed(new DateTime(2026,12,6)),"V7 Sunday closed");
        Check(!V7RiskPolicy.SessionClosed(new DateTime(2026,12,7,0,0,0)),"V7 Monday not weekend blocked");
        Console.WriteLine("ALL "+n+" deterministic cases passed; synthetic data only, not market profitability.");
    }
}
