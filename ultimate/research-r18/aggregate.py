#!/usr/bin/env python3
import json,sys
from pathlib import Path
expected={"eurusd","gbpusd","audusd","nzdusd","usdjpy","usdcad","usdchf","btcusd","ethusd"}
data={x["symbol"]:x for p in Path("results").glob("*.json") for x in [json.loads(p.read_text())]}
missing=sorted(expected-set(data))
summary={"missing":missing,"markets":{},"qualified":[],"status":"RESEARCH_ONLY"}
for market in ("fx","crypto"):
    rows=[]
    for pair,x in sorted(data.items()):
        if x["market"]!=market:continue
        for name,p in x["results"]["development"].items():
            ck=x["results"]["check"][name];b=ck["base"];st=ck["stress"]
            row={"symbol":pair,"model":name,"devN":p["base"]["n"],"devWinPct":p["base"]["winPct"],"devPF":p["base"]["pf"],"checkN":b["n"],"checkWinPct":b["winPct"],"checkPF":b["pf"],"checkNetR":b["netIncludingOpenMarkR"],"stressN":st["n"],"stressWinPct":st["winPct"],"stressPF":st["pf"],"stressNetR":st["netIncludingOpenMarkR"],"eligible":name in x["chronologicalCheckEligible"]}
            rows.append(row)
            if row["eligible"]:summary["qualified"].append(row)
    summary["markets"][market]=rows
    print("MARKET",market,"pairs",len({r["symbol"] for r in rows}),"models",len(rows),"qualified",sum(r["eligible"] for r in rows))
    # Descriptive results only, not a selection based on check data.
    for pair in sorted({r["symbol"] for r in rows}):
        rr=[r for r in rows if r["symbol"]==pair]
        ref=next(r for r in rr if r["model"]=="R17_proxy_2.5")
        best=max(rr,key=lambda r:(r["devPF"] or -1) if r["devN"]>=100 else -2)
        print("PAIR",pair,"reference",json.dumps(ref,separators=(",",":")),"descriptiveDevPFleader",json.dumps(best,separators=(",",":")))
print("MISSING",missing,"QUALIFIED",json.dumps(summary["qualified"],separators=(",",":")))
Path("r18-summary.json").write_text(json.dumps(summary,indent=2))
