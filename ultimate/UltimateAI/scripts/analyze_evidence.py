#!/usr/bin/env python3
"""Local analysis of UAI JSONL/cTrader logs. No network calls or uploads.
Source labels are runtime observations, not independent broker authentication.
Native backtests and synthetic runs remain separated by session.
"""
import argparse, csv, datetime as dt, glob, hashlib, json, math
from collections import Counter, defaultdict
from pathlib import Path

SCHEMA = "uai.execution-evidence.v1"
SOURCES = {"BROKER_DEMO_RUNTIME", "NATIVE_BACKTEST", "SYNTHETIC_RUNTIME_TEST"}

def stamp(x):
    t=dt.datetime.fromisoformat(str(x).replace("Z","+00:00"))
    if t.tzinfo is None: raise ValueError("Timestamp needs UTC offset")
    return t.timestamp()

def number(x):
    if isinstance(x,bool): raise ValueError("Boolean is not a financial value")
    n=float(x)
    if not math.isfinite(n): raise ValueError("Non-finite financial value")
    return n

def flat(x,prefix=""):
    result={}
    for k,v in x.items():
        name=prefix+str(k)
        if isinstance(v,dict): result.update(flat(v,name+"."))
        elif isinstance(v,list): result[name]=json.dumps(v,ensure_ascii=False)
        else: result[name]=v
    return result

def csv_write(path,rows):
    rows=[flat(x) for x in rows]; fields=sorted({k for r in rows for k in r})
    with path.open("w",encoding="utf-8-sig",newline="") as f:
        w=csv.DictWriter(f,fieldnames=fields,lineterminator="\n");w.writeheader();w.writerows(rows)

