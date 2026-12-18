#!/usr/bin/env python3
"""Report frozen C# results; never recomputes strategy signals or changes selection."""
import collections,csv,datetime as dt,gzip,hashlib,json,math,pathlib,sys
root=pathlib.Path(sys.argv[1] if len(sys.argv)>1 else pathlib.Path(__file__).parent).resolve()
out=root.parent/"reports"
def read(name):return json.loads((out/name).read_text())
def sha(path):return hashlib.sha256(path.read_bytes()).hexdigest()
fit=read("v2_fit_results.json");hold=read("v2_holdout_results.json");lock=read("v2_initial_lock.json");selection=read("v2_selection_lock.json")
audit=read("v2_data_audit.json") if (out/"v2_data_audit.json").exists() else None
protocol=json.loads((root/"protocol.json").read_text())
assert len(fit["results"])==336 and len(hold["results"])==168,"Missing predeclared cells"
assert selection["initialLockSha256"]==sha(out/"v2_initial_lock.json")
assert selection["fitResultsSha256"]==sha(out/"v2_fit_results.json")
assert hold["initialLockSha256"]==fit["initialLockSha256"]==sha(out/"v2_initial_lock.json")
assert selection["selectedArm"]==hold["selectedBeforeHoldout"]["selectedArm"]
for name,digest in lock["codeHashes"].items():assert sha(root/name)==digest,("code changed",name)
if audit is not None:assert audit["totalValidPairedSourceCandles"]==sum(s["pairedRows"] for s in hold["sourceQuality"]),"Independent paired-row count mismatch"
rows=fit["results"]+hold["results"]
key=lambda r:(r["phase"],r["timeframeMinutes"],r["riskProfile"],r["profile"],r["arm"])
assert len(set(map(key,rows)))==504,"Duplicate/missing factorial cells"
assert all(r["brokerOrders"]==0 for r in rows)
residuals=[abs(t["reconciliationResidual"]) for r in rows for t in r["trades"]]
assert max(residuals,default=0)<1e-8,"Cost reconciliation failure"
for r in rows:
    year=int(r["phase"]);start=dt.datetime(year,1,1,tzinfo=dt.timezone.utc);end=dt.datetime(year+1,1,1,tzinfo=dt.timezone.utc)
    assert abs(r["closedNetPnl"]-sum(t["net"] for t in r["trades"]))<1e-8
    assert abs(r["closedNetPnl"]-(r["grossBeforeModeledSlippage"]-r["modeledSlippageCost"]-r["commission"]-r["carry"]))<1e-7
    assert abs(r["endEquity"]-r["startEquity"]-r["equityPnl"])<1e-8
    for t in r["trades"]:
        entry=dt.datetime.fromisoformat(t["entry"].replace("Z","+00:00"))
        exit=dt.datetime.fromisoformat(t["exit"].replace("Z","+00:00"))
        assert start<=entry<end and entry<=exit<=end
        assert t["units"]>0 and t["initialPlannedRisk"]>0
metrics=["phase","timeframeMinutes","riskProfile","profile","arm","startEquity","endBalance","endEquity","equityPnl","closedNetPnl","closedTrades","openAtEnd","simulatedFills","winPercent","profitFactor","expectedNetPerClosedTrade","meanR","averageWinLoss","maximumDrawdownPercent","maximumUsedMarginPercent","maxConcurrentPositions","maximumFillsInDay","averageFillsPerCalendarDay","drawdownEntryHalt","grossBeforeModeledSlippage","modeledSlippageCost","executableGross","commission","carry","entryHalfSpreadCost","unknownIntrabarExitSpreadTrades","completeTradeBlocks","blockMeanStandardError","familywiseLowerMeanR","brokerOrders"]
with (out/"v2_metrics.csv").open("w",newline="") as f:
    w=csv.DictWriter(f,fieldnames=metrics,extrasaction="ignore");w.writeheader();w.writerows(rows)
