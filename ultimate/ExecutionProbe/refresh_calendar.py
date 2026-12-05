#!/usr/bin/env python3
"""Retrieve public official ICS releases; augment (never replace) a manually reviewed calendar.
No order access. No automatic approval of a calendar, no runtime cloud feed."""
import argparse, datetime as dt, hashlib, json, re, sys, unittest
from urllib.error import HTTPError, URLError
from pathlib import Path
from urllib.request import Request,urlopen,HTTPRedirectHandler,build_opener
from urllib.parse import urlparse
from zoneinfo import ZoneInfo
from generate_calendar import render, parse
UTC=dt.timezone.utc
URLS={
    "bls":"https://www.bls.gov/schedule/news_release/bls.ics",
    "bea":"https://www.bea.gov/news/schedule/ics/online-calendar-subscription.ics",
}
MAX_BYTES=4_000_000
ZONE={"America/New_York":"America/New_York","US/Eastern":"America/New_York",
      "Eastern Standard Time":"America/New_York","America/Washington":"America/New_York",
      "UTC":"UTC","Etc/UTC":"UTC"}
class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self,*a,**kw):raise ValueError("redirect refused: official feed URL changed")
def download(key):
    url=URLS[key]
    req=Request(url,headers={"User-Agent":"UltimateCalendarResearch/1.0 (public release calendar; diagnostic)","Accept":"text/calendar,text/plain,*/*"})
    with build_opener(NoRedirect()).open(req,timeout=30) as r:
        if r.status!=200 or r.geturl()!=url:raise ValueError("unexpected response")
        data=r.read(MAX_BYTES+1)
    if not 1<=len(data)<=MAX_BYTES:raise ValueError("feed size")
    return data
def time_value(value,params,default_zone="America/New_York"):
    if re.fullmatch(r"\d{8}",value):
        if params.get("VALUE","DATE")!="DATE":raise ValueError("invalid DATE")
        z=ZoneInfo(default_zone)
        d=dt.datetime.strptime(value,"%Y%m%d")
        return (d.replace(tzinfo=z).astimezone(UTC),(d+dt.timedelta(days=1)).replace(tzinfo=z).astimezone(UTC))
    if value.endswith("Z"):
        if "TZID" in params:raise ValueError("UTC has conflicting TZID")
        return (dt.datetime.strptime(value,"%Y%m%dT%H%M%SZ").replace(tzinfo=UTC),None)
    zone=params.get("TZID")
    if zone not in ZONE:raise ValueError("unknown or floating event timezone")
    naive=dt.datetime.strptime(value,"%Y%m%dT%H%M%S");z=ZoneInfo(ZONE[zone])
    a,b=naive.replace(tzinfo=z,fold=0),naive.replace(tzinfo=z,fold=1)
    if a.utcoffset()!=b.utcoffset() or a.astimezone(UTC).astimezone(z).replace(tzinfo=None)!=naive:
        raise ValueError("ambiguous/nonexistent event time")
    return a.astimezone(UTC),None
def events(data):
    if not 1<=len(data)<=MAX_BYTES:raise ValueError("feed size")
    text=data.decode("utf-8-sig",errors="strict")
    lines=[]
    for line in text.splitlines():
        if line.startswith((" ","\t")):
            if not lines:raise ValueError("invalid folded line")
            lines[-1]+=line[1:]
        elif line:lines.append(line)
    if not lines or lines[0]!="BEGIN:VCALENDAR" or lines[-1]!="END:VCALENDAR":raise ValueError("not a complete calendar")
    out=[];event=None;depth=0
    for line in lines:
        if line=="BEGIN:VEVENT":
            if event is not None:raise ValueError("nested event")
            event={};depth=0;continue
        if event is None:continue
        if line=="END:VEVENT":
            if depth:raise ValueError("unfinished component")
            if "DTSTART" not in event or "SUMMARY" not in event or "UID" not in event:raise ValueError("missing event field")
            if any(x in event for x in ("RRULE","RDATE","EXDATE","RECURRENCE-ID")):raise ValueError("recurring events need source review")
            params,value=event["DTSTART"];start,all_end=time_value(value,params)
            if all_end is not None and "DTEND" in event:
                p,v=event["DTEND"];explicit,_=time_value(v,p);all_end=max(all_end,explicit)
            title=event["SUMMARY"][1].replace("\\,",",").replace("\\;",";").replace("\\n"," ")
            if not title.strip():raise ValueError("empty summary")
            if all_end is not None and (all_end<=start or all_end-start>dt.timedelta(days=14)):raise ValueError("invalid all-day duration")
            # Keep even cancelled events as conservative windows; never remove baseline.
            out.append((start,all_end,title[:240],event["UID"][1]));event=None;continue
        if line.startswith("BEGIN:"):depth+=1;continue
        if line.startswith("END:"):
            depth-=1
            if depth<0:raise ValueError("component mismatch")
            continue
        if depth:continue
        if ":" not in line:raise ValueError("malformed event")
        left,value=line.split(":",1);parts=left.split(";");name=parts[0].upper()
        if name not in {"DTSTART","DTEND","SUMMARY","UID","RRULE","RDATE","EXDATE","RECURRENCE-ID"}:continue
        if name in event:raise ValueError("repeated event field")
        params={}
        for item in parts[1:]:
            k,sep,v=item.partition("=")
            if not sep or k.upper() in params:raise ValueError("bad parameter")
            params[k.upper()]=v.strip('"')
        event[name]=(params,value)
    if event is not None or len(out)<1:raise ValueError("incomplete/empty events")
    return out
