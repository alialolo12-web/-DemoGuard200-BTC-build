#!/usr/bin/env python3
"""Summarize every frozen result. Never suppress a losing period or arm."""
from pathlib import Path
import csv
import gzip
import json

ROOT = Path(__file__).resolve().parents[1]
REPORT = ROOT / "reports"


def num(value, digits=2):
    return "—" if value is None else f"{value:.{digits}f}"


def read_json(path):
    if path.exists():
        return json.loads(path.read_text())
    with gzip.open(str(path) + ".gz", "rt") as f:
        return json.load(f)


def main():
    data = read_json(REPORT / "research_results.json")
    rows = data["results"]
    fields = ["dataset", "phase", "profile", "arm", "simulatedFills", "closedTrades", "openAtEnd", "equityPnl", "closedNetPnl",
              "winPercent", "profitFactor", "expectedNetPerClosedTrade", "meanR", "averageWinLoss", "maximumDrawdownPercent",
              "maxConcurrentPositions", "maximumFillsInDay", "averageFillsPerCalendarDay", "maximumUsedMarginPercent", "drawdownEntryHalt"]
    with (REPORT / "research_metrics.csv").open("w", newline="") as f:
        writer = csv.DictWriter(f, fields)
        writer.writeheader()
        writer.writerows({k: r[k] for k in fields} for r in rows)
    adaptive = [r for r in rows if r["arm"] == "ADAPTIVE_ALL"]
    base = [r for r in adaptive if r["profile"] == "base"]
    stress = [r for r in adaptive if r["profile"] == "stress"]
    latest = next(r for r in adaptive if r["dataset"] == "recent" and r["phase"] == "2026-Sep-Dec11" and r["profile"] == "base")
    latest_stress = next(r for r in adaptive if r["dataset"] == "recent" and r["phase"] == "2026-Sep-Dec11" and r["profile"] == "stress")
    lines = [
        "# Ultimate AI DEMO — frozen quantitative evaluation",
        "",
        f"**Decision: the engineering candidate is not a validated profitable trading system. No strategy passed the declared walk-forward qualification rule. The adaptive portfolio lost money in all {len(base)} base-cost segments. The stress scenarios contain {sum(v['equityPnl'] > 0 for v in stress)} small positive segments and {sum(v['simulatedFills'] == 0 for v in stress)} zero-trade segments; those do not establish a stable edge. This report does not support 80% wins, 300 daily trades, or live-account use.**",
        "",
        "## Evidence boundaries",
        "",
        "| Evidence | Completed result |",
        "|---|---|",
        "| Simulator correctness | 12 deterministic synthetic execution checks passed; these are software checks, not market returns. |",
        f"| Historical replay | {sum(d['rows'] for d in data['datasets']):,} historical candle records; {len(rows)} strategy/profile/period comparisons. |",
        "| Data | 608,265 paired-side FX candle records across seven majors; 35,088 primary-exchange crypto trade candles; 122,005 additional paired-side CFD candle records across seven instruments. |",
        f"| Walk-forward | {len(data['walkForward'])} preceding-segment training → later test folds; zero qualifying strategies. |",
        "| Monte Carlo | 2,000 circular block bootstrap paths for each adaptive replay with ≥50 closed trades; this is sensitivity analysis, not prediction. |",
        "| Native cTrader backtesting | Not executed. |",
        "| Real broker DEMO executions observed in this task | Zero. Model fills below must not be presented as broker fills. |",
        "| Additional asset-class coverage | Real H1 bid/ask history replayed for gold, silver, oil, US500, Apple, BTCUSD and ETHUSD. Gold/silver/oil had zero fills under the declared $200 contract/risk proxies, so no trade-return validation is claimed for them. |",
        "| Scalping performance | Not tested: the shared SCALP rule requires M5 or faster; these histories use M15 and H1. |",
        "",
        "The same production `Core.cs` is compiled directly into the replay: `StrategyEngine`, `OrderPlanner`, `ArmPerformance`, and `PortfolioMath`. This avoids a separate approximation of the trading signals. The cTrader adapter, broker order API, contract metadata, persistence, connectivity, market sessions, and actual fills are outside this simulator. Source and data hashes are pinned in [research_run_manifest.json](research_run_manifest.json), [source_manifest.json](../research/source_manifest.json), and [crypto_source_manifest.json](../research/crypto_source_manifest.json).",
        "",
        "A fidelity correction aligned the simulator's adapter-side guards with production: higher-timeframe correlation at 0.70, min(balance,equity) sizing, remaining daily/peak loss headroom minus reserved open risk, the greater of initial/current stop risk, BID reference drift at 0.25 ATR, a three-day carry reserve, and a 90% free-margin reserve. Strategy definitions, dates, cost assumptions, and qualification rules were not optimized after results. The original uncorrected output remains in [research_results_initial.json](research_results_initial.json), with its original [manifest](research_run_manifest_initial.json) and [report](research_performance_initial.md). Final figures below use the corrected model.",
        "",
        "A subsequent coverage expansion added seven real bid/ask CFD histories using predeclared illustrative contract grids and costs. Every one of the preceding 154 FX/Binance results was checked to be exactly unchanged. The preceding corrected output remains in [research_results_fx_crypto_corrected.json](research_results_fx_crypto_corrected.json). No initial unfavorable result was replaced by a favorable date or tuned strategy.",
        "",
        "## Recovered prior research",
        "",
        "Previous work was read and retained, rather than repeated as a new discovery:",
        "",
        "- The repository's five-year readiness evidence records negative stress results for the reference families and no accepted candidate. [Existing evidence](../../readiness/evidence.json).",
        "- R18's archived multi-market summary lists no qualified FX or crypto candidate. [Original run](https://github.com/alialolo12-web/-DemoGuard200-BTC-build/actions/runs/48569527181).",
        "- R24 compared six manual regime configurations and qualified zero. [Original run](https://github.com/alialolo12-web/-DemoGuard200-BTC-build/actions/runs/48938548782).",
        "- R25 trained on 29,270 rows, calibrated on 12,390 rows, compared 14 model/threshold configurations, and qualified zero; both profitability and 80% gates were false. [Original run](https://github.com/alialolo12-web/-DemoGuard200-BTC-build/actions/runs/48942195519).",
        "- R26's archived tick study selected no candidate. Sparse trades and session/affordability gates were visible in its logs. [Original run](https://github.com/alialolo12-web/-DemoGuard200-BTC-build/actions/runs/48944081608).",
        "",
        "The original artifact digests and IDs are retained in [prior_results_manifest.json](../research/prior_results_manifest.json). These findings do not establish that every possible strategy is unprofitable; they do prevent claiming the prior research had already found a proven edge.",
        "",
        "## Data and model fixed before the run",
        "",
        "| Dataset | Period | Instruments | Signal / confirmation | Data interpretation |",
        "|---|---|---|---|---|",
        "| FX historical | 2019–2020 | AUDUSD, EURUSD, GBPUSD, NZDUSD, USDCAD, USDCHF, USDJPY | M15 / H1 | Dukascopy separate bid and ask candles, recovered from pinned GitHub artifacts. |",
        "| FX later comparison | Jan–Dec 11, 2026 | Same seven pairs | M15 / H1 | Previously researched dates; not an untouched blind holdout. |",
        "| Crypto auxiliary | 2024–2025 | BTCUSDT, ETHUSDT | H1 / H4 | Binance spot last-trade OHLCV; constructed spread and CFD-like leverage proxies, not BTCUSD/ETHUSD user-broker quotes. |",
        "| Crossasset CFD replay | 2024–2025 | XAUUSD, XAGUSD, LIGHTCMDUSD, USA500IDXUSD, AAPLUSUSD, BTCUSD, ETHUSD | H1 / H4 | Real separate Dukascopy bid/ask candles; illustrative broker-contract proxies. |",
        "",
        "FX archive ZIP SHA256 digests were verified. All 48 Binance monthly archive digests matched the exchange's published CHECKSUM files. Each crypto series contains 17,544 consecutive hourly bars. Binance's 2025 microsecond timestamps were converted to milliseconds before parsing; no future candle values enter the signal engine. [Binance archive documentation](https://github.com/binance/binance-public-data).",
        "",
        "All seven new CFD artifact digests matched GitHub's SHA256 values from [crossasset data run 50231491041](https://github.com/alialolo12-web/-DemoGuard200-BTC-build/actions/runs/50231491041). Per-file hashes and provenance are in [crossasset_source_manifest.json](../research/crossasset_source_manifest.json). The source includes flat candles during inactive sessions; row counts are not tick counts or tradable opportunities. Each series exposes its flat-candle count and exact start/end timestamps in the results. This provider's candle/session construction can differ from native cTrader histories.",
        "",
        "Every segment starts a hypothetical $200 account solely to compare alternatives. Account currency is USD. Per-trade risk is 0.75% times the asset risk scale; total risk is capped at 6%, same-class risk at 4%, and positively correlated risk at 3%. The model allows at most eight concurrent positions and at most 40% of equity in margin. Daily/weekly limits are 300/1,500 upper bounds. Estimated net target must be at least $0.50 and at least 1× modeled risk. Daily loss at 5% pauses new entries for that day; peak drawdown at 20% pauses further entries for the remainder of the segment. Neither imposes a timed trade exit.",
        "",
        "| Assumption | Base FX | Stress FX | Base crypto proxy | Stress crypto proxy |",
        "|---|---|---|---|---|",
        "| Spread | Observed bid/ask | Observed +1 pip | 10 bps total | 25 bps total |",
        "| Round-trip commission | $7 / 100,000 base units | $10 / 100,000 base units | 10 bps notional | 20 bps notional |",
        "| Slippage per side | 0.1 pip adverse | 0.4 pip adverse | 2 bps adverse | 5 bps adverse |",
        "| Carry | 1 pip/calendar day | 2 pips/calendar day | 5% annual notional | 10% annual notional |",
        "| Leverage | 100:1 proxy | Same | 2:1 proxy | Same |",
        "| Minimum/step | 1,000 base units | Same | BTC 0.0001; ETH 0.001 | Same |",
        "",
        "These assumptions are not verified user-broker settings. They were declared before outcomes were computed. Runtime must use the broker's actual volume grid, margin estimate, commission modes, quote/account currency conversion, and market hours. Three days of carry are reserved during sizing; actual modeled calendar-day carry is charged on exit. Actual swap conventions, triple rollover, corporate actions, liquidation and forced margin close behavior are not reproduced. The simulator's fixed adverse slippage is a stress assumption; it does not reproduce the adapter's live ATR-based market-range acceptance or actual broker rejection probability.",
        "",
        "### Additional CFD contract scenarios",
        "",
        "The following assumptions were fixed in [crossasset_model_manifest.json](../research/crossasset_model_manifest.json) before outcomes were evaluated. They are representative scenarios, not a claim about the user's broker:",
        "",
        "| Instrument | Unit represented by price | Minimum / step units | Leverage proxy |",
        "|---|---|---:|---:|",
        "| XAUUSD | Troy ounce | 1 | 20:1 |",
        "| XAGUSD | Troy ounce | 50 | 10:1 |",
        "| LIGHTCMDUSD | Barrel | 10 | 10:1 |",
        "| USA500IDXUSD | USD per index point | 0.1 | 20:1 |",
        "| AAPLUSUSD | Share | 1 | 5:1 |",
        "| BTCUSD | Coin | 0.001 | 2:1 |",
        "| ETHUSD | Coin | 0.01 | 2:1 |",
        "",
        "Base spread uses the source's actual bid/ask. Stress adds 2 bps of price for metals/oil/index/equity and 15 bps for crypto. Noncrypto adverse slippage is max(2 ticks,0.5 bps price) per side in base and max(2 ticks,2 bps) in stress. Crypto remains 2/5 bps. Metals, oil and the index are modeled as spread-only; Apple round-trip commission is max($0.10,$0.02/share) in base and max($0.20,$0.04/share) in stress. Crypto round-trip commission is 10/20 bps. Noncrypto annual carry is 8%/12%, crypto 5%/10%, with a three-day sizing reserve. Zero explicit commission is a declared spread-only scenario, not a verified fee waiver at the broker.",
        "",
        "## Adaptive portfolio results — every segment",
        "",
        "Each row is a separate hypothetical $200 start. The net column includes marked unresolved trades; PF, win rate, and EV use closed trades only. There is no meaningful total obtained by adding the repeated comparison accounts.",
        "",
        "| Market / period | Cost | Fills / closed / open | Net equity $ | Wins % | PF | EV per close $ | Max drawdown % | Max fills/day |",
        "|---|---|---:|---:|---:|---:|---:|---:|---:|",
    ]
    for r in adaptive:
        lines.append(f"| {r['dataset']} {r['phase']} | {r['profile']} | {r['simulatedFills']} / {r['closedTrades']} / {r['openAtEnd']} | {num(r['equityPnl'])} | {num(r['winPercent'])} | {num(r['profitFactor'],3)} | {num(r['expectedNetPerClosedTrade'],3)} | {num(r['maximumDrawdownPercent'])} | {r['maximumFillsInDay']} |")
    cross = [r for r in adaptive if r["dataset"] == "crossasset"]
    lines += ["", "### Per-instrument evidence in the added CFD scenarios", "",
              "Counts below combine the four independently initialized half-year comparisons, not a continuous account return. 'Fills' means modeled fills. Zero fills does not establish the strategy's profitability or unprofitability for that instrument.", "",
              "| Instrument | Class | Source bars | Base candidates | Base fills | Base minimum-risk rejections | Stress fills |",
              "|---|---|---:|---:|---:|---:|---:|"]
    for instrument in next(d for d in data["datasets"] if d["name"] == "crossasset")["instruments"]:
        symbol = instrument["symbol"]
        def count(profile, key):
            return sum(r["symbolFunnel"].get(symbol, {}).get(key, 0) for r in cross if r["profile"] == profile)
        lines.append(f"| {symbol} | {instrument['kind']} | {instrument['rows']:,} | {count('base','CANDIDATES_SELECTED_ARMS'):,} | {count('base','PLAN_READY')} | {count('base','PLAN_MIN_VOLUME_EXCEEDS_RISK'):,} | {count('stress','PLAN_READY')} |")
    lines += ["", "The gold, silver and oil candidates were not converted into trades by shrinking below the declared contract minimum or raising the risk cap. At a $200 balance, these illustrative minimum sizes and financing reserves could not fit the permitted risk. The actual broker may offer a different minimum contract, leverage or fee schedule; the runtime checks those live values and prints the minimum risk/margin responsible for a rejection. Index and Apple coverage remains limited (33 and 22 modeled base fills respectively across four separate accounts); it is not broad broker validation."]
    lines += [
        "",
        "Stress costs can produce a smaller dollar loss by rejecting more candidates before entry; that is not evidence that higher trading costs improve the strategy. The candidate never approached 300 fills/day in these histories. The drawdown threshold is an entry pause, not a guaranteed maximum loss; gaps and existing open positions can move equity beyond it.",
        "",
        "All six single-strategy alternatives, including losing outcomes and zero-trade outcomes, are included in [research_metrics.csv](research_metrics.csv). The complete per-trade record and every rejection counter are in [research_results.json](research_results.json).",
        "",
        "## Signal → sizing → simulated fill evidence",
        "",
        "For the 2026 Sep–Dec 11 base-cost adaptive replay:",
        "",
        f"- {latest['funnel']['SCANS']:,} symbol/bar scans generated {latest['funnel']['CANDIDATES_SELECTED_ARMS']:,} candidate signals across the enabled arms.",
        f"- {latest['funnel']['PLAN_READY']} candidates passed the production order planner and became {latest['simulatedFills']} modeled fills; all {latest['closedTrades']} had closed by period end.",
        f"- Of the remaining candidates, {latest['funnel'].get('SYMBOL_ALREADY_OPEN',0):,} had an existing position in the same symbol; {latest['funnel'].get('PLAN_MIN_VOLUME_EXCEEDS_RISK',0):,} could not fit the minimum volume within the available risk budget; {latest['funnel'].get('PLAN_NET_REWARD_RISK_TOO_SMALL',0):,} failed net reward/risk; and {latest['funnel'].get('PLAN_NET_TARGET_TOO_SMALL',0):,} failed the net-target floor. The available risk budget includes remaining loss headroom, so near the drawdown floor even an otherwise normal minimum lot can correctly become unaffordable.",
        f"- In the stress replay, {latest_stress['funnel']['CANDIDATES_SELECTED_ARMS']:,} candidates led to {latest_stress['simulatedFills']} modeled fills. Minimum-volume affordability rejected {latest_stress['funnel'].get('PLAN_MIN_VOLUME_EXCEEDS_RISK',0):,} candidates.",
        "",
        f"Every one of the {len(rows)} comparisons passed three accounting invariants: selected candidates equal accepted plus explicitly rejected candidates; fills equal closes plus unresolved positions; realized balance equals initial balance plus all closed net P&L. There were zero modeled FX weekend entries. These checks demonstrate an executable model path and explain its refusals; they do not prove that the broker accepted an order.",
        "",
        "## Walk-forward and overfitting controls",
        "",
        "The six strategy definitions and their thresholds were fixed before evaluating these outcomes. A strategy could qualify only if its immediately preceding training segment had at least 30 closes, positive net equity P&L, positive mean R, PF ≥1.05, and maximum modeled drawdown ≤20% under both base and stress costs. Among qualifiers the rule would select the best worst-profile mean R; none qualified. The later test segment therefore contains zero qualified-deployment orders in every fold. The exploratory all-strategy replays are reported separately and are not relabeled as a qualified walk-forward strategy.",
        "",
        "| Dataset | Training | Later test | Qualified / selected |",
        "|---|---|---|---|",
    ]
    for f in data["walkForward"]:
        lines.append(f"| {f['dataset']} | {f['training']} | {f['test']} | {', '.join(f['qualifiedStrategies']) or 'None'} / {f['selectedStrategy'] or 'None'} |")
    lines += [
        "",
        "Only closed outcomes available before the cutoff enter selection and the online arm statistics. Unresolved trades remain marked separately; their later outcomes are not used to select a model. No post-test parameter adjustment was performed. Reuse of previously observed dates means this is not a certification of independent out-of-sample discovery. No feature crosses a candle-close boundary or uses an unfinished higher timeframe bar.",
        "",
        "## Monte Carlo interpretation",
        "",
        "Each eligible adaptive sample was resampled in circular blocks of ten consecutive closed-trade R values, with 2,000 paths and fixed seed 20261218. The synthetic paths compound a 0.75% nominal risk fraction from $200. This preserves some local dependence but does not reconstruct signals, leverage, correlation, future order rejection, open trades, or the original drawdown entry pause. It must not be read as a future-loss probability or as additional historical trades.",
        "",
        "| Sample | Paths | P5 / median / P95 net $ | Median / P95 drawdown % | Losing resampled paths % |",
        "|---|---:|---:|---:|---:|",
    ]
    for r in adaptive:
        if r["monteCarlo"] is None:
            continue
        m = r["monteCarlo"]
        lines.append(f"| {r['dataset']} {r['phase']} {r['profile']} | {m['paths']} | {num(m['pnlP05'])} / {num(m['pnlMedian'])} / {num(m['pnlP95'])} | {num(m['maximumDrawdownP50'])} / {num(m['maximumDrawdownP95'])} | {num(m['losingPathsPercent'])} |")
    lines += [
        "",
        "## What remains unproven",
        "",
        "The new code does not yet have a profitable strategy selected by this study. It has not been attached to this user's actual cTrader DEMO broker session, has no observed accepted orders, and has not run a native cTrader tick backtest. Crypto venue/quote differences remain substantial. Gold, silver and oil have historical signal/cost checks but zero modeled fills at the declared $200 contract limits; therefore their profitable execution has not been demonstrated. Economic event history, real broker rejects, live execution latency, swap rules, corporate actions, connection outages, cloud persistence, and margin liquidation need their corresponding data or runtime evidence. The current demo candidate is suitable for controlled engineering observation under the user's authorized DEMO experiment; the study does not justify promoting it to real-money use.",
        "",
        "## Reproduction",
        "",
        "See [research README](../research/README.md). Exact hashes, source references, all metrics, and every modeled trade are supplied. Do not compare only favorable slices, delete negative results, or overwrite the declared run manifest when investigating a later hypothesis.",
    ]
    (REPORT / "research_performance.md").write_text("\n".join(lines) + "\n")
    sanity = json.loads((REPORT / "research_sanity.json").read_text())
    assert sanity["status"] == "PASS" and sanity["passed"] == 12 and not sanity["historicalPerformance"]
    checks = {"status": "PASS", "syntheticExecutionSanityChecks": sanity["passed"], "historicalComparisons": len(rows), "historicalInvariantsPerComparison": 3,
              "meaning": "software/accounting checks; not additional market trades", "actualBrokerOrders": 0}
    for r in rows:
        leaves = sum(v for k, v in r["funnel"].items() if k not in ("SCANS", "CANDIDATES_ALL_ARMS", "CANDIDATES_SELECTED_ARMS") and not k.startswith("SCAN_"))
        assert leaves == r["funnel"].get("CANDIDATES_SELECTED_ARMS", 0)
        assert r["simulatedFills"] == r["closedTrades"] + r["openAtEnd"]
        assert abs(r["endBalance"] - 200 - r["closedNetPnl"]) < 1e-6
        for f in r["symbolFunnel"].values():
            leaf = sum(v for k, v in f.items() if k not in ("SCANS", "CANDIDATES_ALL_ARMS", "CANDIDATES_SELECTED_ARMS") and not k.startswith("SCAN_"))
            assert leaf == f.get("CANDIDATES_SELECTED_ARMS", 0)
    prior = read_json(REPORT / "research_results_fx_crypto_corrected.json")
    for a, b in zip(prior["results"], rows):
        assert all(a[k] == b[k] for k in a)
    checks["priorFxCryptoComparisonsExactlyUnchanged"] = len(prior["results"])
    (REPORT / "research_verification.json").write_text(json.dumps(checks, indent=2) + "\n")
    print("WROTE research_performance.md, research_metrics.csv, research_verification.json")


if __name__ == "__main__":
    main()