smallmetrics=["closedTrades","openAtEnd","equityPnl","closedNetPnl","winPercent","profitFactor","meanR","maximumDrawdownPercent","executableGross","commission","carry","modeledSlippageCost"]
def compact(r):return {k:r.get(k) for k in smallmetrics}
bykey={key(r):r for r in rows}
bench=["V1_ADAPTIVE_ORIGINAL_PRIORITY","V1_ADAPTIVE_READY_PRIORITY","V2_ADAPTIVE_READY_PRIORITY"]
compare=[]
for year in ["2021","2022","2023"]:
 for minutes in [1,5,15,30,60,240]:
  for risk in ["default","aggressive"]:
   for cost in ["base","stress"]:
    cells=[bykey[(year,minutes,risk,cost,arm)] for arm in bench]
    compare.append(dict(year=year,minutes=minutes,risk=risk,cost=cost,v1Original=compact(cells[0]),v1Ready=compact(cells[1]),v2Ready=compact(cells[2]),
                        deltaSignalEquityPnl=cells[2]["equityPnl"]-cells[1]["equityPnl"],
                        deltaPriorityEquityPnl=cells[1]["equityPnl"]-cells[0]["equityPnl"]))
def applicability(arm,minutes,instrument):
    # Documentation metadata mirrors the frozen public IsApplicable table.
    # This does not generate or filter signals, trades or qualification.
    forex=instrument["kind"]=="Forex"
    return ((minutes>=60 if forex else minutes>=30) if arm=="V2_CHANNEL_TREND" else
            forex and minutes<=60 if arm=="V2_FX_RANGE_FAILURE" else
            not forex and minutes>=15 if arm=="V2_COMPRESSION_RELEASE" else
            minutes>=15 if arm=="V2_TREND_PULLBACK" else False)
application={}
for dataset in hold["datasets"]:
    minutes=int(dataset["fastMinutes"])
    for arm in protocol["candidateFamilies"]:
        symbols=[s["symbol"] for s in dataset["instruments"] if applicability(arm,minutes,s)]
        application[(arm,minutes)]=dict(arm=arm,minutes=minutes,applicableSymbols=symbols,
            status="APPLICABLE_IN_FIXED_UNIVERSE" if symbols else "NOT_APPLICABLE_TO_ACQUIRED_SYMBOL_TIMEFRAME_COVERAGE")
assert len(application)==24 and sum(bool(a["applicableSymbols"]) for a in application.values())==13
def trade_stats(trades):
    wins=[t["net"] for t in trades if t["net"]>0];losses=[t["net"] for t in trades if t["net"]<0];n=len(trades)
    entries=[dt.datetime.fromisoformat(t["entry"].replace("Z","+00:00")) for t in trades]
    durations=[(dt.datetime.fromisoformat(t["exit"].replace("Z","+00:00"))-e).total_seconds()/3600 for t,e in zip(trades,entries)]
    return dict(closed=n,weekendEntriesAmongClosedTrades=sum(e.weekday()>=5 for e in entries),
                meanHoldingHours=sum(durations)/n if n else None,maxHoldingHours=max(durations) if durations else None,
                net=sum(t["net"] for t in trades),gross=sum(t["executableGross"] for t in trades),
                grossBeforeSlippage=sum(t["grossBeforeModeledSlippage"] for t in trades),slippage=sum(t["modeledSlippageCost"] for t in trades),
                fees=sum(t["commission"] for t in trades),carry=sum(t["carry"] for t in trades),
                entryHalfSpreadContext=sum(t["entryHalfSpreadCost"] for t in trades),
                unknownExitSpreads=sum(t["exitHalfSpreadCostIfKnown"] is None for t in trades),
                winPercent=100*len(wins)/n if n else None,pf=sum(wins)/-sum(losses) if losses else None,
                meanR=sum(t["r"] for t in trades)/n if n else None)
asset=[];regimes=[]
for r in hold["results"]:
    if r["arm"] not in bench or r["riskProfile"]!="default" or r["timeframeMinutes"] not in [60,240]:continue
    for symbol,funnel in sorted(r["symbolFunnel"].items()):
        trades=[t for t in r["trades"] if t["symbol"]==symbol]
        blockers={k:v for k,v in funnel.items() if ("PLAN_" in k and not k.endswith("READY")) or "BUDGET" in k or "PAUSED" in k}
        scans=funnel.get("SCANS",0);candidates=funnel.get("CANDIDATES_SELECTED_ARMS",0);fills=funnel.get("PLAN_READY",0)
        history=funnel.get("SCAN_HISTORY_WARMUP_OR_INVALID",0);notapplicable=funnel.get("SCAN_ASSET_TIMEFRAME_NOT_APPLICABLE",0)
        state=("MODEL_CLOSES_OBSERVED" if trades else "OPEN_MODEL_TRADE_NO_CLOSED_RETURN_EVIDENCE" if fills else
               "HISTORY_NOT_EVALUABLE" if scans and history==scans else
               "NO_APPLICABLE_PATTERN_AFTER_HISTORY_GATES" if scans and history+notapplicable==scans else
               "NO_SELECTED_PATTERN_UNDER_FIXED_GATES" if not candidates else "COST_RISK_OR_ENTRY_POLICY_BLOCKED")
        asset.append(dict(minutes=r["timeframeMinutes"],cost=r["profile"],arm=r["arm"],symbol=symbol,**trade_stats(trades),
                          scans=scans,selectedCandidates=candidates,modelFills=fills,openAtEnd=fills-len(trades),
                          eligibilityState=state,historyWarmupOrInvalidScans=history,
                          scanReasons={k:v for k,v in funnel.items() if k.startswith("SCAN_")},
                          topBlocks=sorted(blockers.items(),key=lambda x:(-x[1],x[0]))[:5]))
    for regime in sorted(set(t["regime"] for t in r["trades"])):
        regimes.append(dict(minutes=r["timeframeMinutes"],cost=r["profile"],arm=r["arm"],regime=regime,
                            **trade_stats([t for t in r["trades"] if t["regime"]==regime])))
