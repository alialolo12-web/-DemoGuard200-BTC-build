#!/usr/bin/env python3
"""V11 offline multi-pair regime and trailing-stop lab. No orders or broker access."""
import argparse,bisect,datetime as dt,importlib.util,json,math,statistics,sys
from pathlib import Path
from collections import defaultdict
root=Path(__file__).resolve().parent.parent
sys.path.insert(0,str(root/"v8-strategy-lab"))
from lab import load,parse_time,agg,ema,atr,rsi
spec=importlib.util.spec_from_file_location("v9_helpers",root/"v9-quote-lab"/"lab.py")
v9=importlib.util.module_from_spec(spec);spec.loader.exec_module(v9)
pair,exit_level=v9.pair,v9.exit_level
PIP=.0001
FIVE=dt.timedelta(minutes=5)
PAIRS=("eurusd","gbpusd","audusd")
NAMES=("M5-control","Trend-retest","Range-sweep","Regime-switch","Regime-trailing")
COSTS={"base":(.25,.60),"stress":(.75,1.20)}
def prepare(q):
    b=[z[2] for z in q];m=agg(b,15);h=agg(b,60)
    c=[z[4] for z in b];mc=[z[4] for z in m];hc=[z[4] for z in h]
    f,s=ema(c,9),ema(c,20);mf,ms,ma=ema(mc,20),ema(mc,50),atr(m)
    hf,hs,ha=ema(hc,20),ema(hc,50),atr(h);rs=rsi(c)
    mt=[z[0]+dt.timedelta(minutes=15) for z in m];ht=[z[0]+dt.timedelta(hours=1) for z in h]
    out={n:[] for n in NAMES};continuous=0
    for i,x in enumerate(b):
        t=x[0]+FIVE
        continuous=continuous+1 if i and x[0]-b[i-1][0]==FIVE else 1
        if i<100 or continuous<25 or t.weekday()>=5 or not 7<=t.hour<19:continue
        j=bisect.bisect_right(mt,t)-1;k=bisect.bisect_right(ht,t)-1
        if j<100 or k<150 or t-mt[j]>=dt.timedelta(minutes=15) or t-ht[k]>=dt.timedelta(hours=1):continue
        a=ma[j];aa=ha[k]
        if not a>0 or not aa>0:continue
        _,o,hi,lo,cl=x;prev=b[i-1];pc=prev[4];rng=hi-lo
        if rng<=0:continue
        d=1 if mf[j]>ms[j] and mc[j]>mf[j] else -1 if mf[j]<ms[j] and mc[j]<mf[j] else 0
        if d and d*(f[i]-s[i])>0 and d*(cl-f[i])>0 and d*(cl-o)>0 and (d*(pc-f[i-1])<=0 or (cl>prev[2] if d>0 else cl<prev[3])):
            out["M5-control"].append((i,d,max(5,1.5*a/PIP),1.5,0,False))
        # Frozen regime discriminator uses completed H1 separation and M15 alignment.
        regime=abs(hf[k]-hs[k])/aa
        aligned=(d!=0 and d*(hf[k]-hs[k])>0 and d*(hc[k]-hf[k])>0 and d*(mf[j]-ms[j])>=.15*a)
        tr=None;rg=None
        if regime>=.35 and aligned:
            tested=lo<=s[i] if d>0 else hi>=s[i]
            broke=cl>prev[2] if d>0 else cl<prev[3]
            if tested and broke and d*(cl-o)>=.25*rng and d*(cl-s[i])>0 and abs(cl-s[i])<=.85*a:
                tr=(i,d,max(10,1.5*a/PIP),2.,36,False)
                out["Trend-retest"].append(tr)
        if regime<.35 and abs(mf[j]-ms[j])<=.5*a:
            upper=max(z[2] for z in b[i-12:i]);lower=min(z[3] for z in b[i-12:i])
            buy=lo<lower and cl>lower and cl>o and (cl-lo)>=.65*rng and rs[i-1]<40
            sell=hi>upper and cl<upper and cl<o and (hi-cl)>=.65*rng and rs[i-1]>60
            if buy!=sell:
                d=1 if buy else -1
                rg=(i,d,max(8,1.25*a/PIP),1.4,24,False)
                out["Range-sweep"].append(rg)
        chosen=tr or rg
        if chosen:
            out["Regime-switch"].append(chosen)
            out["Regime-trailing"].append((*chosen[:-1],True))
    return out
