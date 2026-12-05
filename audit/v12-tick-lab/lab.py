#!/usr/bin/env python3
"""Offline tick execution audit. No broker API and no orders."""
import argparse, array, bisect, csv, datetime as dt, json, math, statistics, sys
from collections import defaultdict
from pathlib import Path
import numpy as np
root=Path(__file__).resolve().parent.parent
sys.path.insert(0,str(root/"v8-strategy-lab"))
from lab import agg,ema,atr
PIP=.0001
BAR=300000
NAMES=("M5-control","Activity-filter","Retest-entry","Activity-trailing")
COSTS={"base":(250,.25,.60),"stress":(1000,.75,1.20)}
DATES={"dev":("2024-03-04","2024-04-01"),"check":("2025-12-01","2025-12-29")}
def ms(s):
    s=str(s).strip()
    if s.isdigit():
        v=int(s)
        return v if v>=1000000000000 else v*1000
    t=dt.datetime.fromisoformat(s.replace("Z","+00:00"))
    if t.tzinfo is None:t=t.replace(tzinfo=dt.timezone.utc)
    return int(t.timestamp()*1000)
def utc(t):return dt.datetime.fromtimestamp(int(t)/1000,dt.timezone.utc)
def load(files,phase):
    start,end=map(ms,DATES[phase])
    tt=array.array("q");bb=array.array("d");aa=array.array("d")
    last=-1;rejected=0
    for path in sorted(files):
        count=0
        with path.open(newline="") as f:
            r=csv.reader(f);header=next(r);ix={x.strip().lower():i for i,x in enumerate(header)}
            ti=ix["timestamp"];bi=ix["bidprice"];ai=ix["askprice"]
            for x in r:
                t=ms(x[ti]);b=float(x[bi]);a=float(x[ai])
                if not start<=t<end:
                    rejected+=1;continue
                if t<last:raise ValueError("unordered tick at "+str(path))
                if not (math.isfinite(b) and math.isfinite(a) and b>0 and a>=b):
                    raise ValueError("invalid tick at "+str(path))
                tt.append(t);bb.append(b);aa.append(a);last=t;count+=1
        print("FILE",path.name,"ticks",count)
        if count<10000:raise ValueError("suspiciously short week "+path.name)
    if len(tt)<200000:raise ValueError("insufficient ticks")
    t=np.asarray(tt);b=np.asarray(bb);a=np.asarray(aa)
    print("TICKS",phase,len(t),"from",utc(t[0]),"through",utc(t[-1]),"outside_excluded",rejected,
          "duplicate_timestamps",int(np.sum(t[1:]==t[:-1])),"median_spread",round(float(np.median((a-b)/PIP)),4))
    return t,b,a
def features(t,b,a):
    bucket=t//BAR*BAR
    ix=np.r_[0,np.flatnonzero(bucket[1:]!=bucket[:-1])+1]
    ends=np.r_[ix[1:],len(t)]
    keys=bucket[ix];mid=(a+b)*.5
    bars=list(zip([utc(x) for x in keys],mid[ix],np.maximum.reduceat(mid,ix),np.minimum.reduceat(mid,ix),mid[ends-1]))
    counts=ends-ix;spread=(a-b)/PIP
    median=np.array([np.median(spread[l:r]) for l,r in zip(ix,ends)])
    m=agg(bars,15);h=agg(bars,60)
    close=[z[4] for z in bars];mc=[z[4] for z in m];hc=[z[4] for z in h]
    f,s=ema(close,9),ema(close,20);mf,mslow,ma=ema(mc,20),ema(mc,50),atr(m)
    mt=[z[0]+dt.timedelta(minutes=15) for z in m];ht=[z[0]+dt.timedelta(hours=1) for z in h]
    out={n:[] for n in NAMES};continuous=0;eligible=0
    for i,x in enumerate(bars):
        continuous=continuous+1 if i and keys[i]-keys[i-1]==BAR else 1
        if i<100 or continuous<25:continue
        decision=int(keys[i]+BAR);dtime=utc(decision)
        if dtime.weekday()>=5 or not 7<=dtime.hour<19:continue
        j=bisect.bisect_right(mt,dtime)-1;k=bisect.bisect_right(ht,dtime)-1
        if j<100 or k<150 or dtime-mt[j]>=dt.timedelta(minutes=15) or dtime-ht[k]>=dt.timedelta(hours=1):continue
        vol=ma[j]
        if vol<=0:continue
        eligible+=1
        _,o,hi,lo,c=x;pc=bars[i-1][4]
        d=1 if mf[j]>mslow[j] and mc[j]>mf[j] else -1 if mf[j]<mslow[j] and mc[j]<mf[j] else 0
        if not d:continue
        if not (d*(f[i]-s[i])>0 and d*(c-f[i])>0 and d*(c-o)>0 and
            (d*(pc-f[i-1])<=0 or (c>bars[i-1][2] if d>0 else c<bars[i-1][3]))):continue
        stop=max(5.,1.5*vol/PIP)
        # activity uses only completed bar and its preceding 24 contiguous bars
        liquid=counts[i]>=np.median(counts[i-24:i]) and median[i]<=.8 and 7<=dtime.hour<16
        base=(decision,d,float(stop),float(c),float(vol),False,False)
        out["M5-control"].append(base)
        if liquid:
            out["Activity-filter"].append(base)
            out["Activity-trailing"].append((*base[:-2],False,True))
        out["Retest-entry"].append((*base[:-2],True,False))
    print("BARS",len(bars),"eligible",eligible,"signals",json.dumps({k:len(v) for k,v in out.items()}))
    return out
