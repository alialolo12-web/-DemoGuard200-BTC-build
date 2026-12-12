import json
from pathlib import Path
rows={x["phase"]:x for x in (json.loads(p.read_text()) for p in Path("results").glob("r26-*.json"))}
assert set(rows)=={"development","check1","check2"}
arms=("tick_continuation","tick_reversal","tick_compression")
def book(phase,arm,profile):
    return next(x for x in rows[phase]["report"]["books"] if x["arm"]==arm and x["profile"]==profile)
def qualifies(x,c):
    return x["closed"]>=30 and x["netUSD"]>0 and x["pf"] is not None and x["pf"]>=(1.2 if c=="raw" else 1.05) and x["avgWinLoss"] is not None and x["avgWinLoss"]>=.5 and x["maxDDPct"]<=8 and not x["hard"]
dev=[a for a in arms if all(qualifies(book("development",a,c),c) for c in ("raw","stress"))]
chosen=max(dev,key=lambda a:book("development",a,"stress")["netUSD"]) if dev else None
positive=chosen is not None and all(qualifies(book(p,chosen,c),c) for p in ("check1","check2") for c in ("raw","stress"))
target80=positive and all(book(p,chosen,c)["winPct"]>=80 for p in ("check1","check2") for c in ("raw","stress"))
out=dict(status="RESEARCH_ONLY",selected=chosen,positiveScreen=positive,target80=target80,phases=rows)
Path("r26-summary.json").write_text(json.dumps(out,indent=2))
for phase,x in rows.items():
    print("PHASE",phase,"TICKS",sum(y["ticks"] for y in x["report"]["pairs"]),"DECISIONS",sum(y["decisions"] for y in x["report"]["pairs"]))
    for b in x["report"]["books"]:print("BOOK",phase,b["arm"],b["profile"],"signals",b["signals"],"closed",b["closed"],"wins",b["wins"],"net",round(b["netUSD"],3),"dd",round(b["maxDDPct"],3))
print("R26_SUMMARY",json.dumps(dict(selected=chosen,positive=positive,target80=target80)))
