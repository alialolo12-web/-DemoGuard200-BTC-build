#!/usr/bin/env python3
"""R19 fixed model protocol. No order code or broker connection.
Train each pair independently on July-Sep 2026, purge last 72 hours.
October-November and December 1-9 untouched by fitting; reused dates from R18 mean
Oct-Nov is not a certified independent holdout. No tuning using these results."""
import argparse,datetime as dt,bisect,math,json,hashlib,importlib.util
from pathlib import Path
import numpy as np
from sklearn.preprocessing import StandardScaler
from sklearn.linear_model import LogisticRegression
spec=importlib.util.spec_from_file_location("r19_helpers",Path(__file__).resolve().parents[2]/"audit/v8-strategy-lab/lab.py")
v=importlib.util.module_from_spec(spec);spec.loader.exec_module(v)
PAIRS=("eurusd","gbpusd","audusd","nzdusd","usdjpy","usdcad","usdchf")
FIVE=dt.timedelta(minutes=5)
COSTS={"base":(.25,.60,.5),"stress":(.75,1.20,1.5)}
START=v.parse_time("2026-07-01");TRAIN_END=v.parse_time("2026-10-01");CHECK_END=v.parse_time("2026-12-01");RECENT_END=v.parse_time("2026-12-10")
def pair(bid,ask):
    amap={x[0]:x for x in ask}
    q=[(x,amap[x[0]]) for x in bid if x[0] in amap and all(a>=b-1e-8 for b,a in zip(x[1:],amap[x[0]][1:]))]
    if len(q)/max(len(bid),len(ask))<.98:raise ValueError("paired coverage")
    return q
def feats(d,a,o,h,l,c,p1,p6,p12,f,s,m,mf,ms,hc,hf,hs,hour):
    if a<=0 or h<=l:return None
    z=[d*(c-p1)/a,d*(c-p6)/a,d*(c-p12)/a,d*(f-s)/a,d*(m-ms)/a,d*(mf-ms)/a,d*(hc-hs)/a,d*(hf-hs)/a,d*(c-o)/a,(h-l)/a,d*(c-(h+l)/2)/(h-l),math.sin(2*math.pi*hour/24),math.cos(2*math.pi*hour/24)]
    return np.clip(z,-5,5)
def prepare(q,pip):
    b=[x[0] for x in q];m=v.agg(b,15);h=v.agg(b,60)
    mt=[x[0]+dt.timedelta(minutes=15) for x in m];ht=[x[0]+dt.timedelta(hours=1) for x in h]
    result={}
    def mean(rows,i,n):return sum(x[4] for x in rows[i-n+1:i+1])/n
    for i in range(101,len(b)-1):
        time=b[i][0]+FIVE;mins=time.hour*60+time.minute
        if time<START or time.weekday()>=5 or mins>=1405 or 1275<=mins<1340 or time.weekday()==4 and mins>=1110:continue
        if b[i+1][0]!=time or b[i][0]-b[i-24][0]!=dt.timedelta(minutes=120):continue
        j=bisect.bisect_right(mt,time)-1;k=bisect.bisect_right(ht,time)-1
        if j<20 or k<20 or j+1>=len(m) or k+1>=len(h):continue
        if time-mt[j]>=dt.timedelta(minutes=15) or time-ht[k]>=dt.timedelta(hours=1):continue
        if m[j+1][0]!=mt[j] or h[k+1][0]!=ht[k] or m[j][0]-m[j-1][0]!=dt.timedelta(minutes=15) or h[k][0]-h[k-1][0]!=dt.timedelta(hours=1):continue
        a=sum(max(m[z][2]-m[z][3],abs(m[z][2]-m[z-1][4]),abs(m[z][3]-m[z-1][4])) for z in range(j-13,j+1))/14
        if a<=0:continue
        stop=max(10*pip,1.5*a)
        if stop>50*pip:continue
        _,o,hi,lo,c=b[i];hour=mins/60
        args=(a,o,hi,lo,c,b[i-1][4],b[i-6][4],b[i-12][4],mean(b,i,5),mean(b,i,20),m[j][4],mean(m,j,5),mean(m,j,20),h[k][4],mean(h,k,5),mean(h,k,20),hour)
        buy,sell=feats(1,*args),feats(-1,*args)
        if buy is None or sell is None:continue
        result[i]=(stop,buy,sell)
    return result
def quote_ok(q,i,stop,pip):
    b,a=q[i+1];spread=a[1]-b[1]
    return 0<=spread<=min(1.5*pip,.2*stop) and abs((a[1]+b[1])/2-q[i][0][4])<=.2*stop+1e-10
def deal(q,i,d,stop,pip,end,profile,times):
    j=i+1;b,a=q[j];t=b[0]
    slip,fee,carry=(x*pip for x in COSTS[profile])
    entry=(a[1] if d>0 else b[1])+d*slip
    sl=entry-d*stop;tp=entry+d*1.5*stop
    for k in range(j,end):
        x=q[k][0 if d>0 else 1];_,o,h,l,c=x
        px=None;why=None
        if d*(o-sl)<=0:px=o;why="stop-gap"
        elif (l<=sl if d>0 else h>=sl):px=sl;why="stop"
        elif (h>=tp if d>0 else l<=tp):px=tp;why="target"
        if px is not None:
            net=(d*(px-entry)-slip-fee-carry*max(0,(x[0].date()-t.date()).days))/(stop+slip+fee)
            return k,net,why
    return None,None,None
def score(x,w):
    return float(1/(1+np.exp(-np.clip(w[0]+np.dot(x,w[1:]),-40,40))))
