#!/usr/bin/env python3
"""R18 offline research screen, no broker/order access. Frozen before retrieval.
Independent per-symbol, one position at a time, executable-side M5 stop/target.
Not exact R17 parity or a portfolio/lot-size simulation."""
import argparse,bisect,datetime as dt,importlib.util,json,math,statistics,hashlib
from pathlib import Path
from collections import Counter
spec=importlib.util.spec_from_file_location("r18_v8_helpers",Path(__file__).resolve().parents[2]/"audit"/"v8-strategy-lab"/"lab.py")
v=importlib.util.module_from_spec(spec);spec.loader.exec_module(v)
FIVE=dt.timedelta(minutes=5)
FX=("eurusd","gbpusd","audusd","nzdusd","usdjpy","usdcad","usdchf")
CRYPTO=("btcusd","ethusd")
PHASES={"development":("2026-07-01","2026-10-01"),"check":("2026-10-01","2026-12-01")}
MODELS={"R17_proxy_2.5":("ref",2.5),"trend_retest_1.0":("trend",1.),"trend_retest_1.5":("trend",1.5),"range_rejection_0.75":("range",.75),"range_rejection_1.0":("range",1.),"momentum_break_1.0":("break",1.),"momentum_break_1.5":("break",1.5)}
# FX in pips; crypto in bps of entry price. Slippage each fill, round-trip fee,
# daily holding-cost proxy. Not Pepperstone quotes or actual commissions/swaps.
COSTS={"fx":{"base":(.25,.60,.5),"stress":(.75,1.20,1.5)},"crypto":{"base":(1.,5.,3.),"stress":(3.,12.,8.)}}
def pair(bid,ask):
    lookup={x[0]:x for x in ask};q=[]
    for b in bid:
        a=lookup.get(b[0])
        if a is not None and all(y>=x-1e-8 for x,y in zip(b[1:],a[1:])):q.append((b,a))
    coverage=len(q)/max(len(bid),len(ask))
    if coverage<.98:raise ValueError(f"paired coverage {coverage:.3%}")
    return q,coverage
def prepare(q,symbol):
    crypto=symbol in CRYPTO;pip=.01 if symbol=="usdjpy" else .0001
    b=[x[0] for x in q];m=v.agg(b,15);h=v.agg(b,60)
    f,s=v.ema([x[4] for x in b],9),v.ema([x[4] for x in b],20)
    tf,ts,atr=v.ema([x[4] for x in m],20),v.ema([x[4] for x in m],50),v.atr(m)
    hf,hs,ha=v.ema([x[4] for x in h],20),v.ema([x[4] for x in h],50),v.atr(h)
    rsi=v.rsi([x[4] for x in b])
    mt=[x[0]+dt.timedelta(minutes=15) for x in m];ht=[x[0]+dt.timedelta(hours=1) for x in h]
    out={k:[] for k in MODELS};run=0
    for i in range(1,len(b)-1):
        run=run+1 if b[i][0]-b[i-1][0]==FIVE else 1
        if i<101 or run<25 or b[i+1][0]-b[i][0]!=FIVE:continue
        time=b[i][0]+FIVE;mins=time.hour*60+time.minute
        # Same broad weekday entry screen for FX; crypto evaluated separately, 24/7.
        # No forced exit at a time boundary for either.
        if not crypto and (time.weekday()>=5 or mins>=1405 or 1275<=mins<1340 or (time.weekday()==4 and mins>=1110)):continue
        j=bisect.bisect_right(mt,time)-1;k=bisect.bisect_right(ht,time)-1
        if j<100 or k<100 or time-mt[j]>=dt.timedelta(minutes=15) or time-ht[k]>=dt.timedelta(hours=1):continue
        if m[j][0]-m[j-1][0]!=dt.timedelta(minutes=15) or h[k][0]-h[k-1][0]!=dt.timedelta(hours=1):continue
        a=atr[j];aa=ha[k]
        _,o,hi,lo,c=b[i];_,po,ph,pl,pc=b[i-1];span=hi-lo;body=abs(c-o)
        if not a>0 or not aa>0 or span<=0 or not all(math.isfinite(x) for x in (a,aa,tf[j],ts[j],f[i],s[i],hf[k],hs[k])):continue
        stop=max(.002*c,1.5*a) if crypto else max(10*pip,1.5*a)
        if stop>(.025*c if crypto else 50*pip):continue
        d=1 if tf[j]>ts[j] and m[j][4]>tf[j] and tf[j]>tf[j-1] else -1 if tf[j]<ts[j] and m[j][4]<tf[j] and tf[j]<tf[j-1] else 0
        aligned=d and abs(tf[j]-ts[j])>=.15*a and d*(f[i]-s[i])>0 and d*(c-f[i])>0 and d*(c-o)>0 and abs(c-f[i])<=.8*a
        direction_close=(c-lo)/span if d>0 else (hi-c)/span
        ref=0
        if aligned:
            if .15*a<=span<=1.5*a and body>=.45*span and (d*(pc-f[i-1])<=0 or (c>ph if d>0 else c<pl)):ref=d
            elif .10*a<=span<=1.5*a and body>=.50*span and d*(c-pc)>=.12*a and direction_close>=.80:ref=d
            elif .15*a<=span<=1.5*a and body>=.45*span and d*(c-pc)>=.05*a and direction_close>=.70 and (lo<=f[i-1] and o>=f[i-1]-.25*a if d>0 else hi>=f[i-1] and o<=f[i-1]+.25*a):ref=d
        upper=max(x[2] for x in b[i-24:i]);lower=min(x[3] for x in b[i-24:i])
        buy=lo<=lower<c and c>o and (c-lo)/span>=.70 and lower-lo<=.5*a
        sell=hi>=upper>c and c<o and (hi-c)/span>=.70 and hi-upper<=.5*a
        rg=1 if buy and not sell else -1 if sell and not buy else 0
        flat=abs(tf[j]-ts[j])<=.35*a and abs(tf[j]-tf[j-1])<=.12*a and .15*a<=span<=1.5*a and body>=.35*span
        edge=upper if rg>0 else lower
        buffer=.0002*c if crypto else pip
        if not ref and rg and flat and rg*(edge-c)>=2.5*stop+buffer:ref=rg
        if ref:out["R17_proxy_2.5"].append((i,ref,stop))
        # Higher timeframe alignment, pullback, momentum recovery; only closed candles.
        trend=d if aligned and d*(hf[k]-hs[k])>=.25*aa and d*(h[k][4]-hf[k])>0 and .15*a<=span<=1.5*a and direction_close>=.65 and body>=.35*span and (lo<=s[i] and rsi[i-1]<=48<rsi[i] if d>0 else hi>=s[i] and rsi[i-1]>=52>rsi[i]) else 0
        # Separate short-horizon breakout hypothesis; no chase of abnormally wide candles.
        brk=d if aligned and d*(hf[k]-hs[k])>=.25*aa and d*(h[k][4]-hf[k])>0 and .35*a<=span<=1.4*a and body>=.60*span and direction_close>=.80 and (c>upper if d>0 else c<lower) else 0
        for name,(kind,rr) in MODELS.items():
            if kind=="trend" and trend:out[name].append((i,trend,stop))
            if kind=="break" and brk:out[name].append((i,brk,stop))
            if kind=="range" and flat and rg and abs(hf[k]-hs[k])<=.45*aa and (rsi[i-1]<=40 if rg>0 else rsi[i-1]>=60) and rg*(edge-c)>=rr*stop+2*buffer:
                out[name].append((i,rg,stop))
    return out
