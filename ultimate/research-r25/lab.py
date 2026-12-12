#!/usr/bin/env python3
"""R25 pooled signal-discrimination benchmark, not a trading release.
2019 train/calibrate/select, 2020 and 2026 frozen chronological comparisons.
Prior experiments accessed these dates; no independent holdout certification.
No orders, no refitting or threshold selection from the comparison periods."""
from pathlib import Path
import importlib.util,datetime as dt,json,math,sys
from bisect import bisect_left,bisect_right
import numpy as np
from sklearn.preprocessing import StandardScaler
from sklearn.linear_model import LogisticRegression
from sklearn.ensemble import HistGradientBoostingClassifier
from sklearn.pipeline import make_pipeline
from sklearn.metrics import roc_auc_score,brier_score_loss,log_loss
spec=importlib.util.spec_from_file_location("r24",Path(__file__).resolve().parents[1]/"research-r24/lab.py")
r=importlib.util.module_from_spec(spec);sys.modules[spec.name]=r;spec.loader.exec_module(r)
sim=r.sim;v=r.v;P=v.P;STEP=v.STEP;PAIRS=v.PAIRS;PIP=v.PIP;USD=v.USD
PHASES={"train":("2019-02-01","2019-07-01"),"cal":("2019-07-01","2019-09-01"),
        "select":("2019-09-01","2020-01-01"),"check1":("2020-01-01","2020-07-01"),
        "check2":("2020-07-01","2021-01-01"),"check2026":("2026-02-01","2026-12-12"),
        "december":("2026-12-01","2026-12-12")}
RR=1.5;HORIZON=dt.timedelta(hours=72)
THRESHOLDS=(.45,.50,.55,.60,.65,.70,.80)
MODELS=("logistic","gradient_boost")
MARGIN=.025
def rows(times,q):
    b=q[:,:,0,:];o,h,l,c=(b[:,:,z] for z in range(4))
    tr=np.maximum(h-l,np.maximum(abs(h-np.roll(c,1,axis=0)),abs(l-np.roll(c,1,axis=0))))
    meta=[];X=[]
    for i,t in enumerate(times):
        if i<97 or t.weekday()>=5 or not 7<=t.hour<17 or (t.weekday()==4 and t.hour>=16):continue
        if times[i-16]!=t-16*STEP:continue
        a=np.maximum(tr[i-16:i].mean(axis=0),3*PIP)
        short=(c[i-1]-c[i-5])/a;long=(c[i-1]-c[i-49])/a
        factor4=float(np.median(short*USD));factor48=float(np.median(long*USD))
        ratio=tr[i-8:i].mean(axis=0)/np.maximum(tr[i-48:i-8].mean(axis=0),PIP)
        fast=(c[i-8:i].mean(axis=0)-c[i-32:i].mean(axis=0))/a
        trend=(c[i-16:i].mean(axis=0)-c[i-80:i].mean(axis=0))/a
        hour=t.hour+t.minute/60
        for j in range(7):
            stop=float(max(12*PIP[j],2.2*a[j]))
            if not stop<=35*PIP[j]:continue
            bid,ask=q[i,j,0,0],q[i,j,1,0]
            if ask<bid:continue
            spread=float((ask-bid)/PIP[j])
            for d in (1,-1):
                u=d*int(USD[j])
                z=[d*(c[i-1,j]-c[i-n-1,j])/a[j] for n in (1,4,8,16,48,96)]
                z += [d*fast[j],d*trend[j],u*factor4,u*factor48,u*(short[j]*USD[j]-factor4),
                      ratio[j],(h[i-1,j]-l[i-1,j])/a[j],
                      d*(c[i-1,j]-o[i-1,j])/a[j],
                      d*(c[i-1,j]-(h[i-1,j]+l[i-1,j])/2)/max(h[i-1,j]-l[i-1,j],1e-12),
                      (c[i-1,j]-l[i-13:i-1,j].min())/a[j] if d>0 else (h[i-13:i-1,j].max()-c[i-1,j])/a[j],
                      spread,stop/PIP[j]/10,a[j]/PIP[j]/10,
                      math.sin(2*math.pi*hour/24),math.cos(2*math.pi*hour/24),
                      math.sin(2*math.pi*t.weekday()/5),math.cos(2*math.pi*t.weekday()/5),d]
                z += [float(j==k) for k in range(7)]
                if not np.isfinite(z).all():continue
                X.append(np.clip(z,-8,8));meta.append((i,j,d,stop))
    return np.array(X,dtype=np.float32),np.array(meta,dtype=np.float64)
