#!/usr/bin/env python3
"""V10: offline regularized expected-return research. No broker connection, no orders."""
import argparse,bisect,datetime as dt,json,math,statistics,sys
from collections import defaultdict
from pathlib import Path
import numpy as np
import importlib.util
root=Path(__file__).resolve().parent.parent
sys.path.insert(0,str(root/"v8-strategy-lab"))
from lab import load,parse_time,agg,ema,atr,rsi
spec=importlib.util.spec_from_file_location("v9_quote_helpers",root/"v9-quote-lab"/"lab.py")
v9=importlib.util.module_from_spec(spec)
spec.loader.exec_module(v9)
pair,exit_level=v9.pair,v9.exit_level
PIP=.0001
FIVE=dt.timedelta(minutes=5)
HORIZONS=(6,24)
THRESHOLDS=(.05,.15,.30)
COSTS={"base":(.25,.60),"stress":(.75,1.20)}
PERIODS={"train":("2023-02-01","2023-07-01"),"cal":("2024-02-01","2024-07-01"),"hold":("2025-08-01","2025-12-01")}
def prepare(q):
    b=[z[2] for z in q];m=agg(b,15);h=agg(b,60)
    mc=[x[4] for x in m];hc=[x[4] for x in h];c=np.array([x[4] for x in b])
    mf,ms,ma,mr=ema(mc,20),ema(mc,50),atr(m),rsi(mc)
    hf,hs,ha=ema(hc,20),ema(hc,50),atr(h)
    mt=[x[0]+dt.timedelta(minutes=15) for x in m];ht=[x[0]+dt.timedelta(hours=1) for x in h]
    rows={};continuous=0
    for i,x in enumerate(b):
        t=x[0]+FIVE
        continuous=continuous+1 if i and x[0]-b[i-1][0]==FIVE else 1
        if i<100 or continuous<25 or t.weekday()>=5 or not 7<=t.hour<19:continue
        j=bisect.bisect_right(mt,t)-1;k=bisect.bisect_right(ht,t)-1
        if j<100 or k<150 or t-mt[j]>=dt.timedelta(minutes=15) or t-ht[k]>=dt.timedelta(hours=1):continue
        a=ma[j];aa=ha[k]
        if not a>0 or not aa>0:continue
        _,o,hi,lo,close=x
        spread=(q[i][1][4]-q[i][0][4])/PIP
        if not 0<=spread<=1.5:continue
        hh=max(z[2] for z in b[i-23:i+1]);ll=min(z[3] for z in b[i-23:i+1])
        if hh<=ll:continue
        hour=t.hour+t.minute/60
        f=np.array([
            *((close-c[i-d])/a for d in (1,3,6,12,24)),
            (mf[j]-ms[j])/a,(mc[j]-mf[j])/a,(hf[k]-hs[k])/aa,(hc[k]-hf[k])/aa,
            (mr[j]-50)/25,(close-o)/a,(hi-lo)/a,
            (close-ll)/(hh-ll)-.5,(hh-ll)/a,
            float(np.std(np.diff(c[i-24:i+1]))/a),a/aa,spread,
            math.sin(2*math.pi*hour/24),math.cos(2*math.pi*hour/24)
        ],dtype=float)
        if np.all(np.isfinite(f)):rows[i]=(f,max(8,1.3*a/PIP))
    return rows
def bounds(q,phase):
    start,end=map(parse_time,PERIODS[phase]);times=[z[0][0] for z in q]
    lo=bisect.bisect_left(times,start);hi=bisect.bisect_left(times,end)
    if hi-lo<8000:raise ValueError("insufficient paired candles in "+phase)
    return lo,hi
