#!/usr/bin/env python3
"""Readiness evidence assessment only. Cannot activate trading or certify future profit."""
import argparse,copy,json,math,datetime as dt
from pathlib import Path
YEARS=tuple(str(y) for y in range(2021,2026))
def number(x):return isinstance(x,(int,float)) and not isinstance(x,bool) and math.isfinite(x)
def metric_pass(r,profile):
    return isinstance(r,dict) and all(number(r.get(k)) for k in ("n","pf","meanR","dd")) and r["n"]>=100 and r["pf"]>=(1.2 if profile=="base" else 1.05) and r["meanR"]>0 and 0<=r["dd"]<=15
def historical_pass(r):
    return isinstance(r,dict) and all(isinstance(r.get(y),dict) and all(metric_pass(r[y].get(p),p) for p in ("base","stress")) for y in YEARS)
def assess(e):
    failures=[]
    if e.get("schema")!=1:failures.append("invalid evidence schema")
    hs=e.get("historical_candidates",{});candidate=e.get("candidate")
    if not isinstance(hs,dict):hs={}
    qualified=[k for k,v in hs.items() if historical_pass(v)]
    if not isinstance(candidate,str) or candidate not in qualified:failures.append("no candidate passes every five-year historical base/stress threshold")
    h=e.get("independent_holdout")
    if not (isinstance(h,dict) and candidate and h.get("candidate")==candidate and h.get("locked_before_test") is True and h.get("source") and all(metric_pass(h.get(p),p) for p in ("base","stress"))):
        failures.append("no qualifying locked independent holdout")
    f=e.get("forward_demo")
    demo_ok=False
    if isinstance(f,dict) and candidate and f.get("candidate")==candidate and f.get("source") and f.get("actual_broker_orders") is True:
        try:days=(dt.date.fromisoformat(f["end"])-dt.date.fromisoformat(f["start"])).days
        except (KeyError,TypeError,ValueError):days=0
        keys=("closed_trades","net_profit","profit_factor","equity_drawdown_pct")
        demo_ok=days>=90 and all(number(f.get(k)) for k in keys) and f["closed_trades"]>=100 and f["net_profit"]>0 and f["profit_factor"]>=1.2 and 0<=f["equity_drawdown_pct"]<=15
    if not demo_ok:failures.append("no >=90-day qualifying actual broker demo history")
    b=e.get("broker_execution")
    if not (isinstance(b,dict) and b.get("source") and b.get("candidate")==candidate and number(b.get("measured_fills")) and b["measured_fills"]>=100 and b.get("fees_reconciled") is True and b.get("protection_tests_passed") is True):
        failures.append("broker fill/cost/protection evidence incomplete")
    if e.get("news_filter_verified") is not True:failures.append("economic-news blackout not verified")
    if e.get("restart_verified") is not True:failures.append("broker/cloud restart recovery not verified")
    return {"qualified_historical":qualified,"candidate":candidate,"status":"BLOCKED_RESEARCH_ONLY" if failures else "EVIDENCE_READY_FOR_MANUAL_REVIEW_NOT_LIVE_APPROVAL","blockers":failures,"live_authorized":False}
def selftest():
    base={"n":120,"pf":1.3,"meanR":.1,"dd":10};stress={"n":120,"pf":1.1,"meanR":.03,"dd":12}
    good={"schema":1,"historical_candidates":{"test":{y:{"base":dict(base),"stress":dict(stress)} for y in YEARS}},"candidate":"test",
      "independent_holdout":{"candidate":"test","locked_before_test":True,"source":"synthetic","base":base,"stress":stress},
      "forward_demo":{"candidate":"test","source":"synthetic","actual_broker_orders":True,"start":"2025-01-01","end":"2025-04-02","closed_trades":120,"net_profit":8,"profit_factor":1.3,"equity_drawdown_pct":8},
      "broker_execution":{"candidate":"test","source":"synthetic","measured_fills":120,"fees_reconciled":True,"protection_tests_passed":True},
      "news_filter_verified":True,"restart_verified":True}
    assert assess(good)["status"].startswith("EVIDENCE_READY") and not assess(good)["live_authorized"]
    for mutate in (
      lambda x:x.update(candidate=None),lambda x:x["historical_candidates"]["test"]["2025"]["stress"].update(pf=.9),
      lambda x:x["independent_holdout"].update(locked_before_test=False),lambda x:x["forward_demo"].update(end="2025-01-10"),
      lambda x:x["forward_demo"].update(actual_broker_orders=False),lambda x:x["forward_demo"].update(net_profit=float("nan")),
      lambda x:x["broker_execution"].update(measured_fills=10),lambda x:x.update(news_filter_verified=False),lambda x:x.update(restart_verified=False)):
        x=copy.deepcopy(good);mutate(x);assert assess(x)["status"]=="BLOCKED_RESEARCH_ONLY"
    print("10 synthetic evidence-gate cases passed. No gate can enable live orders.")
if __name__=="__main__":
    p=argparse.ArgumentParser();p.add_argument("evidence",type=Path);p.add_argument("--selftest",action="store_true");a=p.parse_args()
    if a.selftest:selftest()
    print(json.dumps(assess(json.loads(a.evidence.read_text())),indent=2))