def outcomes(times,q,meta,profile):
    # At the decision, only the open bid/ask is known. Future bars are labels,
    # never input features. Exclude incomplete 72-hour horizons in every phase.
    slip,fee,markup,carry=v.PROFILES[profile]
    n=len(meta);eligible=np.zeros(n,dtype=bool);complete=np.zeros(n,dtype=bool)
    win=np.zeros(n,dtype=np.int8);resolved=np.zeros(n,dtype=bool);returns=np.zeros(n,dtype=np.float64)
    tsec=np.array([int(t.timestamp()) for t in times],dtype=np.int64)
    horizon_ends=np.searchsorted(tsec,tsec+int(HORIZON.total_seconds()),side="right")
    days=np.array([t.date().toordinal() for t in times],dtype=np.int64)
    for z,(ii,jj,dd,stop) in enumerate(meta):
        i,j,d=int(ii),int(jj),int(dd);pip=PIP[j]
        bid,ask=q[i,j,0,0]-markup*pip/2,q[i,j,1,0]+markup*pip/2
        if ask-bid>min(.12*stop,3*pip) or ask<bid:continue
        eligible[z]=True
        if times[i]+HORIZON>times[-1]:continue
        complete[z]=True
        entry=(ask if d>0 else bid)+d*slip*pip;sl=entry-d*stop;tp=entry+d*RR*stop
        end=horizon_ends[i]
        side=q[i:end,j,0 if d>0 else 1,:]-d*markup*pip/2
        op,hi,lo,cl=side.T
        hits_stop=lo<=sl if d>0 else hi>=sl
        hits_target=hi>=tp if d>0 else lo<=tp
        hit=np.flatnonzero(hits_stop|hits_target)
        if len(hit)==0:
            # 72h unresolved: binary label 0, marked diagnostic return only.
            # The actual portfolio replay has no timed exit.
            k=end-1;px=cl[-1]
        else:
            a=int(hit[0]);k=i+a;resolved[z]=True
            if d*(op[a]-sl)<=0:px=op[a]
            elif hits_stop[a]:px=sl
            else:px=tp;win[z]=1
        net=(d*(px-entry)-(slip+fee+carry*max(0,days[k]-days[i]))*pip)/(stop+(slip+fee)*pip)
        returns[z]=net
        if net<=0:win[z]=0
    return dict(eligible=eligible,complete=complete,win=win,resolved=resolved,returns=returns)
def prepare(root,start,end):
    times,q,coverage=r.load(Path(root),start,end)
    X,meta=rows(times,q)
    outs={p:outcomes(times,q,meta,p) for p in v.PROFILES}
    print("DATA",root,"bars",len(times),"feature_rows",len(X),flush=True)
    return dict(times=times,q=q,X=X,meta=meta,outs=outs,coverage=coverage)
def mask(data,phase,profile,labels=True):
    start,end=map(P,PHASES[phase]);ts=data["times"];ii=data["meta"][:,0].astype(int)
    lo=bisect_left(ts,start);hi=bisect_left(ts,end-(HORIZON if labels else dt.timedelta(0)))
    m=(ii>=lo)&(ii<hi)
    if labels:
        o=data["outs"][profile];m&=o["eligible"]&o["complete"]
    return m
def logit(p):
    p=np.clip(p,1e-6,1-1e-6);return np.log(p/(1-p)).reshape(-1,1)
def train(data):
    X=data["X"];y=data["outs"]["stress"]["win"]
    a=mask(data,"train","stress");b=mask(data,"cal","stress")
    assert a.sum()>10000 and b.sum()>3000 and set(y[a])=={0,1} and set(y[b])=={0,1}
    models={"logistic":make_pipeline(StandardScaler(),LogisticRegression(C=.1,max_iter=500,random_state=25)),
            "gradient_boost":HistGradientBoostingClassifier(max_iter=120,max_leaf_nodes=15,min_samples_leaf=100,l2_regularization=5.,learning_rate=.05,early_stopping=False,random_state=25)}
    fitted={}
    for name,m in models.items():
        m.fit(X[a],y[a])
        raw=m.predict_proba(X[b])[:,1]
        cal=LogisticRegression(C=1.,max_iter=500,random_state=25).fit(logit(raw),y[b])
        fitted[name]=(m,cal)
        print("TRAIN",name,int(a.sum()),"cal",int(b.sum()),"trainBase",float(y[a].mean()),"calBase",float(y[b].mean()),flush=True)
    return fitted
def predict(data,pair):
    model,cal=pair
    return cal.predict_proba(logit(model.predict_proba(data["X"])[:,1]))[:,1]
def distribution(data,scores,phase):
    m=mask(data,phase,"stress");y=data["outs"]["stress"]["win"][m];p=scores[m]
    if len(y)<2 or len(set(y))!=2:raise ValueError("inadequate phase")
    base=float(y.mean())
    return dict(n=len(y),basePct=round(100*base,3),auc=round(float(roc_auc_score(y,p)),6),
        brier=round(float(brier_score_loss(y,p)),6),baselineBrier=round(base*(1-base),6),
        minScore=round(float(p.min()),5),medianScore=round(float(np.median(p)),5),maxScore=round(float(p.max()),5),
        quantiles=[round(float(x),5) for x in np.quantile(p,[.9,.95,.99,.999])])