def entry_index(t,b,a,signal,latency):
    decision,d,st,c,vol,retest,trail=signal
    begin=int(np.searchsorted(t,decision+latency,side="left"))
    if begin>=len(t):return None
    if retest:
        end=int(np.searchsorted(t,decision+BAR,side="left"))
        if end<=begin:return None
        mid=(a[begin:end]+b[begin:end])*.5
        # Observe retracement of .2 ATR; cancel at .8 ATR adverse. No assumed limit fills.
        hit=np.flatnonzero(d*(mid-c)<=-.2*vol)
        bad=np.flatnonzero(d*(mid-c)<=-.8*vol)
        if not len(hit) or (len(bad) and bad[0]<=hit[0]):return None
        observed=begin+int(hit[0])
        begin=int(np.searchsorted(t,t[observed]+latency,side="left"))
        if begin>=end or d*((a[begin]+b[begin])*.5-c)<=-.8*vol:return None
    elif t[begin]-decision>30000:return None
    spread=(a[begin]-b[begin])/PIP
    if not 0<=spread<=min(1.5,.2*st):return None
    return begin
def replay_one(t,b,a,s,profile):
    latency,slip,fee=COSTS[profile]
    idx=entry_index(t,b,a,s,latency)
    if idx is None:return None
    decision,d,st,c,vol,retest,trail=s
    entry=(a[idx] if d>0 else b[idx])+d*slip*PIP
    # Signed executable price change: positive is favorable for either side.
    close_time=utc(t[idx]).replace(hour=20,minute=0,second=0,microsecond=0)
    deadline=int(close_time.timestamp()*1000)
    end=min(int(np.searchsorted(t,deadline,side="left")),len(t)-1)
    if end<idx:return None
    q=(b if d>0 else a)
    # The cutoff quote is handled as a market exit, not as an in-session target.
    dif=d*(q[idx:end]-entry)/PIP
    floor=np.full(len(dif),-st)
    if trail and len(dif)>1:
        # Only a quote already observed at least latency ms ago may amend the stop.
        # Target remains 1.5R; stop never loosens; no retroactive favorable fill.
        maxprev=np.maximum.accumulate(dif)
        prior=np.searchsorted(t[idx:end],t[idx:end]-latency,side="right")-1
        active=prior>=0
        fav=np.full(len(dif),-np.inf);fav[active]=maxprev[prior[active]]
        armed=fav>=.8*st
        floor[armed]=slip+fee
        moved=fav>=1.2*st
        floor[moved]=np.maximum(floor[moved],fav[moved]-.8*st)
    hit=np.flatnonzero((dif<=floor)|(dif>=1.5*st))
    reason="cutoff";trigger=end
    if len(hit):
        loc=int(hit[0]);trigger=idx+loc
        reason="stop" if dif[loc]<=floor[loc] else "target"
    # First available quote after simulated execution latency. Target fill capped conservatively.
    fill=int(np.searchsorted(t,t[trigger]+latency,side="left"))
    if fill>=len(t):fill=len(t)-1;reason="sample-end"
    realized=d*(q[fill]-entry)/PIP
    if reason=="target":realized=min(realized,1.5*st)
    net=realized-slip-fee
    risk=st+slip+fee
    # Observed adverse quote excursion until fill, including gap beyond the planned stop.
    worst=min(0.,float(np.min(d*(q[idx:fill+1]-entry)/PIP-slip-fee)))/risk
    return (int(t[idx]),int(t[fill]),float(net),float(net/risk),worst,reason,float((a[idx]-b[idx])/PIP))
