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
        Console.WriteLine("ALL "+n+" deterministic signal/risk cases passed. These are synthetic, not market trades.");
    }
}
