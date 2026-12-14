using System.Globalization;
using cAlgo.Robots;
static class Program
{
    static int n;
    static void T(bool ok,string name){if(!ok)throw new Exception(name);n++;}
    static DateTime D(int i)=>new DateTime(2026,12,7,8,0,0,DateTimeKind.Utc).AddMinutes(15*(i-32));
    static RecoveryBar[] Synthetic(bool buy)
    {
        var x=new RecoveryBar[33];
        for(int i=0;i<33;i++)
        {
            double o=1.1+.0001*i,c=o+.00005;
            if(i==32){o=1.1032;c=1.10340;}
            var b=new RecoveryBar(D(i),o,Math.Max(o,c)+.00008,Math.Min(o,c)-.00008,c);
            x[i]=buy?b:new RecoveryBar(b.Time,2.2-b.O,2.2-b.L,2.2-b.H,2.2-b.C);
        }
        return x;
    }
    static void SelfTest()
    {
        var b=Synthetic(true);var s=Synthetic(false);
        T(RecoverySignal.Evaluate(b,.0001,out var atr,out var pat,out var why)==1,"synthetic buy "+pat+" "+why);
        T(RecoverySignal.Evaluate(s,.0001,out _,out _,out _)==-1,"synthetic sell");
        T(RecoverySignal.Stop(atr,.0001)>=12&&RecoverySignal.Stop(atr,.0001)<=25,"bounded stop");
        T(RecoverySignal.Stop(.004,.0001)==0,"wide stop blocked");
        T(RecoverySignal.Evaluate(null,.0001,out _,out _,out _)==0,"missing data");
        b[31]=new RecoveryBar(b[31].Time.AddMinutes(-1),b[31].O,b[31].H,b[31].L,b[31].C);
        T(RecoverySignal.Evaluate(b,.0001,out _,out _,out _)==0,"recent gap");
        T(RecoverySignal.DirectionRoom(1,0)&&!RecoverySignal.DirectionRoom(1,1)&&!RecoverySignal.DirectionRoom(0,0),"one USD direction");
        T(RecoverySignal.DayAllows(5,1)&&!RecoverySignal.DayAllows(6,1)&&!RecoverySignal.DayAllows(2,2),"day limits");
        T(FxPortfolioPolicy.MaxOpen==2&&FxPortfolioPolicy.MaxDaily==6&&FxPortfolioPolicy.MaxWeekly==30,"caps");
        T(FxPortfolioPolicy.DailyLossLimit(true)==.03&&FxPortfolioPolicy.RiskLimit(true)==.03,"risk limits");
        T(FxPortfolioPolicy.EntryAllocation(10,1.0,0,188.95,true)<=.015*188.95,"single risk cap");
        T(FxPortfolioPolicy.Floor(200)==180,"original floor");
        T(!FxSetupSignal.OrderAuthorized(true,true,true,true,false),"never live");
        T(!FxSetupSignal.OrderAuthorized(false,true,false,true,false),"explicit opt-in");
        T(FxSetupSignal.OrderAuthorized(false,true,true,true,false),"demo experiment authorized");
        T(FxPortfolioPolicy.CreateR19Calendar().Valid,"retained calendar");
        foreach(var p in FxPortfolioPolicy.Pairs)T(FxSetupBank.Plan(p)!=null&&!FxSetupBank.Plan(p).Qualified,"no fake qualification "+p);
        Console.WriteLine("R27_CHECKS "+n+" passed");
    }
    static DateTime Parse(string s)=>long.TryParse(s,NumberStyles.Integer,CultureInfo.InvariantCulture,out long z)?DateTimeOffset.FromUnixTimeMilliseconds(z).UtcDateTime:DateTimeOffset.Parse(s,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal).UtcDateTime;
    static double Num(string s)=>double.Parse(s,CultureInfo.InvariantCulture);
    static void Export(string folder,string output)
    {
        using var w=new StreamWriter(output);w.WriteLine("utc,pair,direction,stop,pattern");
        foreach(var pair in FxPortfolioPolicy.Pairs)
        {
            string path=Path.Combine(folder,pair.ToLowerInvariant()+"-bid.csv");
            using var rd=new StreamReader(path);
            var header=(rd.ReadLine()??throw new Exception("missing header")).Trim().TrimStart('\uFEFF').Split(',');
            int Col(params string[] names){for(int k=0;k<header.Length;k++)if(names.Contains(header[k].Trim(),StringComparer.OrdinalIgnoreCase))return k;throw new Exception("missing column");}
            int ti=Col("timestamp","time","datetime","date"),oi=Col("open"),hi=Col("high"),li=Col("low"),ci=Col("close");
            var history=new Queue<RecoveryBar>();int count=0,signals=0;DateTime last=DateTime.MinValue;string line;
            while((line=rd.ReadLine())!=null)
            {
                if(string.IsNullOrWhiteSpace(line))continue;
                var z=line.Split(',');var t=Parse(z[ti]);var b=new RecoveryBar(t,Num(z[oi]),Num(z[hi]),Num(z[li]),Num(z[ci]));
                if(!b.Valid||t<=last||t.Minute%15!=0||t.Second!=0)throw new Exception("bad bar "+pair);
                // Only at an actual successor open, using the previous closed 33 bars.
                if(history.Count==RecoverySignal.Length&&t==last.AddMinutes(15))
                {
                    int d=RecoverySignal.Evaluate(history.ToArray(),FxPortfolioPolicy.PipFor(pair),out var atr,out var pattern,out _);
                    if(d!=0){signals++;w.WriteLine(FormattableString.Invariant($"{t:O},{pair},{d},{RecoverySignal.Stop(atr,FxPortfolioPolicy.PipFor(pair)):R},{pattern}"));}
                }
                history.Enqueue(b);if(history.Count>RecoverySignal.Length)history.Dequeue();last=t;count++;
            }
            if(count<22000)throw new Exception("short history "+pair);
            Console.WriteLine("R27_SIGNAL_COUNT "+pair+" bars="+count+" signals="+signals);
        }
    }
    static void Main(string[] args){SelfTest();if(args.Length==3&&args[0]=="export")Export(args[1],args[2]);}
}