def exit_level(bar,d,sl,tp):
    _,o,h,l,c=bar
    # Stop first if both levels touched within one bar. Adverse gap execution.
    if d>0:
        if o<=sl:return o,"gap-stop"
        if l<=sl:return sl,"stop"
        if h>=tp:return tp,"target"
    else:
        if o>=sl:return o,"gap-stop"
        if h>=sl:return sl,"stop"
        if l<=tp:return tp,"target"
    return None,None
def stats(values,mark,unresolved,days,signals,skipped,causes):
    n=len(values);wins=sum(x>0 for x in values);losses=sum(x<0 for x in values)
    gains=sum(max(0,x) for x in values);loss=-sum(min(0,x) for x in values)
    avgw=gains/wins if wins else 0;avgl=loss/losses if losses else 0
    eq=peak=dd=0.
    for x in values+[mark]:
        eq+=x;peak=max(peak,eq);dd=max(dd,peak-eq)
    w=wins/n if n else 0
    lower=(w+1.96**2/(2*n)-1.96*math.sqrt(w*(1-w)/n+1.96**2/(4*n*n)))/(1+1.96**2/n) if n else 0
    return dict(n=n,wins=wins,losses=losses,flat=n-wins-losses,winPct=round(w*100,3),wilsonLower95Pct=round(lower*100,3),
        pf=round(gains/loss,4) if loss else None,netR=round(sum(values),5),netIncludingOpenMarkR=round(sum(values)+mark,5),
        meanR=round(sum(values)/n,5) if n else 0,avgWinLoss=round(avgw/avgl,4) if avgl else None,
        closedPlusEndMarkDD_R=round(dd,5),unresolved=unresolved,openMarkR=round(mark,5),activeDays=len(days),
        maxClosedOnOneDay=max(days.values(),default=0),signals=signals,skippedBySpreadOrDrift=skipped,exitReasons=dict(causes))