def eval_phase(q,rows,w,pip,lo,hi,profile,times):
    vals=[];nexti=lo;counts=0;unresolved=0;open_mark=0.;maxscore=0;scored=0
    for i,(stop,buy,sell) in rows.items():
        if i<lo or i+1>=hi:continue
        pb,ps=score(buy,w),score(sell,w);scored+=1;maxscore=max(maxscore,pb,ps)
        if max(pb,ps)<.50 or abs(pb-ps)<.03:continue
        counts+=1
        if i+1<nexti or not quote_ok(q,i,stop,pip):continue
        d=1 if pb>ps else -1
        # Use the same qualitative positive-expectancy gate; broker USD size/fee checks not modeled.
        slip,fee,_=(x*pip for x in COSTS[profile]);spread=q[i+1][1][1]-q[i+1][0][1]
        risk=stop+2*spread+2*pip+fee;net=1.5*stop-(risk-stop)
        if net<.65*risk or max(pb,ps)*net-(1-max(pb,ps))*risk<.05*risk:continue
        k,x,why=deal(q,i,d,stop,pip,hi,profile,times)
        if k is None:
            unresolved=1
            b,a=q[i+1];entry=(a[1] if d>0 else b[1])+d*slip
            side=q[hi-1][0 if d>0 else 1]
            carry=COSTS[profile][2]*pip*max(0,(side[0].date()-b[0].date()).days)
            open_mark=(d*(side[4]-entry)-slip-fee-carry)/(stop+slip+fee)
            break
        vals.append(x);nexti=k+4
    n=len(vals);wins=sum(x>0 for x in vals);losses=sum(x<0 for x in vals)
    gp=sum(max(0,x) for x in vals);gl=-sum(min(0,x) for x in vals)
    equity=peak=dd=0.
    for x in vals+[open_mark]:
        equity+=x;peak=max(peak,equity);dd=max(dd,peak-equity)
    return {"n":n,"wins":wins,"losses":losses,"winPct":round(100*wins/n,3) if n else None,"pf":round(gp/gl,4) if gl else None,"netR":round(sum(vals)+open_mark,5),
        "ddR":round(dd,4),"avgWinLoss":round((gp/wins)/(gl/losses),4) if wins and losses else None,"open":unresolved,"openMarkR":round(open_mark,5),"candidates":counts,"scored":scored,"maxScore":round(maxscore,5)}
def accept(x,profile):
    return x["n"]>=100 and x["winPct"]>=80 and x["pf"] is not None and x["pf"]>=(1.2 if profile=="base" else 1.05) and x["avgWinLoss"] is not None and x["avgWinLoss"]>=.5 and x["netR"]>0 and x["ddR"]<=10 and x["open"]==0
def main():
    parser=argparse.ArgumentParser();parser.add_argument("--symbol",choices=PAIRS,required=True);a=parser.parse_args()
    pip=.01 if a.symbol=="usdjpy" else .0001
    paths=[Path("data")/f"{a.symbol}-{side}.csv" for side in ("bid","ask")]
    q=pair(*(v.load(p) for p in paths));times=[x[0][0] for x in q]
    if times[0]>v.parse_time("2026-06-03") or times[-1]<RECENT_END-dt.timedelta(days=1):raise ValueError("missing data")
    rows=prepare(q,pip);X=[];y=[]
    for i,(stop,buy,sell) in rows.items():
        time=times[i+1]
        if not START<=time<TRAIN_END-dt.timedelta(hours=72) or time.minute%15 or not quote_ok(q,i,stop,pip):continue
        end=bisect.bisect_left(times,time+dt.timedelta(hours=72))
        for d,z in ((1,buy),(-1,sell)):
            _,net,reason=deal(q,i,d,stop,pip,end,"base",times)
            X.append(z);y.append(int(reason=="target" and net is not None and net>0))
    if len(y)<1000 or len(set(y))!=2:raise ValueError("insufficient labels")
    scaler=StandardScaler().fit(X);fit=LogisticRegression(C=.10,max_iter=1000,random_state=19).fit(scaler.transform(X),y)
    beta=fit.coef_[0]/scaler.scale_;w=np.r_[fit.intercept_[0]-np.dot(beta,scaler.mean_),beta]
    assert np.max(np.abs(fit.predict_proba(scaler.transform(X[:10]))[:,1]-np.array([score(x,w) for x in X[:10]])))<1e-10
    # Frozen model, fixed score floor, no tuning on subsequent data.
    results={}
    for phase,start,end in (("check",TRAIN_END,CHECK_END),("recent",CHECK_END,RECENT_END)):
        lo,hi=bisect.bisect_left(times,start),bisect.bisect_left(times,end)
        results[phase]={p:eval_phase(q,rows,w,pip,lo,hi,p,times) for p in COSTS}
    # Recent data is reported, not used to change coefficients or thresholds. A qualified model
    # also needs >=20 recent trades, positive net under both profiles. No certified live approval.
    qualified=all(accept(results["check"][p],p) and results["recent"][p]["n"]>=20 and results["recent"][p]["netR"]>0 for p in COSTS)
    x={"symbol":a.symbol,"trainSamples":len(y),"trainTargetPct":100*sum(y)/len(y),"weights":[float(x) for x in w],"results":results,"qualified":qualified,"pairedRows":len(q),"sha256":{p.name:hashlib.sha256(p.read_bytes()).hexdigest() for p in paths}}
    Path("results").mkdir(exist_ok=True);Path("results/"+a.symbol+".json").write_text(json.dumps(x,indent=2))
    print("R19_RESULT",a.symbol,json.dumps({k:v for k,v in x.items() if k!="weights"},separators=(",",":")))
if __name__=="__main__":main()
