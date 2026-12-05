using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace cAlgo.Robots
{
    public readonly struct Quote
    {
        public readonly DateTime Time;
        public readonly double Bid, Ask;
        public Quote(DateTime time,double bid,double ask) { Time=time; Bid=bid; Ask=ask; }
        public bool Valid => double.IsFinite(Bid)&&double.IsFinite(Ask)&&Bid>0&&Ask>=Bid;
    }
    public sealed class ShadowTrack
    {
        public readonly string Name;
        public readonly bool Activity, Trail;
        private readonly int _delay;
        private readonly double _slip,_fee,_pip;
        private readonly Action<string> _log;
        private readonly Queue<double> _recent = new Queue<double>();
        private readonly Queue<(DateTime time,double fav)> _trailQueue = new Queue<(DateTime,double)>();
        private DateTime _due,_decision,_exitDue,_lastExit=DateTime.MinValue,_entered;
        private int _direction;
        private double _stop,_entry,_floor,_favorable;
        private bool _pending,_open,_exitPending;
        private string _exitReason;
        private double _winsPips,_lossPips,_sumR,_balance=100,_peak=100,_dd;
        private int _closed,_wins,_signals,_skips;
        public bool Busy => _pending||_open;
        public int Closed => _closed;
        public double NetPips => _winsPips-_lossPips;
        public ShadowTrack(string name,bool activity,bool trail,int delay,double slip,double fee,double pip,Action<string> log)
        {
            Name=name; Activity=activity; Trail=trail; _delay=delay; _slip=slip; _fee=fee; _pip=pip; _log=log;
            if(delay<=0||pip<=0||slip<0||fee<0)throw new ArgumentException("invalid assumptions");
        }
        private void Log(string format,params object[] args) => _log(Name+" "+string.Format(CultureInfo.InvariantCulture,format,args));
        public static bool EntrySession(DateTime t) => t.DayOfWeek!=DayOfWeek.Saturday&&t.DayOfWeek!=DayOfWeek.Sunday&&t.Hour>=7&&t.Hour<19;
        public static bool ExitSession(DateTime t,DateTime entered) => t.Date!=entered.Date||t.Hour>=20||t.DayOfWeek==DayOfWeek.Saturday||t.DayOfWeek==DayOfWeek.Sunday;
        public bool Submit(DateTime decision,int direction,double stop)
        {
            if(Busy||decision<=_lastExit||!EntrySession(decision)||(direction!=1&&direction!=-1)||!double.IsFinite(stop)||stop<=0)return false;
            _signals++;_decision=decision;_due=decision.AddMilliseconds(_delay);_direction=direction;_stop=stop;_pending=true;return true;
        }
        private double Signed(Quote q) => _direction*((_direction==1?q.Bid:q.Ask)-_entry)/_pip;
        public static double TrailFloor(double stop,double favorable,double old,double slip,double fee)
        {
            if(favorable>=.8*stop)old=Math.Max(old,slip+fee);
            if(favorable>=1.2*stop)old=Math.Max(old,favorable-.8*stop);
            return old;
        }
        public void Tick(Quote q)
        {
            if(!q.Valid)return;
            if(_pending&&q.Time>=_due)
            {
                _pending=false;
                double spread=(q.Ask-q.Bid)/_pip;
                if(!EntrySession(q.Time)||(q.Time-_decision).TotalSeconds>30||spread>Math.Min(1.5,_stop*.2)+1e-8)
                {
                    _skips++;Log("SHADOW_SKIP stale/session/spread={0:F3}",spread);return;
                }
                _entry=(_direction==1?q.Ask:q.Bid)+_direction*_slip*_pip;_entered=q.Time;_floor=-_stop;_favorable=0;
                _trailQueue.Clear();_open=true;_exitPending=false;
                Log("SHADOW_ENTRY side={0} spread={1:F3} stop={2:F2} assumedFee={3:F2} delayMs={4} quoteDelayMs={5:F0}",
                    _direction==1?"BUY":"SELL",spread,_stop,_fee,_delay,(q.Time-_decision).TotalMilliseconds);
            }
            if(!_open)return;
            double signed=Signed(q);
            if(Trail&&!_exitPending)
            {
                // Only previously observed favorable quotes can affect the stop, after modeled delay.
                while(_trailQueue.Count>0&&_trailQueue.Peek().time.AddMilliseconds(_delay)<=q.Time)
                    _favorable=Math.Max(_favorable,_trailQueue.Dequeue().fav);
                _floor=TrailFloor(_stop,_favorable,_floor,_slip,_fee);
                // Bound memory; overflow disables trailing updates rather than using future data.
                if(_trailQueue.Count<50000)_trailQueue.Enqueue((q.Time,signed));
            }
            double netNow=signed-_slip-_fee;
            _dd=Math.Max(_dd,1-(_balance+_balance*.01*netNow/(_stop+_slip+_fee))/_peak);
            if(!_exitPending)
            {
                if(ExitSession(q.Time,_entered))_exitReason="cutoff";
                else if(signed<=_floor)_exitReason="stop";
                else if(signed>=1.5*_stop)_exitReason="target";
                else return;
                _exitPending=true;_exitDue=q.Time.AddMilliseconds(_delay);return;
            }
            if(q.Time<_exitDue)return;
            if(_exitReason=="target")signed=Math.Min(signed,1.5*_stop);
            double net=signed-_slip-_fee, r=net/(_stop+_slip+_fee);
            _closed++;if(net>0){_wins++;_winsPips+=net;}else _lossPips-=net;
            _sumR+=r;_balance=Math.Max(0,_balance*(1+.01*r));_peak=Math.Max(_peak,_balance);_dd=Math.Max(_dd,1-_balance/_peak);
            _recent.Enqueue(r);if(_recent.Count>100)_recent.Dequeue();
            _open=false;_exitPending=false;_lastExit=q.Time;_trailQueue.Clear();
            Log("SHADOW_CLOSE reason={0} netPips={1:F3} R={2:F4} closed={3} modeledExitDelayMs={4:F0}",_exitReason,net,r,_closed,(q.Time-_exitDue).TotalMilliseconds+_delay);
        }
        public string Report()
        {
            double pf=_lossPips>0?_winsPips/_lossPips:(_winsPips>0?double.PositiveInfinity:0);
            double rr=_recent.Count>0?_recent.Average():0;
            string state=_closed<100?"INSUFFICIENT":(_sumR/_closed>0&&pf>=1.2&&rr>0&&_dd<=.15?"RESEARCH_REVIEW":"WEAK");
            return string.Format(CultureInfo.InvariantCulture,
                "{0} SHADOW_REPORT signals={1} closed={2} wins={3} PF={4:F3} netPips={5:F2} meanR={6:F4} last100MeanR={7:F4} modelBalance={8:F2} modelDD={9:P2} skipped={10} pending={11} open={12} state={13} (not a deployment gate)",
                Name,_signals,_closed,_wins,pf,NetPips,_closed>0?_sumR/_closed:0,rr,_balance,_dd,_skips,_pending,_open,state);
        }
    }
}
