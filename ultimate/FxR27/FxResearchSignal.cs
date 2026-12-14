using System;
using System.Linq;
namespace cAlgo.Robots
{
    // Frozen diagnostic hypothesis. Closed candles only; no profit claim.
    public static class FxResearchSignal
    {
        public static int Direction(double tf,double ts,double trendClose,double priorTf,double fast,double slow,double priorFast,
            double o,double h,double l,double c,double pc,double ph,double pl,double atr,out string arm)
            =>Evaluate(tf,ts,trendClose,priorTf,fast,slow,priorFast,o,h,l,c,pc,ph,pl,atr,false,out arm,out _);
        public static int Evaluate(double tf,double ts,double trendClose,double priorTf,double fast,double slow,double priorFast,
            double o,double h,double l,double c,double pc,double ph,double pl,double atr,bool expanded,out string arm,out string reason)
        {
            arm="NO_SIGNAL";reason="INVALID_INPUT";
            if(new[]{tf,ts,trendClose,priorTf,fast,slow,priorFast,o,h,l,c,pc,ph,pl,atr}.Any(x=>!FxPortfolioPolicy.Positive(x)))return 0;
            double span=h-l,body=Math.Abs(c-o);
            if(span<=0||h<Math.Max(o,c)||l>Math.Min(o,c)||ph<pl||pc>ph||pc<pl){reason="INVALID_CANDLE";return 0;}
            if(Math.Abs(tf-ts)<.15*atr){reason="WEAK_TREND";return 0;}
            int d=tf>ts&&trendClose>tf&&tf>priorTf?1:tf<ts&&trendClose<tf&&tf<priorTf?-1:0;
            if(d==0){reason="M15_TREND_NOT_ALIGNED";return 0;}
            if(d*(fast-slow)<=0||d*(c-fast)<=0||d*(c-o)<=0){reason="M5_DIRECTION_NOT_ALIGNED";return 0;}
            if(Math.Abs(c-fast)>.8*atr){reason="PRICE_OVEREXTENDED";return 0;}
            if(span>=.15*atr&&span<=1.5*atr&&body>=.45*span)
            {
                if(d*(pc-priorFast)<=0){arm="TREND_RECLAIM";reason="QUALIFIED";return d;}
                if(d>0?c>ph:c<pl){arm="TREND_BREAKOUT";reason="QUALIFIED";return d;}
            }
            // New DEMO-only hypothesis: strong aligned continuation, closes toward the trend side,
            // makes progress versus prior close; no entry just to reach a quota.
            if(expanded&&span>=.10*atr&&span<=1.5*atr&&body>=.35*span&&
                d*(c-pc)>=.05*atr&&(d>0?(c-l)/span:(h-c)/span)>=.70)
            {arm="TREND_CONTINUATION";reason="QUALIFIED";return d;}
            reason=span<.10*atr||span>1.5*atr?"CANDLE_RANGE":body<.35*span?"WEAK_CANDLE":"NO_ENTRY_PATTERN";
            return 0;
        }
        // Distinct new research arms. No claim of improved profitability.
        public static int EvaluateR14(double tf,double ts,double trendClose,double priorTf,double fast,double slow,double priorFast,
            double o,double h,double l,double c,double pc,double ph,double pl,double atr,
            double upper,double lower,double pip,bool expanded,out string arm,out string reason)
        {
            int d=Evaluate(tf,ts,trendClose,priorTf,fast,slow,priorFast,o,h,l,c,pc,ph,pl,atr,expanded,out arm,out reason);
            double span=h-l,body=Math.Abs(c-o);
            if(d!=0&&arm!="TREND_CONTINUATION")return d;
            if(d!=0&&arm=="TREND_CONTINUATION"&&span>0&&body>=.5*span&&d*(c-pc)>=.12*atr&&
                (d>0?(c-l)/span:(h-c)/span)>=.80)return d;
            arm="NO_SIGNAL";
            if(!expanded){reason="REFERENCE_ONLY";return 0;}
            if(new[]{tf,ts,trendClose,priorTf,fast,slow,priorFast,o,h,l,c,pc,ph,pl,atr,pip}.Any(x=>!FxPortfolioPolicy.Positive(x))||
                span<=0||h<Math.Max(o,c)||l>Math.Min(o,c)||ph<pl||pc>ph||pc<pl||span<.15*atr||span>1.5*atr)
            {reason="INVALID_OR_EXTREME_CANDLE";return 0;}
            d=tf>ts&&trendClose>tf&&tf>priorTf?1:tf<ts&&trendClose<tf&&tf<priorTf?-1:0;
            if(d!=0&&Math.Abs(tf-ts)>=.15*atr&&d*(fast-slow)>0&&d*(c-fast)>0&&
                d*(c-o)>=.45*span&&d*(c-pc)>=.05*atr&&Math.Abs(c-fast)<=.8*atr&&
                (d>0?l<=priorFast&&o>=priorFast-.25*atr:h>=priorFast&&o<=priorFast+.25*atr)&&
                (d>0?(c-l)/span:(h-c)/span)>=.70)
            {arm="TREND_PULLBACK_RETEST";reason="QUALIFIED";return d;}
            if(FxPortfolioPolicy.Positive(upper)&&FxPortfolioPolicy.Positive(lower)&&upper>lower&&
                Math.Abs(tf-ts)<=.35*atr&&Math.Abs(tf-priorTf)<=.12*atr&&body>=.35*span)
            {
                bool buy=l<=lower&&c>lower&&c>o&&(c-l)/span>=.70&&lower-l<=.5*atr;
                bool sell=h>=upper&&c<upper&&c<o&&(h-c)/span>=.70&&h-upper<=.5*atr;
                int rg=buy==sell?0:buy?1:-1;
                if(rg!=0&&FxPortfolioPolicy.RangeRoom(rg,c,rg>0?upper:lower,FxPortfolioPolicy.FxStop(atr,pip),pip,0))
                {arm="RANGE_REJECTION";reason="QUALIFIED";return rg;}
            }
            reason="NO_R14_QUALIFIED_PATTERN";return 0;
        }
    }
}
