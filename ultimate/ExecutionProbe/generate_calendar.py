#!/usr/bin/env python3
"""Render a reviewed short-lived calendar; not a live feed or completeness certification."""
import argparse,datetime as dt,json,re
from pathlib import Path
ROOT=Path(__file__).resolve().parent
BASE={"eurostat":"ec.europa.eu","ecb":"www.ecb.europa.eu","bls":"www.bls.gov","fed":"www.federalreserve.gov","census":"www.census.gov","bea":"www.bea.gov"}
PORTFOLIO={**BASE,"ons":"www.ons.gov.uk","boe":"www.bankofengland.co.uk","abs":"www.abs.gov.au","rba":"www.rba.gov.au"}
def parse(s):
    if not isinstance(s,str) or not re.fullmatch(r"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z",s):raise ValueError("UTC format required")
    return dt.datetime.strptime(s,"%Y-%m-%dT%H:%M:%SZ")
def render(m):
    from urllib.parse import urlparse
    schema=m.get("schema")
    if type(schema) is not int or schema not in (1,2):raise ValueError("schema")
    ALLOWED=PORTFOLIO if schema==2 else BASE
    reviewed,start,end=[parse(m[k]) for k in ("reviewed","validFrom","validUntil")]
    if not reviewed<=start<end or (end-reviewed)>dt.timedelta(days=7):raise ValueError("calendar freshness")
    if set(m["sources"])!=set(ALLOWED):raise ValueError("source coverage")
    for k,v in m["sources"].items():
        u=urlparse(v)
        if u.scheme!="https" or u.hostname!=ALLOWED[k] or u.username or u.password:raise ValueError("source URL")
    if not 1<=len(m["windows"])<=200:raise ValueError("empty or oversized calendar")
    rows=[]
    for w in sorted(m["windows"],key=lambda w:w["start"]):
        a,b=parse(w["start"]),parse(w["end"])
        if not start<=a<b<=end:raise ValueError("window outside coverage")
        if not w["sources"] or any(k not in ALLOWED for k in w["sources"]):raise ValueError("missing source")
        reason=w["reason"]
        if not isinstance(reason,str) or not 1<=len(reason)<=200 or not reason.isascii() or any(ord(c)<32 for c in reason):raise ValueError("reason")
        rows.append('            new NewsWindow(CalendarGate.Utc('+json.dumps(w["start"])+'),CalendarGate.Utc('+json.dumps(w["end"])+'),'+json.dumps(reason)+'),')
    return '\n'.join(["// Generated from reviewed_calendar.json. Do not edit by hand.","namespace cAlgo.Robots","{","    public static class CompiledCalendar","    {",'        public const bool PortfolioSourcesReviewed='+("true" if schema==2 else "false")+' ;','        public static System.DateTime PortfolioReviewFrom=>CalendarGate.Utc('+json.dumps(m["validFrom"])+');','        public static System.DateTime PortfolioReviewUntil=>CalendarGate.Utc('+json.dumps(m["validUntil"])+');','        public static CalendarGate Create()=>new CalendarGate(CalendarGate.Utc('+json.dumps(m["reviewed"])+'),CalendarGate.Utc('+json.dumps(m["validFrom"])+'),CalendarGate.Utc('+json.dumps(m["validUntil"])+'),new NewsWindow[] {',*rows,"        });","    }","}",""])
if __name__=="__main__":
    p=argparse.ArgumentParser();p.add_argument("--check",action="store_true");a=p.parse_args()
    m=json.loads((ROOT/"reviewed_calendar.json").read_text())
    text=render(m);target=ROOT/"CompiledCalendar.cs"
    if a.check:
        if not target.exists() or target.read_text()!=text:raise SystemExit("calendar source mismatch")
        print("Reviewed calendar schema and generated C# agree. NOT a completeness or freshness-at-runtime assertion.")
    else:target.write_text(text)