def iso(t):return t.strftime("%Y-%m-%dT%H:%M:%SZ")
def compact(t):return t.strftime("%Y%m%d%H%M")
def parsed(s):return parse(s).replace(tzinfo=UTC)
def build(manifest,feeds):
    # Existing manifest validation checks six or ten named official domains, event windows and <=7-day review lifetime.
    render(manifest)
    review,start,end=map(parsed,(manifest["reviewed"],manifest["validFrom"],manifest["validUntil"]))
    if any(t.second or t.microsecond for t in (review,start,end)):raise ValueError("minute precision required")
    raw=[(parsed(w["start"]),parsed(w["end"])) for w in manifest["windows"]]
    details=[];stats={}
    for key in URLS:
        data=feeds[key];es=events(data)
        # A minimal horizon check only; it cannot prove the source includes every release.
        if len(es)<10 or min(x[0] for x in es)>start or max(x[0] for x in es)<end:
            raise ValueError(key+": insufficient feed horizon")
        matched=0
        for t,all_end,title,uid in es:
            a,b=(t,all_end) if all_end else (t-dt.timedelta(minutes=45),t+dt.timedelta(minutes=60))
            if a<end and b>start:
                a=max(a,start);b=min(b,end)
                # Round away from possible release to whole-minute precision.
                a=a.replace(second=0,microsecond=0)
                if b.second or b.microsecond:b=b.replace(second=0,microsecond=0)+dt.timedelta(minutes=1)
                a=max(a,start);b=min(b,end)
                if a<b:
                    raw.append((a,b));matched+=1
                    details.append({"source":key,"event_utc":iso(t),"title":title,"start":iso(a),"end":iso(b)})
        stats[key]={"sha256":hashlib.sha256(data).hexdigest(),"events":len(es),"matched":matched,"first":iso(min(x[0] for x in es)),"last":iso(max(x[0] for x in es))}
    merged=[]
    for a,b in sorted(raw):
        if a.second or b.second or a.microsecond or b.microsecond:raise ValueError("baseline minute precision")
        if merged and a<=merged[-1][1]:merged[-1]=(merged[-1][0],max(b,merged[-1][1]))
        else:merged.append((a,b))
    if not 1<=len(merged)<=200:raise ValueError("calendar window count")
    payload="|".join(["UTRCAL1",compact(review),compact(start),compact(end)]+[compact(a)+","+compact(b) for a,b in merged])
    if len(payload)>5500:raise ValueError("calendar payload too long")
    return payload,{"status":"CANDIDATE_REVIEW_REQUIRED","warning":"Only BLS and BEA are fetched; remaining official sources (including UK/Australia for schema 2) are manually reviewed baseline. No autonomous source or trading approval.","review_anchor":iso(review),"valid_from":iso(start),"valid_until":iso(end),"feeds":stats,"added_source_events":details,"merged_windows":[{"start":iso(a),"end":iso(b)} for a,b in merged],"payload_sha256":hashlib.sha256(payload.encode()).hexdigest()}
