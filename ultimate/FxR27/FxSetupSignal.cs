using System;
using System.Linq;
namespace cAlgo.Robots
{
    public static class FxSetupSignal
    {
        public static readonly string[] Arms={"trend_impulse","trend_dip","range_rejection","exhaustion_reversal","trend_reclaim","break_followthrough"};
        public static bool Match(string arm,double[] z)
        {
            if(z==null||z.Length!=13||z.Any(x=>!FxPortfolioPolicy.Finite(x)))return false;
            double r1=z[0],r6=z[1],r12=z[2],ma=z[3],mc=z[4],mt=z[5],ht=z[7],body=z[8],span=z[9],loc=z[10];
            if(span<.12||span>1.65||body<.04||loc<.12)return false;
            switch(arm)
            {
                case "trend_impulse":return ht>=.3&&mt>=.15&&ma>=.08&&r6>=.2&&body>=.2&&body<=1.0&&loc>=.28;
                case "trend_dip":return ht>=.3&&mt>=.08&&r6<=-.20&&r12>=-.9&&r1>=.12&&loc>=.22;
                case "range_rejection":return Math.Abs(ht)<=.55&&Math.Abs(mt)<=.25&&r6<=-.35&&r12<=-.4&&r1>=.10&&loc>=.28;
                case "exhaustion_reversal":return r12<=-1.4&&r6<=-.7&&r1>=.18&&loc>=.32&&body>=.12;
                case "trend_reclaim":return ht>=.25&&mt>=.10&&mc>=0&&ma<=.02&&r1>=.15&&loc>=.25;
                case "break_followthrough":return ht>=.15&&mt>=.08&&ma>=.08&&r12>=.5&&r6>=.4&&r1>=.2&&body>=.2&&loc>=.32;
                default:return false;
            }
        }
        public static int Direction(string arm,double[] buy,double[] sell)
        {
            if(buy==null||sell==null||buy.Length!=13||sell.Length!=13||
                buy.Any(x=>!FxPortfolioPolicy.Finite(x))||sell.Any(x=>!FxPortfolioPolicy.Finite(x)))return 0;
            bool b=Match(arm,buy),s=Match(arm,sell);
            return b==s?0:b?1:-1;
        }
        public static bool Window(string window,DateTime utc)
            =>utc.Kind!=DateTimeKind.Local&&(window=="all"||window=="asia"&&utc.Hour<8||window=="europe_us"&&utc.Hour>=7&&utc.Hour<19);
        public static bool TargetAllows(double net,double risk)
            =>FxPortfolioPolicy.Positive(risk)&&FxPortfolioPolicy.Finite(net)&&net>=1&&net>=.5*risk;
        // Smallest broker-tick-aligned target satisfying the existing net reward floors.
        // Do not increase lot size or tighten SL simply to manufacture a trade.
        // Expanded TP is a new DEMO hypothesis, not a guarantee of reaching it.
        public static bool TryAdaptiveTarget(double stop,double tickPips,double baseR,double risk,double rawStopRisk,
            Func<double,double> grossAtPips,out double target,out double net)
        {
            target=0;net=double.NaN;
            if(!FxPortfolioPolicy.Positive(stop)||!FxPortfolioPolicy.Positive(tickPips)||tickPips>1||
                !FxPortfolioPolicy.Positive(baseR)||baseR>2.5||!FxPortfolioPolicy.Positive(risk)||
                !FxPortfolioPolicy.Positive(rawStopRisk)||risk<rawStopRisk||grossAtPips==null)return false;
            double first=Math.Ceiling(stop*baseR/tickPips-1e-9),last=Math.Floor(stop*2.5/tickPips+1e-9);
            if(first>last)return false;
            // Use a bounded monotone search, then check the actual rounded estimate.
            double best=last*tickPips;
            net=FxPortfolioPolicy.NetTarget(grossAtPips(best),risk,rawStopRisk);
            if(!TargetAllows(net,risk))return false;
            double lo=first,hi=last;
            for(int i=0;i<40&&lo<hi;i++)
            {
                double mid=Math.Floor(lo+(hi-lo)/2);
                double trial=FxPortfolioPolicy.NetTarget(grossAtPips(mid*tickPips),risk,rawStopRisk);
                if(TargetAllows(trial,risk))hi=mid;else lo=mid+1;
            }
            target=hi*tickPips;net=FxPortfolioPolicy.NetTarget(grossAtPips(target),risk,rawStopRisk);
            return target>=stop*baseR-1e-8&&target<=stop*2.5+1e-8&&TargetAllows(net,risk);
        }
        public static bool PaperCostAllows(double net,double risk)
            =>FxPortfolioPolicy.Positive(risk)&&FxPortfolioPolicy.Finite(net)&&net>=.5*risk;
        public static bool OrderAuthorized(bool live,bool executionTest,bool enabled,bool experiment,bool qualified)
            =>!live&&executionTest&&enabled&&(qualified||experiment);
        public static bool Cooldown(DateTime now,DateTime lastClose)
            =>lastClose==DateTime.MinValue||now>=lastClose.AddMinutes(15);
    }
    public sealed class FxSetupPlan
    {
        public readonly string Arm,Window,Evidence;
        public readonly double RR;
        public readonly bool Qualified;
        public FxSetupPlan(string arm,double rr,string window,bool qualified,string evidence)
        {Arm=arm;RR=rr;Window=window;Qualified=qualified;Evidence=evidence;}
    }
}
