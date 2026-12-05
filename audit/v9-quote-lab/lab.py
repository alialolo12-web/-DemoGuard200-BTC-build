#!/usr/bin/env python3
"""Offline research only. No broker API, no orders, no live deployment."""
import argparse,bisect,datetime as dt,json,math,statistics,sys
from pathlib import Path
from collections import defaultdict
sys.path.insert(0,str(Path(__file__).resolve().parent.parent/"v8-strategy-lab"))
from lab import load,parse_time,agg,ema,atr,rsi
PIP=.0001
FIVE=dt.timedelta(minutes=5)
NAMES=("M5-session-control","M15-pullback","M15-range-reclaim","M30-breakout","H1-momentum")
# actual bid/ask spread included separately, then adverse slippage per market fill and round-trip commission
COSTS={"base":(.25,.60),"stress":(.75,1.20)}
def pair(bid,ask):
    a={x[0]:x for x in ask}
    out=[];bad=0
    for b in bid:
        q=a.get(b[0])
        if q is None:continue
        if any(y<x-1e-8 for x,y in zip(b[1:],q[1:])):
            bad+=1;continue
        mid=(b[0],*((x+y)/2 for x,y in zip(b[1:],q[1:])))
        out.append((b,q,mid))
    coverage=len(out)/max(len(bid),len(ask))
    if coverage<.98:raise ValueError(f"quote pair coverage {coverage:.3%}; inconsistent={bad}")
    print(f"PAIR rows={len(out)} coverage={coverage:.3%} inconsistent={bad} median_open_spread_pips={statistics.median((q[1]-b[1])/PIP for b,q,_ in out):.3f}")
    return out
def series(b,n):
    c=[x[4] for x in b];return (ema(c,9),ema(c,20),ema(c,50),atr(b),rsi(c))
def features(quotes):
    b=[x[2] for x in quotes]; frames={5:b,15:agg(b,15),30:agg(b,30),60:agg(b,60)}
    ind={n:series(x,n) for n,x in frames.items()};closes={n:[x[0]+dt.timedelta(minutes=n) for x in bars] for n,bars in frames.items()}
    res=[]
    for i,x in enumerate(b):
        decision=x[0]+FIVE;t=decision
        signals={n:None for n in NAMES}
        j={n:bisect.bisect_right(closes[n],decision)-1 for n in frames}
        if i<100 or j[15]<100 or j[30]<100 or j[60]<150 or any(decision-closes[n][j[n]]>=dt.timedelta(minutes=n) for n in frames):
            res.append(signals);continue
        if t.weekday()>=5 or not 7<=t.hour<19 or (t.weekday()==4 and t.hour>=19):
            res.append(signals);continue
        f,s,_,_,_=ind[5];m=frames[15];h=frames[60]
        _,mf,ms,ma,mr=ind[15];_,hf,hs,ha,_=ind[60]
        k=j[15];l=j[60];a=ma[k];a1=ha[l]
        if a<=0 or a1<=0 or x[0]-b[i-1][0]!=FIVE:res.append(signals);continue
        trend15=1 if mf[k]>ms[k] and m[k][4]>mf[k] else -1 if mf[k]<ms[k] and m[k][4]<mf[k] else 0
        trend1=1 if hf[l]>hs[l] and h[l][4]>hf[l] else -1 if hf[l]<hs[l] and h[l][4]<hf[l] else 0
        _,o,hi,lo,c=x;p=b[i-1];pc=p[4]
        d=trend15
        if d and d*(f[i]-s[i])>0 and d*(c-f[i])>0 and d*(c-o)>0 and (d*(pc-f[i-1])<=0 or (c>p[2] if d>0 else c<p[3])):
            signals["M5-session-control"]=(d,max(5,1.5*a/PIP),1.5,0)
        # only the newly closed M15 bar; prior complete M15 candle contiguous
        if closes[15][k]==decision and m[k][0]-m[k-1][0]==dt.timedelta(minutes=15):
            _,o,hi,lo,c=m[k];pc=m[k-1][4];d=trend1
            if d and d*(mf[k]-ms[k])>=.15*a and d*(c-mf[k])>0 and d*(c-o)>0 and d*(c-pc)>0 and abs(c-mf[k])<=.7*a and (lo<=mf[k] if d>0 else hi>=mf[k]):
                signals["M15-pullback"]=(d,max(12,1.4*a/PIP),1.6,48)
            # Band of 20 closes strictly before the prior bar, not including the signal bar.
            if m[k-1][0]-m[k-21][0]==dt.timedelta(minutes=15*20) and abs(hf[l]-hs[l])<=.25*a1:
                window=[v[4] for v in m[k-21:k-1]]
                mid=statistics.mean(window);sd=statistics.pstdev(window);lower=mid-2*sd;upper=mid+2*sd
                d=1 if pc<lower and mr[k-1]<35 and c>lower and c>o else -1 if pc>upper and mr[k-1]>65 and c<upper and c<o else 0
                if d:signals["M15-range-reclaim"]=(d,max(12,1.3*a/PIP),1.2,36)
        k=j[30];bb=frames[30];_,_,_,aa,_=ind[30]
        if closes[30][k]==decision and bb[k][0]-bb[k-20][0]==dt.timedelta(minutes=30*20) and trend1 and aa[k]>0:
            _,o,hi,lo,c=bb[k];upper=max(v[2] for v in bb[k-20:k]);lower=min(v[3] for v in bb[k-20:k]);d=trend1
            if d*(c-o)>0 and (c>upper if d>0 else c<lower) and hi-lo<=2.0*aa[k]:
                signals["M30-breakout"]=(d,max(15,1.6*aa[k]/PIP),2.0,72)
        if closes[60][l]==decision and h[l][0]-h[l-5][0]==dt.timedelta(hours=5) and trend1:
            _,o,hi,lo,c=h[l];d=trend1
            if d*(hf[l]-hs[l])>=.25*a1 and d*(c-o)>=.4*a1 and d*(c-h[l-3][4])>=.5*a1 and abs(c-hf[l])<=1.8*a1:
                signals["H1-momentum"]=(d,max(20,1.2*a1/PIP),1.8,96)
        res.append(signals)
    return res