def fixture(events_):
    return ("BEGIN:VCALENDAR\r\nVERSION:2.0\r\n"+"".join("BEGIN:VEVENT\r\nUID:"+str(i)+"\r\nSUMMARY:"+name+"\r\n"+t+"\r\nEND:VEVENT\r\n" for i,(name,t) in enumerate(events_))+"END:VCALENDAR\r\n").encode()
class Tests(unittest.TestCase):
    def test_failed_refresh_removes_stale_payload_and_checks_both_sources(self):
        from unittest.mock import patch
        from tempfile import TemporaryDirectory
        from types import SimpleNamespace
        with TemporaryDirectory() as tmp:
            out=Path(tmp);(out/"candidate-payload.txt").write_text("stale")
            now=dt.datetime.now(UTC);review=now.replace(hour=0,minute=0,second=0,microsecond=0);end=review+dt.timedelta(days=6)
            m=json.loads((Path(__file__).parent/"reviewed_calendar.json").read_text())
            m.update(reviewed=iso(review),validFrom=iso(review),validUntil=iso(end))
            m["windows"]=[{"start":iso(review),"end":iso(review+dt.timedelta(hours=1)),"reason":"fixture","sources":["bls"]}]
            path=out/"fixture.json";emit_json(path,m)
            with patch(__name__+".download",side_effect=[HTTPError(URLS["bls"],403,"Forbidden",{},None),fixture([("event","DTSTART:20261210T133000Z")])]) as fn:
                self.assertEqual(generate_candidate(SimpleNamespace(output=out,manifest=path,bls_file=None,bea_file=None)),2)
                self.assertEqual(fn.call_count,2)
            self.assertFalse((out/"candidate-payload.txt").exists())
            r=json.loads((out/"feed-status.json").read_text());self.assertEqual(r["status"],"BLOCKED_NO_CANDIDATE")
            self.assertEqual(r["feeds"]["bls"]["status"],"blocked");self.assertEqual(r["feeds"]["bea"]["status"],"parsed")
    def test_timezones(self):
        self.assertEqual(iso(time_value("20260309T083000",{"TZID":"America/New_York"})[0]),"2026-03-09T12:30:00Z")
        self.assertEqual(iso(time_value("20261210T083000",{"TZID":"US/Eastern"})[0]),"2026-12-10T13:30:00Z")
        for v,p in (("20261101T013000",{"TZID":"America/New_York"}),("20260308T023000",{"TZID":"America/New_York"}),("20261210T083000",{})):
            with self.assertRaises(ValueError):time_value(v,p)
    def test_all_day(self):
        a,b=time_value("20260308",{"VALUE":"DATE"});self.assertEqual((b-a).total_seconds(),23*3600)
    def test_fold_and_utc(self):
        a=events(fixture([("Consumer Price\r\n Index","DTSTART;VALUE=DATE-TIME:20261210T133000Z")]))
        self.assertEqual(a[0][2],"Consumer PriceIndex");self.assertEqual(iso(a[0][0]),"2026-12-10T13:30:00Z")
    def test_reject(self):
        for data in (b"<html>denied</html>",fixture([("bad","DTSTART:20261210T083000")]),fixture([("bad","DTSTART:20261210T133000Z\r\nRRULE:FREQ=DAILY")])):
            with self.assertRaises(ValueError):events(data)
    def test_portfolio_source_scope(self):
        from copy import deepcopy
        m=json.loads((Path(__file__).parent/"reviewed_calendar.json").read_text())
        self.assertEqual(m["schema"],2)
        self.assertIn("PortfolioSourcesReviewed=true",render(m))
        for key in ("ons","boe","abs","rba"):
            x=deepcopy(m);del x["sources"][key]
            with self.assertRaises(ValueError):render(x)
        x=deepcopy(m);x["sources"]["rba"]="https://unverified.example/calendar"
        with self.assertRaises(ValueError):render(x)
        x=deepcopy(m);x["schema"]=1
        for key in ("ons","boe","abs","rba"):del x["sources"][key]
        x["windows"]=[w for w in x["windows"] if all(k in x["sources"] for k in w["sources"])]
        self.assertIn("PortfolioSourcesReviewed=false",render(x))
    def test_union(self):
        m=json.loads((Path(__file__).parent/"reviewed_calendar.json").read_text())
        es=[("test","DTSTART:202611%02dT130000Z"%i) for i in range(1,11)]+[("new","DTSTART:20261208T100000Z"),("later","DTSTART:20261215T130000Z")]
        data=fixture(es);payload,r=build(m,{k:data for k in URLS})
        self.assertIn("202612080915,202612081100",payload)
        self.assertIn("202612070000,202612080130",payload) # adjacent ABS window merges with all-day baseline
        self.assertEqual(r["status"],"CANDIDATE_REVIEW_REQUIRED")
        with self.assertRaises(ValueError):build(m,{"bls":fixture(es[:-1]),"bea":data})
