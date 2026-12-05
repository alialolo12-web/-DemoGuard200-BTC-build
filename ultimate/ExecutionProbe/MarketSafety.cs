using System;
using System.Linq;
using System.Globalization;
using System.Collections.Generic;

namespace cAlgo.Robots
{
    public readonly struct NewsWindow
    {
        public readonly DateTime Start,End;
        public readonly string Reason;
        public NewsWindow(DateTime start,DateTime end,string reason){Start=start;End=end;Reason=reason;}
    }
    public sealed class CalendarGate
    {
        private readonly DateTime _reviewed,_from,_until;
        private readonly NewsWindow[] _windows;
        public bool Valid {get;}
        public static DateTime Utc(string s)=>DateTime.ParseExact(s,"yyyy-MM-dd'T'HH:mm:ss'Z'",CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal);
        public CalendarGate(DateTime reviewed,DateTime from,DateTime until,IEnumerable<NewsWindow> windows)
        {
            _reviewed=reviewed;_from=from;_until=until;_windows=(windows??Array.Empty<NewsWindow>()).OrderBy(x=>x.Start).ToArray();
            Valid=reviewed.Kind==DateTimeKind.Utc&&from.Kind==DateTimeKind.Utc&&until.Kind==DateTimeKind.Utc&&reviewed<=from&&from<until&&
                (until-reviewed).TotalDays<=7&&_windows.Length>0&&_windows.Length<=200&&
                _windows.All(w=>w.Start.Kind==DateTimeKind.Utc&&w.End.Kind==DateTimeKind.Utc&&w.Start>=from&&w.End<=until&&w.Start<w.End&&!string.IsNullOrWhiteSpace(w.Reason));
        }
        public DateTime ValidUntil=>_until;
        // When a reviewed overlay is supplied, existing known blackout windows cannot be removed.
        public bool KnownWindowBlocked(DateTime utc,int lookaheadMinutes,out string reason)
        {
            reason="known calendar window";
            if(!Valid||utc.Kind==DateTimeKind.Local||lookaheadMinutes<0||lookaheadMinutes>120)return true;
            foreach(var w in _windows)
                if(utc<w.End&&(utc>=w.Start||(w.Start-utc).TotalMinutes<=lookaheadMinutes)){reason=w.Reason;return true;}
            return false;
        }
        public bool Blocked(DateTime utc,int lookaheadMinutes,out string reason)
        {
            // cTrader Robot time zone is UTC. Unspecified Kind is treated as UTC; local Kind is rejected.
            reason="calendar invalid, missing or outside reviewed coverage";
            if(!Valid||utc.Kind==DateTimeKind.Local||lookaheadMinutes<0||lookaheadMinutes>120||utc<_from||utc<_reviewed||utc>=_until)return true;
            if((_until-utc).TotalMinutes<=lookaheadMinutes)return true;
            DateTime through=utc.AddMinutes(lookaheadMinutes);
            foreach(var w in _windows)
                if(through>=w.Start&&utc<w.End){reason=w.Reason;return true;}
            reason="calendar clear for selected scheduled events only";return false;
        }
    }
    public sealed class FeedGuard
    {
        private double _lastElapsed=-1,_lastUsable=-1,_healthySince=-1,_quarantineUntil=-1,_lastMid;
        private DateTime _lastTime=DateTime.MinValue;
        private int _healthyQuotes;
        private bool _validQuote,_clockFault,_recoveryExit;
        public bool ConsumeRecoveryExit(){bool pending=_recoveryExit;_recoveryExit=false;return pending;}
        public string LastReason {get;private set;}="awaiting first quote";
        private void ResetHealthy(){_healthySince=-1;_healthyQuotes=0;}
        private void Quarantine(double elapsed,string reason)
        {
            _quarantineUntil=Math.Max(_quarantineUntil,elapsed+900);
            ResetHealthy();LastReason=reason;
        }
        public bool Observe(DateTime utc,double elapsed,double bid,double ask,double pip)
        {
            if(!double.IsFinite(elapsed)||elapsed<0||(_lastElapsed>=0&&elapsed<_lastElapsed)||utc<_lastTime||utc.Kind==DateTimeKind.Local)
            {_clockFault=true;_validQuote=false;ResetHealthy();LastReason="clock fault: stop until reviewed restart";return false;}
            if(_clockFault)return false;
            bool gap=elapsed-(_lastUsable>=0?_lastUsable:0)>30;
            if(gap){_recoveryExit=true;Quarantine(elapsed,"usable quote gap >30s: 15min entry quarantine");}
            _lastElapsed=elapsed;_lastTime=utc;
            if(!double.IsFinite(bid)||!double.IsFinite(ask)||!double.IsFinite(pip)||bid<=0||ask<bid||pip<=0)
            {_validQuote=false;_lastMid=0;Quarantine(elapsed,"invalid quote");return false;}
            double mid=bid+(ask-bid)*.5,spread=(ask-bid)/pip;
            _validQuote=true;_lastUsable=elapsed;
            bool shock=spread>2.0+1e-8||(_lastMid>0&&Math.Abs(mid-_lastMid)/pip>8.0+1e-8);
            _lastMid=mid;
            if(shock){Quarantine(elapsed,"spread >2 pips or quote jump >8 pips");return true;}
            if(elapsed<_quarantineUntil)return true;
            if(_healthySince<0)_healthySince=elapsed;
            if(_healthyQuotes<int.MaxValue)_healthyQuotes++;
            return true;
        }
        public bool Fresh(double elapsed)=>!_clockFault&&_validQuote&&double.IsFinite(elapsed)&&_lastElapsed>=0&&elapsed>=_lastElapsed&&elapsed-_lastElapsed<=5;
        public bool Outage(double elapsed)=>_clockFault||!double.IsFinite(elapsed)||elapsed<0||(_lastElapsed>=0&&elapsed<_lastElapsed)||elapsed-(_lastUsable>=0?_lastUsable:0)>30;
        public bool CanEnter(double elapsed,out string reason)
        {
            if(!Fresh(elapsed)){reason=_clockFault?"clock fault":"quote invalid or older than 5s";return false;}
            if(elapsed<_quarantineUntil){reason=LastReason;return false;}
            if(_healthySince<0||elapsed-_healthySince<60||_healthyQuotes<20){reason="warmup: 60s and 20 healthy quotes";return false;}
            reason="quote health clear";return true;
        }
    }
}
