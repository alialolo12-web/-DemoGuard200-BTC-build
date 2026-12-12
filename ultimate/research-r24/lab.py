#!/usr/bin/env python3
"""R24 — preregistered regime hypotheses on additional years.
Research only. 2019/2020 outside the documented 2021-26 research periods;
not claimed to be provably untouched across all prior work. No broker orders.
"""
from pathlib import Path
import csv,sys,importlib.util,datetime as dt,json,math,hashlib
from collections import defaultdict,Counter
import numpy as np
spec=importlib.util.spec_from_file_location("r23_pinned",Path(__file__).resolve().parents[1]/"research-r23/lab.py")
sim=importlib.util.module_from_spec(spec);sys.modules[spec.name]=sim;spec.loader.exec_module(sim)
v=sim.v;P=v.P;STEP=v.STEP;PAIRS=v.PAIRS;PIP=v.PIP
PHASES={"dev1":("2019-02-01","2019-07-01"),"dev2":("2019-07-01","2020-01-01"),
        "check1":("2020-01-01","2020-07-01"),"check2":("2020-07-01","2021-01-01"),
        "recent":("2026-02-01","2026-12-12"),"december":("2026-12-01","2026-12-12")}
ARMS=("compression_break","trend_retest","failed_range")
CONFIGS=[(a,rr) for a in ARMS for rr in (1.,1.5)]
def read(path):
    rows={}
    with path.open(newline="") as f:
        rd=csv.DictReader(f);cols={k.lower().strip():k for k in rd.fieldnames}
        tk=next(cols[k] for k in ("timestamp","time","datetime","date") if k in cols)
        last=None
        for row in rd:
            t=P(row[tk]);b=tuple(float(row[cols[k]]) for k in ("open","high","low","close"))
            o,h,l,c=b
            if t.minute%15 or t.second or t.microsecond or last is not None and t<=last or not all(math.isfinite(x) and x>0 for x in b) or h<max(o,c) or l>min(o,c) or l>h:raise ValueError(f"invalid M15 {path} {t}")
            rows[t]=b;last=t
    return rows
def load(root,start,end):
    series=[];hashes={};cover={}
    for pair in PAIRS:
        b,a=[read(root/f"{pair.lower()}-{side}.csv") for side in ("bid","ask")]
        q={t:(x,a[t]) for t,x in b.items() if t in a and all(i<=j+1e-8 for i,j in zip(x,a[t]))}
        cover[pair]=len(q)/max(len(b),len(a))
        if cover[pair]<.98:raise ValueError(f"low side coverage {pair}")
        for side in ("bid","ask"):
            path=root/f"{pair.lower()}-{side}.csv";hashes[path.name]=hashlib.sha256(path.read_bytes()).hexdigest()
        series.append(q)
    times=sorted(set.intersection(*(set(x) for x in series)));common=len(times)/max(len(x) for x in series)
    if common<.98 or len(times)<22000 or times[0]>P(start)+dt.timedelta(days=4) or times[-1]<P(end)-dt.timedelta(days=4):raise ValueError("incomplete joint history")
    q=np.array([[s[t] for s in series] for t in times],dtype=float)
    return times,q,dict(rows=len(times),coverage=common,pairs=cover,first=times[0].isoformat(),last=times[-1].isoformat(),sha256=hashes)
def setup(arm,d,o,h,l,c,prev,upper,lower,atr,ratio,trend,slow):
    if not .25*atr<=h-l<=2.5*atr:return None
    loc=d*(c-(h+l)/2)/(h-l)
    if loc<.18 or d*(c-o)<.10*atr:return None
    edge=upper if d>0 else lower;exc=d*(c-edge)
    if arm=="compression_break":
        if ratio<=.82 and d*trend>=.30*atr and d*slow>=.25*atr and d*(prev-edge)<=0 and .05*atr<=exc<=.8*atr:
            return (1-ratio)+exc/atr+.1*d*trend/atr
    elif arm=="trend_retest":
        # Trend on completed H1; M15 pullback through short range edge
        # followed by a close back in trend direction.
        if d*trend>=.55*atr and d*slow>=.45*atr and d*(prev-edge)>=.03*atr and .03*atr<=exc<=.75*atr:
            near=(edge-.45*atr<=l<=edge+.1*atr) if d>0 else (edge-.1*atr<=h<=edge+.45*atr)
            if near:return exc/atr+.15*d*trend/atr
    elif arm=="failed_range":
        opposite=lower if d>0 else upper
        if abs(trend)<=.45*atr and abs(slow)<=.8*atr and ratio<=1.25 and lower<=c<=upper and .06*atr<=d*(c-opposite)<=1.0*atr:
            if (l<lower-.06*atr if d>0 else h>upper+.06*atr):return d*(c-opposite)/atr+loc
    return None
