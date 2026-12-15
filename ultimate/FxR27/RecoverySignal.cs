using System;
using System.Linq;
namespace cAlgo.Robots
{
    public readonly struct RecoveryBar
    {
        public readonly DateTime Time;public readonly double O,H,L,C;
        public RecoveryBar(DateTime t,double o,double h,double l,double c){Time=t;O=o;H=h;L=l;C=c;}
        public bool Valid=>Time.Kind!=DateTimeKind.Local&&new[]{O,H,L,C}.All(FxPortfolioPolicy.Positive)&&H>=Math.Max(O,C)&&L<=Math.Min(O,C)&&H>=L;
    }
    public static class RecoverySignal
    {
        public const string Arm="R27_M15_RECOVERY";
        public const double TargetR=1.5;
        public const int Length=33,MaxPositions=2;
        public static bool Session(DateTime utc)=>utc.Kind!=DateTimeKind.Local&&utc.DayOfWeek!=DayOfWeek.Saturday&&utc.DayOfWeek!=DayOfWeek.Sunday&&utc.Hour>=7&&utc.Hour<19&&!(utc.DayOfWeek==DayOfWeek.Friday&&utc.Hour>=17);
        public static double Stop(double atr,double pip)
            =>FxPortfolioPolicy.Positive(atr)&&FxPortfolioPolicy.Positive(pip)&&1.2*atr/pip<=25?Math.Max(12,1.2*atr/pip):0;
        public static bool DirectionRoom(int usd,int same)=>usd!=0&&same==0;
        public static bool DayAllows(int entries,int losses)=>entries>=0&&entries<FxPortfolioPolicy.MaxDaily&&losses>=0;
        public static int Evaluate(RecoveryBar[] x,double pip,out double atr,out string pattern,out string reason)
        {
            atr=0;pattern="NONE";reason="M15_HISTORY_INVALID";
            if(x==null||x.Length!=Length||!FxPortfolioPolicy.Positive(pip)||x.Any(b=>!b.Valid))return 0;
            for(int k=1;k<x.Length;k++)if(x[k].Time<=x[k-1].Time)return 0;
            int n=x.Length-1;
            for(int k=n-4;k<=n;k++)if(x[k].Time-x[k-1].Time!=TimeSpan.FromMinutes(15)){reason="M15_GAP";return 0;}
            var t=x[n].Time.AddMinutes(15);
            if(!Session(t)){reason="R27_SESSION";return 0;}
            atr=Enumerable.Range(n-13,14).Average(k=>Math.Max(x[k].H-x[k].L,Math.Max(Math.Abs(x[k].H-x[k-1].C),Math.Abs(x[k].L-x[k-1].C))));
            if(Stop(atr,pip)<=0){reason="STOP_OUTSIDE_12_25_PIPS";return 0;}
            double a=atr,fast=Enumerable.Range(n-7,8).Average(k=>x[k].C),slow=Enumerable.Range(n-31,32).Average(k=>x[k].C);
            double range=x[n].H-x[n].L,body=x[n].C-x[n].O;
            if(range<.20*a||range>2.2*a||Math.Abs(body)<.12*a){reason="NO_CONFIRMATION_CANDLE";return 0;}
            double loc=(x[n].C-(x[n].H+x[n].L)/2)/range;
            double slope=(x[n-1].C-x[n-9].C)/a;
            double up=Enumerable.Range(n-8,8).Max(k=>x[k].H),dn=Enumerable.Range(n-8,8).Min(k=>x[k].L);
            int result=0;
            foreach(int d in new[]{1,-1})
            {
                if(d*(fast-slow)<.15*a||d*slope<.10||d*body<.12*a||d*loc<.12||d*(x[n].C-x[n-1].C)<.06*a)continue;
                // One closed-bar trend-continuation hypothesis, two confirmation patterns.
                // A pullback must have traded towards the short mean, then recovered.
                bool pullback=d*(x[n-1].C-x[n-3].C)<-.10*a&&
                    (d>0?Math.Min(x[n-1].L,x[n].L)<=fast+.15*a:Math.Max(x[n-1].H,x[n].H)>=fast-.15*a)&&d*(x[n].C-fast)>=-.08*a;
                bool breakout=(d>0?x[n].C-up:dn-x[n].C)>=.03*a&&Math.Abs(x[n].C-fast)<=2.5*a;
                if(!pullback&&!breakout)continue;
                if(result!=0){pattern="NONE";reason="DIRECTION_CONFLICT";return 0;}
                result=d;pattern=pullback?"PULLBACK_RECOVERY":"RANGE_BREAK";
            }
            reason=result==0?"NO_TREND_RECOVERY":"R27_CANDIDATE";
            return result;
        }
    }
    public static class FxSetupBank
    {
        public static FxSetupPlan Plan(string pair)=>FxPortfolioPolicy.IsFx(pair)?new FxSetupPlan(RecoverySignal.Arm,RecoverySignal.TargetR,"europe_us",false,"R27 explicit unvalidated DEMO experiment; no profitability qualification"):null;
    }
}
