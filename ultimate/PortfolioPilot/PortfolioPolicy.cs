using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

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
    public readonly struct CashMovement
    {
        public readonly long Id;
        public readonly DateTime Time;
        public readonly int Kind; // 1 initial funding, -1 withdrawal, 0 unsupported
        public readonly double Amount,PostBalance;
        public readonly double? PostEquity;
        public CashMovement(long id,DateTime time,int kind,double amount,double balance,double? equity=null)
        {Id=id;Time=time;Kind=kind;Amount=amount;PostBalance=balance;PostEquity=equity;}
    }
    public sealed class PortfolioLedger
    {
        public double Balance=100,Peak=100,DayStart=100,DayNet,WeekNet,Withdrawn,TradingNet;
        public int Today,Week,WeekClosed,WeekWins,Total,Withdrawals;
        public DateTime LastWithdrawal=DateTime.MinValue;
        public string WithdrawalReviewKey="";
        public double WithdrawableProfit=>Valid&&!HardBreach?Math.Max(0,Math.Floor((Balance-100)*100+1e-7)/100):0;
        public bool Valid=true,HardBreach,DayBreach;
    }
    public readonly struct LotAllocation
    {
        public readonly double Units,Risk,Margin;
        public LotAllocation(double units,double risk,double margin){Units=units;Risk=risk;Margin=margin;}
    }
    // Timer observations are evidence of sampled flatness, not proof of continuous broker state.
    // A stalled timer or invalid observation starts a fresh review period.
    public sealed class WithdrawalFlatClock
    {
        private double _since=-1,_last=-1;
        public double Observe(double elapsed,bool eligible)
        {
            if(!eligible||!double.IsFinite(elapsed)||elapsed<0)
            {_since=_last=-1;return 0;}
            if(_since<0||_last<0||elapsed<_last||elapsed-_last>3)
                _since=elapsed;
            _last=elapsed;
            return elapsed-_since;
        }
    }
    public static class PortfolioPolicy
    {
        public static readonly string[] Pairs={"EURUSD","GBPUSD","AUDUSD"};
        public const double ActualStart=200,VirtualStart=100,MaxUnits=20000,MarginFraction=.60,SharedRisk=.15,DayRisk=.15;
        public const int MaxOpen=3,MaxDaily=20,MaxWeekly=100;
        // Keep exact broker symbol identity and independent M5/M15 series; never silently fall back to chart data.
        public static bool SymbolBindingValid(string expected,string resolved,string m5Symbol,string m15Symbol,bool m5Frame,bool m15Frame)
            =>Pairs.Contains(expected)&&expected==resolved&&expected==m5Symbol&&expected==m15Symbol&&m5Frame&&m15Frame;
        public static bool HistoryReady(int m5,int m15)=>m5>=102&&m15>=101;
        public static bool ExecutionIdentityValid(string expected,string actual,bool directionMatches,bool labelMatches)
            =>Pairs.Contains(expected)&&expected==actual&&directionMatches&&labelMatches;
        public static string PairFeedStatus(bool seen,bool fresh,bool history,bool healthy)
            =>!seen?"WAITING_FOR_QUOTES":!fresh?"STALE_QUOTES":!history?"WAITING_FOR_HISTORY":!healthy?"QUOTE_WARMUP_OR_QUARANTINE":"MARKET_DATA_READY";
        public static bool Finite(double x)=>double.IsFinite(x);
        public static DateTime Monday(DateTime t)=>t.Date.AddDays(-(((int)t.DayOfWeek+6)%7));
        public static double Floor(double peak)=>Math.Max(75,.75*peak);
        public static bool WeekendWindow(DateTime t)=>t.DayOfWeek==DayOfWeek.Saturday||t.DayOfWeek==DayOfWeek.Sunday||(t.DayOfWeek==DayOfWeek.Friday&&t.Hour>=19);
        // Server.Time is UTC for this robot. UAE civil time is UTC+04:00 year-round.
        // Closing begins Friday evening; manual request review is Saturday/Sunday UAE only.
        public static bool WithdrawalRequestWindow(DateTime utc)
        {
            var local=utc.AddHours(4).DayOfWeek;
            return local==DayOfWeek.Saturday||local==DayOfWeek.Sunday;
        }
        // A generic reviewed overlay is not evidence of GBP/AUD source review.
        // A new compiled multi-source baseline is required for cross-pair entry/management.
        public static bool CalendarScopeAllows(string pair,bool portfolioReviewed,DateTime utc,DateTime from,DateTime until,int lookahead)
        {
            if(utc.Kind==DateTimeKind.Local||lookahead<0||lookahead>120)return false;
            if(pair=="EURUSD")return true; // general calendar validation still required
            if(pair!="GBPUSD"&&pair!="AUDUSD")return false;
            return portfolioReviewed&&from.Kind==DateTimeKind.Utc&&until.Kind==DateTimeKind.Utc&&
                from<until&&utc>=from&&utc<until&&(until-utc).TotalMinutes>lookahead;
        }
        public static bool EntryWindow(DateTime t)=>t.DayOfWeek!=DayOfWeek.Saturday&&t.DayOfWeek!=DayOfWeek.Sunday&&t.Hour>=7&&t.Hour<(t.DayOfWeek==DayOfWeek.Friday?18:19);
        public static bool ExitWindow(DateTime t,DateTime entry)=>t.Date!=entry.Date||t.Hour>=20||WeekendWindow(t);
        public static bool WithdrawalReady(bool live,bool requested,bool requestWindow,bool valid,bool hard,bool sending,int positions,int pending,double balance,double equity,double stableSeconds)
            =>!live&&requested&&requestWindow&&valid&&!hard&&!sending&&positions==0&&pending==0&&Finite(balance)&&Finite(equity)&&Math.Abs(balance-equity)<=.02&&Finite(stableSeconds)&&stableSeconds>=60;
        // A previous approval cannot approve a different posted withdrawal ledger.
        // This is a change-detection review key, not authentication or a signature.
        public static bool FundingReviewNeeded(string initialKey,string currentKey,string reviewedKey)
            =>initialKey==null||currentKey==null||!string.Equals(initialKey,currentKey,StringComparison.Ordinal)||
               (currentKey.Length>0&&!string.Equals(currentKey,(reviewedKey??"").Trim(),StringComparison.OrdinalIgnoreCase));
        public static PortfolioLedger Rebuild(IEnumerable<PortfolioDeal> history,DateTime now)
            =>Rebuild(history,Array.Empty<CashMovement>(),now,Array.Empty<DateTime>());
        public static PortfolioLedger Rebuild(IEnumerable<PortfolioDeal> history,IEnumerable<CashMovement> transfers,DateTime now,IEnumerable<DateTime> openEntries)
        {
            var s=new PortfolioLedger();var ids=new HashSet<int>();var txIds=new HashSet<long>();
            DateTime day=DateTime.MinValue;double dayStart=100,dayNet=0;var week=Monday(now);
            var rows=history.OrderBy(x=>x.Close).ThenBy(x=>x.Id).ToArray();
            var tx=transfers.OrderBy(x=>x.Time).ThenBy(x=>x.Id).ToArray();
            var open=openEntries.ToArray();
            foreach(var x in rows)
                if(x.Id<=0||!ids.Add(x.Id)||!Pairs.Contains(x.Symbol)||!Finite(x.Net)||!Finite(x.Units)||x.Units<=0||x.Units>MaxUnits||x.Entry>x.Close||x.Close>now)
                {s.Valid=false;return s;}
            if(open.Any(t=>t>now)){s.Valid=false;return s;}
            bool initialFunding=false;
            foreach(var x in tx)
            {
                if(x.Id<=0||!txIds.Add(x.Id)||x.Time>now||!Finite(x.Amount)||!Finite(x.PostBalance)||x.PostBalance<0||
                   (x.PostEquity.HasValue&&!Finite(x.PostEquity.Value)))
                {s.Valid=false;return s;}
                if(x.Kind==1)
                {
                    // Optional original DEMO seed transaction; no later deposit or account reset.
                    if(initialFunding||x.Id!=tx[0].Id||Math.Abs(x.Amount-ActualStart)>.005||Math.Abs(x.PostBalance-ActualStart)>.02||
                       rows.Any(z=>z.Entry<=x.Time)||open.Any(t=>t<=x.Time))
                    {s.Valid=false;return s;}
                    initialFunding=true;
                }
                else if(x.Kind==-1)
                {
                    // A settled withdrawal must be negative and must not overlap any position.
                    // A tie with a close or entry timestamp is ambiguous; reject rather than guess order.
                    if(x.Amount>=0||Math.Abs(x.Amount-Math.Round(x.Amount,2))>1e-7||
                       rows.Any(z=>z.Entry<=x.Time&&z.Close>=x.Time)||open.Any(t=>t<=x.Time)||
                       (x.PostEquity.HasValue&&Math.Abs(x.PostEquity.Value-x.PostBalance)>.02))
                    {s.Valid=false;return s;}
                }
                else {s.Valid=false;return s;}
            }
            // Replay chronological realized P/L and posted withdrawals. Simultaneous withdrawals/trades are rejected.
            var closes=rows.GroupBy(x=>x.Close).ToDictionary(g=>g.Key,g=>g.ToArray());
            var movements=tx.Where(x=>x.Kind==-1).GroupBy(x=>x.Time).ToDictionary(g=>g.Key,g=>g.ToArray());
            foreach(var t in closes.Keys.Concat(movements.Keys).Distinct().OrderBy(t=>t))
            {
                if(t.Date!=day){day=t.Date;dayStart=s.Balance;dayNet=0;}
                if(closes.TryGetValue(t,out var group))
                {
                    foreach(var x in group)
                    {
                        s.Balance+=x.Net;dayNet+=x.Net;s.TradingNet+=x.Net;s.Total++;
                        if(x.Entry.Date==now.Date)s.Today++;
                        if(Monday(x.Entry)==week)s.Week++;
                        if(Monday(x.Close)==week){s.WeekClosed++;s.WeekWins+=x.Net>0?1:0;s.WeekNet+=x.Net;}
                    }
                    s.Peak=Math.Max(s.Peak,s.Balance);
                    if(s.Balance<=Floor(s.Peak)+1e-8)s.HardBreach=true;
                    if(day==now.Date&&dayNet<=-DayRisk*dayStart+1e-8)s.DayBreach=true;
                }
                if(movements.TryGetValue(t,out var cash))
                {
                    // Require distinct timestamps (broker record ordering otherwise cannot be established).
                    if(cash.Length!=1||closes.ContainsKey(t)){s.Valid=false;return s;}
                    var x=cash[0];double amount=-x.Amount;
                    // Profit-only withdrawal, preserving the original $100 operating capital.
                    // Do not erase a preceding risk breach or lower the $75 capital floor.
                    if(s.HardBreach||s.Balance-amount<VirtualStart-1e-7||s.Balance-amount<Floor(s.Peak)-amount-1e-7||
                       Math.Abs(x.PostBalance-(ActualStart+s.Balance-VirtualStart-amount))>.02)
                    {s.Valid=false;return s;}
                    s.Balance-=amount;s.Withdrawn+=amount;s.Withdrawals++;s.LastWithdrawal=t;
                    s.Peak=Math.Max(s.Balance,s.Peak-amount);
                    dayStart-=amount;
                    if(s.Balance<=Floor(s.Peak)+1e-8)s.HardBreach=true;
                    if(day==now.Date&&dayNet<=-DayRisk*dayStart+1e-8)s.DayBreach=true;
                }
            }
            if(s.Withdrawals>0)
            {
                // Canonical digest includes the entire ordered set of settled withdrawal records, never just a count.
                var canonical=string.Join("|",tx.Where(x=>x.Kind==-1).Select(x=>x.Id.ToString(CultureInfo.InvariantCulture)+","+
                    x.Time.Ticks.ToString(CultureInfo.InvariantCulture)+","+x.Amount.ToString("R",CultureInfo.InvariantCulture)+","+
                    x.PostBalance.ToString("R",CultureInfo.InvariantCulture)+","+
                    (x.PostEquity.HasValue?x.PostEquity.Value.ToString("R",CultureInfo.InvariantCulture):"-")));
                s.WithdrawalReviewKey=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
            }
            if(day==now.Date){s.DayStart=dayStart;s.DayNet=dayNet;}else s.DayStart=s.Balance;
            if(!Finite(s.Balance)||!Finite(s.Peak)||!Finite(s.DayStart)||s.DayStart<=0||
               !Finite(s.Withdrawn)||Math.Abs(s.Balance+s.Withdrawn-(VirtualStart+s.TradingNet))>.02)s.Valid=false;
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
