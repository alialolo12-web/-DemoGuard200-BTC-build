#!/usr/bin/env python3
"""V8 offline research; no broker API, no orders. Frozen candidate rules, costs and gates."""
import csv, sys, math, json, statistics, argparse
from datetime import datetime, timezone, timedelta
from collections import deque, defaultdict
from pathlib import Path
PIP=.0001
FIVE=timedelta(minutes=5)
NAMES=("V7-control","V7-time-exit","H1-pullback","Range-reclaim","Session-breakout")
COSTS=(2.,4.)
def parse_time(s):
    s=s.strip()
    if s.isdigit(): return datetime.fromtimestamp(int(s)/1000,tz=timezone.utc)
    t=datetime.fromisoformat(s.replace("Z","+00:00"))
    return (t.replace(tzinfo=timezone.utc) if t.tzinfo is None else t.astimezone(timezone.utc))
def load(path):
    out=[]
    with open(path,newline="") as f:
        reader=csv.DictReader(f)
        cols={k.lower().strip():k for k in reader.fieldnames}
        timestamp=next(cols[k] for k in ("timestamp","time","datetime","date") if k in cols)
        for row in reader:
            t=parse_time(row[timestamp]); o,h,l,c=[float(row[cols[k]]) for k in ("open","high","low","close")]
            if not all(math.isfinite(v) and v>0 for v in (o,h,l,c)) or h<max(o,c) or l>min(o,c) or l>h:
                raise ValueError(f"invalid bar: {t}")
            if t.minute%5 or t.second or t.microsecond or (out and t<=out[-1][0]): raise ValueError(f"unaligned or duplicate {t}")
            out.append((t,o,h,l,c))
    if len(out)<9000: raise ValueError("too few historical candles")
    print(f"DATA {len(out)} bars {out[0][0]} to {out[-1][0]}; gaps={sum(b[0]-a[0]!=FIVE for a,b in zip(out,out[1:]))}")
    return out