def bounds(q,phase):
    year=2023 if phase=="dev" else 2024
    ts=[z[0][0] for z in q]
    lo=bisect.bisect_left(ts,parse_time(f"{year}-02-01"));hi=bisect.bisect_left(ts,parse_time(f"{year}-07-01"))
    if hi-lo<8000:raise ValueError("insufficient quotes after warmup")
    return lo,hi
def trail_stop(d,e,sl,st,favorable,slip,fee):
    # All inputs come from a previously completed, executable-side bar.
    # Stop changes become active at the next available bar only.
    if favorable<.8*st:return sl
    candidate=e+d*(slip+fee)*PIP
    if favorable>=1.2*st:
        candidate=e+d*max(slip+fee,favorable-.8*st)*PIP
    return max(sl,candidate) if d>0 else min(sl,candidate)
def deal(q,s,hi,profile):
    i,d,st,rr,life,trail=s;slip,fee=COSTS[profile];j=i+1
    if j>=hi or q[j][0][0]-q[i][0][0]!=FIVE:return None
    b,a,_=q[j];t0=b[0];spread=(a[1]-b[1])/PIP
    if not 0<=spread<=min(1.5,st*.2) or t0.weekday()>=5 or not 7<=t0.hour<19:return None
    e=(a[1] if d>0 else b[1])+d*slip*PIP
    sl=e-d*st*PIP;tp=e+d*rr*st*PIP;favorable=0.;worst=0.;denom=st+slip+fee
    for k in range(j,hi):
        b,a,_=q[k];x=b if d>0 else a;t=b[0]
        if trail and k>j:sl=trail_stop(d,e,sl,st,favorable,slip,fee)
        if t.date()!=t0.date() or t.hour>=20 or (life and t-t0>=life*FIVE):
            px=x[1];reason="time"
        else:
            px,reason=exit_level(x,d,sl,tp)
        # Conservative executable adverse excursion up to stop; ambiguous bars stop first.
        adverse=x[1] if reason=="time" else min(x[1],max(x[3],sl)) if d>0 else max(x[1],min(x[2],sl))
        worst=min(worst,(d*(adverse-e)/PIP-slip-fee)/denom)
        if px is not None:
            pp=d*(px-e)/PIP-slip-fee
            return (t0,t,pp,pp/denom,worst,reason,spread,st)
        favorable=max(favorable,d*((x[2] if d>0 else x[3])-e)/PIP)
    # Explicit terminal liquidation, not a silently omitted losing trade.
    b,a,_=q[hi-1];x=b if d>0 else a;pp=d*(x[4]-e)/PIP-slip-fee
    return (t0,x[0],pp,pp/denom,worst,"sample-end",spread,st)
def candidates(q,signals,lo,hi,profile,symbol):
    out={}
    for name,ss in signals.items():
        rows=[]
        for s in ss:
            if not lo<=s[0]<hi-1:continue
            z=deal(q,s,hi,profile)
            if z is not None:rows.append((symbol,*z))
        out[name]=rows
    return out
def schedule(rows):
    # One position globally. Tie-break uses only known opening spread/risk and fixed symbol order,
    # never future returns or close times. Block reentry in the same M5 bar as a close.
    out=[];free=None
    for z in sorted(rows,key=lambda x:(x[1],x[7]/x[8],x[0])):
        if free is not None and z[1]<=free:continue
        out.append(z);free=z[2]
    return out
