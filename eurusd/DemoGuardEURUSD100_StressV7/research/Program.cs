using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using cAlgo.Robots;

record Bar(DateTime Time,double O,double H,double L,double C);
class Audit
{
    const double Pip=.0001;
    static Bar[] Load(string path)
    {
        var list=new List<Bar>();
        foreach(var line in File.ReadLines(path).Skip(1))
        {
            if(string.IsNullOrWhiteSpace(line))continue;
            var f=line.Split(',');
            double N(int i)=>double.Parse(f[i],CultureInfo.InvariantCulture);
            var b=new Bar(DateTimeOffset.Parse(f[0],CultureInfo.InvariantCulture).UtcDateTime,N(1),N(2),N(3),N(4));
            if(new[]{b.O,b.H,b.L,b.C}.Any(x=>!double.IsFinite(x)||x<=0)||b.H<Math.Max(b.O,b.C)||b.L>Math.Min(b.O,b.C))
                throw new Exception("Invalid OHLC "+b.Time);
            if(list.Count>0&&b.Time<=list.Last().Time)throw new Exception("Duplicate/unsorted data");
            list.Add(b);
        }
        if(list.Count<20000)throw new Exception("Dataset unexpectedly short");
        return list.ToArray();
    }
    static Bar[] Aggregate(Bar[] b,int m)
    {
        var span=TimeSpan.FromMinutes(m).Ticks;
        return b.GroupBy(x=>new DateTime(x.Time.Ticks/span*span,DateTimeKind.Utc))
            .Where(g=>g.Count()==m/5&&g.First().Time==g.Key&&g.Last().Time==g.Key.AddMinutes(m-5))
            .Select(g=>new Bar(g.Key,g.First().O,g.Max(x=>x.H),g.Min(x=>x.L),g.Last().C)).ToArray();
    }
    static double[] Ema(Bar[] b,int n)
    {
        var v=new double[b.Length];double a=2.0/(n+1);
        v[0]=b[0].C;for(int i=1;i<b.Length;i++)v[i]=a*b[i].C+(1-a)*v[i-1];return v;
    }
    static double[] Atr(Bar[] b)
    {
        var a=new double[b.Length];
        a[0]=b[0].H-b[0].L;
        for(int i=1;i<b.Length;i++)
        {
            double tr=Math.Max(b[i].H-b[i].L,Math.Max(Math.Abs(b[i].H-b[i-1].C),Math.Abs(b[i].L-b[i-1].C)));
            a[i]=(13*a[i-1]+tr)/14;
        }
        return a;
    }
    static ResearchBar[] Signals(Bar[] b)
    {
        var m=Aggregate(b,15);var h=Aggregate(b,60);
        var f=Ema(b,9);var s=Ema(b,20);var mf=Ema(m,20);var ms=Ema(m,50);var hf=Ema(h,20);var hs=Ema(h,50);var a=Atr(m);
        var rows=new List<ResearchBar>();int common=0,v3n=0,v4n=0;
        for(int i=1;i<b.Length;i++)
        {
            var x=b[i];var p=b[i-1];var decision=x.Time.AddMinutes(5);int v3=0,v4=0;double stop=0;
            int j=SmartRules.ClosedIndex(m.Length,n=>m[n].Time,decision,15);
            int k=SmartRules.ClosedIndex(h.Length,n=>h[n].Time,decision,60);
            // Both strategies on exactly same availability. Warmup 150 completed H1 candles.
            if(i>=100&&j>=100&&k>=150&&x.Time-p.Time==TimeSpan.FromMinutes(5)&&
               decision-m[j].Time.AddMinutes(15)<TimeSpan.FromMinutes(15)&&decision-h[k].Time.AddHours(1)<TimeSpan.FromHours(1))
            {
                common++;stop=Math.Max(5,1.5*a[j]/Pip);
                v3=TrendSignalRules.Direction(mf[j],ms[j],m[j].C,f[i],s[i],f[i-1],x.O,x.C,p.C,p.H,p.L,out _);
                if(v3!=0)
                {
                    v3n++;
                    var med=SmartRules.Median(a.Skip(j-48).Take(48).ToArray());
                    if(SmartRules.QualityAllows(v3,hf[k],hs[k],h[k].C,mf[j],ms[j],a[j],med,x.O,x.C,x.H,x.L,f[i],out _)){v4=v3;v4n++;}
                }
            }
            rows.Add(new ResearchBar(x.Time,x.O,x.H,x.L,x.C,v3,v4,stop));
        }
        Console.WriteLine($"COMMON eligible={common} V3_signals={v3n} V4_signals={v4n} H1={h.Length} M15={m.Length}");
        return rows.ToArray();
    }
    // An independent approximate OHLC demo pilot, NOT a cTrader execution test.
    // No quotes/actual spreads, news, swaps, server latency. Combined fixed costs in pips.
    // Closed peak protects capital; if both stop and target are possible, stop first.
    // Risk floor/daily cap are modeled as adverse intrabar triggers, gaps can exceed them.
    static void Pilot(ResearchBar[] b,bool v4,double costPips,string segment)
    {
        double bal=100,peak=100,dd=0,dayStart=100,entry=0,sl=0,tp=0,units=0;
        int trades=0,wins=0,losses=0,skips=0,dayEntries=0,dayLosses=0,pos=0;
        DateTime day=DateTime.MinValue,lastEntry=DateTime.MinValue,stopTime=DateTime.MinValue;
        bool paused=false,hard=false;
        double cost=costPips*Pip;
        double Equity(double price)=>bal+units*(pos*(price-entry)-cost);
        void Close(double price)
        {
            double pl=units*(pos*(price-entry)-cost);
            bal+=pl;peak=Math.Max(peak,bal);dd=Math.Max(dd,1-bal/peak);
            trades++;if(pl>0)wins++;else if(pl<0){losses++;dayLosses++;}
            pos=0;units=0;
            if(bal<=peak*.95+1e-8){hard=true;}
            if(bal<=dayStart*.98+1e-8||(v4&&dayLosses>=2)){paused=true;if(!v4)hard=true;}
        }
        for(int i=1;i<b.Length;i++)
        {
            var x=b[i];var p=b[i-1];
            if(hard){stopTime=x.Time;break;}
            if(x.Time.Date!=day){day=x.Time.Date;dayStart=bal;dayEntries=0;dayLosses=0;paused=false;}
            if(pos==0&&!paused)
            {
                int sig=v4?p.V4:p.V3;
                if(sig!=0&&x.Time-p.Time==TimeSpan.FromMinutes(5)&&p.StopPips>0&&dayEntries<(v4?4:2)&&
                    (v4||(trades<50&&(x.Time-lastEntry).TotalMinutes>=60)))
                {
                    double cap=Math.Min(bal*.015,Math.Min(bal-peak*.95,bal-dayStart*.98));
                    double marginCap=bal*.10;
                    double Risk(double n)=>n*(p.StopPips*Pip+cost);
                    double Margin(double n)=>n*x.Open/200;
                    double n=v4?SmartRules.Size(1000,10000000,1000,cap,marginCap,Risk,Margin):
                        cap>=Risk(1000)&&marginCap>=Margin(1000)?1000:0;
                    if(n>0){pos=sig;units=n;entry=x.Open;sl=entry-pos*p.StopPips*Pip;tp=entry+pos*p.StopPips*1.5*Pip;dayEntries++;lastEntry=x.Time;}
                    else skips++;
                }
            }
            if(pos==0)continue;
            double floor=Math.Max(peak*.95,dayStart*.98);
            double riskPrice=entry+pos*((floor-bal)/units+cost);
            double stop=pos>0?Math.Max(sl,riskPrice):Math.Min(sl,riskPrice);
            double exit=0;
            if(pos>0){if(x.Open<=stop)exit=x.Open;else if(x.Low<=stop)exit=stop;else if(x.High>=tp)exit=tp;}
            else{if(x.Open>=stop)exit=x.Open;else if(x.High>=stop)exit=stop;else if(x.Low<=tp)exit=tp;}
            double adverse=pos>0?Math.Max(x.Low,stop):Math.Min(x.High,stop);
            if((pos>0&&x.Open<=stop)||(pos<0&&x.Open>=stop))adverse=x.Open;
            dd=Math.Max(dd,1-Equity(adverse)/peak);
            if(exit>0){Close(exit);if(hard)stopTime=x.Time;}
        }
        double final=pos==0?bal:Equity(b.Last().Close);
        dd=Math.Max(dd,1-final/peak);
        Console.WriteLine($"PILOT segment={segment} version={(v4?"V4":"V3")} cost={costPips:F1} closed={trades} wins={wins} losses={losses} winPct={(trades>0?100.0*wins/trades:0):F2} equity={final:F2} maxDD={100*dd:F2} sizeSkips={skips} endOpen={pos!=0} hardStop={hard} stopAt={(stopTime==DateTime.MinValue?"none":stopTime.ToString("yyyy-MM-dd"))}");
    }
    static void PilotV6(ResearchBar[] b,bool v4,double costPips,string segment)
    {
        double bal=100,peak=100,dd=0,dayStart=100,entry=0,sl=0,tp=0,units=0,lastUnits=0;
        int trades=0,wins=0,losses=0,skips=0,dayEntries=0,dayLosses=0,pos=0;
        DateTime day=DateTime.MinValue,lastEntry=DateTime.MinValue,stopTime=DateTime.MinValue;
        bool paused=false,hard=false,lastLost=false;
        double cost=costPips*Pip;
        double Equity(double price)=>bal+units*(pos*(price-entry)-cost);
        void Close(double price)
        {
            double pl=units*(pos*(price-entry)-cost);
            bal+=pl;peak=Math.Max(peak,bal);dd=Math.Max(dd,1-bal/peak);
            trades++;lastUnits=units;lastLost=pl<0;if(pl>0)wins++;else if(pl<0){losses++;dayLosses++;}
            pos=0;units=0;
            if(bal<=V6RiskPolicy.EquityFloor(peak,10)+1e-8){hard=true;}
            if(bal<=dayStart-V6RiskPolicy.DailyLimit(dayStart,2)+1e-8||dayLosses>=2)paused=true;
        }
        for(int i=1;i<b.Length;i++)
        {
            var x=b[i];var p=b[i-1];
            if(hard){stopTime=x.Time;break;}
            if(x.Time.Date!=day){day=x.Time.Date;dayStart=bal;dayEntries=0;dayLosses=0;paused=false;}
            if(pos!=0&&V6RiskPolicy.SessionClosed(x.Time)) Close(x.Open);
            if(pos==0&&!paused&&!V6RiskPolicy.SessionClosed(x.Time))
            {
                int sig=v4?p.V4:p.V3;
                if(sig!=0&&x.Time-p.Time==TimeSpan.FromMinutes(5)&&p.StopPips>0&&dayEntries<4&&trades<50&&(x.Time-lastEntry).TotalMinutes>=30)
                {
                    double cap=V6RiskPolicy.Budget(bal,2,bal,V6RiskPolicy.EquityFloor(peak,10),V6RiskPolicy.DailyLimit(dayStart,2),bal-dayStart);
                    double marginCap=bal*.15;
                    double Risk(double n)=>n*(p.StopPips*Pip+cost);
                    double Margin(double n)=>n*x.Open/200;
                    double n=SmartRules.Size(1000,V6RiskPolicy.VolumeCap(10000000,lastLost,lastUnits),1000,cap,marginCap,Risk,Margin);
                    if(n>0){pos=sig;units=n;entry=x.Open;sl=entry-pos*p.StopPips*Pip;tp=entry+pos*p.StopPips*1.5*Pip;dayEntries++;lastEntry=x.Time;}
                    else skips++;
                }
            }
            if(pos==0)continue;
            double floor=Math.Max(V6RiskPolicy.EquityFloor(peak,10),dayStart-V6RiskPolicy.DailyLimit(dayStart,2));
            double riskPrice=entry+pos*((floor-bal)/units+cost);
            double stop=pos>0?Math.Max(sl,riskPrice):Math.Min(sl,riskPrice);
            double exit=0;
            if(pos>0){if(x.Open<=stop)exit=x.Open;else if(x.Low<=stop)exit=stop;else if(x.High>=tp)exit=tp;}
            else{if(x.Open>=stop)exit=x.Open;else if(x.High>=stop)exit=stop;else if(x.Low<=tp)exit=tp;}
            double adverse=pos>0?Math.Max(x.Low,stop):Math.Min(x.High,stop);
            if((pos>0&&x.Open<=stop)||(pos<0&&x.Open>=stop))adverse=x.Open;
            dd=Math.Max(dd,1-Equity(adverse)/peak);
            if(exit>0){Close(exit);if(hard)stopTime=x.Time;}
        }
        double final=pos==0?bal:Equity(b.Last().Close);
        dd=Math.Max(dd,1-final/peak);
        Console.WriteLine($"PILOT_V6 segment={segment} mode={(v4?"H1":"M5M15")} cost={costPips:F1} closed={trades} wins={wins} losses={losses} winPct={(trades>0?100.0*wins/trades:0):F2} equity={final:F2} maxDD={100*dd:F2} sizeSkips={skips} endOpen={pos!=0} hardStop={hard} stopAt={(stopTime==DateTime.MinValue?"none":stopTime.ToString("yyyy-MM-dd"))}");
    }
    static void PilotV7(ResearchBar[] b,bool v4,double costPips,string segment)
    {
        double bal=100,peak=100,dd=0,dayStart=100,entry=0,sl=0,tp=0,units=0,lastUnits=0;
        int trades=0,wins=0,losses=0,skips=0,dayEntries=0,dayLosses=0,pos=0,maxDaily=0;
        double maxUnits=0;
        DateTime day=DateTime.MinValue,lastEntry=DateTime.MinValue,stopTime=DateTime.MinValue;
        bool paused=false,hard=false,lastLost=false;
        double cost=costPips*Pip;
        double Equity(double price)=>bal+units*(pos*(price-entry)-cost);
        void Close(double price)
        {
            double pl=units*(pos*(price-entry)-cost);
            bal+=pl;peak=Math.Max(peak,bal);dd=Math.Max(dd,1-bal/peak);
            trades++;lastUnits=units;lastLost=pl<0;if(pl>0)wins++;else if(pl<0){losses++;dayLosses++;}
            pos=0;units=0;
            if(bal<=V7RiskPolicy.EquityFloor(peak,25)+1e-8){hard=true;}
            if(bal<=dayStart-V7RiskPolicy.DailyLimit(dayStart,10)+1e-8||dayLosses>=4)paused=true;
        }
        for(int i=1;i<b.Length;i++)
        {
            var x=b[i];var p=b[i-1];
            if(hard){stopTime=x.Time;break;}
            if(x.Time.Date!=day){day=x.Time.Date;dayStart=bal;dayEntries=0;dayLosses=0;paused=false;}
            if(pos!=0&&V7RiskPolicy.SessionClosed(x.Time)) Close(x.Open);
            if(pos==0&&!paused&&!hard&&!V7RiskPolicy.SessionClosed(x.Time))
            {
                int sig=v4?p.V4:p.V3;
                if(sig!=0&&x.Time-p.Time==TimeSpan.FromMinutes(5)&&p.StopPips>0&&dayEntries<20&&trades<200&&(x.Time-lastEntry).TotalMinutes>=5)
                {
                    double cap=V7RiskPolicy.Budget(bal,5,bal,V7RiskPolicy.EquityFloor(peak,25),V7RiskPolicy.DailyLimit(dayStart,10),bal-dayStart);
                    double marginCap=bal*.30;
                    double Risk(double n)=>n*(p.StopPips*Pip+cost);
                    double Margin(double n)=>n*x.Open/200;
                    double n=SmartRules.Size(1000,V7RiskPolicy.VolumeCap(10000000,lastLost,lastUnits),1000,cap,marginCap,Risk,Margin);
                    if(n>0){pos=sig;units=n;entry=x.Open;sl=entry-pos*p.StopPips*Pip;tp=entry+pos*p.StopPips*1.5*Pip;dayEntries++;maxDaily=Math.Max(maxDaily,dayEntries);maxUnits=Math.Max(maxUnits,n);lastEntry=x.Time;}
                    else skips++;
                }
            }
            if(pos==0)continue;
            double floor=Math.Max(V7RiskPolicy.EquityFloor(peak,25),dayStart-V7RiskPolicy.DailyLimit(dayStart,10));
            double riskPrice=entry+pos*((floor-bal)/units+cost);
            double stop=pos>0?Math.Max(sl,riskPrice):Math.Min(sl,riskPrice);
            double exit=0;
            if(pos>0){if(x.Open<=stop)exit=x.Open;else if(x.Low<=stop)exit=stop;else if(x.High>=tp)exit=tp;}
            else{if(x.Open>=stop)exit=x.Open;else if(x.High>=stop)exit=stop;else if(x.Low<=tp)exit=tp;}
            double adverse=pos>0?Math.Max(x.Low,stop):Math.Min(x.High,stop);
            if((pos>0&&x.Open<=stop)||(pos<0&&x.Open>=stop))adverse=x.Open;
            dd=Math.Max(dd,1-Equity(adverse)/peak);
            if(exit>0){Close(exit);if(hard)stopTime=x.Time;}
        }
        double final=pos==0?bal:Equity(b.Last().Close);
        dd=Math.Max(dd,1-final/peak);
        Console.WriteLine($"PILOT_V7 segment={segment} mode={(v4?"H1":"M5M15")} cost={costPips:F1} closed={trades} wins={wins} losses={losses} winPct={(trades>0?100.0*wins/trades:0):F2} equity={final:F2} maxDD={100*dd:F2} sizeSkips={skips} maxDaily={maxDaily} maxUnits={maxUnits:F0} endOpen={pos!=0} hardStop={hard} stopAt={(stopTime==DateTime.MinValue?"none":stopTime.ToString("yyyy-MM-dd"))}");
    }
    static void Segment(ResearchBar[] data,DateTime from,DateTime to,string label)
    {
        var b=data.Where(x=>x.Time>=from&&x.Time<to).ToArray();
        if(b.Length<1000)throw new Exception("Segment too small "+label);
        Console.WriteLine($"SEGMENT {label} {b.First().Time:yyyy-MM-dd} to {b.Last().Time:yyyy-MM-dd} bars={b.Length}");
        foreach(bool v4 in new[]{false,true})
        {
            var r=SmartRules.Replay(b,Pip,v4);
            int w=r.Count(x=>x>0),l=r.Count(x=>x<0);
            Console.WriteLine($"SIGNALS segment={label} version={(v4?"V4":"V3")} closed={r.Length} wins={w} losses={l} winPct={(r.Length>0?100.0*w/r.Length:0):F2} netR={r.Sum():F2} meanR={(r.Length>0?r.Average():0):F4}");
            Pilot(b,v4,2,label);Pilot(b,v4,4,label);PilotV6(b,v4,2,label);PilotV6(b,v4,4,label);PilotV7(b,v4,2,label);PilotV7(b,v4,4,label);
        }
    }
    static void Main(string[] args)
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        var b=Load(args[0]);
        Console.WriteLine($"DATA rows={b.Length} from={b.First().Time:O} through={b.Last().Time:O}");
        var data=Signals(b);
        // Dates specified before running, do not optimize parameters to this sample.
        Segment(data,new DateTime(2026,4,10),new DateTime(2026,7,1),"A");
        Segment(data,new DateTime(2026,7,1),new DateTime(2026,9,26),"B");
    }
}