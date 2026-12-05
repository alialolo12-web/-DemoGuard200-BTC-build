#!/usr/bin/env python3
"""Read-only local audit of Ultimate diagnostic cTrader Journal exports.
Does not connect to a broker, place orders, authenticate exported logs, or authorize trading."""
import argparse,hashlib,json,math,re,statistics,sys,unittest
from decimal import Decimal,InvalidOperation
from pathlib import Path
from tempfile import TemporaryDirectory
from collections import defaultdict
MAX_BYTES=40_000_000
NUM=r"[+-]?(?:\d+(?:\.\d+)?|\.\d+)"
FILL_KEYS=("units","quote","fill","spread","entrySlippagePips","roundTripRequestMs","estimatedRiskUSD","estimatedMarginUSD","actualMarginUSD")
CLOSE_KEYS=("entry","exit","pips","grossUSD","commissionUSD","swapUSD","netUSD")
REPORT_KEYS=("netUSD","commissionUSD","swapUSD","virtualEquity","floor")
def fields(t):
    out={}
    for k,v in re.findall(r"(\w+)=([^\s]+)",t):
        if k in out:raise ValueError("duplicate key "+k)
        out[k]=v
    return out
def num(f,k):
    v=f.get(k,"")
    if not re.fullmatch(NUM,v):raise ValueError("invalid numeric field "+k)
    x=Decimal(v)
    if not x.is_finite() or abs(x)>Decimal("1000000000"):raise ValueError("numeric out of range "+k)
    return x
def whole(f,k):
    x=num(f,k)
    if x<0 or x!=int(x):raise ValueError("invalid integer "+k)
    return int(x)
def record(kind,body):
    f=fields(body)
    if kind=="REPORT":
        v={k:num(f,k) for k in REPORT_KEYS};v.update(closed=whole(f,"closed"),wins=whole(f,"wins"))
        if f.get("valid","").lower()!="true":raise ValueError("broker-ledger report invalid")
        if v["wins"]>v["closed"]:raise ValueError("invalid wins")
        return v
    id_=whole(f,"id")
    if not id_:raise ValueError("invalid position id")
    if kind=="FILL":
        v={k:num(f,k) for k in FILL_KEYS};side=f.get("side","").lower()
        if side not in ("buy","sell"):raise ValueError("invalid side")
        v.update(id=id_,side=side)
        if not 0<v["units"]<=1000 or min(v["quote"],v["fill"],v["estimatedMarginUSD"],v["actualMarginUSD"])<=0 or min(v["spread"],v["roundTripRequestMs"],v["estimatedRiskUSD"])<0:raise ValueError("invalid fill quantities")
        return v
    v={k:num(f,k) for k in CLOSE_KEYS};v.update(id=id_,reason=f.get("reason",""))
    if min(v["entry"],v["exit"])<=0 or not v["reason"]:raise ValueError("invalid close")
    return v
def percentile(a,p):
    if not a:return None
    b=sorted(float(x) for x in a)
    i=(len(b)-1)*p;lo=int(i);hi=min(lo+1,len(b)-1)
    return round(b[lo]+(b[hi]-b[lo])*(i-lo),6)