def deal(q,i,d,stop,horizon,profile,hi):
    """Decision at end of i; next adjacent open only; no cross-boundary labels."""
    slip,fee=COSTS[profile];j=i+1
    if j>=hi or j+horizon>=hi or q[j][0][0]-q[i][0][0]!=FIVE:return None
    b,a,_=q[j];t0=b[0]
    if t0.weekday()>=5 or not 7<=t0.hour<19:return None
    spread=(a[1]-b[1])/PIP
    if not 0<=spread<=min(1.5,stop*.2):return None
    e=(a[1] if d>0 else b[1])+d*slip*PIP
    sl=e-d*stop*PIP;tp=e+d*1.5*stop*PIP
    for k in range(j,hi):
        b,a,_=q[k];t=b[0];x=b if d>0 else a
        if t-t0>=horizon*FIVE or t.date()!=t0.date() or t.hour>=20:
            px=x[1];reason="time"
        else:px,reason=exit_level(x,d,sl,tp)
        if px is not None:
            pp=d*(px-e)/PIP-slip-fee
            return k,pp,pp/(stop+slip+fee),t,reason
    return None
def fit(X,y):
    X=np.asarray(X,dtype=float);y=np.asarray(y,dtype=float)
    if len(y)<500:raise ValueError("too few training labels")
    mu=X.mean(axis=0);sd=X.std(axis=0);sd=np.where(sd<1e-9,1.,sd)
    z=np.clip((X-mu)/sd,-5,5);z=np.column_stack([np.ones(len(z)),z])
    # fixed regularization; not tuned on validation or test
    penalty=np.eye(z.shape[1])*len(y)*.05;penalty[0,0]=0
    coef=np.linalg.solve(z.T@z+penalty,z.T@y)
    return {"mean":mu.tolist(),"sd":sd.tolist(),"coef":coef.tolist(),"n":len(y),"target_mean":float(y.mean())}
def score(model,x):
    z=np.clip((x-np.asarray(model["mean"]))/np.asarray(model["sd"]),-5,5)
    c=model["coef"];return float(c[0]+z@np.asarray(c[1:]))
def train(q,rows,lo,hi):
    out={}
    for h in HORIZONS:
        for d in (-1,1):
            X=[];y=[]
            for i in range(lo,hi-1,3):
                if i not in rows:continue
                x,stop=rows[i];z=deal(q,i,d,stop,h,"base",hi)
                if z is not None:X.append(x);y.append(z[2])
            m=fit(X,y);out[f"{h}:{d}"]=m
            print("TRAIN",h,d,"labels",m["n"],"meanR",round(m["target_mean"],5))
    return out
def walk(q,rows,models,lo,hi,h,threshold,profile):
    i=lo;out=[]
    while i<hi-1:
        if i not in rows:i+=1;continue
        x,stop=rows[i]
        d=max((-1,1),key=lambda side:score(models[f"{h}:{side}"],x))
        pred=score(models[f"{h}:{d}"],x)
        if pred<threshold:i+=1;continue
        z=deal(q,i,d,stop,h,profile,hi)
        if z is None:i+=1;continue
        end,pp,r,t,reason=z;out.append((pp,r,t,pred));i=end+1
    return out
def metrics(out):
    n=len(out);rs=[x[1] for x in out];pips=[x[0] for x in out];g=sum(x for x in pips if x>0);l=-sum(x for x in pips if x<0)
    bal=peak=100.;dd=0.;months=defaultdict(float);weeks=defaultdict(list)
    for pp,r,t,pred in out:
        pl=bal*.01*r;bal+=pl;peak=max(peak,bal);dd=max(dd,1-bal/peak);months[t.strftime("%Y-%m")]+=pl
        iso=t.isocalendar();weeks[(iso.year,iso.week)].append(r)
    # Bootstrap calendar-week clusters. Descriptive interval only, not proof of independence.
    low=None
    if len(weeks)>=8:
        pairs=np.array([(sum(v),len(v)) for v in weeks.values()])
        rng=np.random.default_rng(20261205);ix=rng.integers(0,len(pairs),(2000,len(pairs)))
        sm=pairs[ix].sum(axis=1);low=float(np.quantile(sm[:,0]/sm[:,1],.05))
    return {"n":n,"winPct":round(100*sum(r>0 for r in rs)/n,2) if n else 0,
            "pf":round(g/l,4) if l else (999 if g else 0),"meanR":round(float(np.mean(rs)),6) if n else 0,
            "netPips":round(sum(pips),2),"end":round(bal,2),"closedDD":round(100*dd,2),
            "weeks":len(weeks),"lower90":round(low,6) if low is not None else None,
            "positiveMonths":sum(v>0 for v in months.values())}
