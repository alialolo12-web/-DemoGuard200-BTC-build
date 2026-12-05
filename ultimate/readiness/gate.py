#!/usr/bin/env python3
"""Evidence structure and threshold review only. Never authenticates evidence or enables trading."""
import argparse,copy,json,math,datetime as dt,re
from pathlib import Path
YEARS=tuple(str(y) for y in range(2021,2026))
HIST_END=dt.date(2026,1,1)
DAY=dt.timedelta(days=1)
def number(x):return isinstance(x,(int,float)) and not isinstance(x,bool) and math.isfinite(x)
def integer(x):return number(x) and x>=0 and int(x)==x
def digest(x,length=64):return isinstance(x,str) and re.fullmatch("[0-9a-fA-F]{"+str(length)+"}",x) is not None and len(set(x.lower()))>1
def text(x):return isinstance(x,str) and bool(x.strip())
def date(x):
    if not isinstance(x,str) or not re.fullmatch(r"\d{4}-\d{2}-\d{2}",x):return None
    try:return dt.date.fromisoformat(x)
    except ValueError:return None
def source(r):
    return isinstance(r,dict) and text(r.get("source")) and digest(r.get("source_sha256"))
def metric_pass(r,profile):
    return isinstance(r,dict) and integer(r.get("n")) and r["n"]>=100 and all(number(r.get(k)) for k in ("pf","meanR","dd")) and r["pf"]>=(1.2 if profile=="base" else 1.05) and r["meanR"]>0 and 0<=r["dd"]<=15
def historical_pass(r):
    return isinstance(r,dict) and all(isinstance(r.get(y),dict) and all(metric_pass(r[y].get(p),p) for p in ("base","stress")) for y in YEARS)
def locked_identity(r,lock,candidate):
    return isinstance(r,dict) and isinstance(lock,dict) and text(candidate) and r.get("candidate")==candidate and digest(lock.get("revision"),40) and digest(lock.get("config_sha256")) and r.get("revision")==lock["revision"] and r.get("config_sha256")==lock["config_sha256"]
def full_weeks(start,end):
    d=start+dt.timedelta(days=(-start.weekday())%7)
    while d+dt.timedelta(days=7)<=end:
        yield d.isoformat();d+=dt.timedelta(days=7)
def weekly_pass(f,start,end):
    rows=f.get("weeks")
    if not isinstance(rows,list):return False
    want=list(full_weeks(start,end))
    if len(want)<12 or len(rows)!=len(want):return False
    if any(not isinstance(r,dict) or r.get("monday")!=w or not number(r.get("net_usd")) or not integer(r.get("closed_trades")) for r,w in zip(rows,want)):return False
    if any(r["closed_trades"]==0 and abs(r["net_usd"])>.005 for r in rows):return False
    if not number(f.get("partial_week_net_usd")) or not integer(f.get("partial_week_closed_trades")):return False
    if f["partial_week_closed_trades"]==0 and abs(f["partial_week_net_usd"])>.005:return False
    total=math.fsum(r["net_usd"] for r in rows)+f["partial_week_net_usd"]
    count=sum(r["closed_trades"] for r in rows)+f["partial_week_closed_trades"]
    return sum(r["net_usd"]>0 for r in rows)*5>=len(rows)*4 and math.fsum(r["net_usd"] for r in rows)>0 and abs(total-f["net_profit"])<=.021 and count==f["closed_trades"]