def replay(t,b,a,signals,profile):
    rows=[];free=-1;skipped=0
    for s in signals:
        if s[0]<=free:continue
        z=replay_one(t,b,a,s,profile)
        if z is None:skipped+=1;continue
        rows.append(z);free=z[1]
    return rows,skipped
def metrics(rows,skipped):
    n=len(rows);p=sum(x[2] for x in rows if x[2]>0);l=-sum(x[2] for x in rows if x[2]<0)
    bal=peak=100.;dd=0.;days=defaultdict(int);weeks=defaultdict(float);reasons=defaultdict(int)
    for start,end,pp,r,worst,reason,spread in rows:
        dd=max(dd,1-(bal+bal*.01*worst)/peak)
        pl=bal*.01*r;bal+=pl;peak=max(peak,bal);dd=max(dd,1-bal/peak)
        days[utc(start).date()]+=1;w=utc(end).isocalendar();weeks[(w.year,w.week)]+=pl;reasons[reason]+=1
    return dict(n=n,wins=sum(x[2]>0 for x in rows),winPct=round(100*sum(x[2]>0 for x in rows)/n,2) if n else 0,
        pf=round(p/l,4) if l else (999 if p else 0),netPips=round(p-l,2),
        meanR=round(statistics.mean(x[3] for x in rows),6) if n else 0,end=round(bal,2),dd=round(dd*100,2),
        maxDaily=max(days.values(),default=0),positiveWeeks=sum(x>0 for x in weeks.values()),
        weeks=len(weeks),medianEntrySpread=round(statistics.median(x[6] for x in rows),4) if n else None,
        skips=skipped,reasons=dict(reasons))
def gate(r):
    a,b=r["base"],r["stress"]
    return all(x["n"]>=100 and x["meanR"]>0 and x["dd"]<=15 and x["positiveWeeks"]>=3 for x in (a,b)) and a["pf"]>=1.2 and b["pf"]>=1.05
def selftest():
    start=ms("2024-03-04T10:00:00Z")
    t=np.array([start,start+250,start+500,start+750,start+1000,start+1250,start+1500,start+2000,start+3000])
    b=np.array([1.1,1.1,1.1015,1.1015,1.1015,1.099,1.099,1.099,1.099])
    a=b+.00002
    s=(start,1,8,1.1,.001,False,False)
    z=replay_one(t,b,a,s,"base");assert z and z[5]=="target" and z[2]>0
    b=np.array([1.1,1.1,1.099,1.098,1.098,1.102,1.102,1.102,1.102]);a=b+.00002
    z=replay_one(t,b,a,s,"base");assert z and z[5]=="stop" and z[2]<-8
    assert entry_index(t,b,b+.0005,s,250) is None
    assert entry_index(t+60000,b,a,s,250) is None
    print("SELFTEST PASS: chronological quote fills, adverse stop gap, spread rejection, stale quote rejection")
def main():
    p=argparse.ArgumentParser();p.add_argument("--data",required=True);p.add_argument("--phase",choices=DATES,required=True);a=p.parse_args();selftest()
    files=list(Path(a.data).glob(a.phase+"-*.csv"))
    if len(files)!=4:raise ValueError("expected exactly 4 weekly tick files, got "+str(len(files)))
    t,b,ask=load(files,a.phase);signals=features(t,b,ask);out={}
    for name,ss in signals.items():
        out[name]={}
        for profile in COSTS:
            rows,skipped=replay(t,b,ask,ss,profile);r=metrics(rows,skipped);out[name][profile]=r
            print("RESULT",a.phase,name,profile,json.dumps(r,separators=(",",":")))
    print("PASS_LIST",a.phase,json.dumps([n for n,r in out.items() if gate(r)]))
    Path(a.phase+"-results.json").write_text(json.dumps({"phase":a.phase,"ticks":len(t),"results":out}))
    print("OFFLINE DIAGNOSTIC ONLY. Short samples, no broker execution or new cBot.")
if __name__=="__main__":main()
