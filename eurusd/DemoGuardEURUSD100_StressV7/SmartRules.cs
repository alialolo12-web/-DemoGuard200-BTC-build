using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace cAlgo.Robots
{
    public sealed class ResearchBar
    {
        public readonly DateTime Time;
        public readonly double Open, High, Low, Close, StopPips;
        public readonly int V3, V4;
        public ResearchBar(DateTime time,double open,double high,double low,double close,int v3,int v4,double stop)
        { Time=time; Open=open; High=high; Low=low; Close=close; V3=v3; V4=v4; StopPips=stop; }
    }
    public static class SmartRules
    {
        private static bool Finite(double x) => !double.IsNaN(x) && !double.IsInfinity(x);
        public static bool ParseBlackout(string start,string end,out DateTime from,out DateTime to)
        {
            from=DateTime.MinValue; to=DateTime.MinValue;
            if(string.IsNullOrWhiteSpace(start)&&string.IsNullOrWhiteSpace(end)) return true;
            return DateTime.TryParseExact(start,"yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out from)
                && DateTime.TryParseExact(end,"yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out to) && to>from;
        }
        public static int ClosedIndex(int count,Func<int,DateTime> open,DateTime decision,int minutes)
        {
            int lo=0,hi=count-1,result=-1;
            while(lo<=hi)
            {
                int m=lo+(hi-lo)/2;
                if(open(m).AddMinutes(minutes)<=decision){result=m;lo=m+1;}else hi=m-1;
            }
            return result;
        }
        public static double Median(double[] values)
        {
            if(values.Length==0||values.Any(x=>!Finite(x)||x<=0))return double.NaN;
            var copy=(double[])values.Clone(); Array.Sort(copy);
            int n=copy.Length; return n%2==1?copy[n/2]:(copy[n/2-1]+copy[n/2])/2;
        }
        public static bool QualityAllows(int direction,double hf,double hs,double hc,double tf,double ts,
            double atr,double median,double open,double close,double high,double low,double fast,out string reason)
        {
            reason="invalid quality data";
            if(direction!=1&&direction!=-1)return false;
            if(new[]{hf,hs,hc,tf,ts,atr,median,open,close,high,low,fast}.Any(x=>!Finite(x)||x<=0))return false;
            if(high<Math.Max(open,close)||low>Math.Min(open,close)||high<=low)return false;
            if(direction*(hf-hs)<=0||direction*(hc-hf)<=0){reason="H1 trend disagreement";return false;}
            if(direction*(tf-ts)<0.20*atr){reason="weak M15 trend";return false;}
            if(atr<0.60*median||atr>1.80*median){reason="abnormal M15 volatility";return false;}
            double range=high-low;
            if(range>1.10*atr){reason="M5 candle shock";return false;}
            if(direction*(close-open)<0.45*range){reason="weak M5 candle body";return false;}
            if(direction*(close-fast)<0||Math.Abs(close-fast)>0.75*atr){reason="M5 price overextended";return false;}
            reason="quality checks passed (not a win probability)";return true;
        }
        // Assumes broker risk and required margin nondecreasing with volume. Final caller rechecks actual normalized volume.
        public static double Size(double min,double max,double step,double budget,double marginCap,Func<double,double> risk,Func<double,double> margin)
        {
            if(new[]{min,max,step,budget,marginCap}.Any(x=>!Finite(x)||x<=0)||max<min)return 0;
            bool Fits(double v)
            {
                double r=risk(v),m=margin(v);
                return Finite(r)&&Finite(m)&&r>0&&m>0&&r<=budget&&m<=marginCap;
            }
            if(!Fits(min))return 0;
            double count=Math.Floor((max-min)/step);
            if(!Finite(count)||count<0||count>1000000000)return 0;
            long lo=0,hi=(long)count,best=0;
            while(lo<=hi)
            {
                long mid=lo+(hi-lo)/2;double v=min+mid*step;
                if(Fits(v)){best=mid;lo=mid+1;}else hi=mid-1;
            }
            double result=min+best*step;
            return result<=max&&Fits(result)?result:0;
        }
        public static double[] Replay(ResearchBar[] bars,double pip,bool quality)
        {
            var result=new List<double>();
            if(!Finite(pip)||pip<=0)return result.ToArray();
            int pos=0;double entry=0,stop=0,target=0,denom=0;int signal=0;double cost=2*pip;
            for(int i=1;i<bars.Length;i++)
            {
                var b=bars[i];var prior=bars[i-1];
                if(new[]{b.Open,b.High,b.Low,b.Close}.Any(x=>!Finite(x)||x<=0)||b.High<Math.Max(b.Open,b.Close)||b.Low>Math.Min(b.Open,b.Close))break;
                if(pos==0)
                {
                    signal=quality?prior.V4:prior.V3;
                    if((signal!=1&&signal!=-1)||b.Time-prior.Time!=TimeSpan.FromMinutes(5)||!Finite(prior.StopPips)||prior.StopPips<=0)continue;
                    entry=b.Open;stop=entry-signal*prior.StopPips*pip;target=entry+signal*prior.StopPips*pip*1.5;
                    denom=prior.StopPips*pip+cost;pos=signal;
                }
                double exit=0;
                // Adverse gap uses actual bar open, favorable gap capped at target; stop first if both touched.
                if(pos==1)
                {
                    if(b.Open<=stop)exit=b.Open;else if(b.Low<=stop)exit=stop;else if(b.High>=target)exit=target;
                }
                else
                {
                    if(b.Open>=stop)exit=b.Open;else if(b.High>=stop)exit=stop;else if(b.Low<=target)exit=target;
                }
                if(exit>0){result.Add((pos*(exit-entry)-cost)/denom);pos=0;}
            }
            // Any final open trade is excluded; never assume a winning exit.
            return result.ToArray();
        }
        public static string ProfileName(int p) => p==0?"1.5%":p==1?"5%":p==2?"10%":"escalating 10-40%";
        public static double Fraction(double capital,int p)
        {
            if(p==0)return .015;if(p==1)return .05;if(p==2)return .10;
            return capital<250?.10:capital<400?.20:capital<600?.25:capital<1000?1.0/3:.40;
        }
        public static (double End,double Drawdown,int Trades) Stress(double[] outcomes,int profile)
        {
            double balance=100,peak=100,dd=0;int n=0;
            foreach(double r in outcomes)
            {
                if(!Finite(r)||balance<=0)break;
                balance=Math.Max(0,balance*(1+Fraction(balance,profile)*r));
                peak=Math.Max(peak,balance);dd=Math.Max(dd,1-balance/peak);n++;
            }
            return (balance,dd,n);
        }
    }
}
