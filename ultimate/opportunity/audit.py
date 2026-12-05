#!/usr/bin/env python3
"""Fixed multi-pair opportunity hypotheses and smoother demo stress floor. Offline only."""
import argparse,bisect,datetime as dt,importlib.util,json,math,statistics,sys
from pathlib import Path
from collections import defaultdict
root=Path(__file__).resolve().parent.parent
sys.path.insert(0,str(root/"portfolio-stress"))
import audit as port
v11=port.v11
PIP=port.PIP
FIVE=port.STEP
RULES=("control","reverse-diagnostic","short-reclaim","compression-break","relative-reversal")
PROFILES=("adaptive","adaptive_split")
def smooth_floor(peak):
    # Research-only 25% peak-closed drawdown envelope. No discontinuous profit-lock jump at 105.
    return max(75.,.75*peak)
def prepare_all(data):
    contexts={}
    for sym,(q,lo,hi,_) in data.items():
        b=[x[2] for x in q];m=v11.agg(b,15);h=v11.agg(b,60)
        c=[x[4] for x in b];mc=[x[4] for x in m];hc=[x[4] for x in h]
        m20,m50,ma=v11.ema(mc,20),v11.ema(mc,50),v11.atr(m)
        h20,h50,ha=v11.ema(hc,20),v11.ema(hc,50),v11.atr(h)
        a=v11.atr(b);rs=v11.rsi(c)
        mt=[x[0]+dt.timedelta(minutes=15) for x in m];ht=[x[0]+dt.timedelta(hours=1) for x in h]
        out={k:[] for k in RULES}
        old=v11.prepare(q)["M5-control"]
        out["control"]=old
        # Falsification control: opposite direction, same stop, reward and holding rule.
        out["reverse-diagnostic"]=[(i,-d,st,rr,life,trail) for i,d,st,rr,life,trail in old]
        relative={};cont=0
        for i,x in enumerate(b):
            t=x[0]+FIVE
            cont=cont+1 if i and x[0]-b[i-1][0]==FIVE else 1
            if i<100 or cont<49 or t.weekday()>=5 or not 7<=t.hour<19:continue
            j=bisect.bisect_right(mt,t)-1;k=bisect.bisect_right(ht,t)-1
            if j<100 or k<150 or t-mt[j]>=dt.timedelta(minutes=15) or t-ht[k]>=dt.timedelta(hours=1):continue
            A=ma[j];H=ha[k];S=a[i]
            if min(A,H,S)<=0:continue
            _,o,hi0,lo0,cl=x;rng=hi0-lo0
            if rng<=0:continue
            trend=(h20[k]-h50[k])/H
            md=(m20[j]-m50[j])/A
            # A close reclaim after sweeping a prior 8-bar boundary, with no strong opposing H1 trend.
            lower=min(z[3] for z in b[i-8:i]);upper=max(z[2] for z in b[i-8:i])
            buy=lo0<lower and cl>lower and cl>o and (cl-lo0)>=.7*rng and rng>=1.1*a[i-1] and rs[i-1]<=42 and trend>=-.5
            sell=hi0>upper and cl<upper and cl<o and (hi0-cl)>=.7*rng and rng>=1.1*a[i-1] and rs[i-1]>=58 and trend<=.5
            if buy!=sell:
                out["short-reclaim"].append((i,1 if buy else -1,max(7,1.05*A/PIP),1.35,18,False))
            # H1 trend, previously compressed 12 M5 bars, directional breakout of their high/low.
            prior=b[i-12:i];rh=max(z[2] for z in prior);rl=min(z[3] for z in prior)
            prior_tr=statistics.median(a[i-48:i-12]);recent_tr=statistics.median(a[i-12:i])
            if prior_tr>0 and recent_tr<=.8*prior_tr and rh-rl<=2.3*A and rng<=2.5*S:
                d=1 if trend>=.35 and md>=.15 and cl>rh and cl-o>=.45*rng else -1 if trend<=-.35 and md<=-.15 and cl<rl and o-cl>=.45*rng else 0
                if d:out["compression-break"].append((i,d,max(8,1.15*A/PIP),1.8,36,False))
            # Common USD factor proxy: 30-minute return normalized by completed M15 ATR.
            # Use only exact synchronized completed candle timestamps for all three USD pairs.
            relative[t]=(i,(cl-b[i-6][4])/A,(cl-o)/rng,trend,A)
        contexts[sym]=(out,relative)
    common=set.intersection(*(set(x[1]) for x in contexts.values()))
    for t in sorted(common):
        rows={s:contexts[s][1][t] for s in contexts}
        for sym,(i,z,body,trend,A) in rows.items():
            others=[v[1] for s,v in rows.items() if s!=sym]
            common_z=sum(others)/len(others);resid=z-common_z
            # Counter a sufficiently large idiosyncratic relative move only after a reversal candle.
            # Other-pair agreement prevents treating opposite common moves as a shared factor.
            if abs(others[0]-others[1])>.8 or abs(common_z)>1.5:continue
            d=1 if resid<=-1.25 and z<=-.75 and body>=.30 and trend>=-.6 else -1 if resid>=1.25 and z>=.75 and body<=-.30 and trend<=.6 else 0
            if d:contexts[sym][0]["relative-reversal"].append((i,d,max(8,1.1*A/PIP),1.5,24,False))
    return {s:contexts[s][0] for s in contexts}