mc=[dict(year=r["phase"],minutes=r["timeframeMinutes"],risk=r["riskProfile"],cost=r["profile"],arm=r["arm"],**r["monteCarlo"])
    for r in rows if r.get("monteCarlo")]
eligible=[r for r in hold["results"] if r["arm"] in protocol["candidateFamilies"] and r["closedTrades"]>0]
best=sorted(eligible,key=lambda r:(-r["equityPnl"],r["arm"],r["timeframeMinutes"]))[:5]
best=[dict(interpretation="POST-HOLDOUT RAW DIAGNOSTIC MAXIMUM; NOT FROZEN SELECTION OR DEPLOYMENT EVIDENCE",year=r["phase"],minutes=r["timeframeMinutes"],risk=r["riskProfile"],cost=r["profile"],arm=r["arm"],**compact(r)) for r in best]
selected=[r for r in hold["results"] if r["arm"]==selection["selectedArm"] and r["timeframeMinutes"]==selection["selectedMinutes"]]
def qualifies(r):
 return r["closedTrades"]>=100 and r["equityPnl"]>0 and (r["profitFactor"] or 0)>=(1.2 if r["profile"]=="base" else 1.05) and (r["meanR"] or 0)>0 and r["maximumDrawdownPercent"]<=20 and r["completeTradeBlocks"]>=10 and (r["familywiseLowerMeanR"] or 0)>0
selecteddefault=[r for r in selected if r["riskProfile"]=="default"]
qualifiedholdout=bool(selecteddefault) and len(selecteddefault)==2 and all(map(qualifies,selecteddefault))
def coverage(d):
 return dict(minutes=d["fastMinutes"],higherMinutes=d["higherMinutes"],symbols=[x["symbol"] for x in d["instruments"]],
             aggregatedRows=d["rows"],instruments=d["instruments"],aggregation=d["aggregation"])
