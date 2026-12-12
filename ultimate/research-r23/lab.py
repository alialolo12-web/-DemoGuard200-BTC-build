#!/usr/bin/env python3
"""R23 execution experiment on the frozen R22 New York retest setup.
No orders. All 2026 dates were previously researched, not an independent holdout.
Compare identical signals, fixed initial structural SL/TP, market vs passive limits.
Account-level reservation, no positive price improvement, conservative ambiguous fills.
"""
from pathlib import Path
import datetime as dt,importlib.util,json,math
from collections import Counter
from dataclasses import dataclass
spec=importlib.util.spec_from_file_location("r22",Path(__file__).resolve().parents[1]/"research-r22/lab.py")
r=importlib.util.module_from_spec(spec);spec.loader.exec_module(r)
v=r.v;P=v.P;STEP=v.STEP;PAIRS=v.PAIRS;PIP=v.PIP
ARM="new_york_session_retest";RR=1.5
START=188.95;INITIAL_PEAK=200.0;RISK=.02;TOTAL=.03;DAY=.03;DD=.10
POLICIES={"market":0.,"limit_10pct_stop":.10,"limit_20pct_stop":.20}
PHASES=dict(v.PHASES,continuous=("2026-01-15","2026-12-12"))
@dataclass
class Position:
    j:int
    d:int
    entry:float
    sl:float
    tp:float
    units:int
    reserve:float
    margin:float
    submitted:dt.datetime
    expires:dt.datetime
    filled:dt.datetime|None=None

def signed(p):return v.direction(p.j,p.d)
def conflicts(j,d,rows):return len(rows)>=2 or any(p.j==j or signed(p)==v.direction(j,d) for p in rows)
def executable(q,i,j,d,markup,entry=False):
    side=1 if (d>0)==entry else 0
    sign=1 if side==1 else -1
    return q[i,j,side,:]+sign*markup*PIP[j]/2

def limit_cross(d,limit,o,h,l,buffer):
    # A quote merely touching the limit is insufficient. Through-price buffer
    # and no improved fill credit, even at a favorable opening gap.
    return l<=limit-buffer if d>0 else h>=limit+buffer
def close_bar(p,o,h,l,just_limit=False):
    # Existing/new market position: stop before target when both touched.
    # Limit fill: no profit on fill bar because high/low ordering is unknown.
    # Conservatively charge stop if any adverse extremum crosses it, even
    # if that extremum actually occurred before the fill.
    d=p.d
    if d*(o-p.sl)<=0:return float(o),"gap_stop"
    if (l<=p.sl if d>0 else h>=p.sl):return p.sl,"stop"
    if not just_limit and (h>=p.tp if d>0 else l<=p.tp):return p.tp,"target"
    return None,None

def selftest():
    t=P("2026-12-01T14:00:00")
    p=Position(0,1,1.1,1.099,1.1015,1000,1.5,5,t,t+3*STEP,t)
    assert conflicts(1,1,[p]) and not conflicts(1,-1,[p]) and conflicts(4,-1,[p])
    assert not limit_cross(1,1.1000,1.101,1.102,1.1000,.00002)
    assert limit_cross(1,1.1000,1.101,1.102,1.09997,.00002)
    assert limit_cross(-1,1.1000,1.099,1.10003,1.098,.00002)
    assert close_bar(p,1.1,1.102,1.098)==(1.099,"stop")
    assert close_bar(p,1.1,1.102,1.0995,True)==(None,None)
    assert close_bar(p,1.0985,1.101,1.098)==(1.0985,"gap_stop")
    assert abs(INITIAL_PEAK*(1-DD)-180)<1e-9
    print("SELFTEST PASS concentration, strict limit fill, stop-first, no ambiguous fill-bar target, account floor",flush=True)