def replay(q,signals,lo,hi,symbol,rr,profile):
    crypto=symbol in CRYPTO;pip=.01 if symbol=="usdjpy" else .0001
    slip0,fee0,carry0=COSTS["crypto" if crypto else "fx"][profile]
    values=[];next_idx=lo;unresolved=0;mark=0.;skipped=0;count=0;days=Counter();causes=Counter()
    for i,d,stop in signals:
        j=i+1
        if i<lo or j>=hi:continue
        count+=1
        if j<next_idx:continue
        b,a=q[j];mid=(a[1]+b[1])/2;unit=mid/10000 if crypto else pip
        spread=a[1]-b[1]
        if spread<0 or spread>min((12*unit if crypto else 1.5*pip),.20*stop) or abs(mid-q[i][0][4])>.20*stop+1e-10:
            skipped+=1;continue
        slip=slip0*unit;fee=fee0*unit
        entry=(a[1] if d>0 else b[1])+d*slip
        sl=entry-d*stop;tp=entry+d*rr*stop
        denom=stop+slip+fee
        for k in range(j,hi):
            side=q[k][0] if d>0 else q[k][1]
            px,reason=exit_level(side,d,sl,tp)
            if px is not None:
                carry=carry0*unit*max(0,(side[0].date()-b[0].date()).days)
                net=(d*(px-entry)-slip-fee-carry)/denom
                values.append(net);days[side[0].date().isoformat()]+=1;causes[reason]+=1
                next_idx=k+4 # at least 15 minutes after the exit bar completes
                break
        else:
            side=q[hi-1][0] if d>0 else q[hi-1][1]
            carry=carry0*unit*max(0,(side[0].date()-b[0].date()).days)
            mark=(d*(side[4]-entry)-slip-fee-carry)/denom
            unresolved=1;next_idx=hi
    return stats(values,mark,unresolved,days,count,skipped,causes)
def qualify(m,profile):
    # 80% is the user's research target, not a promised probability.
    return (m["n"]>=100 and m["winPct"]>=80 and m["pf"] is not None and m["pf"]>=(1.20 if profile=="base" else 1.05) and
            m["avgWinLoss"] is not None and m["avgWinLoss"]>=.5 and m["netIncludingOpenMarkR"]>0 and
            m["closedPlusEndMarkDD_R"]<=10 and m["unresolved"]==0)
def selftest():
    t=v.parse_time("2026-10-01")
    assert exit_level((t,1.,1.2,.8,1.),1,.9,1.1)==(.9,"stop")
    assert exit_level((t,.8,.85,.75,.81),1,.9,1.1)==(.8,"gap-stop")
    assert exit_level((t,1.,1.2,.8,1.),-1,1.1,.9)==(1.1,"stop")
    assert exit_level((t,1.2,1.21,1.19,1.2),-1,1.1,.9)==(1.2,"gap-stop")
    assert exit_level((t,1.,1.05,.95,1.),1,.9,1.1)==(None,None)
    x=stats([1.]*80+[-1.]*20,0,0,Counter(),100,0,Counter())
    assert x["winPct"]==80 and x["pf"]==4 and not qualify(x,"base") # drawdown 20R
    x=stats([1.,1.,1.,1.,-1.]*20,0,0,Counter(),100,0,Counter())
    assert qualify(x,"base")
    x["unresolved"]=1;assert not qualify(x,"base")
    print("SELFTEST PASS: stop-first, gaps, unresolved accounting and acceptance rules")
def main():
    parser=argparse.ArgumentParser();parser.add_argument("--symbol",choices=FX+CRYPTO);parser.add_argument("--data",default="data");parser.add_argument("--out",default="result.json");parser.add_argument("--selftest",action="store_true");a=parser.parse_args()
    selftest()
    if a.selftest:return
    if not a.symbol:parser.error("--symbol required")
    paths=[Path(a.data)/f"{a.symbol}-{side}.csv" for side in ("bid","ask")]
    q,coverage=pair(*(v.load(path) for path in paths));times=[x[0][0] for x in q]
    signals=prepare(q,a.symbol)
    results={}
    for phase,(start,end) in PHASES.items():
        begin,finish=v.parse_time(start),v.parse_time(end);lo,hi=bisect.bisect_left(times,begin),bisect.bisect_left(times,finish)
        if hi-lo<8000 or times[lo]-begin>dt.timedelta(days=4) or finish-times[hi-1]>dt.timedelta(days=4):raise ValueError("inadequate phase coverage")
        results[phase]={name:{profile:replay(q,ss,lo,hi,a.symbol,MODELS[name][1],profile) for profile in ("base","stress")} for name,ss in signals.items()}
        for name,profiles in results[phase].items():
            for profile,m in profiles.items():print("RESULT",a.symbol,phase,name,profile,json.dumps(m,separators=(",",":")))
    dev=[name for name in MODELS if all(qualify(results["development"][name][profile],profile) for profile in ("base","stress"))]
    checks=[name for name in dev if all(qualify(results["check"][name][profile],profile) for profile in ("base","stress"))]
    payload={"symbol":a.symbol,"market":"crypto" if a.symbol in CRYPTO else "fx","pairedRows":len(q),"pairedCoverage":coverage,
        "first":times[0].isoformat(),"last":times[-1].isoformat(),"sha256":{p.name:hashlib.sha256(p.read_bytes()).hexdigest() for p in paths},
        "developmentEligible":dev,"chronologicalCheckEligible":checks,"results":results}
    Path(a.out).write_text(json.dumps(payload,indent=2));print("SCREEN",a.symbol,"development",dev,"check",checks)
if __name__=="__main__":main()
