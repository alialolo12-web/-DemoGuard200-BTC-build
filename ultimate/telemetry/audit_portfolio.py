#!/usr/bin/env python3
"""Offline audit of PortfolioPilot DEMO exports; never connects, trades or certifies evidence."""
import argparse, datetime as dt, hashlib, json, re, sys, unittest
from collections import defaultdict
from decimal import Decimal, InvalidOperation
from pathlib import Path
from audit_journal import fields, num, whole, percentile, MAX_BYTES

D=Decimal
ZERO=D(0)
DAY=dt.timedelta(days=1)
SYMBOLS={"EURUSD","GBPUSD","AUDUSD"}
KINDS=r"\b(PORTFOLIO_FILL|PORTFOLIO_CLOSE|PORTFOLIO_REPORT|CAPITAL_REPORT)\b\s+(.*)$"
FILL=("units","ref","fill","spread","estimatedRiskUSD","actualMarginUSD","elapsedMs","slippagePips","stopPips","budgetUSD","marginRoomUSD")
CLOSE=("units","entry","exit","netUSD","commissionUSD","swapUSD","grossUSD","pips")
REPORT=("weekNet","dayNet","virtualBalance","virtualEquity","closedFloor","instanceObservedDD","totalNetUSD","commissionUSD","swapUSD")
CAPITAL=("remainingVirtual","tradingNet","totalWithdrawn","adjustedPeak","profitOnlyAvailable")
def total(rows,k):
    return sum((r[k] for r in rows),ZERO)