def metrics(rows):
    n=len(rows);win=sum(z[3]>0 for z in rows);g=sum(z[3] for z in rows if z[3]>0);l=-sum(z[3] for z in rows if z[3]<0)
    bal=peak=100.;dd=0.;months=defaultdict(float);days=defaultdict(int);pairs=defaultdict(lambda:[0,0.]);reasons=defaultdict(int)
    for symbol,t0,t,pp,r,worst,reason,spread,stop in rows:
        dd=max(dd,1-(bal+bal*.01*worst)/peak)
        pl=bal*.01*r;bal+=pl;peak=max(peak,bal);dd=max(dd,1-bal/peak)
        months[t.strftime("%Y-%m")]+=pl;days[t0.date()]+=1;pairs[symbol][0]+=1;pairs[symbol][1]+=pp;reasons[reason]+=1
    return dict(n=n,winPct=round(100*win/n,2) if n else 0,pf=round(g/l,4) if l else (999 if g else 0),meanR=round(statistics.mean(z[4] for z in rows),6) if n else 0,netPips=round(sum(z[3] for z in rows),2),end=round(bal,2),dd=round(100*dd,2),maxDaily=max(days.values(),default=0),positiveMonths=sum(v>0 for v in months.values()),pairs={k:{"n":v[0],"pips":round(v[1],2)} for k,v in pairs.items()},reasons=dict(reasons))
def gate(r):
    b,s=r["base"],r["stress"]
    return b["n"]>=100 and s["n"]>=100 and b["pf"]>=1.2 and s["pf"]>=1.05 and b["meanR"]>0 and s["meanR"]>0 and max(b["dd"],s["dd"])<=15 and b["positiveMonths"]>=3
def selftest():
    assert abs(trail_stop(1,1.1,1.099,10,7,.25,.6)-1.099)<1e-10
    assert abs(trail_stop(1,1.1,1.099,10,8,.25,.6)-1.100085)<1e-10
    assert abs(trail_stop(-1,1.1,1.101,10,15,.25,.6)-1.0993)<1e-10
    assert trail_stop(1,1.1,1.1009,10,10,.25,.6)==1.1009
    t=parse_time("2024-02-01T10:00:00Z")
    def z(sym,k,j,pp,sp):return (sym,t+k*FIVE,t+j*FIVE,pp,pp/10,-1,"stop",sp,10)
    a=z("eurusd",0,2,-10,.2);b=z("gbpusd",0,1,100,.3);c=z("audusd",2,3,100,.1);d=z("audusd",3,4,10,.1)
    assert schedule([b,c,d,a])==[a,d]
    assert metrics([a,d])["n"]==2
    print("SELFTEST PASS: trailing activation, no stop loosening, causal tie-break, global position lock")
def main():
    p=argparse.ArgumentParser();p.add_argument("--data",required=True);a=p.parse_args();selftest()
    root=Path(a.data);allres={}
    for phase in ("dev","check"):
        pooled={c:{n:[] for n in NAMES} for c in COSTS}
        for sym in PAIRS:
            prefix=("train" if phase=="dev" else "cal") if sym=="eurusd" else f"{phase}-{sym}"
            q=pair(load(root/f"{prefix}-bid.csv"),load(root/f"{prefix}-ask.csv"))
            lo,hi=bounds(q,phase);signals=prepare(q)
            print("PERIOD",phase,sym,hi-lo,"signals",json.dumps({k:len(v) for k,v in signals.items()}))
            for profile in COSTS:
                rr=candidates(q,signals,lo,hi,profile,sym)
                for name in NAMES:
                    pooled[profile][name].extend(rr[name])
                    print("PAIR_RESULT",phase,sym,name,profile,json.dumps(metrics(schedule(rr[name])),separators=(",",":")))
        res={}
        for name in NAMES:
            res[name]={c:metrics(schedule(pooled[c][name])) for c in COSTS}
            print("PORTFOLIO",phase,name,json.dumps(res[name],separators=(",",":")),"gate",gate(res[name]))
        allres[phase]=res
        if phase=="dev":
            passed=[n for n in NAMES if gate(res[n])]
            selected=max(passed,key=lambda n:res[n]["stress"]["meanR"]) if passed else None
            Path("v11-selection.json").write_text(json.dumps({"selected":selected,"passed":passed}))
            print("LOCKED_SELECTION",selected or "NONE")
    print("CHECK_GATE",bool(selected and gate(allres["check"][selected])),"locked",selected or "NONE")
    print("OFFLINE ONLY. No portfolio deployment or broker execution verified. Independent later data remains sealed.")
if __name__=="__main__":main()