def signal_review(data,rule,cost,phase):
    rows=[]
    for sym,(q,lo,hi,sig) in data.items():
        rows.extend(v11.candidates(q,{rule:sig[rule]},lo,hi,cost,sym)[rule])
    scheduled=v11.schedule(rows)
    result=v11.metrics(scheduled)
    # Weekly counts cover every complete Monday-Friday period, not active weeks only.
    trades=[];bal=100.
    for sym,start,end,pips,r,worst,reason,spread,stop in scheduled:
        pl=bal*.01*r;bal+=pl;trades.append((start,end,pl,0,sym,reason))
    year=2023 if phase=="dev" else 2024
    p=port.period_score(trades,dt.date(year,2,1),dt.date(year,7,1),100.)
    result["completeWeeks"]=p["completeWeeks"]
    full=[w["closedTrades"] for w in p["weeks"] if w["completeWeekdays"]]
    result["medianWeeklyTrades"]=statistics.median(full) if full else 0
    result["weeks50Plus"]=sum(x>=50 for x in full)
    result["rawExecutableCandidates"]=len(rows)
    return result
def clean(r):
    p=r["periods"];d={k:v for k,v in r.items() if k!="periods"}
    full=[w["closedTrades"] for w in p["weeks"] if w["completeWeekdays"]]
    d["completeWeeks"]=p["completeWeeks"];d["weekdays"]=p["weekdays"]
    d["medianWeeklyTrades"]=statistics.median(full) if full else 0
    d["weeks50Plus"]=sum(x>=50 for x in full)
    return d
def signal_gate(r):
    return all(r[c]["n"]>=100 and r[c]["meanR"]>0 and r[c]["pf"]>=(1.2 if c=="base" else 1.05) and r[c]["dd"]<=15 and r[c]["completeWeeks"]["profitablePct"]>=80 for c in v11.COSTS)
def portfolio_gate(r):
    return all(r[c]["n"]>=100 and r[c]["end"]>100 and r[c]["conservativeBarDD"]<=30 and r[c]["periods"]["weeklyTargetMet"] and r[c]["medianWeeklyTrades"]>=50 for c in v11.COSTS)
def selftest():
    assert smooth_floor(100)==75 and smooth_floor(104.999)<smooth_floor(105) and smooth_floor(120)==90
    assert port.floor(104.999)<80 and port.floor(105)>100
    # No future price influences current tie-break or closed-candle index.
    port.selftest();port.period_selftest();v11.selftest()
    print("SELFTEST PASS: separate smoother stress floor; original preserved")
def main():
    p=argparse.ArgumentParser();p.add_argument("--data",required=True);a=p.parse_args()
    selftest();allres={};original_floor=port.floor
    for phase in ("dev","check"):
        data={}
        for sym in port.PAIRS:
            prefix=("train" if phase=="dev" else "cal") if sym=="eurusd" else f"{phase}-{sym}"
            q=v11.pair(port.load(Path(a.data)/f"{prefix}-bid.csv"),port.load(Path(a.data)/f"{prefix}-ask.csv"))
            lo,hi=v11.bounds(q,phase);data[sym]=(q,lo,hi,{})
        prepared=prepare_all(data)
        data={s:(q,lo,hi,prepared[s]) for s,(q,lo,hi,_) in data.items()}
        results={}
        for rule in RULES:
            sig={c:signal_review(data,rule,c,phase) for c in v11.COSTS}
            results[rule]={"signal":sig,"portfolio":{}}
            for c,r in sig.items():
                print("SIGNAL",phase,rule,c,json.dumps(r,separators=(",",":")))
            for profile in PROFILES:
                results[rule]["portfolio"][profile]={}
                for cost in v11.COSTS:
                    # Smooth alternative tested for all rules. Original policy remains intact.
                    port.floor=smooth_floor
                    r=port.simulate(data,rule,profile,cost,phase)
                    summary=clean(r);r["medianWeeklyTrades"]=summary["medianWeeklyTrades"];r["weeks50Plus"]=summary["weeks50Plus"]
                    results[rule]["portfolio"][profile][cost]=r
                    print("PORTFOLIO",phase,rule,profile,cost,json.dumps(summary,separators=(",",":")))
            print("GATE",phase,rule,"signal",signal_gate(sig),"portfolio", {p:portfolio_gate(r) for p,r in results[rule]["portfolio"].items()})
        port.floor=original_floor
        allres[phase]=results
        if phase=="dev":
            # Rank only gate-qualified DEV strategies. CHECK is previously observed; not fresh holdout.
            qualified=[(r,p) for r,v in results.items() for p,rows in v["portfolio"].items() if signal_gate(v["signal"]) and portfolio_gate(rows)]
            chosen=max(qualified,key=lambda rp:results[rp[0]]["signal"]["stress"]["meanR"]) if qualified else None
            print("LOCKED_DEV_SELECTION",chosen or "NONE")
    check=bool(chosen and signal_gate(allres["check"][chosen[0]]["signal"]) and portfolio_gate(allres["check"][chosen[0]]["portfolio"][chosen[1]]))
    print("REUSED_CHECK_GATE",check)
    Path("opportunity-results.json").write_text(json.dumps(allres,indent=2))
    print("OFFLINE ONLY: no candidate authorized for trading; no orders.")
if __name__=="__main__":main()