def stamp(f):
    return dt.datetime.strptime(f.get("utc",""),"%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=dt.timezone.utc)
def flag(f,k):
    v=f.get(k,"").lower()
    if v not in ("true","false"):raise ValueError("invalid boolean "+k)
    return v=="true"
def near(a,b,tol):
    return abs(a-b)<=D(tol)
def parse(kind,body):
    f=fields(body)
    t=stamp(f)
    if kind=="PORTFOLIO_REPORT":
        v={k:num(f,k) for k in REPORT}
        v.update({k:whole(f,k) for k in ("weekClosed","weekWins","total","instanceFills","instanceRejects","open")})
        v.update(t=t,week=dt.date.fromisoformat(f.get("week","")),valid=flag(f,"valid"),hard=flag(f,"hard"))
        if v["week"]!=t.date()-dt.timedelta(days=t.weekday()) or v["weekWins"]>v["weekClosed"] or v["weekClosed"]>v["total"] or v["open"]>3 or v["instanceObservedDD"]<0:raise ValueError("invalid portfolio report")
        return v
    if kind=="CAPITAL_REPORT":
        v={k:num(f,k) for k in CAPITAL}
        v.update(t=t,withdrawalCount=whole(f,"withdrawalCount"),reviewRequired=flag(f,"reviewRequired"),reviewKey=f.get("reviewKey",""))
        if v["totalWithdrawn"]<0 or (v["withdrawalCount"]==0)!=(v["totalWithdrawn"]==0):raise ValueError("invalid withdrawal totals")
        if v["withdrawalCount"]==0:
            if v["reviewKey"]!="NONE":raise ValueError("unexpected withdrawal key")
        elif not re.fullmatch(r"[0-9a-fA-F]{64}",v["reviewKey"]):raise ValueError("invalid withdrawal key")
        return v
    v={k:num(f,k) for k in (FILL if kind=="PORTFOLIO_FILL" else CLOSE)}
    v.update(t=t,id=whole(f,"id"),symbol=f.get("symbol",""))
    if not v["id"] or v["symbol"] not in SYMBOLS or not 0<v["units"]<=20000:raise ValueError("invalid id, symbol or units")
    if kind=="PORTFOLIO_FILL":
        v["side"]=f.get("side","").lower()
        if v["side"] not in ("buy","sell") or min(v["ref"],v["fill"],v["estimatedRiskUSD"],v["actualMarginUSD"],v["stopPips"],v["budgetUSD"],v["marginRoomUSD"])<=0 or min(v["spread"],v["elapsedMs"])<0:raise ValueError("invalid fill")
    else:
        v["reason"]=f.get("reason","")
        if not v["reason"] or min(v["entry"],v["exit"])<=0:raise ValueError("invalid close")
    return v

def audit_texts(texts,start,end):
    # Require full calendar weeks. No favorable window selection from log contents.
    if start.weekday()!=0 or end.weekday()!=0 or start>=end or (end-start).days>3660:raise ValueError("start and exclusive end must be Mondays; maximum ten years")
    fills={};closes={};reports=defaultdict(list);caps=defaultdict(list);late=set();issues=[];warnings=[]
    def bad(msg):
        if msg not in issues:issues.append(msg)
    def add(store,row,kind):
        k=row["id"]
        if k in store and store[k]!=row:bad("conflicting "+kind+" for "+str(k))
        else:store[k]=row
    for label,txt in texts:
        for no,line in enumerate(txt.splitlines(),1):
            if any(x in line for x in ("PORTFOLIO FILL/PROTECTION MISMATCH","PORTFOLIO POST_FILL RISK/MARGIN MISMATCH","PORTFOLIO ORDER EXCEPTION","EXIT_EXCEPTION","PORTFOLIO HARD STOP")):
                bad("runtime protection/stop event present; review privately")
            m=re.search(KINDS,line)
            if not m:continue
            k,b=m.groups()
            try:
                if k=="PORTFOLIO_CLOSE" and "ledger not yet visible" in b:
                    late.add(whole(fields(b),"id"));continue
                v=parse(k,b)
                if k=="PORTFOLIO_FILL":add(fills,v,"fill")
                elif k=="PORTFOLIO_CLOSE":add(closes,v,"close")
                else:
                    target=caps if k=="CAPITAL_REPORT" else reports
                    if v not in target[v["t"]]:target[v["t"]].append(v)
            except (ValueError,InvalidOperation,OverflowError) as ex:bad(f"{label}:{no}: {ex}")
    if not fills:bad("no measured portfolio fills")
    if set(fills)!=set(closes):bad("unmatched fill or close records")
    if late-set(closes):bad("unresolved ledger-not-visible records")
    for k in sorted(set(fills)&set(closes)):
        f,c=fills[k],closes[k];side=1 if f["side"]=="buy" else -1
        if f["symbol"]!=c["symbol"] or f["units"]!=c["units"] or f["t"]>c["t"] or not near(f["fill"],c["entry"],".000002"):bad(f"{k}: fill/close identity, time or price mismatch")
        if not near(side*(f["fill"]-f["ref"])*10000,f["slippagePips"],".021"):bad(f"{k}: slippage mismatch")
        if not near(side*(c["exit"]-c["entry"])*10000,c["pips"],".12"):bad(f"{k}: close pips mismatch")
        if not near(c["grossUSD"]+c["commissionUSD"]+c["swapUSD"],c["netUSD"],".001"):bad(f"{k}: net/fee/swap mismatch")
        if f["slippagePips"]>D("1.11") or f["spread"]>min(D("1.501"),D(".2")*f["stopPips"]+D(".002")):bad(f"{k}: adverse execution beyond diagnostic range")
        if f["estimatedRiskUSD"]>f["budgetUSD"]+D(".002") or f["actualMarginUSD"]>f["marginRoomUSD"]+D(".021"):bad(f"{k}: fill exceeds recorded risk or margin room")
    # Reconstruct daily and weekly entry caps from measured entry timestamps.
    daily=defaultdict(int);weekly=defaultdict(int)
    for f in fills.values():
        date=f["t"].date();daily[date]+=1;weekly[date-dt.timedelta(days=date.weekday())]+=1
    if any(v>20 for v in daily.values()) or any(v>100 for v in weekly.values()):bad("diagnostic entry count cap exceeded")
    rows=list(closes.values());net=total(rows,"netUSD");comm=total(rows,"commissionUSD");swap=total(rows,"swapUSD")
    terminal=None;cash=None
    if not reports or not caps:bad("missing portfolio or capital report")
    else:
        last=max(reports)
        if max(caps)!=last or last not in caps:bad("terminal portfolio/capital timestamps differ")
        else:
            terminal=reports[last][-1];cash=caps[last][-1]
            # Multiple exports may repeat reports. Conflicting cumulative fields cannot be resolved by file order.
            keys=("total","totalNetUSD","commissionUSD","swapUSD","virtualBalance","open","valid","hard")
            if len({tuple(r[k] for k in keys) for r in reports[last]})!=1:bad("conflicting terminal portfolio totals")
            keys=("tradingNet","totalWithdrawn","remainingVirtual","withdrawalCount","reviewKey","reviewRequired")
            if len({tuple(r[k] for k in keys) for r in caps[last]})!=1:bad("conflicting terminal capital totals")
            if any(r["t"]>last for r in list(fills.values())+rows):bad("terminal report precedes trade records")
            if terminal["open"] or not terminal["valid"] or terminal["hard"] or cash["reviewRequired"]:bad("terminal account not flat, valid and reviewed")
            if not near(terminal["virtualBalance"],terminal["virtualEquity"],".021"):bad("terminal equity not reconciled")
            if terminal["total"]!=len(rows) or not near(terminal["totalNetUSD"],net,".02") or not near(terminal["commissionUSD"],comm,".02") or not near(terminal["swapUSD"],swap,".02"):bad("terminal close/fee totals do not reconcile")
            if not near(cash["tradingNet"],net,".02") or not near(cash["remainingVirtual"],terminal["virtualBalance"],".02") or not near(cash["remainingVirtual"]+cash["totalWithdrawn"],D(100)+net,".02"):bad("capital/cash-flow identity does not reconcile")
        prev=None
        for t,values in sorted(caps.items()):
            for c in values:
                if not near(c["remainingVirtual"]+c["totalWithdrawn"],D(100)+c["tradingNet"],".02"):bad("capital report cash-flow identity inconsistent")
            sig={(r["withdrawalCount"],r["totalWithdrawn"],r["reviewKey"]) for r in values}
            if len(sig)!=1:bad("ambiguous cash history at same timestamp");continue
            count,withdrawn,key=next(iter(sig))
            if prev:
                pc,pw,pk=prev
                if count<pc or withdrawn<pw or ((count==pc)!=(withdrawn==pw)) or ((count==pc)!=(key==pk)):bad("cash history changed inconsistently")
            prev=(count,withdrawn,key)
    # Daily reports demonstrate sampled log presence only, not continuous runtime.
    report_days={t.date() for t,vs in reports.items() if any(v["valid"] for v in vs)}
    gaps=[];weeks=[];d=start
    while d<end:
        stop=d+dt.timedelta(days=7);part=[r for r in rows if d<=r["t"].date()<stop]
        for i in range(5):
            date=d+dt.timedelta(days=i)
            if date not in report_days:gaps.append(date.isoformat())
        weeks.append({"monday":d.isoformat(),"closed_trades":len(part),"net_usd":float(total(part,"netUSD"))})
        d=stop
    # Boundary needs actual samples on/after the exclusive end; avoids calling a partial week complete.
    if not reports or max(reports).date()<end:bad("missing report at or after exclusive period end")
    if gaps:bad("missing valid weekday report samples in requested weeks (holidays require manual review)")
    sample=[r for r in rows if start<=r["t"].date()<end]
    pair_counts={}
    for symbol in sorted(SYMBOLS):
        fids={k for k,r in fills.items() if r["symbol"]==symbol}
        cids={k for k,r in closes.items() if r["symbol"]==symbol}
        matched=fids&cids
        period=[k for k in matched if start<=closes[k]["t"].date()<end]
        pair_counts[symbol]={"measured_fills":len(fids),"closed":len(cids),"matched":len(matched),
            "period_matched":len(period),"period_net_usd":float(total([closes[k] for k in period],"netUSD"))}
    all_three=not issues and all(v["period_matched"]>0 for v in pair_counts.values())
    if not all_three:warnings.append("Complete matched trade records for all three pairs in the requested period are not established; do not force trades.")
    w=sum(v["net_usd"]>0 for v in weeks)
    positive=total([r for r in sample if r["netUSD"]>0],"netUSD")
    negative=-total([r for r in sample if r["netUSD"]<0],"netUSD")
    warnings.extend(["Local exported logs are not authenticated; independently reconcile broker statement and account identity.",
        "Weekday report presence does not establish continuous observation; weekends/holidays and gaps require review.",
        "Cash-flow identities do not authenticate broker withdrawal settlement, bank receipt or pending requests.",
        "No verified continuous equity drawdown, protective-order test, independent holdout or readiness approval.",
        "All reported trading P/L excludes cash movements; no real account or orders are enabled."])
    return {"status":"RECONCILED_FOR_MANUAL_REVIEW" if not issues else "BLOCKED_INCOMPLETE_OR_INCONSISTENT",
        "period_start_utc":start.isoformat(),"period_end_exclusive_utc":end.isoformat(),"matched_lifetime":len(set(fills)&set(closes)),
        "lifetime_net_usd":float(net),"lifetime_signed_commission_usd":float(comm),"lifetime_swap_usd":float(swap),
        "withdrawn_usd_reported":float(cash["totalWithdrawn"]) if cash else None,
        "remaining_virtual_usd_reported":float(cash["remainingVirtual"]) if cash else None,
        "period_closed_trades":len(sample),"period_net_usd":float(total(sample,"netUSD")),
        "pair_execution_counts":pair_counts,"all_three_pairs_have_reconciled_period_records":all_three,
        "broker_execution_independently_verified":False,
        "period_profit_factor":round(float(positive/negative),6) if negative else None,
        "complete_calendar_weeks":len(weeks),"profitable_weeks":w,"profitable_week_pct":round(100*w/len(weeks),2),
        "weeks":weeks,"missing_weekday_report_dates":gaps,
        "slippage_p95_pips":percentile([r["slippagePips"] for r in fills.values()],.95),
        "response_p95_ms":percentile([r["elapsedMs"] for r in fills.values()],.95),
        "issues":issues,"limitations":warnings,"live_authorized":False}

def audit_paths(paths,start,end):
    texts=[];sources=[]
    for i,p in enumerate(paths,1):
        if p.stat().st_size>MAX_BYTES:raise ValueError("file exceeds audit limit")
        raw=p.read_bytes()
        if len(raw)>MAX_BYTES:raise ValueError("file exceeds audit limit")
        label=f"journal_{i}"
        enc="utf-16" if raw.startswith((b"\xff\xfe",b"\xfe\xff")) else "utf-8-sig"
        texts.append((label,raw.decode(enc,errors="strict")))
        sources.append({"input":label,"sha256":hashlib.sha256(raw).hexdigest(),"bytes":len(raw)})
    r=audit_texts(texts,start,end);r["sources"]=sources;return r

# Synthetic logs are test fixtures only; never copy them into evidence.
START=dt.date(2026,11,23);END=START+dt.timedelta(days=7)
F="PORTFOLIO_FILL id=1 symbol=EURUSD side=Buy units=1000 ref=1.100000 fill=1.100020 spread=0.200 estimatedRiskUSD=1.200 actualMarginUSD=5.500 elapsedMs=235.0 utc=2026-11-23T10:00:00Z slippagePips=0.200 stopPips=10.000 budgetUSD=2.000 marginRoomUSD=60.000"
C="PORTFOLIO_CLOSE id=1 symbol=EURUSD reason=TakeProfit units=1000 entry=1.100020 exit=1.100920 netUSD=0.8400 commissionUSD=-0.0600 swapUSD=0.0000 utc=2026-11-23T11:00:00Z grossUSD=0.9000 pips=9.000"
def report(date,withdrawn=0):
    t=date.isoformat()+"T12:00:00Z";mon=date-dt.timedelta(days=date.weekday())
    n=1 if date<END else 0;v=D("100.84")-D(str(withdrawn))
    return f"CAPITAL_REPORT utc={t} remainingVirtual={v} tradingNet=0.8400 totalWithdrawn={withdrawn} adjustedPeak={v} profitOnlyAvailable=0 withdrawalCount={int(bool(withdrawn))} reviewRequired=False reviewKey={'A'*64 if withdrawn else 'NONE'}\nPORTFOLIO_REPORT utc={t} week={mon} weekClosed={n} weekWins={n} weekNet={'.84' if n else '0'} dayNet=0 total=1 virtualBalance={v} virtualEquity={v} closedFloor=75 instanceObservedDD=0 valid=True hard=False totalNetUSD=.84 commissionUSD=-.06 swapUSD=0 instanceFills=1 instanceRejects=0 open=0"
LOG="\n".join([F,C]+[report(START+dt.timedelta(days=i)) for i in range(5)]+[report(END,.5)])
def fixture(s=LOG,end=END):
    return audit_texts([("synthetic",s)],START,end)
class Tests(unittest.TestCase):
    def test_good(self):
        r=fixture();self.assertEqual(r["issues"],[]);self.assertEqual(r["withdrawn_usd_reported"],.5);self.assertEqual(r["remaining_virtual_usd_reported"],100.34);self.assertEqual(r["period_net_usd"],.84);self.assertEqual(r["profitable_week_pct"],100);self.assertFalse(r["live_authorized"])
    def test_pair_counts(self):
        r=fixture()
        self.assertEqual(r["pair_execution_counts"]["EURUSD"]["period_matched"],1)
        self.assertEqual(r["pair_execution_counts"]["GBPUSD"]["period_matched"],0)
        self.assertFalse(r["all_three_pairs_have_reconciled_period_records"])
        self.assertFalse(r["broker_execution_independently_verified"])
    def test_all_pairs(self):
        # Three synthetic independent pairs; report lifetime totals must reconcile.
        logs=[F,C]
        for id_,symbol in ((2,"GBPUSD"),(3,"AUDUSD")):
            logs.extend([F.replace("id=1","id="+str(id_)).replace("EURUSD",symbol),
                         C.replace("id=1","id="+str(id_)).replace("EURUSD",symbol)])
        for i in (0,1,2,3,4,7):
            day=START+dt.timedelta(days=i)
            r=report(day,0).replace("100.84","102.52").replace("tradingNet=0.8400","tradingNet=2.5200").replace("totalNetUSD=.84","totalNetUSD=2.52").replace("commissionUSD=-.06","commissionUSD=-.18").replace("total=1","total=3").replace("instanceFills=1","instanceFills=3").replace("weekClosed=1","weekClosed=3").replace("weekWins=1","weekWins=3").replace("weekNet=.84","weekNet=2.52")
            logs.append(r)
        result=fixture("\n".join(logs))
        self.assertEqual(result["issues"],[])
        self.assertTrue(result["all_three_pairs_have_reconciled_period_records"])
        self.assertFalse(result["broker_execution_independently_verified"])
        self.assertFalse(result["live_authorized"])
    def test_duplicate(self):self.assertEqual(fixture(LOG+"\n"+LOG)["issues"],[])
    def test_conflict(self):self.assertIn("conflicting fill",str(fixture(LOG+"\n"+F.replace("235.0","236.0"))["issues"]))
    def test_missing_fill(self):self.assertIn("unmatched",str(fixture(LOG.replace(F,""))["issues"]))
    def test_missing_close(self):self.assertIn("unmatched",str(fixture(LOG.replace(C,""))["issues"]))
    def test_wrong_symbol(self):self.assertIn("identity",str(fixture(LOG.replace(C,C.replace("EURUSD","GBPUSD")))["issues"]))
    def test_slip(self):self.assertIn("slippage mismatch",str(fixture(LOG.replace("slippagePips=0.200","slippagePips=0.800"))["issues"]))
    def test_budget(self):self.assertIn("risk or margin",str(fixture(LOG.replace("budgetUSD=2.000","budgetUSD=1.000"))["issues"]))
    def test_cost(self):self.assertIn("net/fee/swap",str(fixture(LOG.replace("grossUSD=0.9000","grossUSD=0.9500"))["issues"]))
    def test_cash(self):self.assertIn("cash-flow identity",str(fixture(LOG.replace("totalWithdrawn=0.5","totalWithdrawn=0.6"))["issues"]))
    def test_missing_day(self):self.assertIn("missing valid weekday",str(fixture(LOG.replace(report(START+DAY),""))["issues"]))
    def test_no_terminal(self):self.assertIn("exclusive period end",str(fixture(LOG.replace(report(END,.5),""))["issues"]))
    def test_nonflat(self):self.assertIn("terminal account",str(fixture(LOG.replace("open=0","open=1"))["issues"]))
    def test_review(self):self.assertIn("terminal account",str(fixture(LOG.replace("reviewRequired=False","reviewRequired=True"))["issues"]))
    def test_hard(self):self.assertIn("runtime protection",str(fixture(LOG+"\nPORTFOLIO HARD STOP")["issues"]))
    def test_locale(self):self.assertTrue(fixture(LOG.replace("ref=1.100000","ref=1,100000"))["issues"])
    def test_invalid_window(self):
        with self.assertRaises(ValueError):fixture(end=END+DAY)
    def test_flat_week(self):
        end=END+dt.timedelta(days=7)
        r=fixture(LOG+"\n"+"\n".join(report(END+dt.timedelta(days=i),.5) for i in range(1,5))+"\n"+report(end,.5),end)
        self.assertEqual(r["issues"],[]);self.assertEqual(r["profitable_week_pct"],50);self.assertEqual(r["weeks"][1]["net_usd"],0)

def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("journal",nargs="*",type=Path);p.add_argument("--start",type=dt.date.fromisoformat);p.add_argument("--end",type=dt.date.fromisoformat);p.add_argument("--output",type=Path);p.add_argument("--selftest",action="store_true");a=p.parse_args()
    if a.selftest:return 0 if unittest.TextTestRunner(verbosity=2).run(unittest.defaultTestLoader.loadTestsFromTestCase(Tests)).wasSuccessful() else 1
    if not a.journal or not a.start or not a.end:p.error("provide private Journal files and explicit UTC Monday start/exclusive end")
    r=audit_paths(a.journal,a.start,a.end);out=json.dumps(r,indent=2,allow_nan=False)
    if a.output:
        if any(a.output.resolve()==x.resolve() for x in a.journal):p.error("output must not overwrite an input Journal")
        a.output.write_text(out+"\n",encoding="utf-8")
    print(out);return 0 if not r["issues"] else 2
if __name__=="__main__":sys.exit(main())