def candidates(data,scores,threshold):
    meta=data["meta"];out={};selected=[]
    assert len(meta)%2==0
    for a in range(0,len(meta),2):
        i,j,d,stop=meta[a];i,j=int(i),int(j)
        if not (d==1 and meta[a+1,2]==-1 and np.array_equal(meta[a,:2],meta[a+1,:2])):raise ValueError("invalid direction pair")
        b=a if scores[a]>scores[a+1] else a+1
        if scores[b]<threshold or abs(scores[a]-scores[a+1])<MARGIN:continue
        d=int(meta[b,2]);score=float(scores[b]);stop=float(stop)
        out.setdefault(i,{}).setdefault("pooled",[]).append((score,j,d,stop))
        selected.append(b)
    for arms in out.values():arms["pooled"].sort(key=lambda z:(-z[0],z[1],z[2]))
    return out,np.array(selected,dtype=int)
def diagnostic(data,ids,phase,profile):
    o=data["outs"][profile]
    eligible=mask(data,phase,profile)
    ids=ids[eligible[ids]]
    vals=o["returns"][ids];y=o["win"][ids];closed=o["resolved"][ids]
    # all selected resolved+marked normalized R, unresolved separately.
    # Samples overlap, not actual portfolio returns.
    gp=float(np.maximum(vals,0).sum());gl=float(-np.minimum(vals,0).sum())
    return dict(n=len(ids),wins=int(y.sum()),winWithin72hPct=round(100*float(y.mean()),3) if len(ids) else None,
        meanR=round(float(vals.mean()),6) if len(ids) else None,pf=round(gp/gl,4) if gl>0 else None,
        unresolved=int((~closed).sum()))
def evaluate(data,scores,threshold,phase):
    sig,ids=candidates(data,scores,threshold)
    sim.ARM="pooled";sim.RR=RR;sim.PHASES=PHASES
    return {profile:{"diagnostic":diagnostic(data,ids,phase,profile),
        "portfolio":sim.replay(data["times"],data["q"],sig,"market",profile,phase)} for profile in v.PROFILES}
def passdiag(z,p):
    return z["n"]>=100 and z["meanR"] is not None and z["meanR"]>0 and z["pf"] is not None and z["pf"]>=(1.2 if p=="raw" else 1.05)
def passport(z,p):
    return z["n"]>=25 and z["netUSD"]>0 and z["pf"] is not None and z["pf"]>=(1.2 if p=="raw" else 1.05) and z["avgWinLoss"] is not None and z["avgWinLoss"]>=.5 and z["maxDDPct"]<=8 and not z["hard"]
def passes(x):return all(passdiag(z["diagnostic"],p) and passport(z["portfolio"],p) for p,z in x.items())
def main():
    sim.selftest()
    old=prepare("historical","2019-01-01","2021-01-01");new=prepare("recent","2026-01-01","2026-12-12")
    fitted=train(old)
    preds={name:{"old":predict(old,pair),"new":predict(new,pair)} for name,pair in fitted.items()}
    calibration={name:{phase:distribution(old if phase!="check2026" and phase!="december" else new,preds[name]["new" if phase in ("check2026","december") else "old"],phase) for phase in ("cal","select","check1","check2","check2026","december")} for name in MODELS}
    variants=[]
    for name in MODELS:
        for th in THRESHOLDS:
            x=evaluate(old,preds[name]["old"],th,"select")
            ok=passes(x)
            stress=x["stress"]["diagnostic"]
            rank=stress["meanR"] if stress["meanR"] is not None else -100.
            variants.append(dict(model=name,threshold=th,select=x,eligible=ok,rank=rank))
            print("SELECT",name,th,"eligible",ok,"diagnosticStress",stress["n"],stress["meanR"],"portfolioStress",x["stress"]["portfolio"]["n"],x["stress"]["portfolio"]["netUSD"],flush=True)
    good=[x for x in variants if x["eligible"]]
    enough=[x for x in variants if all(z["diagnostic"]["n"]>=100 for z in x["select"].values())]
    chosen=max(good or enough or variants,key=lambda x:x["rank"])
    name=chosen["model"];th=chosen["threshold"]
    checks={phase:evaluate(old if phase.startswith("check") and phase!="check2026" else new,preds[name]["old" if phase.startswith("check") and phase!="check2026" else "new"],th,phase) for phase in ("check1","check2","check2026","december")}
    positive=chosen["eligible"] and all(passes(checks[p]) for p in ("check1","check2","check2026"))
    target80=positive and all(z["portfolio"]["winPct"]>=80 for p in ("check1","check2","check2026") for z in checks[p].values())
    out=dict(status="RESEARCH_ONLY",seed=sim.START,peakLowerBound=sim.INITIAL_PEAK,trainingRows=int(mask(old,"train","stress").sum()),calibrationRows=int(mask(old,"cal","stress").sum()),
        variants=len(variants),selectionEligible=len(good),chosen=chosen,checks=checks,positiveScreen=positive,target80=target80,
        calibration=calibration,selection=variants,historicalCoverage=old["coverage"],recentCoverage=new["coverage"])
    Path("r25-results.json").write_text(json.dumps(out,indent=2,allow_nan=False))
    print("R25_RESULT",json.dumps({k:z for k,z in out.items() if k not in ("selection","historicalCoverage","recentCoverage")},separators=(",",":"),allow_nan=False),flush=True)
if __name__=="__main__":main()
