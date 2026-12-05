#!/usr/bin/env python3
"""Ultimate longer-horizon research: sequential bid/ask M15 execution, no orders."""
import argparse,bisect,datetime as dt,importlib.util,json,math,statistics,sys
from collections import defaultdict
from pathlib import Path
from zoneinfo import ZoneInfo
root=Path(__file__).resolve().parent.parent.parent/"audit"
sys.path.insert(0,str(root/"v8-strategy-lab"))
from lab import load,parse_time,ema,atr,rsi
spec=importlib.util.spec_from_file_location("v9_helpers",root/"v9-quote-lab"/"lab.py")
v9=importlib.util.module_from_spec(spec);spec.loader.exec_module(v9)
PIP=.0001
STEP=dt.timedelta(minutes=15)
NY=ZoneInfo("America/New_York")
NAMES=("H1-pullback","H1-range-reversal","H4-channel-breakout","H4-trend-pullback")
# Actual bid/ask plus adverse slippage each execution, commission round trip,
# and conservative positive financing cost per NY calendar rollover date crossed.
COSTS={"base":(.25,.60,.5),"stress":(.75,1.20,1.5)}
def aggregate(bars,hours):
    groups=defaultdict(list)
    for b in bars:
        t=b[0];start=t.replace(hour=t.hour//hours*hours,minute=0,second=0,microsecond=0)
        groups[start].append(b)
    need=hours*4;out=[]
    for t,a in sorted(groups.items()):
        if len(a)!=need or any(x[0]!=t+i*STEP for i,x in enumerate(a)):continue
        out.append((t,a[0][1],max(x[2] for x in a),min(x[3] for x in a),a[-1][4]))
    return out
def rollover_day(t):
    n=t.astimezone(NY)
    return n.date()+dt.timedelta(days=int(n.hour>=17))
def financing(start,end,rate):
    return max(0,(rollover_day(end)-rollover_day(start)).days)*rate
def features(q):
    b=[x[2] for x in q];h=aggregate(b,1);f=aggregate(b,4)
    hs=[x[4] for x in h];fs=[x[4] for x in f]
    h20,h50,ha,hr=ema(hs,20),ema(hs,50),atr(h),rsi(hs)
    f20,f50,fa=ema(fs,20),ema(fs,50),atr(f)
    hc=[x[0]+dt.timedelta(hours=1) for x in h];fc=[x[0]+dt.timedelta(hours=4) for x in f]
    out={n:[] for n in NAMES}
    for i,x in enumerate(b):
        t=x[0]+STEP
        if t.weekday()>=5 or not 7<=t.hour<19 or t.minute!=0:continue
        j=bisect.bisect_right(hc,t)-1;k=bisect.bisect_right(fc,t)-1
        if j<100 or k<100 or t-hc[j]>=dt.timedelta(hours=1) or t-fc[k]>=dt.timedelta(hours=4):continue
        if h[j][0]-h[j-1][0]!=dt.timedelta(hours=1) or ha[j]<=0 or fa[k]<=0:continue
        a=ha[j];aa=fa[k]
        d=1 if f20[k]>f50[k] and fs[k]>f20[k] else -1 if f20[k]<f50[k] and fs[k]<f20[k] else 0
        trend=abs(f20[k]-f50[k])/aa
        _,o,hi,lo,c=h[j];prev=h[j-1]
        if d and trend>=.25 and d*(h20[j]-h50[j])>.1*a and d*(c-o)>0 and d*(c-h20[j])>0 and abs(c-h20[j])<=.8*a and (lo<=h20[j] if d>0 else hi>=h20[j]):
            out["H1-pullback"].append((i,d,max(12,1.25*a/PIP),1.8,8))
        if trend<=.35 and h[j][0]-h[j-20][0]==dt.timedelta(hours=20):
            lo20=min(v[3] for v in h[j-20:j]);hi20=max(v[2] for v in h[j-20:j])
            dr=1 if lo<lo20 and c>lo20 and c>o and hr[j-1]<35 else -1 if hi>hi20 and c<hi20 and c<o and hr[j-1]>65 else 0
            if dr:out["H1-range-reversal"].append((i,dr,max(12,1.1*a/PIP),1.5,8))
        if fc[k]!=t or f[k][0]-f[k-1][0]!=dt.timedelta(hours=4):continue
        _,o,hi,lo,c=f[k]
        if d and trend>=.25:
            # Prior 20 completed H4 candles; no current candle in channel.
            if d*(c-o)>0 and (c>max(v[2] for v in f[k-20:k]) if d>0 else c<min(v[3] for v in f[k-20:k])) and hi-lo<=2.5*aa:
                out["H4-channel-breakout"].append((i,d,max(25,1.5*aa/PIP),2.5,120))
            if d*(c-o)>.2*aa and d*(c-f20[k])>0 and abs(c-f20[k])<=.9*aa and (lo<=f20[k] if d>0 else hi>=f20[k]):
                out["H4-trend-pullback"].append((i,d,max(20,1.35*aa/PIP),2.0,72))
    return out
def exit_price(x,d,sl,tp):
    _,o,h,l,c=x
    if d>0:
        if o<=sl:return o,"gap-stop"
        if l<=sl:return sl,"stop"
        if h>=tp:return tp,"target"
    else:
        if o>=sl:return o,"gap-stop"
        if h>=sl:return sl,"stop"
        if l<=tp:return tp,"target"
    return None,None
def simulate(q,signals,lo,hi,profile):
    slip,fee,carry=COSTS[profile];free=lo-1;rows=[];skips=0;eligible=0;minimum_risks=[]
    for i,d,st,rr,life in signals:
        j=i+1
        if i<lo or j>=hi or j<=free:continue
        b,a,_=q[j];start=b[0]
        if start-q[i][0][0]!=STEP:skips+=1;continue
        spread=(a[1]-b[1])/PIP
        if not 0<=spread<=min(1.5,st*.2):skips+=1;continue
        e=(a[1] if d>0 else b[1])+d*slip*PIP
        sl=e-d*st*PIP;tp=e+d*rr*st*PIP
        # Static fresh $100 account feasibility only, not an executable account replay.
        # Reserve one adverse fill at each side, spread, commission and maximum modeled holding financing.
        reserve=st+spread+2*slip+fee+carry*(math.ceil(life/24)+1)
        risk=reserve*.10
        margin=1000*e/200
        minimum_risks.append(risk)
        eligible+=int(risk<=1.50 and margin<=10)
        worst=0;done=False
        for k in range(j,hi):
            b,a,_=q[k];x=b if d>0 else a;t=b[0]
            fin=financing(start,t,carry)
            if t-start>=dt.timedelta(hours=life):
                px=x[1];reason="time"
                adverse=x[1]
            else:
                px,reason=exit_price(x,d,sl,tp)
                adverse=min(x[1],max(x[3],sl)) if d>0 else max(x[1],min(x[2],sl))
            worst=min(worst,(d*(adverse-e)/PIP-slip-fee-fin)/reserve)
            if px is not None:
                pp=d*(px-e)/PIP-slip-fee-fin
                rows.append((start,t,pp,pp/reserve,worst,fin,reason));free=k;done=True;break
        if not done:
            b,a,_=q[hi-1];x=b if d>0 else a;t=x[0]+STEP
            fin=financing(start,t,carry);pp=d*(x[4]-e)/PIP-slip-fee-fin
            rows.append((start,t,pp,pp/reserve,min(worst,pp/reserve),fin,"sample-end"));free=hi-1
    n=len(rows);p=sum(x[2] for x in rows if x[2]>0);l=-sum(x[2] for x in rows if x[2]<0)
    bal=peak=100.;dd=0.;months=defaultdict(float);reasons=defaultdict(int)
    for start,end,pp,r,worst,fin,reason in rows:
        dd=max(dd,1-(bal+bal*.01*worst)/peak)
        pl=bal*.01*r;bal+=pl;peak=max(peak,bal);dd=max(dd,1-bal/peak)
        months[end.strftime("%Y-%m")]+=pl;reasons[reason]+=1
    return {"n":n,"wins":sum(x[2]>0 for x in rows),"winPct":round(100*sum(x[2]>0 for x in rows)/n,2) if n else 0,
        "pf":round(p/l,4) if l else (999 if p else 0),"meanR":round(statistics.mean(x[3] for x in rows),6) if n else 0,
        "netPips":round(p-l,2),"end":round(bal,2),"dd":round(dd*100,2),"positiveMonths":sum(v>0 for v in months.values()),
        "financingPips":round(sum(x[5] for x in rows),2),"medianHours":round(statistics.median((x[1]-x[0]).total_seconds()/3600 for x in rows),2) if n else None,
        "fresh100Eligible":eligible,"medianMinLotRiskUSD":round(statistics.median(minimum_risks),3) if n else None,
        "skips":skips,"reasons":dict(reasons)}
def selftest():
    t=parse_time("2024-01-08T00:00:00Z")
    b=[(t+i*STEP,1.,1.1,.9,1.) for i in range(16)]
    assert len(aggregate(b,4))==1 and not aggregate(b[:-1],4)
    assert exit_price((t,1.1,1.12,1.08,1.1),1,1.09,1.11)==(1.09,"stop")
    assert exit_price((t,1.08,1.12,1.07,1.1),1,1.09,1.11)==(1.08,"gap-stop")
    assert financing(parse_time("2024-03-08T21:00:00Z"),parse_time("2024-03-11T22:00:00Z"),1)==4
    assert financing(parse_time("2024-03-11T20:59:00Z"),parse_time("2024-03-11T21:00:00Z"),1)==1
    print("SELFTEST PASS: complete H4 bars, stop-first, adverse gap, NY DST rollover and weekend financing")
def main():
    p=argparse.ArgumentParser();p.add_argument("--data",required=True);p.add_argument("--year",type=int,required=True);a=p.parse_args()
    selftest()
    if a.year not in range(2021,2026):raise ValueError("invalid year")
    q=v9.pair(load(Path(a.data)/"bid.csv"),load(Path(a.data)/"ask.csv"))
    if any(z[0][0].minute%15 for z in q):raise ValueError("M15 expected")
    times=[z[0][0] for z in q];lo=bisect.bisect_left(times,parse_time(f"{a.year}-01-01"));hi=bisect.bisect_left(times,parse_time(f"{a.year+1}-01-01"))
    if hi-lo<22000:raise ValueError("incomplete year")
    sig=features(q);result={}
    for name in NAMES:
        result[name]={}
        for c in COSTS:
            r=simulate(q,sig[name],lo,hi,c);result[name][c]=r
            print("RESULT",a.year,name,c,json.dumps(r,separators=(",",":")))
    Path(f"longer-{a.year}.json").write_text(json.dumps({"year":a.year,"bars":hi-lo,"results":result}))
    print("OFFLINE: theoretical normalized risk and static $100 minimum-lot feasibility; no broker orders.")
if __name__=="__main__":main()