def equity_floor(peak):return max(75,peak*.75,100+(peak-100)*.5 if peak>=105 else 75)
def exit_level(q,d,sl,tp):
    _,o,h,l,c=q
    if d>0:
        if o<=sl:return o,"gap-stop"
        if l<=sl:return sl,"stop"
        if h>=tp:return tp,"target"
    else:
        if o>=sl:return o,"gap-stop"
        if h>=sl:return sl,"stop"
        if l<=tp:return tp,"target"
    return None,None
def simulate(quotes,sig,name,profile,pilot=False):
    slip,commission=COSTS[profile]
    bal=peak=100.;dd=0.;p=None;closed=[];months=defaultdict(list);day=None;day_start=100.;entries=losses=0;pause=hard=False;last_loss=False;last_units=0.;max_units=0.;max_daily=0;skip=0;all_entries=0
    def close(px,t,reason):
        nonlocal p,bal,peak,dd,losses,pause,hard,last_loss,last_units
        d,e,sl,tp,units,st,life,age=p
        # All market exits receive adverse slippage, even targets (conservative).
        pp=d*(px-e)/PIP-slip-commission
        r=pp/(st+slip+commission)
        pl=pp*PIP*units if pilot else bal*.01*r
        bal+=pl;peak=max(peak,bal);dd=max(dd,1-bal/peak)
        closed.append((pp,r,pl,reason));months[t.strftime("%Y-%m")].append(pl)
        if pilot:
            last_loss=pl<0;last_units=units;losses+=int(last_loss)
            hard=bal<=equity_floor(peak)+1e-8
            pause=pause or bal<=day_start*.9+1e-8 or losses>=4
        p=None
    for i in range(1,len(quotes)):
        b,a,m=quotes[i];t=b[0]
        if hard:break
        if day!=t.date():
            day=t.date();day_start=bal;entries=losses=0;pause=False
        # force exit at first available quote at/after daily cutoff, no overnight intent
        if p and (t.weekday()>=5 or t.hour>=20 or t.hour<7 or (p[6]>0 and p[7]>=p[6])):
            d=p[0];close(b[1] if d>0 else a[1],t,"time")
        if p is None and not hard and not pause and t.weekday()<5 and 7<=t.hour<19 and t-quotes[i-1][0][0]==FIVE:
            s=sig[i-1][name]
            if s and (not pilot or (entries<20 and all_entries<200)):
                d,st,rr,life=s
                spread=(a[1]-b[1])/PIP
                if spread<0 or spread>min(1.5,.2*st):skip+=1
                else:
                    e=(a[1] if d>0 else b[1])+d*slip*PIP
                    units=1000.
                    if pilot:
                        cap=min(bal*.05,bal-equity_floor(peak),bal-day_start*.9)
                        # include exit slippage/commission, and reserve spread plus entry slippage
                        reserve=(st+2*slip+commission+spread)*PIP
                        units=math.floor(max(0,min(cap/reserve,bal*.30*200/e))/1000)*1000
                        if last_loss:units=min(units,last_units)
                    if units<1000:skip+=1
                    else:
                        p=(d,e,e-d*st*PIP,e+d*st*rr*PIP,units,st,life,0)
                        entries+=1;all_entries+=1;max_daily=max(max_daily,entries);max_units=max(max_units,units)
        if p:
            d,e,sl,tp,units,st,life,age=p;q=b if d>0 else a
            if pilot:
                capfloor=max(equity_floor(peak),day_start*.9)
                riskpx=e+d*((capfloor-bal)/units+(slip+commission)*PIP)
                sl=max(sl,riskpx) if d>0 else min(sl,riskpx)
            px,reason=exit_level(q,d,sl,tp)
            adverse=(min(q[1],max(q[3],sl)) if d>0 else max(q[1],min(q[2],sl)))
            r=(d*(adverse-e)/PIP-slip-commission)/(st+slip+commission)
            worst=bal+(r*bal*.01 if not pilot else units*PIP*(d*(adverse-e)/PIP-slip-commission))
            dd=max(dd,1-worst/peak)
            if px is not None:close(px,t,reason)
            else:p=(d,e,p[2],tp,units,st,life,age+1)
    if p:
        b,a,_=quotes[-1];d=p[0];close(b[4] if d>0 else a[4],b[0],"sample-end")
    n=len(closed);win=sum(x[0]>0 for x in closed);pos=sum(x[0] for x in closed if x[0]>0);neg=-sum(x[0] for x in closed if x[0]<0);rs=[x[1] for x in closed]
    return dict(n=n,wins=win,winPct=round(100*win/n,2) if n else 0,pf=round(pos/neg,4) if neg else (999 if pos else 0),meanR=round(statistics.mean(rs),5) if rs else 0,netPips=round(sum(x[0] for x in closed),2),end=round(bal,2),dd=round(100*dd,2),months={k:{"n":len(v),"pnl":round(sum(v),3)} for k,v in sorted(months.items())},maxDaily=max_daily,maxUnits=int(max_units),skips=skip,hardStop=hard)
