#!/usr/bin/env python3
"""R22 fixed session-range hypotheses, synchronized portfolio and matched controls.
No broker orders. Use the identical pinned 2026 R21 M15 bid/ask bars.
Previously researched periods are NOT independently untouched holdout data."""
from pathlib import Path
import importlib.util,datetime as dt,json,math
from collections import Counter
from zoneinfo import ZoneInfo
import numpy as np
spec=importlib.util.spec_from_file_location("r21",Path(__file__).resolve().parents[1]/"research-r21/lab.py")
v=importlib.util.module_from_spec(spec);spec.loader.exec_module(v)
P=v.P;STEP=v.STEP
ZONES={"london":ZoneInfo("Europe/London"),"new_york":ZoneInfo("America/New_York")}
ARMS=("session_break","session_retest","failed_break")
CONFIGS=[(f"{session}_{arm}",rr) for session in ZONES for arm in ARMS for rr in (1.,1.5)]
PHASES=v.PHASES
def session_open(day,session):
    return dt.datetime.combine(day,dt.time(8),ZONES[session]).astimezone(dt.timezone.utc)
def match(arm,d,close,op,hi,lo,prev,prevhi,prevlo,upper,lower,atr,trend):
    edge=upper if d>0 else lower
    excursion=d*(close-edge);before=d*(prev-edge)
    span=hi-lo
    if not (.20*atr<=span<=2.0*atr) or span<=0:return None
    body=d*(close-op);loc=d*(close-(hi+lo)/2)/span
    if body<.08*atr or loc<.15:return None
    if arm=="session_break":
        if before<=0 and .06*atr<=excursion<=.85*atr and d*trend>=.15*atr:
            return excursion/atr+d*trend/atr*.15
    elif arm=="session_retest":
        near=(lo<=edge+.15*atr and lo>=edge-.35*atr) if d>0 else (hi>=edge-.15*atr and hi<=edge+.35*atr)
        if before>=.08*atr and near and .06*atr<=excursion<=.85*atr and d*trend>=.1*atr:
            return excursion/atr+d*trend/atr*.15
    elif arm=="failed_break":
        # d=+1 after a sweep below lower, d=-1 after a sweep above upper.
        opposite=lower if d>0 else upper
        swept=(lo<lower-.06*atr or prevlo<lower-.06*atr) if d>0 else (hi>upper+.06*atr or prevhi>upper+.06*atr)
        recovery=d*(close-opposite)
        if swept and .06*atr<=recovery<=.9*atr and lower<=close<=upper and abs(trend)<=1.4*atr:
            return recovery/atr+loc
    return None
def signals(times,q):
    lookup={t:i for i,t in enumerate(times)}
    b=q[:,:,0,:];C=b[:,:,3];O=b[:,:,0];H=b[:,:,1];L=b[:,:,2]
    tr=np.maximum(H-L,np.maximum(abs(H-np.roll(C,1,axis=0)),abs(L-np.roll(C,1,axis=0))))
    out={}
    for i,t in enumerate(times):
        if i<100 or t.weekday()>=5 or t.hour>=17 and t.weekday()==4:continue
        if times[i-1]!=t-STEP or times[i-2]!=t-2*STEP or times[i-16]!=t-16*STEP:continue
        atr=np.maximum(tr[i-16:i].mean(axis=0),4*v.PIP)
        # Previous four hours of completed closes, split into two moving averages.
        trend=C[i-8:i].mean(axis=0)-C[i-16:i-8].mean(axis=0)
        for session,zone in ZONES.items():
            so=session_open(t.astimezone(zone).date(),session)
            if not so+STEP<=t<so+dt.timedelta(hours=4):continue
            refidx=[lookup.get(so-dt.timedelta(hours=3)+k*STEP) for k in range(12)]
            if any(k is None or k>=i for k in refidx):continue
            high=H[refidx].max(axis=0);low=L[refidx].min(axis=0)
            for arm in ARMS:
                rows=[]
                for j in range(7):
                    a=float(atr[j]);width=float(high[j]-low[j])
                    if not 2*a<=width<=9*a:continue
                    for d in (1,-1):
                        score=match(arm,d,float(C[i-1,j]),float(O[i-1,j]),float(H[i-1,j]),float(L[i-1,j]),float(C[i-2,j]),float(H[i-2,j]),float(L[i-2,j]),float(high[j]),float(low[j]),a,float(trend[j]))
                        if score is None:continue
                        # Fixed volatility stop independent of the subsequent outcome.
                        stop=float(max(15*v.PIP[j],2*a))
                        if stop>40*v.PIP[j]:continue
                        rows.append((float(score),j,d,stop))
                if rows:out.setdefault(i,{})[f"{session}_{arm}"]=sorted(rows,key=lambda x:(-x[0],x[1],x[2]))
    return out
