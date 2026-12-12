using System.Globalization;
using System.Text.Json;
using R26;
static class Program
{
    static int n;
    static void T(bool x,string name){if(!x)throw new Exception(name);n++;}
    static DateTime D(int min=0,int sec=0)=>new DateTime(2026,12,7,8,0,0,DateTimeKind.Utc).AddMinutes(min).AddSeconds(sec);
    static Quote Q(string p,DateTime t,double mid=1.1)=>new Quote(p,t,mid-.000025,mid+.000025);
    static void SelfTest()
    {
        var tape=new Tape();Bucket[] last=null;
        for(int b=0;b<3;b++)
        {
            for(int j=0;j<60;j++)
            {
                var q=Q("EURUSD",D(5*b,5*j),1.1+.00001*(60*b+j));
                T(tape.Push(q)==null,"no premature bucket");
            }
        }
        last=tape.Push(Q("EURUSD",D(15),1.1018));
        T(last!=null&&last.Length==3,"three completed buckets");
        T(last[0].Count==60&&last[2].Last==D(14,55),"no future quotes");
        T(Signal.Direction("tick_continuation",last,.0001)==1,"up continuation");
        T(tape.Push(Q("EURUSD",D(40)))==null,"gap resets");
        T(Signal.Dollar("EURUSD",1)==Signal.Dollar("GBPUSD",1)&&Signal.Dollar("EURUSD",1)!=Signal.Dollar("USDJPY",1),"signed USD");
        T(!Signal.Session(D().AddHours(12)),"closed session");
        var q0=Q("EURUSD",D());var q1=Q("GBPUSD",D());
        var latest=new Dictionary<string,Quote>{{q0.Pair,q0},{q1.Pair,q1}};
        var b0=new Book("tick_continuation","raw",188.95,200,true);
        b0.OnQuote(q0,latest);T(b0.TryEntry(q0,1,12,latest),"first virtual order");
        T(!b0.TryEntry(q1,1,12,latest),"same exposure blocked");
        T(!b0.TryEntry(q0,-1,12,latest),"same pair blocked");
        var p=b0.Open[q0.Pair];var take=Q("EURUSD",D(1),p.TP+.0002);latest[q0.Pair]=take;b0.OnQuote(take,latest);
        T(b0.Closed==1&&b0.Wins==1&&b0.Open.Count==0&&b0.Balance>188.95,"virtual target");
        var b1=new Book("tick_continuation","stress",188.95,200,true);
        latest[q0.Pair]=q0;b1.OnQuote(q0,latest);T(b1.TryEntry(q0,1,12,latest),"stress entry");
        var p1=b1.Open[q0.Pair];var stop=Q("EURUSD",D(1),p1.SL-.0004);latest[q0.Pair]=stop;b1.OnQuote(stop,latest);
        T(b1.Closed==1&&b1.Losses==1&&b1.Balance<188.95,"gap loss");
        var floor=new Book("tick_continuation","raw",180,200,true);floor.OnQuote(q0,latest);
        T(floor.Hard&&!floor.TryEntry(q0,1,12,latest),"retained floor");
        var e=new Engine(new[]{"EURUSD"},188.95,200,true);e.Observe(q0);e.Observe(Q("EURUSD",D(-1)));T(e.OutOfOrder==1,"out of order");
        T(e.Books.All(x=>x.Entries==0),"no forced entry");
        Console.WriteLine("R26_TESTS "+n+" passed");
    }
    static DateTime Parse(string s)
        =>long.TryParse(s,NumberStyles.Integer,CultureInfo.InvariantCulture,out long t)?DateTimeOffset.FromUnixTimeMilliseconds(t).UtcDateTime:DateTimeOffset.Parse(s,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal).UtcDateTime;
    static IEnumerable<Quote> Load(string path,string pair)
    {
        using var rd=new StreamReader(path);
        string[] header=(rd.ReadLine()??throw new Exception("missing header")).Trim().TrimStart('\uFEFF').Split(',');
        int Col(params string[] names){for(int i=0;i<header.Length;i++)if(names.Contains(header[i].Trim(),StringComparer.OrdinalIgnoreCase))return i;throw new Exception("missing "+string.Join("/",names)+" in "+string.Join(",",header));}
        int ti=Col("timestamp","time","datetime","date"),bi=Col("bidPrice","bid"),ai=Col("askPrice","ask");
        DateTime last=DateTime.MinValue;
        string line;long count=0;
        while((line=rd.ReadLine())!=null)
        {
            if(string.IsNullOrWhiteSpace(line))continue;
            var z=line.Split(',');var t=Parse(z[ti]);var q=new Quote(pair,t,double.Parse(z[bi],CultureInfo.InvariantCulture),double.Parse(z[ai],CultureInfo.InvariantCulture));
            if(!q.Valid||t<last)throw new Exception("bad quote "+path+" "+line);
            last=t;count++;yield return q;
        }
        if(count<10000)throw new Exception("inadequate tick sample "+path);
    }
    static void Replay(string path,string phase)
    {
        var pairs=new[]{"EURUSD","GBPUSD","USDJPY"};
        var streams=pairs.Select(p=>Load(Path.Combine(path,p.ToLowerInvariant()+".csv"),p).GetEnumerator()).ToArray();
        var queue=new PriorityQueue<(Quote q,int stream),(long time,int stream)>();
        for(int i=0;i<streams.Length;i++)if(streams[i].MoveNext())queue.Enqueue((streams[i].Current,i),(streams[i].Current.Time.Ticks,i));
        var engine=new Engine(pairs,188.95,200,true);DateTime first=DateTime.MinValue;
        while(queue.TryDequeue(out var x,out _))
        {
            if(first==DateTime.MinValue)first=x.q.Time;
            engine.Observe(x.q);
            if(streams[x.stream].MoveNext()){var q=streams[x.stream].Current;queue.Enqueue((q,x.stream),(q.Time.Ticks,x.stream));}
        }
        foreach(var s in streams)s.Dispose();
        if(engine.Now-first<TimeSpan.FromDays(2)||engine.Invalid!=0||engine.OutOfOrder!=0)throw new Exception("coverage/order invalid");
        Console.WriteLine("R26_REPLAY "+phase+" "+JsonSerializer.Serialize(engine.Report()));
        File.WriteAllText("r26-"+phase+".json",JsonSerializer.Serialize(new{phase,first,last=engine.Now,report=engine.Report()},new JsonSerializerOptions{WriteIndented=true}));
    }
    static void Main(string[] args)
    {
        SelfTest();if(args.Length==3&&args[0]=="replay")Replay(args[1],args[2]);
    }
}