def audit_texts(texts):
    fills={};closes={};reports=defaultdict(list);issues=[];warnings=[];missing_ledger=set();reject_lines=0
    def issue(s):issues.append(s)
    for label,text in texts:
        for no,line in enumerate(text.splitlines(),1):
            match=re.search(r"\bPROBE_(FILL|CLOSE|REPORT|REJECT)\b\s+(.*)$",line)
            if not match:continue
            kind,body=match.groups()
            if kind=="REJECT":reject_lines+=1;continue
            try:
                if kind=="CLOSE" and "ledger not yet visible" in body:
                    missing_ledger.add(whole(fields(body),"id"));continue
                v=record(kind,body)
                if kind=="REPORT":
                    if v not in reports[v["closed"]]:reports[v["closed"]].append(v)
                    continue
                store=fills if kind=="FILL" else closes
                key=v["id"]
                if key in store and store[key]!=v:issue(f"conflicting {kind} for position {key}")
                else:store[key]=v
            except (ValueError,InvalidOperation,OverflowError) as e:issue(f"{label}:{no}: {e}")
    missing_close=sorted(set(fills)-set(closes));missing_fill=sorted(set(closes)-set(fills))
    if missing_close:issue("fills without corresponding broker close")
    if missing_fill:issue("closes without corresponding measured fill")
    if missing_ledger-set(closes):issue("unresolved ledger-not-visible messages")
    matched=sorted(set(fills)&set(closes))
    for id_ in matched:
        f,c=fills[id_],closes[id_]
        signed=(f["fill"]-f["quote"])*(1 if f["side"]=="buy" else -1)/Decimal(".0001")
        if abs(signed-f["entrySlippagePips"])>Decimal(".02"):issue(f"position {id_}: recorded slippage does not match quote/fill")
        if abs(c["entry"]-f["fill"])>Decimal(".000002"):issue(f"position {id_}: close entry does not match measured fill")
        price_pips=(c["exit"]-c["entry"])*(1 if f["side"]=="buy" else -1)/Decimal(".0001")
        if abs(price_pips-c["pips"])>Decimal(".12"):issue(f"position {id_}: pips inconsistent with recorded prices")
        if abs(c["grossUSD"]+c["commissionUSD"]+c["swapUSD"]-c["netUSD"])>Decimal(".001"):issue(f"position {id_}: gross + signed commission + swap != net; inspect broker convention")
        if f["entrySlippagePips"]>Decimal("1.11"):issue(f"position {id_}: adverse fill beyond diagnostic range")
        if f["estimatedRiskUSD"]>Decimal("1.501"):issue(f"position {id_}: estimated risk beyond diagnostic cap")
        if f["spread"]>Decimal("1.501"):issue(f"position {id_}: spread beyond diagnostic cap")
    values=list(closes.values());net=sum((x["netUSD"] for x in values),Decimal(0));comm=sum((x["commissionUSD"] for x in values),Decimal(0));swap=sum((x["swapUSD"] for x in values),Decimal(0))
    wins=sum(x["netUSD"]>0 for x in values);gross_w=sum((max(x["netUSD"],0) for x in values),Decimal(0));gross_l=-sum((min(x["netUSD"],0) for x in values),Decimal(0))
    if not fills:issue("no measured fill records")
    if not reports:issue("no valid cumulative broker-ledger report")
    else:
        latest=reports[max(reports)]
        # Equity and floor can change with a floating position; compare only cumulative closed metrics.
        signatures={(x["wins"],x["netUSD"],x["commissionUSD"],x["swapUSD"]) for x in latest}
        if len(signatures)!=1:issue("conflicting cumulative close totals")
        r=latest[-1]
        if r["closed"]!=len(values) or r["wins"]!=wins:issue("cumulative broker close/win counts do not reconcile")
        if abs(r["netUSD"]-net)>Decimal(".02") or abs(r["commissionUSD"]-comm)>Decimal(".01") or abs(r["swapUSD"]-swap)>Decimal(".01"):issue("cumulative broker net/fee/swap totals do not reconcile")
    if len(matched)<100:warnings.append("fewer than 100 matched fills; diagnostic sample only")
    warnings.extend(["Exported text authenticity, account continuity, complete date coverage, actual protection tests and equity drawdown are not independently established.",
        "Request response elapsed includes API overhead; it is not pure network or exchange latency.",
        "Rejection lines can repeat across exports; count is not deduplicated.",
        "No readiness evidence is automatically written and live authorization is always false."])
    return {"status":"RECONCILED_FOR_MANUAL_REVIEW" if not issues else "BLOCKED_INCOMPLETE_OR_INCONSISTENT",
        "measured_fill_records":len(fills),"closed_records":len(closes),"matched":len(matched),"missing_fill_ids":missing_fill,"missing_close_ids":missing_close,"wins":wins,
        "win_pct":round(100*wins/len(values),2) if values else None,"net_usd":float(net),"signed_commission_usd":float(comm),"swap_usd":float(swap),
        "net_profit_factor":round(float(gross_w/gross_l),6) if gross_l else None,
        "entry_slippage_p50_pips":percentile([x["entrySlippagePips"] for x in fills.values()],.5),
        "entry_slippage_p95_pips":percentile([x["entrySlippagePips"] for x in fills.values()],.95),
        "request_response_p50_ms":percentile([x["roundTripRequestMs"] for x in fills.values()],.5),
        "request_response_p95_ms":percentile([x["roundTripRequestMs"] for x in fills.values()],.95),
        "reject_log_lines":reject_lines,"issues":issues,"limitations":warnings,"live_authorized":False}
def audit_paths(paths):
    sources=[];texts=[]
    for i,p in enumerate(paths,1):
        if p.stat().st_size>MAX_BYTES:raise ValueError("file exceeds audit limit")
        raw=p.read_bytes()
        enc="utf-16" if raw.startswith((b"\xff\xfe",b"\xfe\xff")) else "utf-8-sig"
        texts.append((f"journal_{i}",raw.decode(enc,errors="strict")))
        sources.append({"input":f"journal_{i}","sha256":hashlib.sha256(raw).hexdigest(),"bytes":len(raw)})
    r=audit_texts(texts);r["sources"]=sources;return r
