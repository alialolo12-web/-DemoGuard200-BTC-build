#!/usr/bin/env python3
"""R21 synchronized USD portfolio research. No broker orders. Frozen before data retrieval.
Use completed hourly candles, M15 execution-side quotes. Select only on Jan-Jun 2026.
Compare unchanged candidate in Jul-Sep, Oct-Nov, Dec1-11. Previously viewed 2026 periods
are chronological checks, NOT an independent holdout. No tuning after seeing results."""
from pathlib import Path
import datetime as dt,importlib.util,json,math,hashlib
from collections import defaultdict,Counter
import numpy as np
spec=importlib.util.spec_from_file_location("v8",Path(__file__).resolve().parents[2]/"audit/v8-strategy-lab/lab.py")
v=importlib.util.module_from_spec(spec);spec.loader.exec_module(v)
P=v.parse_time
PAIRS=("EURUSD","GBPUSD","AUDUSD","NZDUSD","USDJPY","USDCAD","USDCHF")
USD=np.array([-1,-1,-1,-1,1,1,1])
PIP=np.array([.01 if p=="USDJPY" else .0001 for p in PAIRS])
PHASES={"dev1":("2026-01-15","2026-04-01"),"dev2":("2026-04-01","2026-07-01"),"check1":("2026-07-01","2026-10-01"),"check2":("2026-10-01","2026-12-01"),"recent":("2026-12-01","2026-12-12")}
# The 2026 dates have previously been researched; no independent holdout claim.
# Conservative assumptions: cTrader raw-account fee proxy, standard markup/stress,
# and adverse execution and carry. $188.95 is a simulation seed, not a deposit.
PROFILES={"raw":(.25,.60,0.,.6),"stress":(.75,1.20,.75,1.5)}
START=188.95
RISK=.02;TOTAL=.03;DAY=.03;DRAWDOWN=.10
CONFIGS=[(arm,rr) for arm in ("factor_trend","relative_break","relative_retest","relative_reversal") for rr in (1.,1.5)]
STEP=dt.timedelta(minutes=15)
def usd_value(j,units,delta,price):
    return float(units*delta/price if USD[j]==1 else units*delta)
def direction(j,d):return int(USD[j]*d)
def load():
    allq=[];coverage={};hashes={}
    for name in PAIRS:
        files=[Path("data")/f"{name.lower()}-{s}.csv" for s in ("bid","ask")]
        b,a=[v.load(p) for p in files]
        am={x[0]:x[1:] for x in a};q={x[0]:(x[1:],am[x[0]]) for x in b if x[0] in am and all(x1<=y1+1e-8 for x1,y1 in zip(x[1:],am[x[0]]))}
        c=len(q)/max(len(b),len(a))
        if c<.98:raise ValueError(f"{name} paired coverage {c}")
        coverage[name]=c
        for f in files:hashes[f.name]=hashlib.sha256(f.read_bytes()).hexdigest()
        allq.append(q)
    times=sorted(set.intersection(*(set(x) for x in allq)))
    if len(times)<22000 or times[0]>P("2026-01-04") or times[-1]<P("2026-12-11T20:00:00"):raise ValueError("missing 2026 joint coverage")
    common=len(times)/max(len(x) for x in allq)
    if common<.98:raise ValueError(f"joint coverage {common}")
    q=np.array([[q[t] for q in allq] for t in times],dtype=float)
    return times,q,{"commonRows":len(times),"commonCoverage":common,"pairs":coverage,"sha256":hashes,"first":times[0].isoformat(),"last":times[-1].isoformat()}
