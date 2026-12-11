#!/usr/bin/env python3
"""R20: predeclared setup catalogue, independent chronological development and checks.
No broker orders. Per-symbol screening only; not a full account simulation."""
import argparse,bisect,datetime as dt,hashlib,importlib.util,json,math
from pathlib import Path
from functools import lru_cache
import numpy as np
root=Path(__file__).resolve().parents[1]
spec=importlib.util.spec_from_file_location("r19",root/"FxR19/train.py")
v=importlib.util.module_from_spec(spec);spec.loader.exec_module(v)
v.START=v.v.parse_time("2026-01-15")
P=v.v.parse_time
PHASES={"dev1":("2026-01-15","2026-04-01"),"dev2":("2026-04-01","2026-07-01"),"check1":("2026-07-01","2026-10-01"),"check2":("2026-10-01","2026-12-01"),"recent":("2026-12-01","2026-12-11")}
ARMS=("trend_impulse","trend_dip","range_rejection","exhaustion_reversal","trend_reclaim","break_followthrough")
WINDOWS={"all":(0,24),"asia":(0,8),"europe_us":(7,19)}
RRS=(1.,1.5)
def setup(arm,z):
    r1,r6,r12,ma,mc,mt,hc,ht,body,span,loc,_,_=z
    if not .12<=span<=1.65 or body<.04 or loc<.12:return False
    if arm=="trend_impulse":
        return ht>=.3 and mt>=.15 and ma>=.08 and r6>=.2 and .2<=body<=1.0 and loc>=.28
    if arm=="trend_dip":
        return ht>=.3 and mt>=.08 and r6<=-.20 and r12>=-.9 and r1>=.12 and loc>=.22
    if arm=="range_rejection":
        return abs(ht)<=.55 and abs(mt)<=.25 and r6<=-.35 and r12<=-.4 and r1>=.10 and loc>=.28
    if arm=="exhaustion_reversal":
        return r12<=-1.4 and r6<=-.7 and r1>=.18 and loc>=.32 and body>=.12
    if arm=="trend_reclaim":
        return ht>=.25 and mt>=.10 and mc>=0 and ma<=.02 and r1>=.15 and loc>=.25
    if arm=="break_followthrough":
        return ht>=.15 and mt>=.08 and ma>=.08 and r12>=.5 and r6>=.4 and r1>=.2 and body>=.2 and loc>=.32
    raise ValueError(arm)
def direction(arm,buy,sell):
    b=setup(arm,buy);s=setup(arm,sell)
    return 1 if b and not s else -1 if s and not b else 0
def metrics(trades,openmark,days):
    xs=[x[1] for x in trades];n=len(xs);w=sum(x>0 for x in xs);loss=sum(x<0 for x in xs)
    gp=sum(max(x,0) for x in xs);gl=-sum(min(x,0) for x in xs)
    eq=peak=dd=0.
    for x in xs+([openmark] if openmark is not None else []):
        eq+=x;peak=max(peak,eq);dd=max(dd,peak-eq)
    # Wilson interval is descriptive only; serially dependent trades reduce effective sample.
    lower=(w/n+1.96**2/(2*n)-1.96*math.sqrt((w/n)*(1-w/n)/n+1.96**2/(4*n*n)))/(1+1.96**2/n) if n else None
    return dict(n=n,wins=w,losses=loss,winPct=round(100*w/n,3) if n else None,
        wilsonLower=round(100*lower,3) if lower is not None else None,
        pf=round(gp/gl,4) if gl else None,netR=round(sum(xs)+(openmark or 0),5),meanR=round(sum(xs)/n,6) if n else None,
        ddR=round(dd,4),avgWinLoss=round((gp/w)/(gl/loss),4) if w and loss else None,
        open=0 if openmark is None else 1,openMarkR=round(openmark or 0,5),tradesPerDay=round(n/max(1,days),3))
def minimum(m,n,profile,pf=1.05):
    return m["n"]>=n and m["pf"] is not None and m["pf"]>=pf and m["netR"]>0 and m["avgWinLoss"] is not None and m["avgWinLoss"]>=.5 and m["ddR"]<=12
