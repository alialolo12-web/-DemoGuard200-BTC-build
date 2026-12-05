#!/usr/bin/env python3
"""Independent $100 weekly cohorts: diagnostic stress scenarios, not deposit/restart advice."""
import argparse,bisect,datetime as dt,importlib.util,json,math,statistics,sys
from pathlib import Path
spec=importlib.util.spec_from_file_location("ultimate_opportunity",Path(__file__).resolve().parent/"audit.py")
op=importlib.util.module_from_spec(spec);spec.loader.exec_module(op)
port=op.port;v11=op.v11
def mondays(start,end):
    d=start+dt.timedelta(days=(-start.weekday())%7)
    while d+dt.timedelta(days=4)<end:
        yield d
        d+=dt.timedelta(days=7)
def summary(rows):
    n=len(rows)
    if n==0:raise ValueError("no complete weeks")
    p=[r["netUSD"] for r in rows];tr=[r["n"] for r in rows]
    positive=sum(x>0 for x in p);negative=sum(x<0 for x in p)
    worst=sorted(p)[:max(1,math.ceil(.1*n))]
    return {"weeks":n,"positive":positive,"negative":negative,"flat":n-positive-negative,
        "positivePct":round(100*positive/n,2),"avgNetUSD":round(statistics.mean(p),2),"medianNetUSD":round(statistics.median(p),2),
        "worstWeekUSD":min(p),"bestWeekUSD":max(p),"worst10PctMeanUSD":round(statistics.mean(worst),2),
        "weeks50Trades":sum(x>=50 for x in tr),"weeks50AndProfit":sum(r["n"]>=50 and r["netUSD"]>0 for r in rows),
        "medianTrades":statistics.median(tr),"minTrades":min(tr),"maxTrades":max(tr),"totalTrades":sum(tr),
        "hardStops":sum(r["hardStop"] for r in rows),"weeksAtOrBelow75":sum(r["end"]<=75 for r in rows),
        "weeksAtOrBelow80":sum(r["end"]<=80 for r in rows),"worstModeledDDPct":max(r["conservativeBarDD"] for r in rows),
        "maximumLot":max(r["maxLot"] for r in rows),"maxConcurrent":max(r["maxConcurrent"] for r in rows)}
def gate(r):
    return r["weeks"]>=12 and r["positivePct"]>=80 and r["avgNetUSD"]>0 and r["medianTrades"]>=50 and r["weeksAtOrBelow75"]==0 and r["worstModeledDDPct"]<=30
def selftest():
    assert len(list(mondays(dt.date(2023,2,1),dt.date(2023,7,1))))==21
    assert len(list(mondays(dt.date(2024,2,1),dt.date(2024,7,1))))==21
    rows=[{"netUSD":10.,"n":60,"hardStop":False,"end":110.,"conservativeBarDD":5.,"maxLot":.05,"maxConcurrent":2} for _ in range(12)]
    assert gate(summary(rows))
    rows[0].update(netUSD=-30,end=70,hardStop=True,conservativeBarDD=30)
    assert not gate(summary(rows))
    assert summary(rows)["weeks50AndProfit"]==11
    print("SELFTEST PASS: complete calendar weeks, risk loss, inactivity, joint profit and activity")
def main():
    p=argparse.ArgumentParser();p.add_argument("--data",required=True);a=p.parse_args()
    selftest();allres={};port.floor=op.smooth_floor
    for phase in ("dev","check"):
        data={}
        for sym in port.PAIRS:
            prefix=("train" if phase=="dev" else "cal") if sym=="eurusd" else f"{phase}-{sym}"
            q=v11.pair(port.load(Path(a.data)/f"{prefix}-bid.csv"),port.load(Path(a.data)/f"{prefix}-ask.csv"))
            lo,hi=v11.bounds(q,phase);data[sym]=(q,lo,hi,{})
        prep=op.prepare_all(data)
        times={s:[x[0][0] for x in q] for s,(q,_,_,_) in data.items()}
        year=2023 if phase=="dev" else 2024
        cohorts={rule:{profile:{cost:[] for cost in v11.COSTS} for profile in op.PROFILES} for rule in op.RULES}
        for mon in mondays(dt.date(year,2,1),dt.date(year,7,1)):
            start=dt.datetime.combine(mon,dt.time(),tzinfo=dt.timezone.utc)
            end=start+dt.timedelta(days=7)
            week={}
            for sym,(q,lo,hi,_) in data.items():
                left=max(lo,bisect.bisect_left(times[sym],start))
                right=min(hi,bisect.bisect_left(times[sym],end))
                if right-left<700:raise ValueError(f"insufficient weekly quote coverage {sym} {mon}")
                week[sym]=(q,left,right,prep[sym])
            for rule in op.RULES:
                for profile in op.PROFILES:
                    for cost in v11.COSTS:
                        r=port.simulate(week,rule,profile,cost,phase)
                        cohorts[rule][profile][cost].append({"mondayUTC":mon.isoformat(),**{k:v for k,v in r.items() if k!="periods"}})
        result={}
        for rule in op.RULES:
            result[rule]={}
            for profile in op.PROFILES:
                result[rule][profile]={}
                for cost in v11.COSTS:
                    rows=cohorts[rule][profile][cost];s=summary(rows)
                    result[rule][profile][cost]={"summary":s,"weeks":rows}
                    print("COHORT",phase,rule,profile,cost,json.dumps(s,separators=(",",":")))
                print("WEEKLY_COHORT_GATE",phase,rule,profile,all(gate(x["summary"]) for x in result[rule][profile].values()))
        allres[phase]=result
    joint=[]
    for rule in op.RULES:
        for profile in op.PROFILES:
            if all(gate(allres[p][rule][profile][c]["summary"]) for p in ("dev","check") for c in v11.COSTS):joint.append((rule,profile))
    print("QUALIFIED_COHORTS",json.dumps(joint))
    Path("weekly-cohort-results.json").write_text(json.dumps(allres,indent=2))
    print("Diagnostic fresh-start cohorts only. Not continuous compounding, not deposits, not deployment approval.")
if __name__=="__main__":main()
