"""Fixed-calendar realized net profit score; no orders, no profit guarantee."""
import datetime as dt
from collections import defaultdict
from math import isfinite, fsum
DAY=dt.timedelta(days=1)
def summarize(values):
    vals=[round(v,2) for v in values]
    n=len(vals);pos=sum(x>0 for x in vals);neg=sum(x<0 for x in vals)
    streak=longest=0
    for x in vals:
        streak=streak+1 if x<=0 else 0
        longest=max(streak,longest)
    return {"total":n,"profitable":pos,"losing":neg,"flat":n-pos-neg,
            "profitablePct":round(100*pos/n,2) if n else 0.,
            "netUSD":round(fsum(values),2),"bestUSD":max(vals,default=0.),
            "worstUSD":min(vals,default=0.),"longestNonProfitableStreak":longest}
def period_score(trades,start,end,initial):
    if not start<end or not isfinite(initial) or initial<=0:raise ValueError("invalid period")
    net=defaultdict(list);counts=defaultdict(int)
    for row in trades:
        t=row[1];pl=row[2]
        if t.tzinfo is None or not isfinite(pl):raise ValueError("invalid close")
        day=t.astimezone(dt.timezone.utc).date()
        if not start<=day<end:raise ValueError("close outside test period")
        net[day].append(pl);counts[day]+=1
    days=[];weeks=[];daily_values=[];weekly_values=[];weekends=[];partial=[]
    d=start;bal=initial;week_net=defaultdict(list);week_entries=defaultdict(int);week_end_balance={}
    while d<end:
        pl=fsum(net[d]);bal+=pl;monday=d-dt.timedelta(days=d.weekday())
        week_net[monday].append(pl);week_entries[monday]+=counts[d];week_end_balance[monday]=bal
        if d.weekday()<5:
            daily_values.append(pl)
            days.append({"utcDate":d.isoformat(),"closedTrades":counts[d],"netUSD":round(pl,2),"closedBalanceUSD":round(bal,2)})
        else:weekends.append(pl)
        d+=DAY
    for monday,values in sorted(week_net.items()):
        pl=fsum(values);complete=start<=monday and monday+dt.timedelta(days=4)<end
        if complete:weekly_values.append(pl)
        else:partial.append(pl)
        weeks.append({"utcMonday":monday.isoformat(),"completeWeekdays":complete,
                      "closedTrades":week_entries[monday],"netUSD":round(pl,2),"closedBalanceUSD":round(week_end_balance[monday],2)})
    weekly=summarize(weekly_values);daily=summarize(daily_values)
    return {"startUTC":start.isoformat(),"endExclusiveUTC":end.isoformat(),"initialUSD":initial,
            "totalNetUSD":round(fsum(pl for vals in net.values() for pl in vals),2),"closedEndBalanceUSD":round(bal,2),
            "weekdays":daily,"completeWeeks":weekly,"partialWeekNetUSD":round(fsum(partial),2),
            "weekendCloseNetUSD":round(fsum(weekends),2),"weeklyTargetMet":weekly["total"]>=12 and weekly["profitable"]*5>=weekly["total"]*4 and weekly["netUSD"]>0,
            "days":days,"weeks":weeks}
def selftest():
    start=dt.date(2024,1,1);end=start+dt.timedelta(days=21)
    def trade(day,pl):
        t=dt.datetime.combine(day,dt.time(12),tzinfo=dt.timezone.utc)
        return(t,t,pl,1000,"eurusd","test")
    p=period_score([trade(start,5),trade(start+DAY,-2),trade(start+dt.timedelta(days=7),-1)],start,end,100)
    assert p["weekdays"]["total"]==15 and p["weekdays"]["profitable"]==1 and p["weekdays"]["losing"]==2
    assert p["completeWeeks"]["profitable"]==1 and p["completeWeeks"]["losing"]==1 and p["completeWeeks"]["flat"]==1
    assert p["closedEndBalanceUSD"]==102 and p["completeWeeks"]["profitablePct"]==33.33
    assert not p["weeklyTargetMet"]
    p=period_score([trade(start+DAY,5)],start+DAY,end,100)
    assert p["completeWeeks"]["total"]==2 and p["completeWeeks"]["profitable"]==0 and p["partialWeekNetUSD"]==5
    p=period_score([trade(start+dt.timedelta(days=7*i),1) for i in range(12)],start,start+dt.timedelta(weeks=15),100)
    assert p["weeklyTargetMet"] and p["completeWeeks"]["flat"]==3 and p["completeWeeks"]["profitablePct"]==80
    print("SELFTEST PASS: full calendar, stopped/flat weeks included, partial weeks excluded, realized net and 80% threshold")