def main():
    ap=argparse.ArgumentParser();ap.add_argument("--symbol",choices=v.PAIRS,required=True);a=ap.parse_args()
    pip=.01 if a.symbol=="usdjpy" else .0001
    paths=[Path("data")/f"{a.symbol}-{side}.csv" for side in ("bid","ask")]
    q=v.pair(*(v.v.load(path) for path in paths));times=[x[0][0] for x in q]
    if times[0]>P("2026-01-04") or times[-1]<P("2026-12-10"):raise ValueError("incomplete date coverage")
    rows=v.prepare(q,pip)
    # Frozen candidate generation from completed bars; same signals before evaluating results.
    signals={arm:[] for arm in ARMS}
    for i,(stop,buy,sell) in rows.items():
        if not v.quote_ok(q,i,stop,pip):continue
        for arm in ARMS:
            d=direction(arm,buy,sell)
            if d:signals[arm].append((i,d,stop))
    @lru_cache(maxsize=None)
    def deal(i,d,stop,rr,hi,profile):
        slip,fee,carry=(x*pip for x in v.COSTS[profile]);b,a=q[i+1];t=b[0]
        entry=(a[1] if d>0 else b[1])+d*slip;sl=entry-d*stop;tp=entry+d*rr*stop
        denom=stop+slip+fee
        # Conservative actual-side gaps and same-bar stop-first; no session or time exit.
        for k in range(i+1,hi):
            x=q[k][0 if d>0 else 1];_,o,h,l,c=x
            px=None
            if d*(o-sl)<=0:px=o
            elif (l<=sl if d>0 else h>=sl):px=sl
            elif (h>=tp if d>0 else l<=tp):px=tp
            if px is not None:
                return k,(d*(px-entry)-slip-fee-carry*max(0,(x[0].date()-t.date()).days))/denom,True
        x=q[hi-1][0 if d>0 else 1]
        return hi-1,(d*(x[4]-entry)-slip-fee-carry*max(0,(x[0].date()-t.date()).days))/denom,False
    def replay(arm,rr,window,phase,profile):
        start,end=map(P,PHASES[phase]);lo=bisect.bisect_left(times,start);hi=bisect.bisect_left(times,end)
        if hi-lo<500:raise ValueError("incomplete segment")
        nexti=lo;trades=[];mark=None
        for i,d,stop in signals[arm]:
            if i<lo or i+1>=hi or i+1<nexti:continue
            hour=times[i+1].hour
            if not WINDOWS[window][0]<=hour<WINDOWS[window][1]:continue
            # Reject cost-heavy opportunities, without making expected win probability a gate.
            spread=q[i+1][1][1]-q[i+1][0][1]
            fee=v.COSTS[profile][1]*pip
            risk=stop+2*spread+2*pip+fee;net=rr*stop-(risk-stop)
            if net<.5*risk:continue
            k,x,closed=deal(i,d,stop,rr,hi,profile)
            if not closed:mark=x;break
            trades.append((k,x));nexti=k+4
        return metrics(trades,mark,(end-start).days)
    candidates=[]
    for arm in ARMS:
        for rr in RRS:
            for window in WINDOWS:
                dev={phase:{profile:replay(arm,rr,window,phase,profile) for profile in v.COSTS} for phase in ("dev1","dev2")}
                eligible=all(minimum(dev[phase][p],25,p,1.10 if p=="base" else 1.05) for phase in dev for p in v.COSTS)
                rank=min(dev[phase]["stress"]["meanR"] if dev[phase]["stress"]["meanR"] is not None else -100 for phase in dev)
                candidates.append(dict(arm=arm,rr=rr,window=window,development=dev,eligible=eligible,rank=rank))
    # Freeze one development-selected candidate per pair. If no eligible setup, only
    # a descriptive development leader is tested, not eligible for deployment.
    valid=[x for x in candidates if x["eligible"]]
    diverse=[x for x in candidates if min(x["development"][z]["stress"]["n"] for z in ("dev1","dev2"))>=25]
    selected=max(valid or diverse or candidates,key=lambda x:(x["rank"],min(x["development"][z]["stress"]["n"] for z in ("dev1","dev2"))))
    checks={phase:{p:replay(selected["arm"],selected["rr"],selected["window"],phase,p) for p in v.COSTS} for phase in ("check1","check2","recent")}
    # The research-only positive expectancy screen is NOT the user's 80% acceptance.
    positive=selected["eligible"] and all(minimum(checks[phase][p],50,p,1.10 if p=="base" else 1.05) for phase in ("check1","check2") for p in v.COSTS)
    target80=positive and all(checks[phase][p]["winPct"]>=80 for phase in ("check1","check2") for p in v.COSTS) and all(checks["recent"][p]["n"]>=10 and checks["recent"][p]["netR"]>0 for p in v.COSTS)
    result={"symbol":a.symbol,"rows":len(q),"candidateCount":len(candidates),"developmentEligible":len(valid),"selected":selected,"checks":checks,"positiveScreen":positive,"target80":target80,"candidates":candidates,"sha256":{p.name:hashlib.sha256(p.read_bytes()).hexdigest() for p in paths}}
    Path("results").mkdir(exist_ok=True);Path("results/"+a.symbol+".json").write_text(json.dumps(result,indent=2))
    print("R20_RESULT",a.symbol,json.dumps({k:v for k,v in result.items() if k not in ("candidates","sha256")},separators=(",",":")))
if __name__=="__main__":main()
