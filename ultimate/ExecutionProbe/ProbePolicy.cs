using System;
using System.Collections.Generic;
using System.Linq;
namespace cAlgo.Robots
{
    public readonly struct ProbeDeal
    {
        public readonly int Id;
        public readonly DateTime Entry, Close;
        public readonly double Net, Units;
        public ProbeDeal(int id,DateTime entry,DateTime close,double net,double units)
        {Id=id;Entry=entry;Close=close;Net=net;Units=units;}
    }
    public sealed class ProbeSnapshot
    {
        public double Balance=100,Peak=100,DayStart=100,DayNet,Floor=95,DailyLimit=2;
        public int Total,EntriesToday,LossesToday;
        public bool Valid=true,HardBreach,DayBreach;
        public double Budget(double equity,double floating)
        {
            if(!Valid||HardBreach||DayBreach||!double.IsFinite(equity)||!double.IsFinite(floating))return 0;
            double capital=Math.Min(Balance,equity);
            return Math.Max(0,Math.Min(1.5,Math.Min(capital*.015,Math.Min(equity-Floor,DailyLimit+DayNet+Math.Min(0,floating)))));
        }
    }
    public static class ProbePolicy
    {
        public const int MaxEntries=4,MaxTrades=60,MaxLosses=2;
        public const double Start=100,ActualStart=200,MaxUnits=1000;
        public static double Floor(double peak) => Math.Max(95,Math.Max(peak*.95,peak>=105?100+(peak-100)*.5:95));
        public static double DailyCap(double start) => Math.Max(0,Math.Min(2,start*.02));
        public static bool EntryWindow(DateTime t) => t.DayOfWeek!=DayOfWeek.Saturday&&t.DayOfWeek!=DayOfWeek.Sunday&&t.Hour>=7&&t.Hour<19;
        public static bool ExitWindow(DateTime t,DateTime opened) => t.Date!=opened.Date||t.Hour>=20||t.DayOfWeek==DayOfWeek.Saturday||t.DayOfWeek==DayOfWeek.Sunday||(t-opened).TotalMinutes>=120;
        public static bool Permit(bool live,bool enabled,bool reviewed,bool prior,bool ownOpen,bool isolated,bool paused,ProbeSnapshot s)
        {
            return !live&&enabled&&(!prior||reviewed)&&!ownOpen&&isolated&&!paused&&s.Valid&&!s.HardBreach&&!s.DayBreach&&s.Total<MaxTrades&&s.EntriesToday<MaxEntries;
        }
        public static ProbeSnapshot Rebuild(IEnumerable<ProbeDeal> history,DateTime now)
        {
            var r=new ProbeSnapshot();var seen=new HashSet<int>();DateTime day=DateTime.MinValue;
            double start=100,net=0;int losses=0;
            foreach(var x in history.OrderBy(z=>z.Close).ThenBy(z=>z.Id))
            {
                if(x.Id<=0||!seen.Add(x.Id)||!double.IsFinite(x.Net)||!double.IsFinite(x.Units)||x.Units<=0||x.Units>MaxUnits||x.Entry>x.Close||x.Close>now)
                {r.Valid=false;return r;}
                if(x.Close.Date!=day){day=x.Close.Date;start=r.Balance;net=0;losses=0;}
                r.Balance+=x.Net;r.Peak=Math.Max(r.Peak,r.Balance);r.Floor=Floor(r.Peak);
                if(r.Balance<=r.Floor+1e-8)r.HardBreach=true;
                net+=x.Net;if(x.Net<0)losses++;
                r.Total++;
                if(x.Entry.Date==now.Date)r.EntriesToday++;
                if(day==now.Date&&(net<=-DailyCap(start)+1e-8||losses>=MaxLosses))r.DayBreach=true;
            }
            if(day==now.Date){r.DayStart=start;r.DayNet=net;r.LossesToday=losses;}
            else r.DayStart=r.Balance;
            r.DailyLimit=DailyCap(r.DayStart);
            return r;
        }
        public static bool Protection(bool buy,double entry,double? sl,double? tp,double pip,double maxStop)
        {
            if(!sl.HasValue||!tp.HasValue||!double.IsFinite(entry)||entry<=0||!double.IsFinite(sl.Value)||!double.IsFinite(tp.Value)||!double.IsFinite(pip)||pip<=0||maxStop<=0)return false;
            double risk=(buy?entry-sl.Value:sl.Value-entry)/pip;
            double reward=(buy?tp.Value-entry:entry-tp.Value)/pip;
            return risk>0&&risk<=maxStop+.11&&reward>0;
        }
        public static double EntrySlippage(bool buy,double requested,double filled,double pip) => (buy?filled-requested:requested-filled)/pip;
        public static bool FillWithinLimits(bool buy,double requested,double fill,double pip,double units,double expectedUnits,double margin,double cap)
        {
            if(!double.IsFinite(requested)||!double.IsFinite(fill)||requested<=0||fill<=0||
               !double.IsFinite(pip)||pip<=0||!double.IsFinite(units)||!double.IsFinite(expectedUnits)||
               !double.IsFinite(margin)||!double.IsFinite(cap)||margin<=0||cap<=0)return false;
            return units==expectedUnits&&units>0&&units<=MaxUnits&&margin<=cap+.02&&EntrySlippage(buy,requested,fill,pip)<=1.11;
        }
    }
}
