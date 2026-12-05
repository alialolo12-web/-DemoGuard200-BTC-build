using System;
using System.Collections.Generic;
using System.Linq;

namespace cAlgo.Robots
{
    public readonly struct PortfolioDeal
    {
        public readonly int Id;
        public readonly string Symbol;
        public readonly DateTime Entry,Close;
        public readonly double Net,Units;
        public PortfolioDeal(int id,string symbol,DateTime entry,DateTime close,double net,double units)
        {Id=id;Symbol=symbol;Entry=entry;Close=close;Net=net;Units=units;}
    }
    public sealed class PortfolioLedger
    {
        public double Balance=100,Peak=100,DayStart=100,DayNet,WeekNet;
        public int Today,Week,WeekClosed,WeekWins,Total;
        public bool Valid=true,HardBreach,DayBreach;
    }
    public readonly struct LotAllocation
    {
        public readonly double Units,Risk,Margin;
        public LotAllocation(double units,double risk,double margin){Units=units;Risk=risk;Margin=margin;}
    }
    public static class PortfolioPolicy
    {
        public static readonly string[] Pairs={"EURUSD","GBPUSD","AUDUSD"};
        public const double ActualStart=200,VirtualStart=100,MaxUnits=20000,MarginFraction=.60,SharedRisk=.15,DayRisk=.15;
        public const int MaxOpen=3,MaxDaily=20,MaxWeekly=100;
        public static bool Finite(double x)=>double.IsFinite(x);
        public static DateTime Monday(DateTime t)=>t.Date.AddDays(-(((int)t.DayOfWeek+6)%7));
        public static double Floor(double peak)=>Math.Max(75,.75*peak);
        public static bool EntryWindow(DateTime t)=>t.DayOfWeek!=DayOfWeek.Saturday&&t.DayOfWeek!=DayOfWeek.Sunday&&t.Hour>=7&&t.Hour<19;
        public static bool ExitWindow(DateTime t,DateTime entry)=>t.Date!=entry.Date||t.Hour>=20||t.DayOfWeek==DayOfWeek.Saturday||t.DayOfWeek==DayOfWeek.Sunday;
        public static PortfolioLedger Rebuild(IEnumerable<PortfolioDeal> history,DateTime now)
        {
            var s=new PortfolioLedger();var ids=new HashSet<int>();DateTime day=DateTime.MinValue;
            double dayStart=100,dayNet=0;var week=Monday(now);
            var rows=history.OrderBy(x=>x.Close).ThenBy(x=>x.Id).ToArray();
            foreach(var group in rows.GroupBy(x=>x.Close))
            {
                if(group.Key.Date!=day){day=group.Key.Date;dayStart=s.Balance;dayNet=0;}
                foreach(var x in group)
                {
                    if(x.Id<=0||!ids.Add(x.Id)||!Pairs.Contains(x.Symbol)||!Finite(x.Net)||!Finite(x.Units)||x.Units<=0||x.Units>MaxUnits||x.Entry>x.Close||x.Close>now)
                    {s.Valid=false;return s;}
                    s.Balance+=x.Net;dayNet+=x.Net;s.Total++;
                    if(x.Entry.Date==now.Date)s.Today++;
                    if(Monday(x.Entry)==week)s.Week++;
                    if(Monday(x.Close)==week){s.WeekClosed++;s.WeekWins+=x.Net>0?1:0;s.WeekNet+=x.Net;}
                }
                s.Peak=Math.Max(s.Peak,s.Balance);
                if(s.Balance<=Floor(s.Peak)+1e-8)s.HardBreach=true;
                if(day==now.Date&&dayNet<=-DayRisk*dayStart+1e-8)s.DayBreach=true;
            }
            if(day==now.Date){s.DayStart=dayStart;s.DayNet=dayNet;}else s.DayStart=s.Balance;
            if(!Finite(s.Balance)||!Finite(s.Peak)||!Finite(s.DayStart)||s.DayStart<=0)s.Valid=false;
            return s;
        }
        public static double Budget(PortfolioLedger s,double equity,double floating,double reserved,double perTrade)
        {
            if(!s.Valid||s.HardBreach||s.DayBreach||!Finite(equity)||!Finite(floating)||!Finite(reserved)||reserved<0||
               !Finite(perTrade)||perTrade<=0||perTrade>.10)return 0;
            var capital=Math.Min(s.Balance,equity);
            if(capital<=0)return 0;
            return Math.Max(0,Math.Min(perTrade*capital,Math.Min(SharedRisk*capital-reserved,
                Math.Min(DayRisk*s.DayStart+s.DayNet+Math.Min(0,floating)-reserved,equity-Floor(s.Peak)-reserved))));
        }
        public static double MarginRoom(PortfolioLedger s,double equity,double used,double free)
        {
            if(!s.Valid||!Finite(equity)||!Finite(used)||!Finite(free)||used<0||free<=0)return 0;
            return Math.Max(0,Math.Min(MarginFraction*Math.Min(s.Balance,equity)-used,free*.49));
        }
        public static bool Permit(bool live,bool enabled,bool paused,bool hard,bool isolated,int open,int today,int week)
            =>!live&&enabled&&!paused&&!hard&&isolated&&open>=0&&open<MaxOpen&&today>=0&&today<MaxDaily&&week>=0&&week<MaxWeekly;
        public static LotAllocation Size(double min,double max,double step,double budget,double room,Func<double,double> risk,Func<double,double> margin,Func<double,double> normalize)
        {
            if(new[]{min,max,step,budget,room}.Any(x=>!Finite(x)||x<=0)||max<min||step<1)return default;
            max=Math.Min(max,MaxUnits);if(max<min)return default;
            // Check each downward step (bounded by 20000 units), so not dependent on monotone margin tiers.
            for(long i=(long)Math.Floor((max-min)/step+1e-9);i>=0;i--)
            {
                var candidate=min+i*step;
                var v=normalize(candidate);
                if(!Finite(v)||v<min||v>candidate+1e-6||v>max+1e-6)continue;
                var r=risk(v);var m=margin(v);
                if(Finite(r)&&Finite(m)&&r>0&&m>0&&r<=budget+1e-8&&m<=room+1e-8)return new LotAllocation(v,r,m);
            }
            return default;
        }
        public static bool StillFits(double units,double risk,double margin,double budget,double room)
            =>new[]{units,risk,margin,budget,room}.All(x=>Finite(x)&&x>0)&&units<=MaxUnits&&risk<=budget+1e-8&&margin<=room+1e-8;
        public static bool FillSafe(bool buy,double requested,double entry,double? sl,double? tp,double pip,double plannedStop,double actualUnits,double expectedUnits,double margin,double marginRoom)
        {
            if(!sl.HasValue||!tp.HasValue||new[]{requested,entry,sl.Value,tp.Value,pip,plannedStop,actualUnits,expectedUnits,margin,marginRoom}.Any(x=>!Finite(x)||x<=0))return false;
            double stop=(buy?entry-sl.Value:sl.Value-entry)/pip;
            double reward=(buy?tp.Value-entry:entry-tp.Value)/pip;
            double slip=(buy?entry-requested:requested-entry)/pip;
            return stop>0&&stop<=plannedStop+.11&&reward>0&&slip<=1.11&&actualUnits==expectedUnits&&actualUnits<=MaxUnits&&margin<=marginRoom+.02;
        }
    }
}
