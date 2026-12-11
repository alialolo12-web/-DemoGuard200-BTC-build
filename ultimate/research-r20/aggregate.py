import json
from pathlib import Path
rows=[json.loads(p.read_text()) for p in sorted(Path("results").glob("*.json"))]
assert len(rows)==7
out=[]
for x in rows:
    row={k:v for k,v in x.items() if k!="candidates"};out.append(row)
    a=x["selected"];b=x["checks"]
    print("PAIR",x["symbol"],"SETUP",a["arm"],a["rr"],a["window"],"DEV_PASS",x["developmentEligible"],
        "CHECK1",b["check1"]["base"]["n"],b["check1"]["base"]["winPct"],b["check1"]["base"]["netR"],"STRESS",b["check1"]["stress"]["netR"],
        "CHECK2",b["check2"]["base"]["n"],b["check2"]["base"]["winPct"],b["check2"]["base"]["netR"],"STRESS",b["check2"]["stress"]["netR"],
        "RECENT",b["recent"]["base"]["n"],b["recent"]["base"]["netR"],"POSITIVE",x["positiveScreen"],"TARGET80",x["target80"])
print("SUMMARY","pairs",len(rows),"setups",sum(x["candidateCount"] for x in rows),"positive",sum(x["positiveScreen"] for x in rows),"target80",sum(x["target80"] for x in rows))
Path("r20-summary.json").write_text(json.dumps(out,indent=2))
