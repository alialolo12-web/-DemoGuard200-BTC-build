import json,math
from pathlib import Path
pairs=("eurusd","gbpusd","audusd","nzdusd","usdjpy","usdcad","usdchf")
rows=[json.loads(Path("results/"+p+".json").read_text()) for p in pairs]
for p,x in zip(pairs,rows):
    assert x["symbol"]==p and len(x["weights"])==14 and all(math.isfinite(v) for v in x["weights"])
    assert type(x["qualified"]) is bool
    b=x["results"]["check"]["base"];s=x["results"]["check"]["stress"];recent=x["results"]["recent"]["base"]
    print("MODEL",p,"TRAIN",x["trainSamples"],"CHECK",b["n"],b["winPct"],b["pf"],b["netR"],"STRESS",s["n"],s["winPct"],s["pf"],s["netR"],"RECENT",recent["n"],recent["winPct"],recent["netR"],"QUALIFIED",x["qualified"])
def f(x):return format(x,".17g")
def evidence(x):
    b=x["results"]["check"]["base"];s=x["results"]["check"]["stress"];r=x["results"]["recent"]["base"]
    return f'train={x["trainSamples"]}; checkN={b["n"]} winPct={b["winPct"]} PF={b["pf"]} stressPF={s["pf"]}; recentN={r["n"]} recentNetR={r["netR"]}; research only'
lines=["namespace cAlgo.Robots { public static class FxLearnedBank {",
       "public static double[] Weights(string pair)=>pair switch {"]
lines += ['"'+x["symbol"].upper()+'"=>new double[]{'+",".join(f(v) for v in x["weights"])+'},' for x in rows]
lines+=["_=>null};","public static bool Qualified(string pair)=>pair switch {"]
lines+=['"'+x["symbol"].upper()+'"=>'+str(x["qualified"]).lower()+',' for x in rows]
lines+=["_=>false};","public static string Evidence(string pair)=>pair switch {"]
lines+=['"'+x["symbol"].upper()+'"=>'+json.dumps(evidence(x))+',' for x in rows]
lines+=['_=>"NO_MODEL"};','}}']
Path("ultimate/FxR19/FxLearnedBank.generated.cs").write_text("\n".join(lines))
Path("r19-results.json").write_text(json.dumps(rows,indent=2))