summary=dict(schema=2,status="FROZEN_RESEARCH_ONLY_NOT_PROFITABILITY_OR_BROKER_APPROVAL",actualBrokerOrders=0,nativeCTraderBacktests=0,
 totalCells=len(rows),fitCells=len(fit["results"]),holdoutCells=len(hold["results"]),fixedCandidateCells=24,
 applicableCandidateCells=13,inapplicableCoverageCells=11,applicability=list(application.values()),
 riskPresetScope="Default/aggressive are risk settings on separate common-timeframe research portfolios. The production mixed-timeframe portfolio (default FX M15 and other assets H1) is not directly replayed.",
 costAttributionScope="Accounting decomposition of the actual modeled trades, not a separate zero-cost strategy rerun. Costs also change acceptance, size, fill paths and resulting trades.",
 qualifiedFitCells=selection["qualifiedCells"],screen2021Qualified=sum(x["screen2021"] for x in selection["screens"]),
 selectedArm=selection["selectedArm"],selectedMinutes=selection["selectedMinutes"],selectedHoldoutQualified=qualifiedholdout,
 selectedPolicyHoldoutFills=sum(r["simulatedFills"] for r in selecteddefault if r["profile"]=="base") if selecteddefault else 0,
 selectedPolicyHoldoutFillsByCost={r["profile"]:r["simulatedFills"] for r in selecteddefault},
 selectedHoldout=[dict(risk=r["riskProfile"],cost=r["profile"],**compact(r)) for r in selected],
 walkForward2021To2022={"selectedArm":selection["walkForward2021To2022"]["selectedArm"],"selectedMinutes":selection["walkForward2021To2022"]["selectedMinutes"],"status":selection["walkForward2021To2022"]["status"]},
 freezeUtc=lock["frozenUtc"],selectionLockUtc=selection["frozenUtc"],fitGeneratedUtc=fit["generatedUtc"],holdoutGeneratedUtc=hold["generatedUtc"],
 totalPairedSourceCandles=sum(s["pairedRows"] for s in hold["sourceQuality"]),sourceQuality=hold["sourceQuality"],coverage=[coverage(d) for d in hold["datasets"]],
 comparisons=compare,holdoutAssetsDefault=asset,holdoutRegimesDefault=regimes,postHoldoutBestRawDiagnostics=best,
 monteCarloCount=len(mc),monteCarlo=mc,
 costReconciliationMaxAbs=max(residuals,default=0),selectionScreens=[dict(s,applicableSymbols=application[(s["arm"],s["timeframeMinutes"])]["applicableSymbols"]) for s in selection["screens"]],
 limitations=hold["limitations"]+["No positive result here proves an 80% future win rate or profits. Multiple cells and counterfactual accounts are not additive portfolio returns.",
 "V1 and V2 same-data costs/contract grids are identical. V1 original-vs-ready isolates priority; V1 ready-vs-V2 ready changes the signal family while retaining priority.",
 "Entry half-spread is explanatory context already inside executable prices; do not subtract it again. Intrabar exit half-spread remains unknown.",
 "Flat/inactive provider candles can occur outside the user broker trading session; timestamp coverage and modeled fills do not certify executable market availability.",
 "A pre-outcome review corrected inherited stale-symbol marking: when a quote is absent use its known close and current calendar carry, consistently in equity, risk and margin; both V1 and V2 use the fix.",
 "The old V1 JSON did not preserve explicit gross/fee/carry telemetry; it cannot be reconstructed honestly. New same-data V1/V2 runs supply that comparison."])