def passes(x):
    b,s=x["base"],x["stress"]
    return b["n"]>=100 and s["n"]>=100 and b["pf"]>=1.20 and s["pf"]>=1.05 and b["meanR"]>0 and s["meanR"]>0 and max(b["dd"],s["dd"])<=15 and sum(v["pnl"]>0 for v in b["months"].values())>=3
def report(q,s,tag):
    out={}
    for n in NAMES:
        out[n]={}
        for profile in COSTS:
            x=simulate(q,s,n,profile);out[n][profile]=x
            print("RESULT",tag,n,profile,json.dumps(x,separators=(",",":")))
    return out
def sub(q,s,start,end):
    lo=parse_time(start);hi=parse_time(end);indices=[i for i,x in enumerate(q) if lo<=x[0][0]<hi]
    if len(indices)<8000:raise ValueError("too few paired bars after warmup")
    i,j=indices[0],indices[-1]+1;return q[i:j],s[i:j]
def selftest():
    t=parse_time("2025-01-06T10:00:00Z")
    assert exit_level((t,1.1,1.102,1.098,1.1),1,1.099,1.101)==(1.099,"stop")
    assert exit_level((t,1.097,1.098,1.096,1.097),1,1.099,1.101)==(1.097,"gap-stop")
    assert exit_level((t,1.1,1.102,1.098,1.1),-1,1.101,1.099)==(1.101,"stop")
    assert equity_floor(105)==102.5
    print("SELFTEST PASS: stop-first buy/sell, adverse gap, profit floor")
def main():
    p=argparse.ArgumentParser();p.add_argument("--bid",required=True);p.add_argument("--ask",required=True);p.add_argument("--phase",choices=["dev","holdout"],required=True);p.add_argument("--selection",default="v9-selection.json");args=p.parse_args();selftest()
    q=pair(load(args.bid),load(args.ask));s=features(q)
    start,end=("2024-02-01","2024-07-01") if args.phase=="dev" else ("2025-02-01","2025-07-01")
    q,s=sub(q,s,start,end);print("PERIOD",args.phase,len(q),q[0][0][0],q[-1][0][0]);r=report(q,s,args.phase)
    if args.phase=="dev":
        eligible=[n for n in NAMES if passes(r[n])]
        selected=max(eligible,key=lambda n:r[n]["stress"]["meanR"]) if eligible else None
        Path(args.selection).write_text(json.dumps({"selected":selected,"eligible":eligible}));print("LOCKED_SELECTION",selected or "NONE",eligible)
    else:selected=json.loads(Path(args.selection).read_text())["selected"];print("HOLDOUT_GATE",bool(selected and passes(r[selected])),"locked",selected or "NONE")
    for n in dict.fromkeys(["M5-session-control",selected] if selected else ["M5-session-control"]):
        for profile in COSTS:print("PILOT",args.phase,n,profile,json.dumps(simulate(q,s,n,profile,True),separators=(",",":")))
    print("RESEARCH ONLY; no live authorization and no cBot promotion.")
if __name__=="__main__":main()
