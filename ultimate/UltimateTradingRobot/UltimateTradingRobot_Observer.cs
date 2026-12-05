using System;
using System.Collections.Generic;
using System.Linq;
using cAlgo.API;
using cAlgo.API.Indicators;

namespace cAlgo.Robots
{
    // Intentionally has NO broker order execution functions. Demo market observation only.
    [Robot(TimeZone=TimeZones.UTC,AccessRights=AccessRights.None)]
    public class UltimateTradingRobot_Observer : Robot
    {
        private Bars _m15,_h1;
        private ExponentialMovingAverage _f,_s,_tf,_ts;
        private AverageTrueRange _atr;
        private readonly List<ShadowTrack> _tracks = new List<ShadowTrack>();
        private readonly Queue<int> _counts = new Queue<int>();
        private readonly List<double> _spreads = new List<double>();
        private DateTime _bucket=DateTime.MinValue,_lastQuote=DateTime.MinValue;
        private bool _full,_overflow,_ready;
        private int _ticks,_finished;
        private double _minSpread=double.PositiveInfinity,_maxSpread;
        [Parameter("Report interval (closed M5 bars)",DefaultValue=12,MinValue=1,MaxValue=48)]
        public int ReportInterval {get;set;}
        protected override void OnStart()
        {
            if(Account.IsLive||Account.Asset.Name!="USD"||SymbolName!="EURUSD"||TimeFrame!=cAlgo.API.TimeFrame.Minute5)
            {Print("BLOCKED: EURUSD M5 USD DEMO ONLY.");Stop();return;}
            if(Symbol.PipSize<=0||ReportInterval<1||ReportInterval>48){Print("BLOCKED: invalid contract/parameter.");Stop();return;}
            _m15=MarketData.GetBars(cAlgo.API.TimeFrame.Minute15,SymbolName);_h1=MarketData.GetBars(cAlgo.API.TimeFrame.Hour,SymbolName);
            _f=Indicators.ExponentialMovingAverage(Bars.ClosePrices,9);_s=Indicators.ExponentialMovingAverage(Bars.ClosePrices,20);
            _tf=Indicators.ExponentialMovingAverage(_m15.ClosePrices,20);_ts=Indicators.ExponentialMovingAverage(_m15.ClosePrices,50);
            _atr=Indicators.AverageTrueRange(_m15,14,MovingAverageType.WilderSmoothing);
            foreach(bool stress in new[]{false,true})
            {
                int delay=stress?1000:250;double slip=stress?.75:.25,fee=stress?1.20:.60;
                string tag=stress?"STRESS":"BASE";
                Action<string> log=x=>Print(x);
                _tracks.Add(new ShadowTrack("CONTROL/"+tag,false,false,delay,slip,fee,Symbol.PipSize,log));
                _tracks.Add(new ShadowTrack("ACTIVITY/"+tag,true,false,delay,slip,fee,Symbol.PipSize,log));
                _tracks.Add(new ShadowTrack("TRAIL/"+tag,true,true,delay,slip,fee,Symbol.PipSize,log));
            }
            _ready=true;
            Print("ULTIMATE OBSERVER 1.0 | DEMO OBSERVATION ONLY | no real or demo orders | six independent virtual tracks; no credential or network access.");
            Print("Actual received broker quotes; server time approximates quote timestamp. SL/TP fills, fees and delay are simulated, NOT actual execution. 1% illustrative virtual risk, not account P/L.");
            Print("New instance resets all counters/virtual trades; save Journal before stopping. First partial M5 ignored; activity waits for 24 complete observed bars. No autonomous promotion or news feed.");
            Print("CONTRACT pip={0} minUnits={1} step={2} pipValue={3} actual demo balance={4:F2}",Symbol.PipSize,Symbol.VolumeInUnitsMin,Symbol.VolumeInUnitsStep,Symbol.PipValue,Account.Balance);
        }
        private static DateTime Bucket(DateTime t) => new DateTime(t.Ticks-t.Ticks%TimeSpan.FromMinutes(5).Ticks,t.Kind);
        private static int ClosedIndex(Bars bars,DateTime decision,int minutes)
        {
            int lo=0,hi=bars.Count-1,r=-1;
            while(lo<=hi){int m=lo+(hi-lo)/2;if(bars.OpenTimes[m].AddMinutes(minutes)<=decision){r=m;lo=m+1;}else hi=m-1;}
            return r;
        }
        private static double Median(IEnumerable<double> values)
        {var x=values.OrderBy(v=>v).ToArray();if(x.Length==0)return double.NaN;return x.Length%2==1?x[x.Length/2]:(x[x.Length/2-1]+x[x.Length/2])/2;}
        private void FinishBucket(DateTime next,Quote q)
        {
            if(next-_bucket!=TimeSpan.FromMinutes(5)||!_full||_overflow||_ticks==0)
            {_counts.Clear();return;}
            _finished++;
            double med=Median(_spreads);
            bool activity=_counts.Count==24&&_ticks>=Median(_counts.Select(x=>(double)x))&&med<=.8&&next.Hour>=7&&next.Hour<16;
            _counts.Enqueue(_ticks);if(_counts.Count>24)_counts.Dequeue();
            if(_finished%ReportInterval==0||next.Date!=_bucket.Date)
            {
                Print("QUOTE_REPORT utc={0:yyyy-MM-dd HH:mm} completeBarTicks={1} medianSpread={2:F3} min={3:F3} max={4:F3} activity={5} warmupBars={6}",next,_ticks,med,_minSpread,_maxSpread,activity,_counts.Count);
                foreach(var tr in _tracks)Print(tr.Report());
            }
            if(!ShadowTrack.EntrySession(next)||(q.Time-next).TotalSeconds>30)return;
            int i=ClosedIndex(Bars,next,5),j=ClosedIndex(_m15,next,15),h=ClosedIndex(_h1,next,60);
            if(i<100||j<100||h<150||Bars.OpenTimes[i]!=_bucket||Bars.OpenTimes[i]-Bars.OpenTimes[i-1]!=TimeSpan.FromMinutes(5)||
                next-_m15.OpenTimes[j].AddMinutes(15)>=TimeSpan.FromMinutes(15)||next-_h1.OpenTimes[h].AddHours(1)>=TimeSpan.FromHours(1))return;
            double atr=_atr.Result[j]/Symbol.PipSize;if(!double.IsFinite(atr)||atr<=0)return;
            string why;
            int d=TrendSignalRules.Direction(_tf.Result[j],_ts.Result[j],_m15.ClosePrices[j],_f.Result[i],_s.Result[i],_f.Result[i-1],
                Bars.OpenPrices[i],Bars.ClosePrices[i],Bars.ClosePrices[i-1],Bars.HighPrices[i-1],Bars.LowPrices[i-1],out why);
            if(d==0)return;
            double stop=Math.Max(5,1.5*atr);
            Print("SIGNAL utc={0:HH:mm} side={1} activity={2} ticks={3} medianSpread={4:F3} stop={5:F2} reason={6}",next,d,activity,_ticks,med,stop,why);
            foreach(var tr in _tracks)if(!tr.Activity||activity)tr.Submit(next,d,stop);
        }
        protected override void OnTick()
        {
            if(!_ready)return;
            if(Account.IsLive){Stop();return;}
            Quote q=new Quote(Server.Time,Symbol.Bid,Symbol.Ask);
            if(!q.Valid||q.Time<_lastQuote)return;
            _lastQuote=q.Time;
            foreach(var tr in _tracks)tr.Tick(q);
            DateTime now=Bucket(q.Time);
            if(now!=_bucket)
            {
                bool had=_bucket!=DateTime.MinValue;
                if(had)FinishBucket(now,q);
                _bucket=now;_full=had&&(q.Time-now).TotalSeconds<=30;_overflow=false;_ticks=0;_spreads.Clear();_minSpread=double.PositiveInfinity;_maxSpread=0;
            }
            double spread=(q.Ask-q.Bid)/Symbol.PipSize;
            if(_ticks<int.MaxValue)_ticks++;
            if(_spreads.Count<50000)_spreads.Add(spread);else _overflow=true;
            _minSpread=Math.Min(_minSpread,spread);_maxSpread=Math.Max(_maxSpread,spread);
        }
        protected override void OnStop()
        {
            foreach(var tr in _tracks)Print(tr.Report());
            Print("OBSERVER_STOPPED: all state was virtual and instance-local. No positions were opened. Save Journal; restart begins new observation.");
        }
    }
}
