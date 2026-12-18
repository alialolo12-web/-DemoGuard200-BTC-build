# Final engineering and research status — V2, 18 December 2026

**DEMO-only engineering/research delivery. No financially qualified strategy, no verified broker orders, and no native cTrader backtests.**

The current implementation defaults to `StrategiesV2` and retains the original `StrategyEngine` for baseline comparisons. Four fixed hypotheses were declared before fresh outcomes: channel continuation, FX range rejection, compression release, and trend pullback. Signal periods 1, 5, 15, 30, 60 and 240 minutes are supported with explicit asset applicability and closed-bar higher-timeframe confirmation. The production order planner and economic-readiness priority are shared with the research model; risk and contract constraints are not bypassed to manufacture fills.

The current verification record contains **876 passing software checks**, including 165 focused V2 signal checks and 18 research-execution sanity fixtures. Coverage includes protected-order API reachability in a simulated host, real-account rejection, ledger/recovery behavior, timeframe validity, delayed receipts, affordability, and new signal-to-planner paths. These are software assertions, not profitable trades or broker receipts. The release workflow and `BUILD_MANIFEST.json` identify the exact packaged source, build checks and artifact hashes; a green build does not establish financial qualification.

## Completed V2 research

| Evidence | Result |
|---|---:|
| Valid paired Dukascopy source candles, 2021–2023 | 1,505,637 |
| Comparisons | 504: 336 screen/confirmation + 168 holdout |
| Fixed family/timeframe slots | 24 declared; 13 applicable to acquired coverage |
| Unavailable family/timeframe combinations | 11, retained explicitly rather than called losing strategies |
| Qualified 2021 screen cells | 0 |
| Cells passing both 2021 and 2022 | 0 |
| Frozen selection before 2023 | NONE |
| Selected-policy holdout fills | 0 |
| Actual broker orders / native cTrader backtests | 0 / 0 |

M1/M5/M15/M30 data cover **USDJPY only**. H1/H4 cover USDJPY, XAUUSD, XAGUSD, LIGHTCMDUSD, USA500IDXUSD, AAPLUSUSD, BTCUSD and ETHUSD. This is not complete asset-by-timeframe coverage. Provider flat/inactive candles and session gaps remain disclosed; incomplete aggregate groups are skipped, not interpolated. Previously examined EURUSD and other documented overlapping cells were excluded. “Sealed holdout” describes this frozen experiment, not certified independence from all market knowledge.

The 2021 screen and independent 2022 confirmation use the default risk setting only. Each year/cost requires at least 100 closes, positive marked equity and mean R, PF ≥1.20 base/1.05 stress, drawdown ≤20%, at least ten complete ten-trade blocks, and a positive multiplicity-adjusted block-mean screen. The latter is a conservative Gaussian approximation with explicit dependence and tail limitations. Code/data/config hashes and selection were locked before 2023; completed outputs cannot be silently overwritten.

## What the same-period comparison says

V1 original priority → V1 economic-readiness priority isolates the ordering change. V1 ready → V2 ready compares new signal families under the same data, execution, contract and cost assumptions.

For 2023 default/base comparisons, V2 ready produced −$3.1091 on M1 (12 closes), +$1.5379 on M5 (18), −$9.7245 on M15 (15), +$0.4837 on M30 (5), −$0.3695 on H1 (3), and no trades on H4. All six matching V1-ready accounts were negative. These improvements in some account outcomes coincide with much less trading and do not establish a profitable selected strategy. Every cell is a separately initialized hypothetical $200 account; cells are not additive portfolio returns.

The raw 2023 H1 channel-only aggressive/base result was **+$18.0365 from 39 closes**, PF 1.364 and 7.21% maximum modeled drawdown. Its aggressive/stress counterpart was **−$3.4437 from three closes**. It is unqualified: too few closes, no prior fit qualification, and the aggressive preset is not eligible for selection. It must not replace the prelocked NONE decision. The all-V2 adaptive H1 aggressive/base result is a different cell: +$10.6569 from 47 closes, versus −$0.9552 from seven under stress.

**No V2 cell reached 100 closed trades; the maximum was 62. All 80 Monte Carlo analyses × 2,000 paths therefore belong to the V1 controls only. There is no qualifying V2 Monte Carlo analysis.** These circular ten-trade-block resamples are sensitivity diagnostics, not additional historical trades or calibrated future-loss probabilities.

## Diagnosis, costs and current settings

The archived V1 adaptive study had 2,560 closes across 15 independent base-cost comparison accounts, 29.73% wins, PF 0.7431, and mean −0.1504R. Its realized mean win/loss sizes imply a descriptive 36.28% break-even win rate. Minimum-volume risk rejected 40,510 of 60,545 candidates. All 15 base periods lost money and no earlier walk-forward strategy qualified. The old ledger lacks gross/fee/carry detail, so exact old loss attribution cannot be invented.

The new replay records executable gross, modeled slippage, commission and carry with accounting reconciliation. This decomposes the actual modeled trades; it is not a separate zero-cost strategy rerun. Spread/slippage already embedded in executable prices must not be deducted twice, and unobservable intrabar exit spread remains unknown. A pre-outcome review corrected stale-symbol valuation consistently for both V1/V2: known prior close and current-calendar carry are used when an instrument is absent from a frame.

Current default risk remains **0.75% per entry**, 6% aggregate, 4% class, 3% correlated, eight positions, 5% daily/20% peak drawdown entry pauses, and 40% margin budget. Optional aggressive settings are **1.5%**, 12%, 8%, 6%, twelve positions, 10%/30%, and 60%, respectively. The 300/day and 1,500/week entry limits are ceilings, not demonstrated throughput or quotas. The 0.50 account-currency planned net target is not positive expected-value evidence.

**Research used separate common-timeframe portfolios. It did not directly replay the complete production mixed-timeframe portfolio, whose defaults are FX M15/H1 and other assets H1/H4.** Risk-preset sensitivity results must not be represented as validation of those exact mixed portfolios.

## Remaining limits and delivery meaning

Ordinary exits remain SL/TP; no timed or segment-end liquidation is introduced. Open positions remain marked separately. Risk pauses do not guarantee a maximum loss through gaps or existing exposure, and three-day carry reserves do not cap holding duration.

No connected broker session, native tick-order backtest, actual accepted broker orders, verified user-broker fees/contract grids/swaps, economic-news history, full margin-liquidation model, or forward DEMO record is present. Inactive provider timestamps do not certify broker market availability. Live accounts remain unconditionally blocked. No new ML model is activated or implied by the product name.

The outcome is an implemented, tested DEMO research candidate with all unsuccessful evidence retained. **There is no profitability, 80% win-rate, 300-fills/day, or real-money deployment approval.** Release notes and the build manifest govern the packaged revision; the financial conclusion remains zero qualifiers. Full compressed fit and holdout ledgers are delivery-bundle/release assets rather than Git-tracked files; tracked summaries, locks and manifests identify them.

Primary evidence: [Ultimate_AI_Trading_Report_AR.md](Ultimate_AI_Trading_Report_AR.md), [v2_research_report.md](v2_research_report.md), [v2_summary.json](v2_summary.json), [v2_metrics.csv](v2_metrics.csv), [v2_diagnosis.md](v2_diagnosis.md), [v2_research_sources.md](v2_research_sources.md), [v2_initial_lock.json](v2_initial_lock.json), [v2_selection_lock.json](v2_selection_lock.json), [v2_data_audit.json](v2_data_audit.json), and [v2_run_manifest.json](v2_run_manifest.json).
