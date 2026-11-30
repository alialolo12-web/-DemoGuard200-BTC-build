using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using cAlgo.Robots;

record Bar(DateTime Time,double O,double H,double L,double C);
class Research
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
    record Candidate(string Name,int MaxBars);
    record Signal(int Side,double Stop,double Target);
    record Frame(Bar B,Signal[] Signals);
    record Deal(double R,double Cash,DateTime Exit);
    static readonly Candidate[] Candidates = {
        new("V4-control",0),new("Trend-pullback",36),new("Range-rejection",24),new("Trend-breakout",36)
    };
    static double[] Rsi(Bar[] b,int n)
    {
        var v=new double[b.Length];double up=0,down=0;v[0]=50;
        for(int i=1;i<b.Length;i++){
            double ch=b[i].C-b[i-1].C;
            up=(up*(n-1)+Math.Max(0,ch))/n;down=(down*(n-1)+Math.Max(0,-ch))/n;
            v[i]=down==0?(up==0?50:100):100-100/(1+up/down);
        }
        return v;
    }
    static Frame[] Build(Bar[] b)
    {
        var m=Aggregate(b,15);var h=Aggregate(b,60);
        var f=Ema(b,9);var s=Ema(b,20);var mf=Ema(m,20);var ms=Ema(m,50);var hf=Ema(h,20);var hs=Ema(h,50);var a=Atr(m);var r=Rsi(b,14);
        var result=new Frame[b.Length];int eligible=0;
        for(int i=0;i<b.Length;i++)
        {
            var x=b[i];var sig=new Signal[Candidates.Length];Array.Fill(sig,new Signal(0,0,0));result[i]=new Frame(x,sig);
            if(i<100)continue;
            var p=b[i-1];var d=x.Time.AddMinutes(5);
            int j=SmartRules.ClosedIndex(m.Length,n=>m[n].Time,d,15);
            int k=SmartRules.ClosedIndex(h.Length,n=>h[n].Time,d,60);
            if(j<100||k<150||x.Time-p.Time!=TimeSpan.FromMinutes(5)||
                d-m[j].Time.AddMinutes(15)>=TimeSpan.FromMinutes(15)||d-h[k].Time.AddHours(1)>=TimeSpan.FromHours(1))continue;
            if(!Enumerable.Range(i-24,24).All(n=>b[n+1].Time-b[n].Time==TimeSpan.FromMinutes(5)))continue;
            eligible++;
            double atr=a[j],median=SmartRules.Median(a.Skip(j-48).Take(48).ToArray());
            if(!double.IsFinite(atr)||atr<=0||!double.IsFinite(median)||median<=0)continue;
            double stop=Math.Max(5,1.5*atr/Pip);
            int v3=TrendSignalRules.Direction(mf[j],ms[j],m[j].C,f[i],s[i],f[i-1],x.O,x.C,p.C,p.H,p.L,out _);
            if(v3!=0&&SmartRules.QualityAllows(v3,hf[k],hs[k],h[k].C,mf[j],ms[j],atr,median,x.O,x.C,x.H,x.L,f[i],out _))
                sig[0]=new Signal(v3,stop,1.5*stop);
            // All new candidates share abnormal volatility, shock and stale-data rejection.
            if(atr<.65*median||atr>1.65*median||x.H-x.L>1.0*atr||x.H<=x.L)continue;
            double body=x.C-x.O,range=x.H-x.L;
            int trend=hf[k]>hs[k]&&h[k].C>hf[k]&&mf[j]-ms[j]>=.25*atr?1:
                      hf[k]<hs[k]&&h[k].C<hf[k]&&ms[j]-mf[j]>=.25*atr?-1:0;
            double hi=b.Skip(i-24).Take(24).Max(z=>z.H),lo=b.Skip(i-24).Take(24).Min(z=>z.L);
            // Pullback must actually approach EMA20 and then reclaim EMA9 on the closed candle.
            if(trend!=0&&trend*(f[i]-s[i])>0&&trend*body>=.45*range&&trend*(x.C-f[i])>0&&
               Math.Abs(x.C-f[i])<=.7*atr&&trend*(p.C-f[i-1])<=0&&
               (trend>0?p.L<=s[i-1]+.15*atr&&r[i-1]<48:p.H>=s[i-1]-.15*atr&&r[i-1]>52))
                sig[1]=new Signal(trend,stop,1.5*stop);
            // Range reversal only when higher-timeframe trend is weak, with a failed range break and RSI reversal.
            if(Math.Abs(hf[k]-hs[k])<=.75*atr&&Math.Abs(mf[j]-ms[j])<=.35*atr&&hi-lo>=1.6*atr)
            {
                int side=x.L<lo&&x.C>lo&&body>0&&r[i-1]<38&&r[i]>r[i-1]&&x.C-x.L>=.65*range?1:
                         x.H>hi&&x.C<hi&&body<0&&r[i-1]>62&&r[i]<r[i-1]&&x.H-x.C>=.65*range?-1:0;
                if(side!=0){
                    double st=Math.Max(5,Math.Max(atr,side>0?x.C-x.L+.15*atr:x.H-x.C+.15*atr)/Pip);
                    sig[2]=new Signal(side,st,1.5*st);
                }
            }
            // Breakout of a previous 24-bar range; no entry on an oversized candle.
            if(trend!=0&&trend*body>=.60*range&&trend*(x.C-f[i])>0&&Math.Abs(x.C-f[i])<=.85*atr&&
                (trend>0?x.C>hi&&x.C-hi<=.35*atr:x.C<lo&&lo-x.C<=.35*atr))
                sig[3]=new Signal(trend,stop,1.5*stop);
        }
        Console.WriteLine($"ELIGIBLE common={eligible} total={b.Length}");
        return result;
    }

    record Stats(int N,int Wins,double PF,double MeanR,double NetR,double End,double DD,int Skips,int Open,int Days);
    // One position, next-bar open, adverse gap at open, stop-first ambiguity, no forced trades.
    // In pilot mode: size at 1.5%, 1000-unit increments, estimated 1:200 margin, 10% margin cap,
    // 2% daily budget and 5% peak closed balance floor, four entries/day and two losing closes/day.
    // Costs are fixed round-trip assumptions; no tick-level quotes, news or actual broker fills.
    static Stats Run(Frame[] all,int c,double costPips,bool pilot)
    {
        double bal=100,peak=100,dd=0,dayStart=100,entry=0,sl=0,tp=0,units=0,denom=0;
        double cost=costPips*Pip;
        int side=0,held=0,entries=0,losing=0,skips=0;
        bool paused=false,hard=false;
        var day=DateTime.MinValue;var deals=new List<Deal>();
        double Mark(double price)=>bal+units*(side*(price-entry)-cost);
        void Exit(double price,DateTime time)
        {
            double pl=units*(side*(price-entry)-cost),rr=(side*(price-entry)-cost)/denom;
            deals.Add(new Deal(rr,pl,time));bal+=pl;
            peak=Math.Max(peak,bal);dd=Math.Max(dd,1-bal/peak);
            if(pl<0)losing++;
            side=0;units=0;
            if(pilot){
                if(bal<=peak*.95+1e-8)hard=true;
                if(bal<=dayStart*.98+1e-8||losing>=2)paused=true;
            }
        }
        for(int i=1;i<all.Length;i++)
        {
            var x=all[i].B;var p=all[i-1];var sg=p.Signals[c];
            if(hard)break;
            if(day!=x.Time.Date){day=x.Time.Date;dayStart=bal;entries=0;losing=0;paused=false;}
            if(side==0&&!paused&&(!pilot||entries<4)&&sg.Side!=0&&x.Time-p.B.Time==TimeSpan.FromMinutes(5))
            {
                double riskP=sg.Stop*Pip+cost;
                double budget=pilot?Math.Min(bal*.015,Math.Min(bal-peak*.95,bal-dayStart*.98)):1;
                double volume=pilot?SmartRules.Size(1000,10000000,1000,budget,bal*.10,v=>v*riskP,v=>v*x.O/200):1/riskP;
                if(volume>0){
                    side=sg.Side;units=volume;entry=x.O;sl=entry-side*sg.Stop*Pip;tp=entry+side*sg.Target*Pip;
                    denom=riskP;held=0;entries++;
                }else skips++;
            }
            if(side==0)continue;
            held++;
            double stop=sl;
            if(pilot){
                double floor=Math.Max(peak*.95,dayStart*.98);
                double riskPrice=entry+side*((floor-bal)/units+cost);
                stop=side>0?Math.Max(stop,riskPrice):Math.Min(stop,riskPrice);
            }
            double exit=0;
            if(side>0){if(x.O<=stop)exit=x.O;else if(x.L<=stop)exit=stop;else if(x.H>=tp)exit=tp;}
            else{if(x.O>=stop)exit=x.O;else if(x.H>=stop)exit=stop;else if(x.L<=tp)exit=tp;}
            if(exit==0&&Candidates[c].MaxBars>0&&held>=Candidates[c].MaxBars)exit=x.C;
            double adverse=side>0?Math.Max(x.L,stop):Math.Min(x.H,stop);
            if((side>0&&x.O<=stop)||(side<0&&x.O>=stop))adverse=x.O;
            dd=Math.Max(dd,1-Mark(adverse)/peak);
            if(exit>0)Exit(exit,x.Time);
        }
        int open=side!=0?1:0;
        // Mark final exposure to market including costs; do not count it as a completed strategy trade.
        double end=open==1?Mark(all.Last().B.C):bal;
        dd=Math.Max(dd,1-end/peak);
        double pos=deals.Where(z=>z.R>0).Sum(z=>z.R),neg=-deals.Where(z=>z.R<0).Sum(z=>z.R);
        return new Stats(deals.Count,deals.Count(z=>z.R>0),neg>0?pos/neg:pos>0?double.PositiveInfinity:0,
            deals.Count>0?deals.Average(z=>z.R):0,deals.Sum(z=>z.R),end,dd,skips,open,
            deals.Select(z=>z.Exit.Date).Distinct().Count());
    }
    static void Print(string part,int c,double cost,bool pilot,Stats s)
    {
        double p=s.N>0?(double)s.Wins/s.N:0,z=1.96;
        double lower=s.N>0?(p+z*z/(2*s.N)-z*Math.Sqrt(p*(1-p)/s.N+z*z/(4.0*s.N*s.N)))/(1+z*z/s.N):0;
        Console.WriteLine($"RESULT {part} {Candidates[c].Name} {(pilot?"pilot":"signal")} cost={cost:F0} n={s.N} wins={s.Wins} win={p:P2} WilsonLow={lower:P2} PF={s.PF:F3} meanR={s.MeanR:F4} netR={s.NetR:F2} end={s.End:F2} DD={s.DD:P2} sizeSkips={s.Skips} open={s.Open} days={s.Days}");
    }
    static void Main(string[] args)
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        var b=Load(args[0]);Console.WriteLine($"DATA {b.Length} {b.First().Time:O} {b.Last().Time:O}");
        var f=Build(b);
        Frame[] Slice(DateTime a,DateTime z)=>f.Where(x=>x.B.Time>=a&&x.B.Time<z).ToArray();
        var dev=Slice(new DateTime(2026,4,10),new DateTime(2026,7,1));
        var check=Slice(new DateTime(2026,7,1),new DateTime(2026,9,26));
        // Precommitted eligibility: >=50 completed signal trades, positive expectancy and PF>=1.15 at 2 pips,
        // positive expectancy at 4 pips; pick by stressed expectancy on development ONLY.
        // No candidate is authorized by this exploratory study, even if it passes.
        int chosen=-1;double best=double.NegativeInfinity;
        for(int c=0;c<Candidates.Length;c++){
            var a=Run(dev,c,2,false);var z=Run(dev,c,4,false);
            Print("DEV",c,2,false,a);Print("DEV",c,4,false,z);
            if(c>0&&a.N>=50&&z.N>=50&&a.MeanR>0&&a.PF>=1.15&&z.MeanR>0&&z.MeanR>best){chosen=c;best=z.MeanR;}
        }
        Console.WriteLine("LOCKED selection="+(chosen<0?"NONE":Candidates[chosen].Name));
        for(int c=0;c<Candidates.Length;c++){
            foreach(double cost in new[]{2.0,4.0}){
                Print("CHECK",c,cost,false,Run(check,c,cost,false));
                Print("CHECK",c,cost,true,Run(check,c,cost,true));
            }
        }
        if(chosen>=0){
            var a=Run(check,chosen,2,false);var z=Run(check,chosen,4,false);
            bool passed=a.N>=50&&z.N>=50&&a.MeanR>0&&a.PF>=1.15&&z.MeanR>0;
            Console.WriteLine("CHECK_GATE="+(passed?"EXPLORATORY_PASS_NEW_DATA_REQUIRED":"FAIL"));
        }else Console.WriteLine("CHECK_GATE=NO_CANDIDATE");
        Console.WriteLine("No order code. Same previously inspected public sample; not independent broker validation. No performance promise.");
    }
}