def analyze(paths,out):
    out=Path(out);out.mkdir(parents=True,exist_ok=True)
    events=[]; issues=[]; identities={}; receipts=[]
    for path in map(Path,paths):
        raw=path.read_bytes()
        receipts.append({"file":path.name,"sha256":hashlib.sha256(raw).hexdigest(),"bytes":len(raw)})
        for line_no,line in enumerate(raw.decode("utf-8-sig").splitlines(),1):
            if "UAI_EVIDENCE " in line: line=line.split("UAI_EVIDENCE ",1)[1]
            elif not line.lstrip().startswith("{"): continue
            try:
                e=json.loads(line)
                if e.get("schema")!=SCHEMA: continue
                if e.get("source") not in SOURCES or not isinstance(e.get("data"),dict): raise ValueError("Invalid source/data")
                t=stamp(e["utc"]); seq=int(e["sequence"])
                if seq<1 or not e.get("session") or not e.get("eventType"): raise ValueError("Invalid event identity")
                account=e.get("accountKey")
                if not account:
                    account="unidentified-session:"+e["session"]
                    issues.append({"file":path.name,"line":line_no,"reason":"Missing accountKey; session kept separate"})
                key=(e["source"],account,e["session"],seq)
                content=json.dumps(e,sort_keys=True,ensure_ascii=False)
                if key in identities:
                    if identities[key]!=content: raise ValueError("Conflicting copies of event")
                    continue
                identities[key]=content
                e.update(_time=t,_account=account)
                events.append(e)
            except (KeyError,TypeError,ValueError,OverflowError) as ex:
                issues.append({"file":path.name,"line":line_no,"reason":str(ex)})
    events.sort(key=lambda e:(e["_time"],e["session"],e["sequence"]))
    groups=defaultdict(list)
    for e in events:
        run="" if e["source"]=="BROKER_DEMO_RUNTIME" else e["session"]
        groups[(e["source"],e["_account"],run)].append(e)
    summaries=[]; all_deals=[]
    for (source,account,run),rows in sorted(groups.items()):
        latest={}
        for e in rows:
            if e["eventType"] not in {"closed_deal","closed_deal_revision"}: continue
            try:
                d=e["data"]; deal=int(d["dealId"]);position=int(d["positionId"])
                if min(deal,position)<=0: raise ValueError("Invalid deal/position ID")
                money={k:number(d[k]) for k in ("gross","commission","swap","net")}
                if not d.get("currency") or not isinstance(d.get("positionStillOpen"),bool): raise ValueError("Missing currency/position state")
                latest[deal]={**d,**money,"dealId":deal,"positionId":position,"source":source,"accountKey":account,
                              "sessionScope":run,"observedUtc":e["utc"],"_close":stamp(d["closeUtc"])}
            except (KeyError,TypeError,ValueError,OverflowError) as ex:
                issues.append({"source":source,"eventType":e["eventType"],"reason":str(ex)})
        for currency in sorted({d["currency"] for d in latest.values()}) or [None]:
            deals=sorted((d for d in latest.values() if d["currency"]==currency),key=lambda d:(d["_close"],d["dealId"]))
            positions=defaultdict(list);cash=peak=drawdown=0.0
            for d in deals:
                positions[d["positionId"]].append(d)
                cash+=d["net"];peak=max(peak,cash);drawdown=max(drawdown,peak-cash)
                all_deals.append({k:v for k,v in d.items() if not k.startswith("_")})
            closed=[sum(d["net"] for d in ds) for ds in positions.values() if not ds[-1]["positionStillOpen"]]
            win=sum(x for x in closed if x>0);loss=-sum(x for x in closed if x<0)
            summaries.append({"source":source,"accountKey":account,"sessionScope":run,"currency":currency,
                "independently_verified_broker_execution":False,
                "origin_note":"Runtime observations; reconcile with cTrader statement. Source labels are not authentication.",
                "event_counts":dict(Counter(e["eventType"] for e in rows)),
                "closed_deals_after_revisions":len(deals),"positions_represented":len(positions),
                "positions_reported_fully_closed":len(closed),
                "net_realized_deals":cash,"gross_realized_deals":sum(d["gross"] for d in deals),
                "commissions_reported":sum(d["commission"] for d in deals),"swap_reported":sum(d["swap"] for d in deals),
                "net_reconciliation_difference":sum(d["net"]-d["gross"]-d["commission"]-d["swap"] for d in deals),
                "win_percent_closed_positions":100*sum(x>0 for x in closed)/len(closed) if closed else None,
                "profit_factor_closed_positions":win/loss if loss else None,
                "expected_net_per_closed_position":sum(closed)/len(closed) if closed else None,
                "realized_close_sequence_drawdown_money":drawdown,
                "drawdown_note":"Closed-deal cash flow only; not equity drawdown. Excludes floating P/L, cash transfers and unseen history.",
                "rejection_event_counts":dict(Counter(e["data"].get("reason","UNSPECIFIED") for e in rows
                    if e["eventType"] in {"entry_blocked","preflight_rejected","order_rejected"})),
                "count_note":"Rejection event count is not necessarily unique opportunities. Native/synthetic runs remain session-separated."})
    report={"schema":"uai.local-evidence-analysis.v1","network_upload":False,"independently_verified_broker_execution":False,
            "inputs":receipts,"unique_events":len(events),"groups":summaries,"issues":issues}
    (out/"summary.json").write_text(json.dumps(report,ensure_ascii=False,indent=2,allow_nan=False)+"\n",encoding="utf-8")
    csv_write(out/"closed_deals.csv",all_deals)
    for name,kinds in {"contracts.csv":{"contract","contract_rejected"},
        "order_events.csv":{"order_attempt","order_filled","order_rejected","order_acknowledgement_unknown","recovered_position"},
        "rejections.csv":{"entry_blocked","preflight_rejected","order_rejected","preflight_exception"}}.items():
        csv_write(out/name,[{"source":e["source"],"accountKey":e["_account"],"session":e["session"],
            "utc":e["utc"],"eventType":e["eventType"],**flat(e["data"])} for e in events if e["eventType"] in kinds])
    return report

def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("inputs",nargs="+",help="Local JSONL/log paths or globs")
    p.add_argument("--out",type=Path,required=True)
    args=p.parse_args()
    paths=sorted({Path(x).resolve() for pattern in args.inputs for x in glob.glob(pattern) if Path(x).is_file()})
    if not paths:p.error("No input files found")
    report=analyze(paths,args.out)
    print("Files:",len(paths),"events:",report["unique_events"],"separate groups:",len(report["groups"]),"issues:",len(report["issues"]))
    print("Output:",args.out.resolve(),"; no upload or independent broker authentication.")

if __name__=="__main__":main()