(out/"v2_summary.json").write_text(json.dumps(summary,indent=2)+"\n")
def n(x,places=3):return "n/a" if x is None else f"{x:.{places}f}"
lines=["# Ultimate AI V2 frozen research results","",f"**Qualified fit cells: {selection['qualifiedCells']}/24. Frozen selected cell: {selection['selectedArm'] or 'NONE'}. Selected-policy holdout fills: {summary['selectedPolicyHoldoutFills']}. Actual broker orders: 0; native cTrader backtests: 0.**","",
"This is a historical model using public Dukascopy bid/ask candles and declared contract/cost proxies. Every failed cell and trade is retained. There is no ordinary timed exit; unresolved positions remain open and are marked separately. A green build is software evidence only.","",
"## Protocol and data","",
f"Eight fixed instruments,2021-01-01 inclusive through 2024-01-01 exclusive: {summary['totalPairedSourceCandles']:,} valid paired source candles. 2021 is the screen; 2022 is a separate confirmation; 2023 is opened only after the source/config/data hashes and deterministic selection are locked.","",
"| Signal timeframe | Higher timeframe | Instruments | Aggregated candles |","|---|---|---|---:|"]
for c in summary["coverage"]:lines.append(f"| M{int(c['minutes'])} | M{int(c['higherMinutes'])} | {', '.join(c['symbols'])} | {c['aggregatedRows']:,} |")
lines+=["","M1/M5/M15/M30 cover USDJPY only. H1/H4 cover USDJPY, XAUUSD, XAGUSD, LIGHTCMDUSD, USA500IDXUSD, AAPLUSUSD, BTCUSD, ETHUSD. No claims of complete class/timeframe coverage.","",
"EURUSD was deliberately excluded from new fit data because the repository already contained 2021–2025 five-year/longer-horizon audits. GBPUSD/AUDUSD 2023 had also been examined. No documented prior project access was found for the selected symbol/year cells, but this cannot certify independence from all market knowledge.","",
"[Public quote acquisition run 50235066015](https://github.com/alialolo12-web/-DemoGuard200-BTC-build/actions/runs/50235066015). Exact source hashes and structural checks are in v2_initial_lock.json and v2_data_audit.json. Complete contiguous aggregation is required; missing bars are not interpolated.","",
"Provider timestamps include inactive/weekend candles; a metadata-only check before evaluation found AAPL 2021–2022 has 17,096 H1 rows, 692 complete 24-hour daily groups and 4,272 complete H4 groups. H4 is therefore not automatically unsupported, but flat bars do not certify broker session liquidity. Incomplete groups are skipped. Summary eligibility states distinguish unavailable history or no applicable pattern from cost/risk rejection, open-only positions and actual model closes.","",
"## Bounded selection and walk-forward","",
"Four fixed families × six timeframes give 24 declared slots, of which 13 are applicable to the acquired universe; the other 11 are unavailable combinations, not losing strategies. All 24 remain in the conservative multiplicity denominator. There is no parameter grid or per-symbol selection. Only the default risk profile can select a candidate. Each year and each cost profile separately requires 100 closes, positive marked equity and meanR, PF>=1.20 base/1.05 stress, DD<=20%, ten complete 10-trade blocks and MeanR−3.30×block standard error>0. The lower bound is a conservative Gaussian screening approximation, not calibrated proof after all prior research.","",
"2021-qualified cells are tested unchanged in 2022. The final cell must pass both years; it is ranked by the worst stress meanR, then strategy and timeframe. If no cell passes, no holdout strategy is selected and no fallback is created. All predeclared 2023 diagnostics are still disclosed. Independent comparison accounts must never be summed into a continuous return.","",
"| Family | Minutes | Applicable symbols |2021 pass|2022 pass|Both pass|Worst stress meanR|","|---|---:|---:|---|---|---|---:|"]
for s in selection["screens"]:lines.append(f"| {s['arm']} | {s['timeframeMinutes']} | {len(application[(s['arm'],s['timeframeMinutes'])]['applicableSymbols'])} | {s['screen2021']} | {s['confirmation2022']} | {s['qualified']} | {n(s['worstStressMeanR'])} |")
lines+=["","These labels refer to risk settings. H1/H4 research portfolios place the eight assets on one common signal timeframe. The production default mixes FX M15 with other assets H1, so its complete mixed-timeframe portfolio is not directly validated by these runs.","",
"Default risk settings: 0.75% per-trade risk, 6% aggregate, 8 positions, 5% daily-entry pause, 20% peak drawdown-entry pause, 40% margin budget. Aggressive: 1.5%, 12%, 12 positions, 10%, 30%, 60%. Asset risk scales, class/correlation budgets, minimum contracts and three-day carry reserve remain unchanged. Aggressive results are sensitivity, not selected multipliers.","",
"## Same-data 2023 comparison","",
"V1 original→V1 ready changes only entry priority; V1 ready→V2 ready changes the signal families with the same readiness priority, execution, costs, contracts, data and risk profile. Net below is marked equity P/L from a fresh hypothetical $200 account for each cell. Closed net is in the CSV; PF excludes unresolved positions.","",
"| Minutes | Risk | Cost | Engine/priority | Closed | Open | Net$ | PF | Win% | MaxDD% |","|---:|---|---|---|---:|---:|---:|---:|---:|---:|"]
for c in compare:
 if c["year"]!="2023":continue
 for label,k in [("V1 original","v1Original"),("V1 ready","v1Ready"),("V2 ready","v2Ready")]:
    r=c[k];lines.append(f"| {c['minutes']} | {c['risk']} | {c['cost']} | {label} | {r['closedTrades']} | {r['openAtEnd']} | {n(r['equityPnl'])} | {n(r['profitFactor'])} | {n(r['winPercent'],1)} | {n(r['maximumDrawdownPercent'],2)} |")
lines+=["","## Cost and asset attribution","",
"This is an accounting decomposition of actual modeled trades, not a separate zero-cost strategy rerun; costs also affect eligibility, size and the resulting price path. Exact modeled closed net=executable gross−commission−carry. Gross before modeled slippage−known entry/exit slippage equals executable gross. Observed entry half-spread is explanatory context already inside executable prices. An intrabar exit spread cannot be recovered from separate OHLC extrema and is left unknown; gap-open spreads are observed. No spread is subtracted twice.","",
"| Minutes | Cost | Symbol | V2 closes | Closed net$ | Exec gross$ | Fees$ | Carry$ | Slip$ | Leading rejection |","|---:|---|---|---:|---:|---:|---:|---:|---:|---|"]
for a in asset:
 if a["arm"]!="V2_ADAPTIVE_READY_PRIORITY":continue
 block="; ".join(f"{k}:{v}" for k,v in a["topBlocks"][:2]) or "none"
 lines.append(f"| {a['minutes']} | {a['cost']} | {a['symbol']} | {a['closed']} | {n(a['net'])} | {n(a['gross'])} | {n(a['fees'])} | {n(a['carry'])} | {n(a['slippage'])} | {block} |")