def replay(times,q,sig,policy,profile,phase):
    slip,fee,markup,carry=v.PROFILES[profile]
    start,end=map(P,PHASES[phase])
    lo=next(i for i,t in enumerate(times) if t>=start);hi=next((i for i,t in enumerate(times) if t>=end),len(times))
    bal=START;peak=INITIAL_PEAK;maxdd=(peak-bal)/peak;intrabar_bound=maxdd
    active={};pending={};trades=[];last={};blocks=Counter();events=Counter();pairs=Counter()
    day=None;daystart=bal;daypaused=False;hard=False;emergency=False
    def pnl(p,px,t,exit_slip=True):
        # px is already executable side adjusted for spread markup.
        px=px-p.d*(slip*PIP[p.j] if exit_slip else 0)
        days=max(0,(t.date()-p.filled.date()).days)
        delta=p.d*(px-p.entry)-(fee+carry*days)*PIP[p.j]
        return v.usd_value(p.j,p.units,delta,px)
    def mark(i,field):
        return sum(pnl(p,float(executable(q,i,p.j,p.d,markup)[field]),times[i]) for p in active.values())
    def remove_pending(reason):
        events[reason]+=len(pending);pending.clear()
    def settle(j,px,t,why):
        nonlocal bal,peak,maxdd
        p=active.pop(j);x=pnl(p,px,t);bal+=x;peak=max(peak,bal)
        maxdd=max(maxdd,(peak-bal)/peak);trades.append((x,j,why));last[j]=t
    def guard(eq):
        nonlocal maxdd,hard,daypaused,emergency
        maxdd=max(maxdd,(peak-eq)/peak)
        if eq<=peak*(1-DD):
            hard=True;emergency=bool(active);remove_pending("cancelled_account_floor")
        if eq<=daystart*(1-DAY):
            daypaused=True;remove_pending("cancelled_daily_pause")
    def fill(p,t):
        pending.pop(p.j,None);p.filled=t;active[p.j]=p;events["fills"]+=1;pairs[PAIRS[p.j]]+=1
    for i in range(lo,hi):
        t=times[i]
        if day!=t.date():
            day=t.date();daystart=bal;daypaused=False
            remove_pending("cancelled_day_boundary")
        # Known opening gaps on existing positions are processed before new entry.
        if emergency:
            for j,p in list(active.items()):settle(j,float(executable(q,i,j,p.d,markup)[0]),t,"ACCOUNT_EMERGENCY")
            emergency=False
        for j,p in list(active.items()):
            o=float(executable(q,i,j,p.d,markup)[0])
            if p.d*(o-p.sl)<=0:settle(j,o,t,"gap_stop")
            elif p.d*(o-p.tp)>=0:settle(j,p.tp,t,"target")
        for j,p in list(pending.items()):
            if t>=p.expires or t.weekday()>=5:
                del pending[j];events["expired_unfilled"]+=1
        eq=bal+mark(i,0);guard(eq)
        # All decisions occur at the known open. No high/low data used in sizing or submission.
        for _,j,d,stop in sig.get(i,{}).get(ARM,[]):
            events["signals"]+=1
            if hard or daypaused:blocks["account_pause"]+=1;continue
            rows=list(active.values())+list(pending.values())
            if conflicts(j,d,rows):blocks["shared_USD_exposure"]+=1;continue
            if j in last and t<last[j]+dt.timedelta(minutes=30):blocks["cooldown"]+=1;continue
            bid=float(q[i,j,0,0]-markup*PIP[j]/2);ask=float(q[i,j,1,0]+markup*PIP[j]/2)
            spread=ask-bid
            if spread<0 or spread>min(.12*stop,3*PIP[j]):blocks["spread"]+=1;continue
            market=(ask if d>0 else bid)+d*slip*PIP[j]
            sl=market-d*stop;tp=market+d*RR*stop
            offset=POLICIES[policy]*stop
            # Same stop and target prices as the market-entry reference.
            entry=market-d*offset
            if offset and (d*(entry-(ask if d>0 else bid))>=0 or abs(entry-sl)<10*PIP[j]):
                blocks["limit_not_passive_or_stop_too_close"]+=1;continue
            avail=min(RISK*min(bal,eq),TOTAL*min(bal,eq)-sum(p.reserve for p in rows),
                      eq-peak*(1-DD)-sum(p.reserve for p in rows),
                      eq-daystart*(1-DAY)-sum(p.reserve for p in rows))
            # Risk reserve uses the original stop distance for ALL entry styles,
            # rather than increasing size merely because a limit is closer to the stop.
            selected=None
            session_end=r.session_open(t.astimezone(r.ZONES["new_york"]).date(),"new_york")+dt.timedelta(hours=4)
            expiry=min(t+3*STEP,session_end)
            for units in (2000,1000):
                reserve=abs(v.usd_value(j,units,stop+spread+(2*slip+fee+markup+carry)*PIP[j],max(1e-8,market-stop)))
                margin=float(units*(1 if v.USD[j]==1 else max(entry,market))/200)
                net=v.usd_value(j,units,abs(tp-entry)-(slip+fee+carry)*PIP[j],entry+stop)
                if reserve<=avail and net>=1 and net>=.5*reserve and sum(p.margin for p in rows)+margin<=.20*eq:
                    selected=Position(j,d,float(entry),float(sl),float(tp),units,reserve,margin,t,expiry);break
            if selected is None:blocks["min_lot_cost_risk_margin"]+=1;continue
            events["submitted"]+=1
            if policy=="market":
                fill(selected,t);eq=bal+mark(i,0)
            else:pending[j]=selected
        # Existing pending orders have reserved full risk and margin, including
        # concentration. A through-quote fill is only a model, not broker evidence.
        just_limit=set()
        if not hard and not daypaused:
            for j,p in list(pending.items()):
                o,h,l,c=executable(q,i,j,p.d,markup,True)
                buffer=max(.2,slip)*PIP[j]
                if limit_cross(p.d,p.entry,o,h,l,buffer):
                    fill(p,t);just_limit.add(j)
        # Adverse extremes simultaneously across positions are a deliberately
        # pessimistic exposure bound, not proof they happened at the same time.
        adverse=bal
        for j,p in active.items():
            o,h,l,c=executable(q,i,j,p.d,markup)
            adverse+=pnl(p,float(l if p.d>0 else h),t)
        intrabar_bound=max(intrabar_bound,(peak-adverse)/peak)
        # No intrabar cross-pair optimistic re-entry. Stops win ambiguous bars.
        for j,p in list(active.items()):
            o,h,l,c=executable(q,i,j,p.d,markup)
            px,why=close_bar(p,o,h,l,j in just_limit)
            if px is not None:settle(j,px,t,why)
        eq=bal+mark(i,3);guard(eq)
    open_mark=mark(hi-1,3)
    vals=[x[0] for x in trades];n=len(vals);wins=sum(x>0 for x in vals);losses=sum(x<0 for x in vals)
    gp=sum(max(0,x) for x in vals);gl=-sum(min(0,x) for x in vals)
    assert events["fills"]==n+len(active)
    assert events["submitted"]==events["fills"]+len(pending)+sum(x for k,x in events.items() if k.startswith("cancelled_") or k=="expired_unfilled")
    return dict(n=n,wins=wins,losses=losses,winPct=round(100*wins/n,3) if n else None,
        pf=round(gp/gl,4) if gl else None,netUSD=round(bal+open_mark-START,4),endEquity=round(bal+open_mark,4),
        maxDDPct=round(100*maxdd,4),adverseExtremeBoundPct=round(100*intrabar_bound,4),
        hard=hard,open=len(active),pending=len(pending),openMark=round(open_mark,4),
        avgWinLoss=round((gp/wins)/(gl/losses),4) if wins and losses else None,
        fillPct=round(100*events["fills"]/events["submitted"],3) if events["submitted"] else None,
        events=dict(events),blocks=dict(blocks),entriesByPair=dict(pairs),exitReasons=dict(Counter(x[2] for x in trades)))