def collect(files,now):
    data={};status={}
    for key in URLS:
        path=files.get(key)
        try:
            if path is not None:
                # Explicit review input only. mtime is a freshness sanity check, not authentication.
                age=(now-dt.datetime.fromtimestamp(path.stat().st_mtime,UTC)).total_seconds()
                if age<0 or age>86400 or path.stat().st_size>MAX_BYTES:raise ValueError("local input not recent or too large")
                raw=path.read_bytes();kind="operator-provided file (source unverified by tool)"
            else:
                raw=download(key);kind="official HTTPS"
            es=events(raw)
            data[key]=raw;status[key]={"status":"parsed","input":kind,"url":URLS[key],"events":len(es),"sha256":hashlib.sha256(raw).hexdigest()}
        except (OSError,ValueError) as ex:
            status[key]={"status":"blocked","url":URLS[key],"error":type(ex).__name__,"detail":str(ex)[:250]}
    return data,status
def emit_json(path,report):
    path.write_text(json.dumps(report,indent=2,ensure_ascii=True)+"\n")
def generate_candidate(a):
    now=dt.datetime.now(UTC)
    a.output.mkdir(parents=True,exist_ok=True)
    # Never leave a previously valid-looking payload after a failed refresh.
    for name in ("candidate-payload.txt","candidate-report.json","feed-status.json"):
        (a.output/name).unlink(missing_ok=True)
    try:
        m=json.loads(a.manifest.read_text())
        render(m)
        if now<parsed(m["reviewed"]) or now>=parsed(m["validUntil"]):
            raise ValueError("reviewed baseline absent, future or expired; human review required")
    except (OSError,ValueError,KeyError,TypeError) as ex:
        report={"status":"BLOCKED_NO_CANDIDATE","reason":"baseline review failed","detail":str(ex)[:250]}
        emit_json(a.output/"feed-status.json",report);print(json.dumps(report));return 2
    feeds,health=collect({"bls":a.bls_file,"bea":a.bea_file},now)
    status={"status":"BLOCKED_NO_CANDIDATE","checked_utc":iso(now),"feeds":health}
    if len(feeds)!=len(URLS):
        status["reason"]="one or more official feeds unavailable; no fallback or partial payload"
        emit_json(a.output/"feed-status.json",status);print(json.dumps(status,indent=2));return 2
    try:
        payload,report=build(m,feeds)
    except (ValueError,KeyError,TypeError) as ex:
        status["reason"]="feed horizon or merged calendar validation failed";status["detail"]=str(ex)[:250]
        emit_json(a.output/"feed-status.json",status);print(json.dumps(status,indent=2));return 2
    report["input_health"]=health
    status["status"]="CANDIDATE_REVIEW_REQUIRED"
    emit_json(a.output/"feed-status.json",status)
    emit_json(a.output/"candidate-report.json",report)
    (a.output/"candidate-payload.txt").write_text(payload+"\n")
    print(json.dumps(report,indent=2,ensure_ascii=True));return 0
def main():
    p=argparse.ArgumentParser();p.add_argument("--selftest",action="store_true");p.add_argument("--manifest",type=Path,default=Path(__file__).parent/"reviewed_calendar.json");p.add_argument("--fetch",action="store_true");p.add_argument("--bls-file",type=Path);p.add_argument("--bea-file",type=Path);p.add_argument("--output",type=Path,default=Path("calendar-candidate"));a=p.parse_args()
    if a.selftest:
        result=unittest.TextTestRunner(verbosity=2).run(unittest.defaultTestLoader.loadTestsFromTestCase(Tests))
        if not result.wasSuccessful():return 1
    if a.fetch:return generate_candidate(a)
    if a.bls_file or a.bea_file:p.error("local inputs require --fetch")
    return 0
if __name__=="__main__":sys.exit(main())
