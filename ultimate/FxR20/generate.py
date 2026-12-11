#!/usr/bin/env python3
"""Generate exact selected plan bank and parity test fixtures from pinned R20 evidence."""
import ast,json,math,random
from pathlib import Path
rows=json.loads(Path("evidence/r20-summary.json").read_text())
pairs={"eurusd","gbpusd","audusd","nzdusd","usdjpy","usdcad","usdchf"}
arms={"trend_impulse","trend_dip","range_rejection","exhaustion_reversal","trend_reclaim","break_followthrough"}
assert len(rows)==7 and {r["symbol"] for r in rows}==pairs
assert all(r["candidateCount"]==36 and r["developmentEligible"]==0 and r["positiveScreen"] is False and r["target80"] is False for r in rows)
cs=["namespace cAlgo.Robots { public static class FxSetupBank {","public static FxSetupPlan Plan(string pair)=>pair switch {"]
for r in sorted(rows,key=lambda x:x["symbol"]):
    a=r["selected"];assert a["arm"] in arms and a["rr"] in (1.,1.5) and a["window"] in ("all","asia","europe_us")
    assert a["eligible"] is False
    b=r["checks"];recent=b["recent"]["base"]
    note=f'check1 n={b["check1"]["base"]["n"]} netR={b["check1"]["base"]["netR"]}; check2 n={b["check2"]["base"]["n"]} netR={b["check2"]["base"]["netR"]}; recent n={recent["n"]} wins={recent["wins"]} netR={recent["netR"]}; target80=false'
    cs.append(f'{json.dumps(r["symbol"].upper())}=>new FxSetupPlan({json.dumps(a["arm"])},{a["rr"]},{json.dumps(a["window"])},false,{json.dumps(note)}),')
cs+=["_=>null};","}}"]
Path("ultimate/FxR20/FxSetupBank.generated.cs").write_text("\n".join(cs)+"\n")
# Execute only the two pure, already frozen Python setup functions, no import/network/training.
tree=ast.parse(Path("ultimate/research-r20/lab.py").read_text())
ns={}
exec(compile(ast.Module(body=[n for n in tree.body if isinstance(n,ast.FunctionDef) and n.name in ("setup","direction")],type_ignores=[]),"r20-frozen-setup","exec"),ns)
rng=random.Random(20)
vectors=[
[.3,.5,.8,.2,.3,.2,.4,.4,.4,.8,.35,0,1],
[.25,-.5,-.5,.1,.3,.2,.4,.4,.3,.8,.3,0,1],
[.2,-.5,-.7,.01,0,.1,0,.1,.2,.8,.35,0,1],
[.25,-.9,-1.8,-.2,-.4,-.2,-.5,-.4,.25,.8,.4,0,1],
[.2,.1,.2,-.01,.2,.2,.4,.4,.2,.8,.3,0,1],
]
for _ in range(128):
    vectors.append([rng.uniform(-2,2) for _ in range(8)]+[rng.uniform(-.2,1.2),rng.uniform(.05,2),rng.uniform(-.5,.5),0,1])
def mirror(z):return [-x if i in (0,1,2,3,4,5,6,7,8,10) else x for i,x in enumerate(z)]
def arr(z):return "new double[]{"+",".join(format(x,".17g") for x in z)+"}"
lines=["using System.Collections.Generic; namespace cAlgo.Robots { public static class FxSetupParity {","public static IEnumerable<(int Id,string Arm,double[] Buy,double[] Sell,int Expected)> Cases(){"];i=0
for arm in sorted(arms):
    counts={-1:0,0:0,1:0}
    for z in vectors:
        for buy,sell in ((z,mirror(z)),(mirror(z),z)):
            d=ns["direction"](arm,buy,sell);counts[d]+=1;i+=1
            lines.append(f'yield return ({i},{json.dumps(arm)},{arr(buy)},{arr(sell)},{d});')
    assert all(counts[d]>0 for d in (-1,0,1)),(arm,counts)
lines+=["}","}}"]
Path("ultimate/FxR20/FxSetupParity.generated.cs").write_text("\n".join(lines)+"\n")
print("R20_PARITY_FIXTURES",i,"PLANS",len(rows),"QUALIFIED",0)