def make_signals(times,q):
    b=q[:,:,0,:];o,h,l,c=(b[:,:,i] for i in range(4))
    tr=np.maximum(h-l,np.maximum(abs(h-np.roll(c,1,axis=0)),abs(l-np.roll(c,1,axis=0))))
    # hourly closes, never use forming higher-timeframe data
    groups=defaultdict(list)
    for i,t in enumerate(times):groups[t.replace(minute=0)].append(i)
    ht=[];hc=[]
    for t,idx in groups.items():
        if len(idx)==4 and times[idx[0]]==t and times[idx[-1]]==t+3*STEP:
            ht.append(t+dt.timedelta(hours=1));hc.append(c[idx[-1]])
    hc=np.array(hc);k=-1;out={}
    for i,t in enumerate(times):
        while k+1<len(ht) and ht[k+1]<=t:k+=1
        if i<60 or k<25 or t-ht[k]>=dt.timedelta(hours=1):continue
        if t.weekday()>=5 or not 7<=t.hour<17 or t.weekday()==4 and t.hour>=16:continue
        if times[i-41]!=t-41*STEP or ht[k]-ht[k-5]!=dt.timedelta(hours=5):continue
        atr=np.maximum(tr[i-16:i].mean(axis=0),3*PIP)
        ratio=tr[i-9:i-1].mean(axis=0)/np.maximum(tr[i-41:i-9].mean(axis=0),PIP)
        trend=hc[k-4:k+1].mean(axis=0)-hc[k-19:k+1].mean(axis=0)
        slow=hc[k]-hc[k-6]
        upper=h[i-13:i-1].max(axis=0);lower=l[i-13:i-1].min(axis=0)
        # For retests use an older range that ends before the preceding breakout bar.
        ret_hi=h[i-14:i-2].max(axis=0);ret_lo=l[i-14:i-2].min(axis=0)
        for arm in ARMS:
            rows=[]
            for j in range(7):
                a=float(atr[j]);u=float(ret_hi[j] if arm=="trend_retest" else upper[j]);z=float(ret_lo[j] if arm=="trend_retest" else lower[j])
                if not 2*a<=u-z<=10*a:continue
                stop=float(max(12*PIP[j],2.2*a))
                if stop>35*PIP[j]:continue
                for d in (1,-1):
                    rank=setup(arm,d,float(o[i-1,j]),float(h[i-1,j]),float(l[i-1,j]),float(c[i-1,j]),float(c[i-2,j]),u,z,a,float(ratio[j]),float(trend[j]),float(slow[j]))
                    if rank is not None:rows.append((float(rank),j,d,stop))
            if rows:out.setdefault(i,{})[arm]=sorted(rows,key=lambda row:(-row[0],row[1],row[2]))
    return out
def signal_diagnostic(times,q,sig,arm,rr,profile,phase):
    # Independent hypothetical top-ranked signals. Overlap allowed: diagnostic only.
    # No account minimum-lot or equity floor; assess direction and friction before sizing.
    slip,fee,markup,carry=v.PROFILES[profile];start,end=map(P,PHASES[phase])
    endi=next((i for i,t in enumerate(times) if t>=end),len(times));vals=[];unresolved=0;blocked=0
    for i,arms in sig.items():
        if not start<=times[i]<end or arm not in arms:continue
        _,j,d,stop=arms[arm][0];pip=PIP[j]
        bid,ask=q[i,j,0,0]-markup*pip/2,q[i,j,1,0]+markup*pip/2
        if ask-bid>min(.12*stop,3*pip):blocked+=1;continue
        entry=float((ask if d>0 else bid)+d*slip*pip)
        sl=entry-d*stop;tp=entry+d*rr*stop
        for k in range(i,endi):
            if times[k]>times[i]+dt.timedelta(days=5):break
            o,h,l,c=sim.executable(q,k,j,d,markup)
            if d*(o-sl)<=0:px=o
            elif (l<=sl if d>0 else h>=sl):px=sl
            elif (h>=tp if d>0 else l<=tp):px=tp
            else:continue
            net=(d*(px-entry)-(slip+fee+carry*max(0,(times[k].date()-times[i].date()).days))*pip)/(stop+(slip+fee)*pip)
            vals.append(float(net));break
        else:
            unresolved+=1;continue
        # A loop terminated by the time horizon, not an actual closing price.
        if times[k]>times[i]+dt.timedelta(days=5):unresolved+=1
    n=len(vals);w=sum(x>0 for x in vals);gp=sum(max(x,0) for x in vals);gl=-sum(min(x,0) for x in vals)
    return dict(n=n,wins=w,winPct=round(100*w/n,3) if n else None,meanR=round(sum(vals)/n,5) if n else None,pf=round(gp/gl,4) if gl else None,unresolved=unresolved,spreadBlocked=blocked)