def assess(e,as_of=None):
    as_of=as_of or dt.datetime.now(dt.timezone.utc).date()
    failures=[]
    if not isinstance(e,dict):e={}
    if e.get("schema")!=2:failures.append("invalid evidence schema")
    hs=e.get("historical_candidates",{});candidate=e.get("candidate")
    if not isinstance(hs,dict):hs={}
    qualified=[k for k,v in hs.items() if historical_pass(v)]
    if not text(candidate) or candidate not in qualified:failures.append("no candidate passes every five-year historical base/stress threshold")
    lock=e.get("strategy_lock");lock_date=None
    if isinstance(lock,dict) and locked_identity(lock,lock,candidate) and digest(lock.get("historical_dataset_sha256")) and source(lock):
        lock_date=date(lock.get("locked_date_utc"))
    if lock_date is None or lock_date>as_of:
        failures.append("no documented frozen strategy revision/config/dataset and prior lock date");lock_date=None
    h=e.get("independent_holdout")
    holdout_ok=False;hend=None
    if lock_date and source(h) and locked_identity(h,lock,candidate) and h.get("locked_before_test") is True and digest(h.get("dataset_sha256")) and h["dataset_sha256"]!=lock["historical_dataset_sha256"]:
        a,b=date(h.get("start")),date(h.get("end_exclusive"))
        holdout_ok=bool(a and b and HIST_END<=a<b<=as_of and lock_date<a and (b-a).days>=28 and all(metric_pass(h.get(p),p) for p in ("base","stress")))
        if holdout_ok:hend=b
    if not holdout_ok:failures.append("no qualifying separately hashed, chronologically independent locked holdout")
    f=e.get("forward_demo")
    demo_ok=weeks_ok=False
    if hend and source(f) and locked_identity(f,lock,candidate) and f.get("actual_broker_orders") is True and f.get("demo_account_only") is True and f.get("cash_flows_excluded_from_profit") is True and f.get("broker_statement_reconciled") is True and f.get("coverage_reviewed") is True:
        a,b=date(f.get("start")),date(f.get("end_exclusive"))
        keys=("net_profit","profit_factor","equity_drawdown_pct")
        demo_ok=bool(a and b and hend<=a<b<=as_of and (b-a).days>=90 and integer(f.get("closed_trades")) and f["closed_trades"]>=100 and all(number(f.get(k)) for k in keys) and f["net_profit"]>0 and f["profit_factor"]>=1.2 and 0<=f["equity_drawdown_pct"]<=15)
        if demo_ok:weeks_ok=weekly_pass(f,a,b)
    if not demo_ok:failures.append("no >=90-day qualifying actual reconciled broker demo history after holdout")
    if not weeks_ok:failures.append("no complete reconciled forward weekly series with >=80% profitable full weeks")
    b=e.get("broker_execution")
    if not (demo_ok and source(b) and locked_identity(b,lock,candidate) and integer(b.get("measured_fills")) and b["measured_fills"]>=100 and b.get("fees_reconciled") is True and b.get("protection_tests_passed") is True):
        failures.append("broker fill/cost/protection evidence incomplete")
    for name,label in (("news_filter","economic-news blackout"),("restart","broker/cloud restart recovery"),("withdrawal","profit withdrawal and settlement recovery")):
        v=e.get(name+"_evidence")
        if not (source(v) and locked_identity(v,lock,candidate) and v.get("verified") is True and v.get("actual_demo_validation") is True):
            failures.append(label+" not verified on candidate demo runtime")
    return {"qualified_historical":qualified,"candidate":candidate,"status":"BLOCKED_RESEARCH_ONLY" if failures else "EVIDENCE_READY_FOR_MANUAL_REVIEW_NOT_LIVE_APPROVAL","blockers":failures,"live_authorized":False}
