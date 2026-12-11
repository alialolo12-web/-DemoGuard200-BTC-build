using System;
using System.Linq;
namespace cAlgo.Robots
{
    // Frozen R19 feature schema. All statistics use completed bid bars.
    public static class FxLearnedSignal
    {
        public const double GrossTargetR=1.5, ScoreFloor=.50, NetRewardRisk=.65;
        public static int UsdDirection(string pair,int d)
            =>!FxPortfolioPolicy.IsFx(pair)||(d!=1&&d!=-1)?0:FxPortfolioPolicy.UsdBase(pair)?d:-d;
        public static bool DirectionRoom(int direction,int sameDirection)=>direction!=0&&sameDirection>=0&&sameDirection<2;
        public static double[] Features(int d,double atr,double o,double h,double l,double c,double p1,double p6,double p12,
            double m5fast,double m5slow,double m15c,double m15fast,double m15slow,double h1c,double h1fast,double h1slow,double hour)
        {
            if((d!=1&&d!=-1)||!FxPortfolioPolicy.Positive(atr)||h<=l||h<Math.Max(o,c)||l>Math.Min(o,c)||
                new[]{o,h,l,c,p1,p6,p12,m5fast,m5slow,m15c,m15fast,m15slow,h1c,h1fast,h1slow}.Any(x=>!FxPortfolioPolicy.Positive(x))||
                !FxPortfolioPolicy.Finite(hour)||hour<0||hour>=24)return null;
            var a=new[]{d*(c-p1)/atr,d*(c-p6)/atr,d*(c-p12)/atr,d*(m5fast-m5slow)/atr,
                d*(m15c-m15slow)/atr,d*(m15fast-m15slow)/atr,d*(h1c-h1slow)/atr,d*(h1fast-h1slow)/atr,
                d*(c-o)/atr,(h-l)/atr,d*(c-(h+l)/2)/(h-l),Math.Sin(2*Math.PI*hour/24),Math.Cos(2*Math.PI*hour/24)};
            return a.Select(x=>Math.Max(-5,Math.Min(5,x))).ToArray();
        }
        public static double Probability(double[] x,double[] weights)
        {
            if(x==null||weights==null||x.Length!=13||weights.Length!=14||x.Any(v=>!FxPortfolioPolicy.Finite(v))||weights.Any(v=>!FxPortfolioPolicy.Finite(v)))return double.NaN;
            double z=weights[0];for(int i=0;i<x.Length;i++)z+=x[i]*weights[i+1];
            return 1/(1+Math.Exp(-Math.Max(-40,Math.Min(40,z))));
        }
        public static int Select(double buy,double sell)
            =>!FxPortfolioPolicy.Finite(buy)||!FxPortfolioPolicy.Finite(sell)||Math.Max(buy,sell)<ScoreFloor||Math.Abs(buy-sell)<.03?0:buy>sell?1:-1;
        public static bool TargetAllows(double score,double net,double risk)
            =>FxPortfolioPolicy.Finite(score)&&score>=ScoreFloor&&score<=1&&FxPortfolioPolicy.Finite(net)&&FxPortfolioPolicy.Positive(risk)&&
                net>=1&&net>=NetRewardRisk*risk&&score*net-(1-score)*risk>=.05*risk;
    }
}