lines+=["","Zero fills are reported as unvalidated trading performance, not zero risk or proof of profitability. Blocked contracts are not resized upward or made artificially cheaper. Asset/regime details for all three comparison engines and both costs remain in v2_summary.json.","",
"## Monte Carlo and diagnostic maxima","",
f"{len(mc)} eligible adaptive/selected runs have 2,000 circular 10-trade-block paths, seed 20261218, with at least 100 realized closes. These paths resample observed R and compound nominal risk; they do not reproduce signal selection, actual volume grids, margin, simultaneous positions, equity-entry pauses or unresolved positions. They are sensitivity diagnostics, not forecast probabilities.","",
"Any highest raw 2023 cells below are reported because all outcomes must remain visible. They were identified after the holdout was opened and cannot replace the prelocked selection.","",
"| Family | Minutes | Risk | Cost | Closed | Marked net$ | PF | MaxDD% |","|---|---:|---|---|---:|---:|---:|---:|"]
for r in best:lines.append(f"| {r['arm']} | {r['minutes']} | {r['risk']} | {r['cost']} | {r['closedTrades']} | {n(r['equityPnl'])} | {n(r['profitFactor'])} | {n(r['maximumDrawdownPercent'],2)} |")
lines+=["","## Evidence limits and artifacts","",
"No actual account was connected. Broker fills, minimum grids, commissions, swaps, rejections, native tick order, economic news and forward execution remain unvalidated. Loss limits pause new entries; gaps and existing positions can exceed them. There is no 80% win-rate claim, profit guarantee or deployment approval.","",
"Complete machine-readable outputs: v2_fit_results.json.gz, v2_holdout_results.json.gz, v2_metrics.csv, v2_summary.json, v2_initial_lock.json, v2_selection_lock.json, v2_data_audit.json, v2_run_manifest.json. Failed and zero-trade cells remain included. Old V1 results and source were preserved.","",
"## Reproduce","",
"Use the research-v2 README and pinned quote acquisition workflow. Run the C#18-fixture execution sanity check, then --freeze, independent input validation, --fit, --holdout, and this report generator. Never silently overwrite an initial or selection lock. A new dataset/revision requires a new declared experiment.",""]
(out/"v2_research_report.md").write_text("\n".join(lines)+"\n")
compressed=[]
for name in ["v2_fit_results.json","v2_holdout_results.json"]:
    raw=(out/name).read_bytes();target=out/(name+".gz")
    with target.open("wb") as f:
        with gzip.GzipFile(filename="",mode="wb",fileobj=f,mtime=0) as z:z.write(raw)
    compressed.append(dict(path=target.name,sha256=sha(target),uncompressedSha256=hashlib.sha256(raw).hexdigest(),bytes=target.stat().st_size))
manifest=dict(schema=2,status="VERIFIED_FROZEN_MODEL_OUTPUTS",generatedUtc=dt.datetime.now(dt.timezone.utc).isoformat(),
              sourceHashes=lock["codeHashes"],dataHashes=lock["dataHashes"],compressedResults=compressed,
              reports={p.name:sha(p) for p in [out/"v2_initial_lock.json",out/"v2_selection_lock.json",out/"v2_metrics.csv",out/"v2_summary.json",out/"v2_research_report.md"]},
              actualBrokerOrders=0,nativeCTraderBacktests=0,checks=dict(cells=504,uniqueCells=504,costReconciliationMaxAbs=max(residuals,default=0),
              selectedBeforeHoldout=True,sourceUnchangedSinceFreeze=True,noTradeAfterYearBoundary=True),
              limitations="Model evidence only; no source/authentication guarantee beyond recorded byte hashes and public artifact provenance.")
(out/"v2_run_manifest.json").write_text(json.dumps(manifest,indent=2)+"\n")
print(json.dumps({"status":"PASS","cells":len(rows),"qualified":selection["qualifiedCells"],"selected":selection["selectedArm"],
                  "selectedHoldoutQualified":qualifiedholdout,"monteCarloRuns":len(mc),"pairedCandles":summary["totalPairedSourceCandles"],
                  "summaryBytes":(out/"v2_summary.json").stat().st_size,"reportBytes":(out/"v2_research_report.md").stat().st_size}))