def selftest():
    # All values below are synthetic gate fixtures, NOT trading evidence.
    base={"n":120,"pf":1.3,"meanR":.1,"dd":10};stress={"n":120,"pf":1.1,"meanR":.03,"dd":12}
    identity={"candidate":"test","revision":"ab"*20,"config_sha256":"cd"*32}
    src={"source":"synthetic fixture only","source_sha256":"ef"*32}
    a=dt.date(2026,3,2);b=dt.date(2026,6,1)
    weeks=[{"monday":d,"net_usd":1.0,"closed_trades":10} for d in full_weeks(a,b)]
    good={"schema":2,"historical_candidates":{"test":{y:{"base":dict(base),"stress":dict(stress)} for y in YEARS}},"candidate":"test",
       "strategy_lock":{**identity,**src,"historical_dataset_sha256":"12"*32,"locked_date_utc":"2026-01-01"},
       "independent_holdout":{**identity,**src,"locked_before_test":True,"dataset_sha256":"34"*32,"start":"2026-01-02","end_exclusive":"2026-03-02","base":base,"stress":stress},
       "forward_demo":{**identity,**src,"actual_broker_orders":True,"demo_account_only":True,"cash_flows_excluded_from_profit":True,"broker_statement_reconciled":True,"coverage_reviewed":True,"start":a.isoformat(),"end_exclusive":b.isoformat(),"closed_trades":sum(r["closed_trades"] for r in weeks),"net_profit":sum(r["net_usd"] for r in weeks),"profit_factor":1.3,"equity_drawdown_pct":8,"weeks":weeks,"partial_week_net_usd":0,"partial_week_closed_trades":0},
       "broker_execution":{**identity,**src,"measured_fills":120,"fees_reconciled":True,"protection_tests_passed":True}}
    for k in ("news_filter","restart","withdrawal"):good[k+"_evidence"]={**identity,**src,"verified":True,"actual_demo_validation":True}
    now=dt.date(2026,6,2)
    assert assess(good,now)["status"].startswith("EVIDENCE_READY") and not assess(good,now)["live_authorized"]
    mutations=(
      lambda x:x.update(candidate=None),lambda x:x.update(schema=1),lambda x:x["historical_candidates"]["test"]["2025"]["stress"].update(pf=.9),
      lambda x:x["strategy_lock"].update(locked_date_utc="2026-01-03"),lambda x:x["independent_holdout"].update(locked_before_test=False),
      lambda x:x["independent_holdout"].update(dataset_sha256="12"*32),lambda x:x["independent_holdout"].update(start="2025-12-01"),
      lambda x:x["independent_holdout"].update(config_sha256="56"*32),lambda x:x["independent_holdout"].update(source_sha256=""),
      lambda x:x["forward_demo"].update(end_exclusive="2026-03-10"),lambda x:x["forward_demo"].update(end_exclusive="2027-06-01"),
      lambda x:x["forward_demo"].update(actual_broker_orders=False),lambda x:x["forward_demo"].update(cash_flows_excluded_from_profit=False),
      lambda x:x["forward_demo"].update(net_profit=float("nan")),lambda x:x["forward_demo"].update(closed_trades=130.5),
      lambda x:x["forward_demo"]["weeks"].pop(),lambda x:x["forward_demo"]["weeks"][0].update(net_usd=1000),
      lambda x:x["forward_demo"]["weeks"][0].update(closed_trades=0),lambda x:x["forward_demo"]["weeks"][0].update(monday="2026-03-03"),
      lambda x:[x["forward_demo"]["weeks"][i].update(net_usd=-1) for i in range(4)],
      lambda x:x["broker_execution"].update(measured_fills=10),lambda x:x["news_filter_evidence"].update(verified=False),
      lambda x:x["restart_evidence"].update(actual_demo_validation=False),lambda x:x.update(withdrawal_evidence=None))
    for i,mutate in enumerate(mutations):
        x=copy.deepcopy(good);mutate(x);assert assess(x,now)["status"]=="BLOCKED_RESEARCH_ONLY",i
    # Test an internally reconciled but unprofitable-week-heavy series separately.
    x=copy.deepcopy(good)
    for i in range(4):x["forward_demo"]["weeks"][i]["net_usd"]=0
    x["forward_demo"]["net_profit"]=sum(r["net_usd"] for r in x["forward_demo"]["weeks"])
    assert not weekly_pass(x["forward_demo"],a,b)
    assert assess(None,now)["status"]=="BLOCKED_RESEARCH_ONLY"
    print(f"{len(mutations)+3} synthetic evidence-gate cases passed. Never enables live orders.")
if __name__=="__main__":
    p=argparse.ArgumentParser();p.add_argument("evidence",type=Path);p.add_argument("--selftest",action="store_true");a=p.parse_args()
    if a.selftest:selftest()
    print(json.dumps(assess(json.loads(a.evidence.read_text())),indent=2,allow_nan=False))