def paired_control(times,q,sig,arm,phase):
    """Same signal times, original vs reversed direction, 1R equal gross levels.
    Non-overlap NOT enforced: diagnostic only; no sizing or account P&L.
    Up to 48 hours of observations; unresolved excluded from win % and reported.
    Midpoint is counterfactual zero friction, not tradable. Raw/stress use same
    candidate timestamps; spread, slippage, fee and carry change barrier hits."""
    start,end=map(P,PHASES[phase]);endidx=next((i for i,t in enumerate(times) if t>=end),len(times))
    result={}
    for mode in ("mid","raw","stress"):
        for orientation in (1,-1):
            vals=[];unresolved=0
            for i,arms in sig.items():
                if not start<=times[i]<end or arm not in arms:continue
                # At most one candidate per decision for the diagnostic; highest pretrade rank.
                _,j,d,stop=arms[arm][0];d*=orientation
                if mode=="mid":
                    slip=fee=markup=carry=0.;entry=float(q[i,j,:,0].mean())
                else:
                    slip,fee,markup,carry=v.PROFILES[mode]
                    entry=float(q[i,j,1 if d>0 else 0,0]+d*(slip+markup/2)*v.PIP[j])
                sl=entry-d*stop;tp=entry+d*stop;closed=False
                for k in range(i,endidx):
                    if times[k]>times[i]+dt.timedelta(hours=48):break
                    o,h,l,c=q[k,j].mean(axis=0) if mode=="mid" else q[k,j,0 if d>0 else 1]
                    if d*(o-sl)<=0:px=o
                    elif (l<=sl if d>0 else h>=sl):px=sl
                    elif (h>=tp if d>0 else l<=tp):px=tp
                    else:continue
                    net=d*(px-entry)-(slip+markup/2+fee+carry*max(0,(times[k].date()-times[i].date()).days))*v.PIP[j]
                    vals.append(float(net/stop));closed=True;break
                if not closed:unresolved+=1
            n=len(vals);w=sum(x>0 for x in vals);g=sum(max(x,0) for x in vals);loss=-sum(min(x,0) for x in vals)
            result[f"{mode}_{'original' if orientation==1 else 'reverse'}"]={"n":n,"wins":w,"winPct":round(100*w/n,3) if n else None,"meanR":round(sum(vals)/n,5) if n else None,"pf":round(g/loss,4) if loss else None,"unresolved":unresolved}
    return result
def selftest():
    assert session_open(dt.date(2026,1,15),"london").hour==8
    assert session_open(dt.date(2026,7,15),"london").hour==7
    assert session_open(dt.date(2026,1,15),"new_york").hour==13
    assert session_open(dt.date(2026,7,15),"new_york").hour==12
    assert match("session_break",1,10.2,9.9,10.25,9.85,9.95,10,9.8,10,8,1,.3) is not None
    assert match("session_break",1,10.2,9.9,10.25,9.85,10.1,10.2,9.8,10,8,1,.3) is None
    assert match("failed_break",1,8.3,8,8.4,7.8,7.95,8.1,7.7,10,8,1,.2) is not None
    print("SELFTEST PASS session DST, first break, false break",flush=True)
def main():
    selftest()
    times,q,coverage=v.load();sig=signals(times,q)
    rows=[]
    for arm,rr in CONFIGS:
        dev={p:{c:v.replay(times,q,sig,arm,rr,c,p) for c in v.PROFILES} for p in ("dev1","dev2")}
        ok=all(v.eligible(dev[p][c],20,c) for p in dev for c in v.PROFILES)
        row=dict(arm=arm,rr=rr,development=dev,eligible=ok,rank=min(dev[p]["stress"]["netUSD"] for p in dev))
        rows.append(row)
        print("DEV",arm,rr,"PASS",ok,"MIN_STRESS_NET",row["rank"],"CLOSED",[dev[p][c]["n"] for p in dev for c in v.PROFILES],flush=True)
    passing=[r for r in rows if r["eligible"]]
    enough=[r for r in rows if all(r["development"][p][c]["n"]>=20 for p in ("dev1","dev2") for c in v.PROFILES)]
    chosen=max(passing or enough or rows,key=lambda x:x["rank"])
    checks={p:{c:v.replay(times,q,sig,chosen["arm"],chosen["rr"],c,p) for c in v.PROFILES} for p in ("check1","check2","recent")}
    positive=chosen["eligible"] and all(v.eligible(checks[p][c],25,c) for p in ("check1","check2") for c in v.PROFILES)
    target80=positive and all(checks[p][c]["winPct"]>=80 for p in ("check1","check2") for c in v.PROFILES) and all(checks["recent"][c]["n"]>=5 and checks["recent"][c]["netUSD"]>0 for c in v.PROFILES)
    diagnostics={p:paired_control(times,q,sig,chosen["arm"],p) for p in ("check1","check2","recent")}
    out=dict(status="RESEARCH_ONLY",coverage=coverage,candidateCount=len(rows),signalBars=len(sig),developmentEligible=len(passing),chosen=chosen,checks=checks,positiveScreen=positive,target80=target80,pairedControls=diagnostics,development=rows)
    Path("r22-results.json").write_text(json.dumps(out,indent=2,allow_nan=False))
    print("R22_RESULT",json.dumps({k:x for k,x in out.items() if k not in ("coverage","development")},separators=(",",":"),allow_nan=False),flush=True)
if __name__=="__main__":main()