def passes(m,n,profile):
    return m["n"]>=n and m["netUSD"]>0 and m["pf"] is not None and m["pf"]>=(1.2 if profile=="raw" else 1.05) and m["avgWinLoss"] is not None and m["avgWinLoss"]>=.5 and m["maxDDPct"]<=8 and not m["hard"]
def main():
    selftest()
    times,q,coverage=v.load();sig=r.signals(times,q)
    # Fix the R22 candidate; no choice of entry variant based on later periods.
    rows={}
    for policy in POLICIES:
        dev={p:{c:replay(times,q,sig,policy,c,p) for c in v.PROFILES} for p in ("dev1","dev2")}
        ok=all(passes(dev[p][c],20,c) for p in dev for c in v.PROFILES)
        rows[policy]={"development":dev,"eligible":ok,"rank":min(dev[p]["stress"]["netUSD"] for p in dev)}
        print("DEV",policy,"eligible",ok,"rank",rows[policy]["rank"],flush=True)
    good=[p for p in POLICIES if rows[p]["eligible"]]
    chosen=max(good,key=lambda p:rows[p]["rank"]) if good else None
    # Report comparison for all policies but never certify a post-hoc winner.
    for policy in POLICIES:
        row=rows[policy]
        row["checks"]={p:{c:replay(times,q,sig,policy,c,p) for c in v.PROFILES} for p in ("check1","check2","recent","continuous")}
        row["positiveScreen"]=policy==chosen and all(passes(row["checks"][p][c],25,c) for p in ("check1","check2") for c in v.PROFILES) and all(passes(row["checks"]["continuous"][c],80,c) for c in v.PROFILES)
        row["target80"]=row["positiveScreen"] and all(row["checks"][p][c]["winPct"]>=80 for p in ("check1","check2") for c in v.PROFILES) and all(row["checks"]["recent"][c]["n"]>=5 and row["checks"]["recent"][c]["netUSD"]>0 for c in v.PROFILES)
        for phase,profiles in row["checks"].items():
            for c,m in profiles.items():
                print("CHECK",policy,phase,c,json.dumps(m,separators=(",",":"),allow_nan=False),flush=True)
    report=dict(status="RESEARCH_ONLY",arm=ARM,rr=RR,seed=START,peakLowerBound=INITIAL_PEAK,initialFloor=INITIAL_PEAK*(1-DD),
                selected=chosen,qualified=[p for p in POLICIES if rows[p]["target80"]],coverage=coverage,policies=rows)
    Path("r23-results.json").write_text(json.dumps(report,indent=2,allow_nan=False))
    print("R23_SUMMARY",json.dumps({"selected":chosen,"qualified":report["qualified"],"policies":{k:{"eligible":v["eligible"],"positive":v["positiveScreen"],"target80":v["target80"]} for k,v in rows.items()}},separators=(",",":")),flush=True)
if __name__=="__main__":main()
