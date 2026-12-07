using System;
using System.Linq;
namespace cAlgo.Robots
{
    // Frozen diagnostic hypothesis. Closed candles only; no profit claim.
    public static class FxResearchSignal
    {
        public static int Direction(double tf,double ts,double trendClose,double priorTf,double fast,double slow,double priorFast,
            double o,double h,double l,double c,double pc,double ph,double pl,double atr,out string arm)
        {
            arm="NO_SIGNAL";
            if(new[]{tf,ts,trendClose,priorTf,fast,slow,priorFast,o,h,l,c,pc,ph,pl,atr}.Any(x=>!FxPortfolioPolicy.Positive(x)))return 0;
            double span=h-l;
            if(span<=0||h<Math.Max(o,c)||l>Math.Min(o,c)||ph<pl||pc>ph||pc<pl||
                span<.15*atr||span>1.5*atr||Math.Abs(c-o)<.45*span||Math.Abs(tf-ts)<.15*atr)return 0;
            int d=tf>ts&&trendClose>tf&&tf>priorTf?1:tf<ts&&trendClose<tf&&tf<priorTf?-1:0;
            if(d==0||d*(fast-slow)<=0||d*(c-fast)<=0||d*(c-o)<=0||Math.Abs(c-fast)>.8*atr)return 0;
            if(d*(pc-priorFast)<=0){arm="TREND_RECLAIM";return d;}
            if(d>0?c>ph:c<pl){arm="TREND_BREAKOUT";return d;}
            return 0;
        }
    }
}
