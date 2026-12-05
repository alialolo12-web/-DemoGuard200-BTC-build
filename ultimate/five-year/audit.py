#!/usr/bin/env python3
"""Frozen historical comparison over 5 calendar years. Offline only."""
import argparse,importlib.util,json,sys
from pathlib import Path
root=Path(__file__).resolve().parent.parent.parent/"audit"
sys.path.insert(0,str(root/"v8-strategy-lab"))
import lab
sp=importlib.util.spec_from_file_location("quote_lab",root/"v9-quote-lab"/"lab.py")
v9=importlib.util.module_from_spec(sp);sp.loader.exec_module(v9)
p=argparse.ArgumentParser();p.add_argument("--year",type=int,required=True);p.add_argument("--data",required=True);a=p.parse_args()
if a.year not in range(2021,2026):raise ValueError("unexpected year")
v9.selftest()
q=v9.pair(lab.load(Path(a.data)/"bid.csv"),lab.load(Path(a.data)/"ask.csv"))
s=v9.features(q)
q,s=v9.sub(q,s,f"{a.year}-01-01",f"{a.year+1}-01-01")
if len(q)<65000:raise ValueError("incomplete calendar year")
print("YEAR",a.year,"paired scoring bars",len(q),q[0][0][0],q[-1][0][0])
r=v9.report(q,s,str(a.year))
Path(f"result-{a.year}.json").write_text(json.dumps({"year":a.year,"bars":len(q),"rules":r}))
print("NO ORDERS; reference strategies only, not the observer's live shadow tracks.")
