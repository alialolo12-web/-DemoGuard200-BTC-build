#!/usr/bin/env python3
"""Independent input validation only: no signal, performance, fitting or selection logic."""
import collections, csv, datetime as dt, hashlib, json, math, pathlib, sys
root=pathlib.Path(sys.argv[1] if len(sys.argv)>1 else pathlib.Path(__file__).parent).resolve()
reports=root.parent/"reports"
locked=json.loads((reports/"v2_initial_lock.json").read_text())
start=int(dt.datetime(2021,1,1,tzinfo=dt.timezone.utc).timestamp()*1000)
end=int(dt.datetime(2024,1,1,tzinfo=dt.timezone.utc).timestamp()*1000)
def sha(path):
    h=hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda:f.read(1024*1024),b""):h.update(chunk)
    return h.hexdigest()
def rows(path):
    with path.open(newline="") as f:
        reader=csv.reader(f);header=next(reader)
        if header[:5]!=["timestamp","open","high","low","close"]:raise ValueError(("Unexpected header",str(path),header))
        for row in reader:
            t=int(row[0]);p=list(map(float,row[1:5]));v=float(row[5]) if len(row)>5 else 0.
            if not all(math.isfinite(x) and x>0 for x in p) or not math.isfinite(v) or v<0:raise ValueError(("nonfinite/negative",str(path),t))
            o,h,l,c=p
            if h<max(o,c) or l>min(o,c) or l>h:raise ValueError(("invalid OHLC",str(path),t))
            yield t,p,v
files=[]
for path in sorted((root/"data").rglob("*.csv")):
    relative=path.relative_to(root).as_posix();digest=sha(path)
    if locked["dataHashes"].get(relative)!=digest:raise ValueError(("Not frozen bytes",relative))
    minutes=1 if path.parent.name=="m1" else 60
    previous=None;count=flat=gaps=0;maxgap=0;years=collections.Counter();months=collections.Counter()
    first=last=None
    for t,p,v in rows(path):
        if not start<=t<end or t%(minutes*60000):raise ValueError(("date/grid",relative,t))
        if previous is not None:
            if t<=previous:raise ValueError(("duplicate/unsorted",relative,t))
            gap=(t-previous)//60000;maxgap=max(maxgap,gap)
            if gap>minutes:gaps+=1
        previous=last=t;first=t if first is None else first;count+=1;flat+=p[1]==p[2]
        day=dt.datetime.fromtimestamp(t/1000,dt.timezone.utc);years[str(day.year)]+=1;months[day.strftime("%Y-%m")]+=1
    if count<500 or set(years)!={"2021","2022","2023"}:raise ValueError(("missing period",relative))
    files.append(dict(path=relative,sha256=digest,bytes=path.stat().st_size,rows=count,firstUtc=dt.datetime.fromtimestamp(first/1000,dt.timezone.utc).isoformat(),
                      lastUtc=dt.datetime.fromtimestamp(last/1000,dt.timezone.utc).isoformat(),sourceMinutes=minutes,flatCandles=flat,sessionOrDataGaps=gaps,
                      largestGapMinutes=maxgap,yearRows=dict(years),monthRows=dict(months)))
if len(files)!=16:raise ValueError("Exactly 16 frozen files required")
pairs=[]
for path in sorted((root/"data").rglob("*-bid.csv")):
    asks=iter(rows(path.with_name(path.name.replace("-bid.csv","-ask.csv"))));bids=iter(rows(path))
    a=next(asks,None);b=next(bids,None);paired=crossed=bidmissing=askmissing=0;totalspread=0.;maxspread=0.;minspread=math.inf
    while a is not None or b is not None:
        if b is None or (a is not None and a[0]<b[0]):askmissing+=1;a=next(asks,None);continue
        if a is None or b[0]<a[0]:bidmissing+=1;b=next(bids,None);continue
        paired+=1;crossed+=any(bp>ap+1e-10 for bp,ap in zip(b[1],a[1]))
        spread=a[1][0]-b[1][0];totalspread+=spread;maxspread=max(maxspread,spread);minspread=min(minspread,spread)
        a=next(asks,None);b=next(bids,None)
    valid=paired-crossed
    if valid<.98*max(paired+bidmissing,paired+askmissing):raise ValueError(("paired coverage below98%",path.name))
    pairs.append(dict(symbol=path.name.split("-")[0].upper(),sourceMinutes=1 if path.parent.name=="m1" else 60,matchedTimestamps=paired,
                      validPairedCandles=valid,crossedExcluded=crossed,bidTimestampWithoutAsk=bidmissing,askTimestampWithoutBid=askmissing,
                      meanOpenSpread=totalspread/max(1,paired),minimumOpenSpread=minspread,maximumOpenSpread=maxspread))
known_prior=[
{"path":"../research/source_manifest.json","period":"FX 2019-2020 and 2026; selected new USDJPY2021-2023 does not overlap"},
{"path":"../research/crossasset_source_manifest.json","period":"Selected cross-assets2024-2025; new2021-2023 does not overlap"},
{"path":"../research/crypto_source_manifest.json","period":"BinanceBTC/ETH2024-2025, another venue; newDukascopy2021-2023 does not overlap"}]
for item in known_prior:
    p=(root/item["path"]).resolve()
    item["sha256"]=sha(p) if p.exists() else None
report=dict(schema=2,status="PASS",scope="Independent structural/source integrity audit, not performance or broker validation",
            initialLockSha256=sha(reports/"v2_initial_lock.json"),files=files,pairs=pairs,totalValidPairedSourceCandles=sum(x["validPairedCandles"] for x in pairs),
            actualBrokerOrders=0,nativeCTraderBacktests=0,priorEvidence=known_prior,
            excludedReusedUniverse="EURUSD2021-2025 was already studied in ultimate/five-year, longer-horizon and readiness. GBPUSD/AUDUSD2023 were in V11. USDJPY and seven cross-assets were fixed before outputs.",
            freshnessLimitation="No documented prior project access found for selected symbol/year cells; cannot certify independence from all market knowledge or undocumented research.",
            providerRun="https://github.com/alialolo12-web/-DemoGuard200-BTC-build/actions/runs/50235066015",
            limitations=["Flat inactive-session candles and market/session/data gaps are retained and counted, not interpolated.",
                         "Complete higher-timeframe aggregation is separately enforced by the C# replay; source validation does not infer missing ticks.",
                         "No fabricated quote side, volume grid, outcome or broker contract is supplied."])
(reports/"v2_data_audit.json").write_text(json.dumps(report,indent=2)+"\n")
print(json.dumps({"status":"PASS","files":len(files),"pairedCandles":report["totalValidPairedSourceCandles"],"symbols":[x["symbol"] for x in pairs]}))