FILL="PROBE_FILL id=1 side=Buy units=1000 quote=1.100000 fill=1.100020 spread=0.200 entrySlippagePips=0.200 roundTripRequestMs=235.0 estimatedRiskUSD=1.050 estimatedMarginUSD=5.500 actualMarginUSD=5.500"
CLOSE="PROBE_CLOSE id=1 reason=TakeProfit entry=1.100020 exit=1.100920 pips=9.000 grossUSD=0.9000 commissionUSD=-0.0600 swapUSD=0.0000 netUSD=0.8400"
REPORT="PROBE_REPORT closed=1 wins=1 netUSD=0.84 commissionUSD=-0.0600 swapUSD=0.0000 PF=Infinity virtualEquity=100.84 floor=95.80 instanceObservedDD=0.00% attemptsThisInstance=1 rejectsThisInstance=0 valid=True"
def run_fixture(*lines):return audit_texts([("fixture","\n".join(lines))])
class Tests(unittest.TestCase):
    def test_valid(self):
        r=run_fixture(FILL,CLOSE,REPORT);self.assertEqual(r["status"],"RECONCILED_FOR_MANUAL_REVIEW");self.assertEqual(r["matched"],1);self.assertAlmostEqual(r["net_usd"],.84);self.assertFalse(r["live_authorized"])
    def test_dedup(self):self.assertEqual(run_fixture(FILL,FILL,CLOSE,CLOSE,REPORT,REPORT)["matched"],1)
    def test_missing(self):self.assertTrue(run_fixture(FILL,REPORT)["issues"])
    def test_conflict(self):self.assertIn("conflicting FILL",str(run_fixture(FILL,FILL.replace("235.0","240.0"),CLOSE,REPORT)["issues"]))
    def test_cost(self):self.assertIn("signed commission",str(run_fixture(FILL,CLOSE.replace("0.8400","0.9400"),REPORT)["issues"]))
    def test_slip(self):self.assertIn("slippage does not match",str(run_fixture(FILL.replace("entrySlippagePips=0.200","entrySlippagePips=0.900"),CLOSE,REPORT)["issues"]))
    def test_range(self):self.assertIn("beyond diagnostic range",str(run_fixture(FILL.replace("entrySlippagePips=0.200","entrySlippagePips=1.500"),CLOSE,REPORT)["issues"]))
    def test_report(self):self.assertIn("counts do not reconcile",str(run_fixture(FILL,CLOSE,REPORT.replace("closed=1","closed=2"))["issues"]))
    def test_invalid_locale(self):self.assertTrue(run_fixture(FILL.replace("quote=1.100000","quote=1,100000"),CLOSE,REPORT)["issues"])
    def test_late_ledger(self):
        self.assertTrue(run_fixture(FILL,"PROBE_CLOSE id=1 reason=StopLoss ledger not yet visible; inspect History.",REPORT)["issues"])
        self.assertFalse(run_fixture(FILL,"PROBE_CLOSE id=1 reason=TakeProfit ledger not yet visible; inspect History.",CLOSE,REPORT)["issues"])
    def test_sell(self):
        f=FILL.replace("side=Buy","side=Sell").replace("fill=1.100020","fill=1.099980")
        c=CLOSE.replace("entry=1.100020 exit=1.100920","entry=1.099980 exit=1.099080")
        self.assertFalse(run_fixture(f,c,REPORT)["issues"])
    def test_path(self):
        with TemporaryDirectory() as d:
            p=Path(d)/"fixture.log";p.write_text("\n".join([FILL,CLOSE,REPORT]),encoding="utf-16");r=audit_paths([p]);self.assertEqual(r["matched"],1);self.assertEqual(len(r["sources"][0]["sha256"]),64)
def main():
    p=argparse.ArgumentParser();p.add_argument("journal",type=Path,nargs="*");p.add_argument("--output",type=Path);p.add_argument("--selftest",action="store_true");a=p.parse_args()
    if a.selftest:
        r=unittest.TextTestRunner(verbosity=2).run(unittest.defaultTestLoader.loadTestsFromTestCase(Tests));return 0 if r.wasSuccessful() else 1
    if not a.journal:p.error("provide actual exported probe Journal logs")
    r=audit_paths(a.journal);out=json.dumps(r,indent=2)
    if a.output:a.output.write_text(out+"\n")
    print(out);return 0 if r["status"]=="RECONCILED_FOR_MANUAL_REVIEW" else 2
if __name__=="__main__":sys.exit(main())