def compute(times,q):
    # q: time,pair,bid/ask,OHLC. Strictly completed H1/H4 intervals.
    groups=defaultdict(list)
    for i,t in enumerate(times):groups[t.replace(minute=0)].append(i)
    ht=[];bars=[]
    for start,idx in groups.items():
        if len(idx)!=4 or times[idx[0]]!=start or times[idx[-1]]!=start+3*STEP:continue
        b=q[idx,:,0,:];ht.append(start);bars.append(np.stack((b[0,:,0],b[:,:,1].max(axis=0),b[:,:,2].min(axis=0),b[-1,:,3]),axis=1))
    H=np.array(bars);C=H[:,:,3];T={t+dt.timedelta(hours=1):i for i,t in enumerate(ht)}
    groups=defaultdict(list)
    for i,t in enumerate(ht):groups[t.replace(hour=t.hour//4*4)].append(i)
    ft=[];F=[]
    for start,idx in groups.items():
        if len(idx)==4 and ht[idx[0]]==start and ht[idx[-1]]==start+dt.timedelta(hours=3):
            ft.append(start+dt.timedelta(hours=4));F.append(C[idx[-1]])
    F=np.array(F);fend={t:i for i,t in enumerate(ft)}
    result={};last_f=-1
    tr=np.maximum(H[:,:,1]-H[:,:,2],np.maximum(abs(H[:,:,1]-np.roll(C,1,axis=0)),abs(H[:,:,2]-np.roll(C,1,axis=0))))
    for i,t in enumerate(times):
        if t.minute or t.weekday()>=5 or not 6<=t.hour<20 or t.weekday()==4 and t.hour>=17:continue
        h=T.get(t)
        while last_f+1<len(ft) and ft[last_f+1]<=t:last_f+=1
        k=last_f
        if h is None or h<30 or k<24 or t-ft[k]>=dt.timedelta(hours=4):continue
        if ht[h]-ht[h-4]!=dt.timedelta(hours=4) or ft[k]-ft[k-2]!=dt.timedelta(hours=8):continue
        # Avoid making decisions after missing hourly history; long lookback can span weekends.
        a=tr[h-13:h+1].mean(axis=0);scale=np.maximum(a,8*PIP)
        fast=(C[h]-C[h-4])/scale;slow=(C[h]-C[h-24])/scale
        trend=(F[k-4:k+1].mean(axis=0)-F[k-19:k+1].mean(axis=0))/scale
        body=(C[h]-H[h,:,0])/scale;span=(H[h,:,1]-H[h,:,2])/scale
        loc=(C[h]-(H[h,:,1]+H[h,:,2])/2)/np.maximum(H[h,:,1]-H[h,:,2],1e-12)
        factor4=float(np.median(fast*USD));factor24=float(np.median(slow*USD))
        residual=fast*USD-factor4
        # All signals use only quotes observed before t. No current-bar extrema.
        sig={arm:[] for arm,_ in CONFIGS}
        for j in range(len(PAIRS)):
            if not .20<=span[j]<=2.5:continue
            stop=max(18*PIP[j],1.35*a[j])
            if stop>55*PIP[j]:continue
            for d in (1,-1):
                u=direction(j,d)
                arms={}
                arms["factor_trend"]=(u*factor4>=.45 and u*factor24>=.65 and d*trend[j]>=.35 and d*fast[j]>=.35 and d*body[j]>=.12 and d*loc[j]>=.12,
                    min(u*factor4,u*factor24)+d*trend[j]/2)
                br=(C[h,j]>H[h-8:h,j,1].max()) if d>0 else (C[h,j]<H[h-8:h,j,2].min())
                arms["relative_break"]=(br and u*residual[j]>=.35 and u*factor4>=-.10 and d*trend[j]>=.2 and d*loc[j]>=.18,
                    u*residual[j]+d*trend[j]/2)
                arms["relative_retest"]=(d*trend[j]>=.6 and u*factor24>=.3 and d*fast[j]<=-.25 and d*body[j]>=.15 and d*loc[j]>=.18,
                    d*trend[j]-d*fast[j])
                arms["relative_reversal"]=(abs(factor4)<=.55 and abs(trend[j])<=1.25 and u*residual[j]<=-.7 and d*body[j]>=.20 and d*loc[j]>=.22,
                    -u*residual[j])
                for arm,(yes,rank) in arms.items():
                    if yes:sig[arm].append((float(rank),j,d,float(stop)))
        result[i]={arm:sorted(rows, key=lambda x:(-x[0],x[1],x[2])) for arm,rows in sig.items()}
    return result
def replay(times,q,signals,arm,rr,profile,phase):
    slip,fee,markup,carry=PROFILES[profile];start,end=map(P,PHASES[phase])
    lo=next(i for i,t in enumerate(times) if t>=start);hi=next((i for i,t in enumerate(times) if t>=end),len(times))
    bal=peak=START;maxdd=0.;openpos={};trades=[];day=None;daystart=START;daypaused=False;hard=False;emergency=False
    blocks=Counter();opens=Counter();last={};days=Counter()
    def cost(p,x,t,exitslip=True):
        j,d,entry,stop,tp,units,opened,reserve,margin=p
        # Adverse modeled exit spread/mark-up and slippage. Gap stops use actual observed side.
        x=x-d*(markup/2+(slip if exitslip else 0))*PIP[j]
        # Carry charged only as a conservative calendar-day proxy; not exact swap.
        delta=d*(x-entry)-(fee+carry*max(0,(t.date()-opened.date()).days))*PIP[j]
        return usd_value(j,units,delta,x)
    def mark(i,field):
        return sum(cost(p,q[i,j,0 if p[1]>0 else 1,field],times[i]) for j,p in openpos.items())
    def settle(j,px,t,why):
        nonlocal bal,peak,maxdd
        p=openpos.pop(j);x=cost(p,px,t);bal+=x;peak=max(peak,bal);maxdd=max(maxdd,(peak-bal)/peak);trades.append((x,j,why));last[j]=t;days[t.date()]+=1
    for i in range(lo,hi):
        t=times[i]
        if day!=t.date():day=t.date();daystart=bal;daypaused=False
        # Only emergency can flatten; at next known executable open, never because of time.
        if emergency:
            for j,p in list(openpos.items()):settle(j,q[i,j,0 if p[1]>0 else 1,0],t,"ACCOUNT_EMERGENCY")
            emergency=False
        eq=bal+mark(i,0);maxdd=max(maxdd,(peak-eq)/peak)
        if eq<=peak*(1-DRAWDOWN):hard=True;emergency=bool(openpos)
        if eq<=daystart*(1-DAY):daypaused=True
        # Orders may be sent only before seeing intrabar high/low; all open positions
        # reserve initial risk and margin until actual close. No free future information.
        for _,j,d,stop in signals.get(i,{}).get(arm,[]):
            if hard or daypaused:blocks["account_pause"]+=1;continue
            if j in openpos or len(openpos)>=2 or any(direction(k,p[1])==direction(j,d) for k,p in openpos.items()):blocks["shared_USD_exposure"]+=1;continue
            if j in last and t<last[j]+dt.timedelta(minutes=30):blocks["cooldown"]+=1;continue
            bid,ask=q[i,j,0,0],q[i,j,1,0];spread=ask-bid+markup*PIP[j]
            if spread>min(.12*stop,3*PIP[j]) or spread<0:blocks["spread"]+=1;continue
            entry=(ask if d>0 else bid)+d*(slip+markup/2)*PIP[j]
            sl=entry-d*stop;tp=entry+d*rr*stop
            # Size only in 1000-unit increments, max 2000, conservative USD conversion.
            # Account seed and equity are not actual account access.
            avail=min(RISK*min(bal,eq),TOTAL*min(bal,eq)-sum(p[7] for p in openpos.values()),eq-peak*(1-DRAWDOWN)-sum(p[7] for p in openpos.values()),eq-daystart*(1-DAY)-sum(p[7] for p in openpos.values()))
            selected=None
            for units in (2000,1000):
                modeled=abs(usd_value(j,units,stop+spread+(2*slip+fee+markup+carry)*PIP[j],max(1e-8,entry-stop)))
                margin=units*(1 if USD[j]==1 else entry)/200
                net=usd_value(j,units,rr*stop-(slip+fee+markup+carry)*PIP[j],entry+stop)
                if modeled<=avail and net>=1 and net>=.5*modeled and sum(p[8] for p in openpos.values())+margin<=.20*eq:
                    selected=(j,d,entry,sl,tp,units,t,modeled,margin);break
            if selected is None:blocks["min_lot_cost_risk_margin"]+=1;continue
            openpos[j]=selected;opens[PAIRS[j]]+=1;eq=bal+mark(i,0)
        for j,p in list(openpos.items()):
            _,d,entry,sl,tp,units,opened,_,_=p
            o,h,l,c=q[i,j,0 if d>0 else 1,:]
            if d*(o-sl)<=0:settle(j,o,t,"gap_stop")
            elif (l<=sl if d>0 else h>=sl):settle(j,sl,t,"stop")
            elif (h>=tp if d>0 else l<=tp):settle(j,tp,t,"target")
        eq=bal+mark(i,3);maxdd=max(maxdd,(peak-eq)/peak)
        if eq<=peak*(1-DRAWDOWN):hard=True;emergency=bool(openpos)
        if eq<=daystart*(1-DAY):daypaused=True
    vals=[x[0] for x in trades];n=len(vals);w=sum(x>0 for x in vals);l=sum(x<0 for x in vals);gp=sum(max(0,x) for x in vals);gl=-sum(min(0,x) for x in vals);endmark=mark(hi-1,3)
    return {"n":n,"wins":w,"losses":l,"winPct":round(100*w/n,3) if n else None,"pf":round(gp/gl,4) if gl else None,"netUSD":round(bal+endmark-START,4),"endEquity":round(bal+endmark,4),"maxDDPct":round(100*maxdd,4),"hard":hard,"open":len(openpos),"openMark":round(endmark,4),"avgWinLoss":round((gp/w)/(gl/l),4) if w and l else None,"blocks":dict(blocks),"entriesByPair":dict(opens),"exitReasons":dict(Counter(x[2] for x in trades))}
def eligible(m,n,profile):
    return m["n"]>=n and m["netUSD"]>0 and m["pf"] is not None and m["pf"]>=(1.2 if profile=="raw" else 1.05) and m["avgWinLoss"] is not None and m["avgWinLoss"]>=.5 and m["maxDDPct"]<=8 and not m["hard"]
def main():
    assert direction(0,1)==direction(1,1)==-1 and direction(4,1)==1 and direction(0,-1)==direction(4,1)
    assert abs(usd_value(0,1000,.001,1.1)-1)<1e-8
    times,q,coverage=load();signals=compute(times,q);print("JOINT_DATA",json.dumps(coverage),flush=True)
    rows=[]
    for arm,rr in CONFIGS:
        dev={p:{c:replay(times,q,signals,arm,rr,c,p) for c in PROFILES} for p in ("dev1","dev2")}
        ok=all(eligible(dev[p][c],20,c) for p in dev for c in PROFILES)
        rows.append(dict(arm=arm,rr=rr,development=dev,eligible=ok,rank=min(dev[p]["stress"]["netUSD"] for p in dev)))
        print("DEVELOPMENT",arm,rr,"eligible",ok,json.dumps(dev,separators=(",",":"),allow_nan=False),flush=True)
    passing=[x for x in rows if x["eligible"]]
    enough=[x for x in rows if all(x["development"][p][c]["n"]>=20 for p in ("dev1","dev2") for c in PROFILES)]
    chosen=max(passing or enough or rows,key=lambda x:x["rank"])
    checks={p:{c:replay(times,q,signals,chosen["arm"],chosen["rr"],c,p) for c in PROFILES} for p in ("check1","check2","recent")}
    positive=chosen["eligible"] and all(eligible(checks[p][c],25,c) for p in ("check1","check2") for c in PROFILES)
    target80=positive and all(checks[p][c]["winPct"]>=80 for p in ("check1","check2") for c in PROFILES) and all(checks["recent"][c]["n"]>=5 and checks["recent"][c]["netUSD"]>0 for c in PROFILES)
    out={"status":"RESEARCH_ONLY","coverage":coverage,"seedUSD":START,"candidateCount":len(rows),"developmentEligible":len(passing),"chosen":chosen,"checks":checks,"positiveScreen":positive,"target80":target80,"development":rows}
    Path("r21-results.json").write_text(json.dumps(out,indent=2,allow_nan=False));print("R21_RESULT",json.dumps({k:x for k,x in out.items() if k not in ("coverage","development")},separators=(",",":")),flush=True)
if __name__=="__main__":main()