def replay(times,q,sig,arm,rr,phase,profile):
    sim.ARM=arm;sim.RR=rr;sim.PHASES=PHASES
    return sim.replay(times,q,sig,"market",profile,phase)
def diagpass(m,profile):
    return m["n"]>=60 and m["meanR"] is not None and m["meanR"]>0 and m["pf"] is not None and m["pf"]>=(1.20 if profile=="raw" else 1.05)
def portfolio_pass(m,profile):
    return m["n"]>=15 and m["netUSD"]>0 and m["pf"] is not None and m["pf"]>=(1.2 if profile=="raw" else 1.05) and m["avgWinLoss"] is not None and m["avgWinLoss"]>=.5 and m["maxDDPct"]<=8 and not m["hard"]
def evaluate(data,arm,rr,phase):
    times,q,sig=data
    return {profile:{"portfolio":replay(times,q,sig,arm,rr,phase,profile),"direction":signal_diagnostic(times,q,sig,arm,rr,profile,phase)} for profile in v.PROFILES}
def phasepass(x):
    return all(diagpass(z["direction"],p) and portfolio_pass(z["portfolio"],p) for p,z in x.items())
def selftest():
    sim.selftest()
    assert setup("compression_break",1,9.9,10.4,9.8,10.3,9.95,10,8,1,.7,.5,.4) is not None
    assert setup("compression_break",1,9.9,10.4,9.8,10.3,9.95,10,8,1,1.1,.5,.4) is None
    assert setup("failed_range",1,8.0,8.4,7.7,8.3,8.1,10,8,1,.8,.1,.2) is not None
    assert setup("trend_retest",1,10,10.45,9.9,10.35,10.2,10,8,1,.9,.6,.5) is not None
    print("R24_SELFTEST PASS frozen signal predicates",flush=True)
def main():
    selftest()
    t,q,old=load(Path("historical"),"2019-01-01","2021-01-01");olddata=(t,q,make_signals(t,q))
    t,q,new=load(Path("recent"),"2026-01-01","2026-12-12");newdata=(t,q,make_signals(t,q))
    rows=[]
    for arm,rr in CONFIGS:
        dev={phase:evaluate(olddata,arm,rr,phase) for phase in ("dev1","dev2")}
        ok=all(phasepass(x) for x in dev.values())
        rank=min(x["stress"]["direction"]["meanR"] if x["stress"]["direction"]["meanR"] is not None else -100. for x in dev.values())
        rows.append(dict(arm=arm,rr=rr,development=dev,eligible=ok,rank=rank))
        print("R24_DEV",arm,rr,"eligible",ok,"weakestStressR",rank,flush=True)
    good=[x for x in rows if x["eligible"]]
    # Lock selection on 2019 only. When none passes, descriptive direction leader
    # is examined, never treated as a qualified candidate.
    enough=[x for x in rows if all(z["direction"]["n"]>=60 for p in x["development"].values() for z in p.values())]
    chosen=max(good or enough or rows,key=lambda x:x["rank"])
    checks={phase:evaluate(olddata if phase.startswith("check") else newdata,chosen["arm"],chosen["rr"],phase) for phase in ("check1","check2","recent","december")}
    positive=chosen["eligible"] and all(phasepass(checks[p]) for p in ("check1","check2","recent"))
    target80=positive and all(z["portfolio"]["winPct"]>=80 for p in ("check1","check2","recent") for z in checks[p].values())
    out=dict(status="RESEARCH_ONLY",candidateCount=len(rows),developmentEligible=len(good),historicalCoverage=old,recentCoverage=new,
             seedUSD=sim.START,peakLowerBound=sim.INITIAL_PEAK,selected=chosen,checks=checks,positiveScreen=positive,target80=target80,development=rows)
    Path("r24-results.json").write_text(json.dumps(out,indent=2,allow_nan=False))
    print("R24_RESULT",json.dumps({k:x for k,x in out.items() if k not in ("historicalCoverage","recentCoverage","development")},separators=(",",":"),allow_nan=False),flush=True)
if __name__=="__main__":main()
