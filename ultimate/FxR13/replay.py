#!/usr/bin/env python3
"""Frozen R13 continuation signal screen; reused bid/ask M5 quotes, not broker execution or portfolio simulation."""
import sys,bisect,datetime as dt,json,math,statistics
from pathlib import Path
import importlib.util
spec=importlib.util.spec_from_file_location("r12_v11_helpers",Path(__file__).resolve().parents[2]/"audit"/"v11-regime-lab"/"lab.py")
v=importlib.util.module_from_spec(spec);spec.loader.exec_module(v)
PIP=.0001
FIVE=dt.timedelta(minutes=5)
def prepare(q):
    b=[x[0] for x in q];m=v.agg(b,15)
    f,s=v.ema([x[4] for x in b],9),v.ema([x[4] for x in b],20)
    tf,ts,atr=v.ema([x[4] for x in m],20),v.ema([x[4] for x in m],50),v.atr(m)
    mt=[x[0]+dt.timedelta(minutes=15) for x in m];out=[]
    for i in range(101,len(b)-1):
        t=b[i][0]+FIVE
        if b[i][0]-b[i-1][0]!=FIVE or b[i+1][0]!=t or t.weekday()>=5 or not 7<=t.hour<(18 if t.weekday()==4 else 19):continue
        j=bisect.bisect_right(mt,t)-1
        if j<100 or t-mt[j]>=dt.timedelta(minutes=15) or m[j][0]-m[j-1][0]!=dt.timedelta(minutes=15):continue
        a=atr[j];_,o,h,l,c=b[i];_,po,ph,pl,pc=b[i-1];span=h-l
        if not all(math.isfinite(x) and x>0 for x in (a,o,h,l,c,ph,pl,pc,tf[j],ts[j],tf[j-1],f[i],s[i],f[i-1],m[j][4])):continue
        body=abs(c-o)
        if span<=0 or h<max(o,c) or l>min(o,c) or ph<pl or not pl<=pc<=ph or abs(tf[j]-ts[j])<.15*a:continue
        d=1 if tf[j]>ts[j] and m[j][4]>tf[j] and tf[j]>tf[j-1] else -1 if tf[j]<ts[j] and m[j][4]<tf[j] and tf[j]<tf[j-1] else 0
        if not d or d*(f[i]-s[i])<=0 or d*(c-f[i])<=0 or d*(c-o)<=0 or abs(c-f[i])>.8*a:continue
        arm=None
        if .15*a<=span<=1.5*a and body>=.45*span:
            arm="TREND_RECLAIM" if d*(pc-f[i-1])<=0 else "TREND_BREAKOUT" if (c>ph if d>0 else c<pl) else None
        if arm is None and .10*a<=span<=1.5*a and body>=.35*span and d*(c-pc)>=.05*a and ((c-l)/span if d>0 else (h-c)/span)>=.70:
            arm="TREND_CONTINUATION"
        stop=max(10,1.5*a/PIP)
        if arm and stop<=50:out.append((i,d,stop,arm))
    return out
def replay(q,signals,lo,hi,cost):
    rows=[];until=None;slip,fee=v.COSTS[cost]
    for i,d,stop,arm in signals:
        j=i+1
        if i<lo or j>=hi:continue
        b,a,_=q[j];t=b[0]
        if until is not None and t<until:continue
        spread=(a[1]-b[1])/PIP
        if not 0<=spread<=min(1.5,.2*stop):continue
        if abs((a[1]+b[1])/2-q[i][0][4])/PIP>.2*stop+1e-8:continue
        # Independent fixed USD200 anchor, one slot's $4 estimated risk and $40 margin.
        # This is a signal/size screen, not the live shared-account or historical news-calendar replay.
        per1000=(stop+2*spread+2)*.1+.12
        unit=1000*math.floor(min(4/per1000,40*200/(a[1]*1000),20))
        if unit<1000:continue
        risk=unit/1000*per1000;net_target=unit/1000*((2.5*stop-2*spread-2)*.1-.12)
        if net_target<1 or net_target<1.5*risk:continue
        e=(a[1] if d>0 else b[1])+d*slip*PIP;sl=e-d*stop*PIP;tp=e+d*2.5*stop*PIP
        for k in range(j,hi):
            bid,ask,_=q[k];x=bid if d>0 else ask;end=x[0]
            if end.date()!=t.date() or end.hour>=(19 if end.weekday()==4 else 20):
                px=x[1];reason="session"
            else:px,reason=v.exit_level(x,d,sl,tp)
            if px is not None:break
        else:
            bid,ask,_=q[hi-1];x=bid if d>0 else ask;end=x[0];px=x[4];reason="sample-end"
        net=(d*(px-e)/PIP-slip-fee)*unit/10000
        rows.append((arm,d,net,reason));until=end+dt.timedelta(minutes=20)
    values=[r[2] for r in rows];g=sum(max(0,x) for x in values);loss=-sum(min(0,x) for x in values)
    return dict(n=len(rows),wins=sum(x>0 for x in values),losses=sum(x<0 for x in values),netUSD=round(sum(values),2),
        pf=round(g/loss,4) if loss else None,meanUSD=round(statistics.mean(values),4) if values else 0,
        arms={a:sum(r[0]==a for r in rows) for a in ("TREND_RECLAIM","TREND_BREAKOUT","TREND_CONTINUATION")},buys=sum(r[1]>0 for r in rows),sells=sum(r[1]<0 for r in rows))
def main():
    root=Path("data");allres={}
    for phase in ("dev","check"):
        allres[phase]={}
        for sym in v.PAIRS:
            prefix=("train" if phase=="dev" else "cal") if sym=="eurusd" else f"{phase}-{sym}"
            q=v.pair(v.load(root/f"{prefix}-bid.csv"),v.load(root/f"{prefix}-ask.csv"))
            lo,hi=v.bounds(q,phase);sig=prepare(q);r={cost:replay(q,sig,lo,hi,cost) for cost in v.COSTS}
            allres[phase][sym]=r
            print("R13_PAIR",phase,sym,"bars",hi-lo,json.dumps(r,separators=(",",":")),flush=True)
    Path("r13-replay.json").write_text(json.dumps(allres,indent=2))
    print("RESEARCH ONLY; reused 2023/24 quotes, fixed per-pair sizing, approximate spread/slippage/commission; no historical news replay, portfolio risk, broker fills or profitability approval.")
if __name__=="__main__":main()
