#!/usr/bin/env python3
"""Frozen session-range hypotheses, reused historical quotes; no broker API or orders."""
import argparse, datetime as dt, importlib.util, json, statistics
from pathlib import Path
spec=importlib.util.spec_from_file_location("opportunity_reference",Path(__file__).resolve().parents[1]/"opportunity"/"audit.py")
op=importlib.util.module_from_spec(spec);spec.loader.exec_module(op)
port=op.port;v11=op.v11;STEP=port.STEP;PIP=port.PIP
RULES=("session-break","session-failed-break","session-regime")
# (prior range start, observation start, observation end), all UTC.
SESSIONS=((0,7,9),(7,9,11),(9,12,14),(12,14,16))
PROFILES=("adaptive_split","adaptive")
def choose(row,previous,low,high,efficiency):
    _,o,h,l,c=row
    span=(high-low)/PIP;bar=h-l
    if not 10<=span<=70 or bar<=0:return {}
    buffer=max(PIP,.025*(high-low))
    inside=low<=previous<=high
    br=1 if inside and c>=high+buffer and c-o>=.5*bar else -1 if inside and c<=low-buffer and o-c>=.5*bar else 0
    fade=1 if l<=low-buffer and low+buffer<=c<=high and c-o>=.35*bar else -1 if h>=high+buffer and low<=c<=high-buffer and o-c>=.35*bar else 0
    # Dual-boundary sweep is ambiguous; reject it rather than select direction.
    if h>=high+buffer and l<=low-buffer:br=fade=0
    stop=max(8.,min(24.,.35*span))
    results={}
    if br:results["session-break"]=(br,stop,1.6,24,False)
    if fade:results["session-failed-break"]=(fade,stop,1.35,18,False)
    if efficiency>=.6 and br:results["session-regime"]=results["session-break"]
    elif efficiency<.6 and fade:results["session-regime"]=results["session-failed-break"]
    return results
def prepare(q):
    # Midpoint OHLC is used only for signals. Existing executable bid/ask simulator determines P/L.
    bars=[z[2] for z in q];index={b[0]:i for i,b in enumerate(bars)}
    if len(index)!=len(bars):raise ValueError("duplicate paired bar timestamps")
    dates=sorted({b[0].date() for b in bars if b[0].weekday()<5})
    out={r:[] for r in RULES}
    for date in dates:
        midnight=dt.datetime.combine(date,dt.time(),tzinfo=dt.timezone.utc)
        for start,anchor,end in SESSIONS:
            prior=[midnight+dt.timedelta(minutes=m) for m in range(start*60,anchor*60,5)]
            if any(t not in index for t in prior):continue
            base=[bars[index[t]] for t in prior]
            low=min(x[3] for x in base);high=max(x[2] for x in base)
            if not high>low:continue
            eff=abs(base[-1][4]-base[0][1])/(high-low)
            if not 0<=eff<=1+1e-9:raise ValueError("inconsistent OHLC range")
            used=set();previous=base[-1][4]
            for m in range(anchor*60,end*60-5,5):
                t=midnight+dt.timedelta(minutes=m)
                if t not in index:break # no signal across a gap
                i=index[t];bar=bars[i]
                if i<1 or bars[i-1][0]!=t-STEP:break
                for name,signal in choose(bar,previous,low,high,eff).items():
                    if name not in used:
                        out[name].append((i,*signal));used.add(name)
                previous=bar[4]
                if len(used)==len(RULES):break
    return out
def selftest():
    t=dt.datetime(2024,2,5,tzinfo=dt.timezone.utc);low=1.1000;high=1.1030
    br=(t,1.1029,1.1037,1.1028,1.1036);fade=(t,1.1000,1.1008,1.0996,1.1007)
    assert choose(br,1.1029,low,high,.8)["session-regime"][0]==1
    assert "session-regime" not in choose(br,1.1029,low,high,.2)
    assert choose(fade,1.1001,low,high,.2)["session-regime"][0]==1
    assert "session-break" not in choose(fade,1.1001,low,high,.2)
    assert not choose((t,1.101,1.104,1.099,1.1038),1.101,low,high,.8)
    assert not choose(br,1.104,low,high,.8)
    # Future observations cannot change an already emitted signal.
    q=[]
    for i in range(108):
        time=t+i*STEP
        b=(time,1.1002,1.1030,1.1000,1.1029) if i<84 else (time,*br[1:])
        q.append((b,b,b))
    prefix=prepare(q[:90])
    extended=prepare(q)
    for k in RULES:assert prefix[k]==[z for z in extended[k] if z[0]<90]
    missing=q[:40]+q[41:90]
    assert not prepare(missing)["session-break"]
    port.selftest();port.period_selftest();v11.selftest()
    print("SELFTEST PASS: prior range only, causal prefix, missing quote block, ambiguous sweep rejection")
def main():
    p=argparse.ArgumentParser();p.add_argument("--data",type=Path,required=True);a=p.parse_args();selftest()
    allres={};original=port.floor
    try:
        port.floor=op.smooth_floor
        for phase in ("dev","check"):
            data={}
            for sym in port.PAIRS:
                prefix=("train" if phase=="dev" else "cal") if sym=="eurusd" else f"{phase}-{sym}"
                q=v11.pair(port.load(a.data/f"{prefix}-bid.csv"),port.load(a.data/f"{prefix}-ask.csv"))
                lo,hi=v11.bounds(q,phase);prep=prepare(q)
                data[sym]=(q,lo,hi,prep)
                print("SIGNALS",phase,sym,{k:sum(lo<=z[0]<hi for z in v) for k,v in prep.items()},flush=True)
            results={}
            for rule in RULES:
                signal={c:op.signal_review(data,rule,c,phase) for c in v11.COSTS}
                results[rule]={"signal":signal,"portfolio":{}}
                print("SESSION_SIGNAL",phase,rule,json.dumps(signal,separators=(",",":")),flush=True)
                for profile in PROFILES:
                    rr={}
                    for cost in v11.COSTS:
                        r=port.simulate(data,rule,profile,cost,phase);summary=op.clean(r)
                        r["medianWeeklyTrades"]=summary["medianWeeklyTrades"];r["weeks50Plus"]=summary["weeks50Plus"]
                        rr[cost]=r
                        print("SESSION_PORTFOLIO",phase,rule,profile,cost,json.dumps(summary,separators=(",",":")),flush=True)
                    results[rule]["portfolio"][profile]=rr
                print("SESSION_GATE",phase,rule,op.signal_gate(signal),{p:op.portfolio_gate(r) for p,r in results[rule]["portfolio"].items()},flush=True)
            allres[phase]=results
            if phase=="dev":
                qualified=[(r,p) for r,v in results.items() for p,x in v["portfolio"].items() if op.signal_gate(v["signal"]) and op.portfolio_gate(x)]
                chosen=max(qualified,key=lambda rp:results[rp[0]]["signal"]["stress"]["meanR"]) if qualified else None
                print("LOCKED_DEV_SELECTION",chosen or "NONE",flush=True)
        check=bool(chosen and op.signal_gate(allres["check"][chosen[0]]["signal"]) and op.portfolio_gate(allres["check"][chosen[0]]["portfolio"][chosen[1]]))
        print("REUSED_CHECK_GATE",check,flush=True)
        Path("session-range-results.json").write_text(json.dumps(allres,indent=2))
        print("REUSED DATA RESEARCH ONLY: no independent holdout, no orders, no promotion.",flush=True)
    finally:port.floor=original
if __name__=="__main__":main()
