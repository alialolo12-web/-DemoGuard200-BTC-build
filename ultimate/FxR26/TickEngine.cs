using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
namespace R26
{
    public readonly record struct Quote(string Pair,DateTime Time,double Bid,double Ask)
    {
        public double Pip=>Pair=="USDJPY"?.01:.0001;
        public double Mid=>(Bid+Ask)/2;
        public bool Valid=>Engine.Pairs.Contains(Pair)&&Time.Kind!=DateTimeKind.Local&&double.IsFinite(Bid)&&double.IsFinite(Ask)&&Bid>0&&Ask>=Bid;
    }
    public sealed class Bucket
    {
        public DateTime Start,First,Last;
        public int Count,Up,Down;
        public double Open,Close,High,Low,Variation,SpreadSum,MaxSpread,MaxGap;
        public Bucket(Quote q)
        {Start=q.Time.Date.AddMinutes(5*Math.Floor(q.Time.TimeOfDay.TotalMinutes/5));First=Last=q.Time;Open=Close=High=Low=q.Mid;Count=1;SpreadSum=MaxSpread=(q.Ask-q.Bid)/q.Pip;}
        public void Add(Quote q)
        {
            double move=(q.Mid-Close)/q.Pip;
            if(move>1e-7)Up++;else if(move< -1e-7)Down++;
            Variation+=Math.Abs(move);Close=q.Mid;High=Math.Max(High,Close);Low=Math.Min(Low,Close);
            double spread=(q.Ask-q.Bid)/q.Pip;SpreadSum+=spread;MaxSpread=Math.Max(MaxSpread,spread);
            MaxGap=Math.Max(MaxGap,(q.Time-Last).TotalSeconds);Last=q.Time;Count++;
        }
        public bool Usable=>Count>=40&&Up+Down>=15&&Variation>0&&MaxGap<=30&&(First-Start).TotalSeconds<=15&&(Start.AddMinutes(5)-Last).TotalSeconds<=30&&SpreadSum/Count<=1.3&&MaxSpread<=3;
        public double Efficiency(double pip)=>(Close-Open)/pip/Math.Max(Variation,1e-12);
        public double Imbalance=>(double)(Up-Down)/Math.Max(1,Up+Down);
    }
    public sealed class Tape
    {
        private Bucket current;private readonly Queue<Bucket> recent=new Queue<Bucket>();
        public long Ticks,Rejected,Decisions;
        public Bucket[] Push(Quote q)
        {
            if(!q.Valid){Rejected++;current=null;recent.Clear();return null;}
            Ticks++;
            if(current!=null&&q.Time<current.Last){Rejected++;current=null;recent.Clear();return null;}
            var start=q.Time.Date.AddMinutes(5*Math.Floor(q.Time.TimeOfDay.TotalMinutes/5));
            if(current==null){current=new Bucket(q);return null;}
            if(start==current.Start){current.Add(q);return null;}
            bool contiguous=start==current.Start.AddMinutes(5);
            if(!contiguous||!current.Usable)recent.Clear();else
            {recent.Enqueue(current);while(recent.Count>3)recent.Dequeue();}
            current=new Bucket(q);
            if(recent.Count!=3||(q.Time-start).TotalSeconds>15)return null;
            Decisions++;return recent.ToArray();
        }
    }
    public static class Signal
    {
        public static readonly string[] Arms={"tick_continuation","tick_reversal","tick_compression"};
        // Quote-change asymmetry is a proxy, not order-flow or exchange-wide volume.
        public static int Direction(string arm,Bucket[] bars,double pip)
        {
            if(bars==null||bars.Length!=3||bars.Any(x=>!x.Usable)||!double.IsFinite(pip)||pip<=0)return 0;
            var a=bars[0];var b=bars[1];var c=bars[2];
            if(b.Start!=a.Start.AddMinutes(5)||c.Start!=b.Start.AddMinutes(5))return 0;
            double first=(b.Close-a.Open)/pip,last=(c.Close-c.Open)/pip;
            double e=c.Efficiency(pip),imb=c.Imbalance;
            bool B(int d)
            {
                if(arm=="tick_continuation")return d*first>=2&&d*last>=1&&d*e>=.20&&d*imb>=.12&&Math.Abs(last)<=10;
                if(arm=="tick_reversal")return d*first<=-4&&d*last>=1.5&&d*e>=.18&&d*imb>=.10&&d*(c.Close-b.Close)/pip>=1;
                if(arm=="tick_compression")
                {
                    double range=(Math.Max(a.High,b.High)-Math.Min(a.Low,b.Low))/pip;
                    double beyond=d>0?(c.Close-Math.Max(a.High,b.High))/pip:(Math.Min(a.Low,b.Low)-c.Close)/pip;
                    return range>=1&&range<=5&&beyond>=.5&&beyond<=4&&d*e>=.22&&d*imb>=.12&&d*last>=1;
                }
                return false;
            }
            bool buy=B(1),sell=B(-1);return buy==sell?0:buy?1:-1;
        }
        public static double StopPips(Bucket[] bars,double pip)
            =>Math.Max(12,2*bars.Average(x=>(x.High-x.Low)/pip));
        public static bool Session(DateTime utc)=>utc.Kind!=DateTimeKind.Local&&utc.DayOfWeek!=DayOfWeek.Saturday&&utc.DayOfWeek!=DayOfWeek.Sunday&&utc.Hour>=7&&utc.Hour<17&&!(utc.DayOfWeek==DayOfWeek.Friday&&utc.Hour>=16);
        public static int Dollar(string pair,int d)=>pair.StartsWith("USD",StringComparison.Ordinal)?d:-d;
    }
    public sealed class VirtualPosition
    {
        public string Pair;public int Direction;public double Entry,SL,TP,Reserve,Margin,Pip;
        public DateTime Opened;public const int Units=1000;
    }
    public sealed class Book
    {
        public readonly string Arm,Profile;
        public readonly double Seed,InitialPeak;
        public readonly Dictionary<string,VirtualPosition> Open=new();
        private readonly Dictionary<string,DateTime> lastClose=new();
        public long Signals,Entries,Closed,Wins,Losses,Zero;
        public double Balance,Peak,MaxDD,GrossWin,GrossLoss;
        public bool Hard,DayPaused;
        private DateTime day=DateTime.MinValue;private double dayStart;
        public readonly Dictionary<string,long> Blocks=new();
        public Action<string> Log;
        private double Slip=>Profile=="stress"?.75:.25;
        private double Fee=>Profile=="stress"?1.20:.60;
        private double Markup=>Profile=="stress"?.75:0;
        private double Carry=>Profile=="stress"?1.5:.6;
        private readonly bool historical;
        public Book(string arm,string profile,double seed,double peak,bool historical,Action<string> log=null)
        {
            if(!Signal.Arms.Contains(arm)||!(profile=="raw"||profile=="stress")||!double.IsFinite(seed)||!double.IsFinite(peak)||seed<=0||peak<seed)throw new ArgumentException("invalid book");
            Arm=arm;Profile=profile;Seed=Balance=seed;InitialPeak=Peak=peak;this.historical=historical;Log=log;
            MaxDD=(peak-seed)/peak;Hard=seed<=.90*peak;
        }
        static string F(double x)=>x.ToString("0.0000",CultureInfo.InvariantCulture);
        void Block(string reason){Blocks.TryGetValue(reason,out var n);Blocks[reason]=n+1;}
        double ExitPrice(VirtualPosition p,Quote q)=>p.Direction>0?q.Bid-Markup*q.Pip/2:q.Ask+Markup*q.Pip/2;
        static double USD(string pair,double units,double priceDelta,double price)=>pair.StartsWith("USD",StringComparison.Ordinal)?units*priceDelta/price:units*priceDelta;
        double Pnl(VirtualPosition p,double exit,DateTime time)
        {
            double px=exit-p.Direction*Slip*p.Pip;
            double days=Math.Max(0,(time.Date-p.Opened.Date).Days);
            return USD(p.Pair,VirtualPosition.Units,p.Direction*(px-p.Entry)-(Fee+Carry*days)*p.Pip,px);
        }
        public double Equity(IReadOnlyDictionary<string,Quote> quotes,DateTime now)
            =>Balance+Open.Values.Sum(p=>Pnl(p,ExitPrice(p,quotes[p.Pair]),now));
        private void Guard(double eq)
        {MaxDD=Math.Max(MaxDD,(Peak-eq)/Peak);if(eq<=.90*Peak)Hard=true;if(eq<=.97*dayStart)DayPaused=true;}
        private void Close(VirtualPosition p,double exit,DateTime time,string why)
        {
            double net=Pnl(p,exit,time);Open.Remove(p.Pair);lastClose[p.Pair]=time;
            Balance+=net;Peak=Math.Max(Peak,Balance);Closed++;
            if(net>0){Wins++;GrossWin+=net;}else if(net<0){Losses++;GrossLoss-=net;}else Zero++;
            Log?.Invoke($"R26_PAPER_CLOSE arm={Arm} cost={Profile} pair={p.Pair} utc={time:O} reason={why} netUSD={F(net)} balance={F(Balance)}; virtual only");
        }
        public void OnQuote(Quote q,IReadOnlyDictionary<string,Quote> quotes)
        {
            if(day!=q.Time.Date){day=q.Time.Date;dayStart=Balance;DayPaused=false;}
            // Evaluate the equity floor even between signal decisions.
            Guard(Equity(quotes,q.Time));
            if(Open.TryGetValue(q.Pair,out var p))
            {
                double px=ExitPrice(p,q);
                if(p.Direction*(px-p.SL)<=0)Close(p,px,q.Time,"STOP_OR_GAP");
                else if(p.Direction*(px-p.TP)>=0)Close(p,p.TP,q.Time,"TARGET");
                else if(Hard)Close(p,px,q.Time,"VIRTUAL_ACCOUNT_EMERGENCY");
            }
            Guard(Equity(quotes,q.Time));
        }
        public bool TryEntry(Quote q,int d,double stop,IReadOnlyDictionary<string,Quote> quotes)
        {
            if(d!=1&&d!=-1)return false;
            Signals++;
            if(Hard||DayPaused){Block("ACCOUNT_PAUSE");return false;}
            if(!Signal.Session(q.Time)){Block("SESSION");return false;}
            if(Open.Count>=2||Open.ContainsKey(q.Pair)||Open.Values.Any(p=>Signal.Dollar(p.Pair,p.Direction)==Signal.Dollar(q.Pair,d))){Block("USD_CONCENTRATION");return false;}
            if(lastClose.TryGetValue(q.Pair,out var last)&&q.Time<last.AddMinutes(30)){Block("COOLDOWN");return false;}
            if(Open.Keys.Any(k=>!quotes.ContainsKey(k)||q.Time-quotes[k].Time>TimeSpan.FromSeconds(30))){Block("STALE_OTHER_POSITION_QUOTE");return false;}
            if(!double.IsFinite(stop)||stop<12||stop>25){Block("STOP_RANGE");return false;}
            double spread=(q.Ask-q.Bid)/q.Pip+Markup;
            if(spread>Math.Min(1.8,.12*stop)){Block("SPREAD");return false;}
            double entry=(d>0?q.Ask:q.Bid)+d*(Slip+Markup/2)*q.Pip;
            double eq=Equity(quotes,q.Time),capital=Math.Min(Balance,eq),reserved=Open.Values.Sum(x=>x.Reserve);
            double room=Math.Min(.02*capital,Math.Min(.03*capital-reserved,Math.Min(eq-.90*Peak-reserved,eq-.97*dayStart-reserved)));
            double reserve=USD(q.Pair,VirtualPosition.Units,(stop+spread+2*Slip+Fee+Carry)*q.Pip,Math.Max(1e-8,entry-stop*q.Pip));
            double target=USD(q.Pair,VirtualPosition.Units,(1.5*stop-Slip-Fee-Carry)*q.Pip,entry+stop*q.Pip);
            double margin=VirtualPosition.Units*(q.Pair.StartsWith("USD",StringComparison.Ordinal)?1:entry)/200;
            if(reserve>room||target<1||target<.5*reserve||Open.Values.Sum(x=>x.Margin)+margin>.20*eq){Block("MIN_LOT_COST_RISK_MARGIN");return false;}
            var p=new VirtualPosition{Pair=q.Pair,Direction=d,Entry=entry,SL=entry-d*stop*q.Pip,TP=entry+d*1.5*stop*q.Pip,Reserve=reserve,Margin=margin,Pip=q.Pip,Opened=q.Time};
            Open[q.Pair]=p;Entries++;
            Log?.Invoke($"R26_PAPER_OPEN arm={Arm} cost={Profile} pair={q.Pair} direction={d} utc={q.Time:O} stopPips={F(stop)} reserveUSD={F(reserve)}; virtual only");
            return true;
        }
        public object Summary(IReadOnlyDictionary<string,Quote> quotes,DateTime now)
        {
            double eq=Equity(quotes,now);
            return new{arm=Arm,profile=Profile,signals=Signals,entries=Entries,closed=Closed,wins=Wins,losses=Losses,zero=Zero,
                winPct=Closed>0?100.0*Wins/Closed:(double?)null,pf=GrossLoss>0?GrossWin/GrossLoss:(double?)null,netUSD=eq-Seed,
                balance=Balance,equity=eq,maxDDPct=100*MaxDD,hard=Hard,open=Open.Count,blocks=Blocks,
                avgWinLoss=Wins>0&&Losses>0?(GrossWin/Wins)/(GrossLoss/Losses):(double?)null};
        }
    }
    public sealed class Engine
    {
        public static readonly string[] Pairs={"EURUSD","GBPUSD","AUDUSD","NZDUSD","USDJPY","USDCAD","USDCHF"};
        public readonly Dictionary<string,Tape> Tapes=new();
        public readonly Dictionary<string,Quote> Latest=new();
        public readonly Book[] Books;
        public DateTime Now=DateTime.MinValue;
        public long Invalid,OutOfOrder;
        public Engine(IEnumerable<string> pairs,double seed,double peak,bool historical,Action<string> log=null)
        {
            foreach(string p in pairs){if(!Pairs.Contains(p)||Tapes.ContainsKey(p))throw new ArgumentException("pair");Tapes[p]=new Tape();}
            if(Tapes.Count==0)throw new ArgumentException("no pairs");
            Books=(from a in Signal.Arms from c in new[]{"raw","stress"} select new Book(a,c,seed,peak,historical,log)).ToArray();
        }
        public void Observe(Quote q)
        {
            if(!q.Valid||!Tapes.TryGetValue(q.Pair,out var tape)){Invalid++;return;}
            if(q.Time<Now){OutOfOrder++;return;}
            Now=q.Time;Latest[q.Pair]=q;
            foreach(var book in Books)book.OnQuote(q,Latest);
            var bars=tape.Push(q);if(bars==null)return;
            double stop=Signal.StopPips(bars,q.Pip);
            foreach(var book in Books)
            {
                int d=Signal.Direction(book.Arm,bars,q.Pip);
                if(d!=0)book.TryEntry(q,d,stop,Latest);
            }
        }
        public object Report()=>new{utc=Now,invalid=Invalid,outOfOrder=OutOfOrder,
            pairs=Tapes.Select(x=>new{pair=x.Key,ticks=x.Value.Ticks,rejected=x.Value.Rejected,decisions=x.Value.Decisions}).ToArray(),
            books=Books.Select(x=>x.Summary(Latest,Now)).ToArray()};
    }
}