def agg(bars,m):
    groups=defaultdict(list)
    for x in bars:
        t=x[0]; k=t.replace(minute=t.minute//m*m,second=0,microsecond=0);groups[k].append(x)
    return [(k,a[0][1],max(x[2] for x in a),min(x[3] for x in a),a[-1][4]) for k,a in groups.items()
            if len(a)==m//5 and a[0][0]==k and a[-1][0]==k+timedelta(minutes=m-5)]
def ema(vals,n):
    a=2/(n+1); out=[vals[0]]
    for x in vals[1:]:out.append(a*x+(1-a)*out[-1])
    return out
def atr(bars,n=14):
    out=[bars[0][2]-bars[0][3]]
    for a,b in zip(bars,bars[1:]):
        tr=max(b[2]-b[3],abs(b[2]-a[4]),abs(b[3]-a[4]))
        out.append((out[-1]*(n-1)+tr)/n)
    return out
def rsi(vals,n=14):
    up=dn=0.; out=[50.]
    for a,b in zip(vals,vals[1:]):
        up=(up*(n-1)+max(0,b-a))/n;dn=(dn*(n-1)+max(0,a-b))/n
        out.append(100*up/(up+dn) if up+dn else 50.)
    return out
def cutoff(t):return t.weekday()>=5 or (t.weekday()==4 and t.hour>=20)
def features(b):
    m=agg(b,15); h=agg(b,60); f=ema([x[4] for x in b],9);s=ema([x[4] for x in b],20)
    mf=ema([x[4] for x in m],20);ms=ema([x[4] for x in m],50);hf=ema([x[4] for x in h],20);hs=ema([x[4] for x in h],50)
    ma=atr(m);a=atr(b);rs=rsi([x[4] for x in b]); j=k=-1; continuous=0
    ranges={}; rows=[]; prior_band=None
    for i,x in enumerate(b):
        t,o,hi,lo,c=x; day=t.date(); decision=t+FIVE
        if 6<=t.hour<7:
            rg=ranges.setdefault(day,[]);rg.append(x)
        while j+1<len(m) and m[j+1][0]+timedelta(minutes=15)<=decision:j+=1
        while k+1<len(h) and h[k+1][0]+timedelta(hours=1)<=decision:k+=1
        if i and t-b[i-1][0]==FIVE: continuous+=1
        else: continuous=1;prior_band=None
        band=None
        if continuous>=20:
            prices=[z[4] for z in b[i-19:i+1]];mid=statistics.mean(prices);sd=statistics.pstdev(prices);band=(mid-2*sd,mid+2*sd)
        sig={n:None for n in NAMES}
        eligible=(i>=100 and j>=100 and k>=150 and continuous>=24 and
            decision-(m[j][0]+timedelta(minutes=15))<timedelta(minutes=15) and
            decision-(h[k][0]+timedelta(hours=1))<timedelta(hours=1) and ma[j]>0 and a[i]>0)
        if eligible:
            prev=b[i-1];pc=prev[4]; up=mf[j]>ms[j] and m[j][4]>mf[j];down=mf[j]<ms[j] and m[j][4]<mf[j]
            # V7 core, with common 24-bar/H1 availability for fair comparison.
            d=1 if up and f[i]>s[i] and c>f[i] and c>o and (pc<=f[i-1] or c>prev[2]) else -1 if down and f[i]<s[i] and c<f[i] and c<o and (pc>=f[i-1] or c<prev[3]) else 0
            stop=max(5,1.5*ma[j]/PIP)
            if d:
                sig["V7-control"]=(d,stop,1.5,0)
                sig["V7-time-exit"]=(d,stop,1.0,12)
            # Trend pullback: H1 and M15 agree, price tests M5 EMA20 and reclaims in direction, no overextension.
            aligned=1 if up and hf[k]>hs[k] and h[k][4]>hf[k] else -1 if down and hf[k]<hs[k] and h[k][4]<hf[k] else 0
            if aligned and 7<=t.hour<19 and abs(mf[j]-ms[j])>=.20*ma[j] and abs(c-s[i])<=.65*ma[j]:
                reclaim=aligned*(c-s[i])>0 and aligned*(c-o)>0 and (lo<=s[i] if aligned>0 else hi>=s[i]) and aligned*(c-pc)>0
                if reclaim:
                    sig["H1-pullback"]=(aligned,max(6,1.2*ma[j]/PIP),1.5,24)
            # Range reclaim: prior close outside Bollinger band, current back inside, weak M15 regime.
            if prior_band and band and 7<=t.hour<19 and abs(mf[j]-ms[j])<.25*ma[j]:
                low,high=prior_band
                d=1 if pc<low and rs[i-1]<30 and c>low and c>o else -1 if pc>high and rs[i-1]>70 and c<high and c<o else 0
                if d:sig["Range-reclaim"]=(d,max(6,ma[j]/PIP),1.2,18)
            # Fixed 06:00-07:00 UTC range; one breakout per direction/day later enforced.
            rg=ranges.get(day,[])
            if 7<=t.hour<10 and len(rg)==12 and rg[0][0].hour==6 and rg[0][0].minute==0 and rg[-1][0].minute==55:
                rh=max(z[2] for z in rg);rl=min(z[3] for z in rg);width=(rh-rl)/PIP
                if 8<=width<=30:
                    d=1 if aligned==1 and pc<=rh and c>rh else -1 if aligned==-1 and pc>=rl and c<rl else 0
                    if d:sig["Session-breakout"]=(d,max(8,min(20,width*.75)),1.75,36)
        rows.append((x,sig));prior_band=band
    return rows
def exit_price(x,d,sl,tp):
    _,o,h,l,_=x
    if d>0:
        if o<=sl:return o
        if l<=sl:return sl
        if h>=tp:return tp
    else:
        if o>=sl:return o
        if h>=sl:return sl
        if l<=tp:return tp
    return None
def floor(peak):
    return max(75,peak*.75,100+(peak-100)*.5 if peak>=105 else 75)
def simulate(rows,name,cost,pilot=False):
    balance=peak=100.;dd=0.;p=None;profits=[];rs=[];day=None;day_start=100.;entries=loses=skips=busy=0
    paused=hard=False;last_units=0.;last_loss=False;max_units=0.;done=set();max_daily=0
    def close(price):
        nonlocal p,balance,peak,dd,loses,paused,last_units,last_loss,hard
        d,e,sl,tp,units,st,life,age=p
        pp=d*(price-e)/PIP-cost; r=pp/(st+cost)
        profits.append(pp);rs.append(r)
        if pilot:
            pl=pp*PIP*units;balance+=pl;last_units=units;last_loss=pl<0;loses+=int(pl<0)
            hard=balance<=floor(peak)+1e-8
            paused=paused or balance<=day_start*.9+1e-8 or loses>=4
        else:balance*=max(0,1+.01*r)
        peak=max(peak,balance);dd=max(dd,1-balance/peak);p=None
    for i in range(1,len(rows)):
        x,_=rows[i];prev,signals=rows[i-1];t,o,h,l,c=x
        if hard:break
        if day!=t.date():
            day=t.date();day_start=balance;entries=loses=0;paused=False;done=set()
        if p and (cutoff(t) or (p[6] and p[7]>=p[6])):
            close(o)
        if p is None and not paused and not hard and not cutoff(t) and t-prev[0]==FIVE:
            signal=signals[name]
            if signal and (not pilot or (entries<20 and len(profits)<200)):
                d,st,rr,life=signal
                if name=="Session-breakout" and d in done:signal=None
                if signal:
                    units=1.
                    if pilot:
                        cap=min(balance*.05,balance-floor(peak),balance-day_start*.9)
                        units=math.floor(max(0,min(cap/((st+cost)*PIP),balance*.30*200/o))/1000)*1000
                        if last_loss:units=min(units,last_units)
                    if units<=0:skips+=1
                    else:
                        p=(d,o,o-d*st*PIP,o+d*st*rr*PIP,units,st,life,0)
                        entries+=1;max_daily=max(max_daily,entries);max_units=max(max_units,units);done.add(d)
        if p:
            d,e,sl,tp,units,st,life,age=p
            if pilot:
                risk_price=e+d*((max(floor(peak),day_start*.9)-balance)/units+cost*PIP)
                sl=max(sl,risk_price) if d>0 else min(sl,risk_price)
                adverse=min(o,max(l,sl)) if d>0 else max(o,min(h,sl))
                adverse_equity=balance+units*(d*(adverse-e)-cost*PIP)
                dd=max(dd,1-adverse_equity/peak)
            px=exit_price(x,d,sl,tp)
            if px is not None:close(px)
            else:p=(d,e,p[2],tp,units,st,life,age+1)
    end=balance
    if p and pilot:
        d,e,sl,tp,u,*_=p;end+=u*(d*(rows[-1][0][4]-e)-cost*PIP);dd=max(dd,1-end/peak)
    wins=sum(r>0 for r in rs);positive=sum(r for r in rs if r>0);negative=-sum(r for r in rs if r<0)
    return dict(n=len(rs),win=round(100*wins/len(rs),2) if rs else 0,pf=round(positive/negative,4) if negative else (999 if positive else 0),meanR=round(sum(rs)/len(rs),5) if rs else 0,netR=round(sum(rs),3),netPips=round(sum(profits),2),end=round(end,2),dd=round(dd*100,2),maxDaily=max_daily,maxUnits=int(max_units),skips=skips,open=int(p is not None))
def segment(rows,from_,to_):
    a=parse_time(from_);z=parse_time(to_)
    sub=[r for r in rows if a<=r[0][0]<z]
    if len(sub)<8000:raise ValueError(f"insufficient segment {from_} {to_}: {len(sub)}")
    return sub
def gate(x,strict=True):
    a,b=x[2.],x[4.]
    return (a["n"]>=100 and b["n"]>=100 and a["pf"]>=1.2 and b["pf"]>=1.05 and a["meanR"]>0 and b["meanR"]>0 and a["dd"]<=15 and b["dd"]<=15)
def run(rows,tag):
    print("SEGMENT",tag,len(rows),rows[0][0],rows[-1][0]); results={}
    for n in NAMES:
        results[n]={}
        for c in COSTS:
            x=simulate(rows,n,c);results[n][c]=x
            print("RESULT",tag,n,"cost",c,json.dumps(x,separators=(",",":")))
    return results
def pilot_report(rows,tag,name):
    for c in COSTS:
        print("PILOT",tag,name,"cost",c,json.dumps(simulate(rows,name,c,True),separators=(",",":")))
def selftest():
    t=parse_time("2025-01-06T10:00:00Z")
    x=(t,1.1,1.102,1.098,1.1)
    assert exit_price(x,1,1.099,1.101)==1.099
    assert exit_price(x,-1,1.101,1.099)==1.101
    assert exit_price((t,1.097,1.098,1.096,1.097),1,1.099,1.101)==1.097
    assert floor(105)==102.5 and floor(100)==75
    def row(k,o,h,l,c,s=None):return ((t+k*FIVE,o,h,l,c),{n:s if n=="V7-control" else None for n in NAMES})
    r=[row(0,1.1,1.1,1.1,1.1,(1,10,1.5,0)),row(1,1.1,1.102,1.1,1.101)]
    v=simulate(r,"V7-control",2);assert v["n"]==1 and v["netPips"]==13
    assert simulate(r[:1],"V7-control",2)["n"]==0
    assert simulate([r[0],row(2,1.1,1.102,1.1,1.101)],"V7-control",2)["n"]==0
    print("SELFTEST PASS: conservative ambiguous bars, adverse gaps, floors, next-open entry and stale signals")
def main():
    p=argparse.ArgumentParser();p.add_argument("--dev");p.add_argument("--holdout");p.add_argument("--selection",default="selection.json");args=p.parse_args();selftest()
    if args.dev:
        rows=features(load(args.dev));dev=segment(rows,"2026-04-10","2026-07-01");check=segment(rows,"2026-07-01","2026-09-26")
        a=run(dev,"DEV");passed=[n for n in NAMES if gate(a[n])]
        selected=max(passed,key=lambda n:a[n][2.]["meanR"]) if passed else None
        Path(args.selection).write_text(json.dumps({"selected":selected,"dev_pass":passed}))
        print("LOCKED_SELECTION",selected or "NONE","eligible",passed)
        b=run(check,"REUSED_CHECK")
        for n in dict.fromkeys(["V7-control",selected] if selected else ["V7-control"]):
            pilot_report(dev,"DEV",n);pilot_report(check,"REUSED_CHECK",n)
        print("REUSED_GATE",bool(selected and gate(b[selected])))
    if args.holdout:
        chosen=json.loads(Path(args.selection).read_text())["selected"];rows=features(load(args.holdout))
        hold=segment(rows,"2026-10-10","2026-11-26");a=run(hold,"EXTERNAL_HOLDOUT")
        for n in dict.fromkeys(["V7-control",chosen] if chosen else ["V7-control"]):pilot_report(hold,"EXTERNAL_HOLDOUT",n)
        print("EXTERNAL_GATE",bool(chosen and gate(a[chosen])),"locked",chosen or "NONE")
        print("NO DEPLOYMENT: independent broker execution, further validation and risk review required even if research gate passes.")
if __name__=="__main__":main()