def gate(a):
    b,s=a["base"],a["stress"]
    return (b["n"]>=100 and s["n"]>=100 and b["pf"]>=1.2 and s["pf"]>=1.05 and
            b["meanR"]>0 and s["meanR"]>0 and max(b["closedDD"],s["closedDD"])<=15 and
            b["positiveMonths"]>=3 and s["lower90"] is not None and s["lower90"]>0)
def evaluate(q,rows,models,lo,hi,h,th):
    return {c:metrics(walk(q,rows,models,lo,hi,h,th,c)) for c in COSTS}
def selftest():
    t=parse_time("2025-01-06T10:00:00Z")
    def bar(k,o,h,l,c):return (t+k*FIVE,o,h,l,c)
    q=[(bar(k,1.1,1.102,1.098,1.1),bar(k,1.1001,1.1021,1.0981,1.1001),bar(k,1.10005,1.10205,1.09805,1.10005)) for k in range(10)]
    z=deal(q,0,1,8,6,"base",10)
    assert z and z[0]==1 and z[4]=="stop" and z[2]<0
    assert deal(q,4,1,8,6,"base",10) is None
    assert deal(q[:1]+q[2:],0,1,8,6,"base",9) is None
    m=fit(np.arange(600).reshape(-1,1),np.linspace(-1,1,600))
    assert score(m,np.array([500]))>score(m,np.array([100]))
    print("SELFTEST PASS: causal entry, ambiguous stop-first, data gaps, split boundary, ridge model")
def main():
    p=argparse.ArgumentParser();p.add_argument("--data",required=True);p.add_argument("--phase",required=True,choices=PERIODS);a=p.parse_args()
    selftest();root=Path(a.data);phase=a.phase
    if phase=="hold":
        selection=json.loads(Path("selection.json").read_text())
        if selection["selected"] is None:
            print("HOLDOUT SEALED: no calibration candidate; no model promoted and no holdout evaluation.")
            return
    q=pair(load(root/f"{phase}-bid.csv"),load(root/f"{phase}-ask.csv"));rows=prepare(q);lo,hi=bounds(q,phase)
    print("PERIOD",phase,hi-lo,"feature rows",sum(lo<=i<hi for i in rows))
    if phase=="train":
        models=train(q,rows,lo,hi);Path("models.json").write_text(json.dumps(models))
        return
    models=json.loads(Path("models.json").read_text())
    if phase=="cal":
        results=[];eligible=[]
        for h in HORIZONS:
            for th in THRESHOLDS:
                r=evaluate(q,rows,models,lo,hi,h,th)
                row={"h":h,"threshold":th,"result":r,"pass":gate(r)}
                results.append(row)
                if row["pass"]:eligible.append(row)
                print("RESULT CAL",json.dumps(row,separators=(",",":")))
        chosen=max(eligible,key=lambda row:row["result"]["stress"]["meanR"]) if eligible else None
        Path("selection.json").write_text(json.dumps({"selected":chosen,"all_calibration":results}))
        print("LOCKED_SELECTION",json.dumps(chosen,separators=(",",":")))
    else:
        chosen=selection["selected"];r=evaluate(q,rows,models,lo,hi,chosen["h"],chosen["threshold"])
        print("RESULT HOLDOUT",json.dumps(r,separators=(",",":")));print("HOLDOUT_GATE",gate(r))
    print("OFFLINE RESEARCH ONLY: no cBot, no orders, no authorization.")
if __name__=="__main__":main()
