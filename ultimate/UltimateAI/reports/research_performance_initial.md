# Ultimate AI DEMO — frozen quantitative evaluation

**Decision: the engineering candidate is not a validated profitable trading system. No strategy passed the declared walk-forward qualification rule. The all-strategy adaptive portfolio lost money in every tested segment under both cost profiles. This report does not support 80% wins, 300 daily trades, or live-account use.**

## Evidence boundaries

| Evidence | Completed result |
|---|---|
| Simulator correctness | 12 deterministic synthetic execution checks passed; these are software checks, not market returns. |
| Historical replay | 643,353 historical candle records; 154 strategy/profile/period comparisons. |
| Data | 608,265 synchronized-side FX candle records across seven majors; 35,088 primary-exchange crypto trade candles across two assets. |
| Walk-forward | 8 preceding-segment training → later test folds; zero qualifying strategies. |
| Monte Carlo | 2,000 circular block bootstrap paths for each adaptive replay with ≥50 closed trades; this is sensitivity analysis, not prediction. |
| Native cTrader backtesting | Not executed. |
| Real broker DEMO executions observed in this task | Zero. Model fills below must not be presented as broker fills. |
| Metals, energy, indices, equities historical validation | Not executed; no corresponding verified dataset was recovered in this task. |
| Scalping performance | Not tested: the shared SCALP rule requires M5 or faster; these histories use M15 and H1. |

The same production `Core.cs` is compiled directly into the replay: `StrategyEngine`, `OrderPlanner`, `ArmPerformance`, and `PortfolioMath`. This avoids a separate approximation of the trading signals. The cTrader adapter, broker order API, contract metadata, persistence, connectivity, market sessions, and actual fills are outside this simulator. Source and data hashes are pinned in [research_run_manifest.json](research_run_manifest_initial.json), [source_manifest.json](../research/source_manifest.json), and [crypto_source_manifest.json](../research/crypto_source_manifest.json).

## Recovered prior research

Previous work was read and retained, rather than repeated as a new discovery:

- The repository's five-year readiness evidence records negative stress results for the reference families and no accepted candidate. [Existing evidence](../../readiness/evidence.json).
- R18's archived multi-market summary lists no qualified FX or crypto candidate. [Original run](https://github.com/alialolo12-web/-DemoGuard200-BTC-build/actions/runs/48569527181).
- R24 compared six manual regime configurations and qualified zero. [Original run](https://github.com/alialolo12-web/-DemoGuard200-BTC-build/actions/runs/48938548782).
- R25 trained on 29,270 rows, calibrated on 12,390 rows, compared 14 model/threshold configurations, and qualified zero; both profitability and 80% gates were false. [Original run](https://github.com/alialolo12-web/-DemoGuard200-BTC-build/actions/runs/48942195519).
- R26's archived tick study selected no candidate. Sparse trades and session/affordability gates were visible in its logs. [Original run](https://github.com/alialolo12-web/-DemoGuard200-BTC-build/actions/runs/48944081608).

The original artifact digests and IDs are retained in [prior_results_manifest.json](../research/prior_results_manifest.json). These findings do not establish that every possible strategy is unprofitable; they do prevent claiming the prior research had already found a proven edge.

## Data and model fixed before the run

| Dataset | Period | Instruments | Signal / confirmation | Data interpretation |
|---|---|---|---|---|
| FX historical | 2019–2020 | AUDUSD, EURUSD, GBPUSD, NZDUSD, USDCAD, USDCHF, USDJPY | M15 / H1 | Dukascopy separate bid and ask candles, recovered from pinned GitHub artifacts. |
| FX later comparison | Jan–Dec 11, 2026 | Same seven pairs | M15 / H1 | Previously researched dates; not an untouched blind holdout. |
| Crypto auxiliary | 2024–2025 | BTCUSDT, ETHUSDT | H1 / H4 | Binance spot last-trade OHLCV; constructed spread and CFD-like leverage proxies, not BTCUSD/ETHUSD user-broker quotes. |

FX archive ZIP SHA256 digests were verified. All 48 Binance monthly archive digests matched the exchange's published CHECKSUM files. Each crypto series contains 17,544 consecutive hourly bars. Binance's 2025 microsecond timestamps were converted to milliseconds before parsing; no future candle values enter the signal engine. [Binance archive documentation](https://github.com/binance/binance-public-data).

Every segment starts a hypothetical $200 account solely to compare alternatives. Account currency is USD. Per-trade risk is 0.75% times the asset risk scale; total risk is capped at 6%, same-class risk at 4%, and positively correlated risk at 3%. The model allows at most eight concurrent positions and at most 40% of equity in margin. Daily/weekly limits are 300/1,500 upper bounds. Estimated net target must be at least $0.50 and at least 1× modeled risk. Daily loss at 5% pauses new entries for that day; peak drawdown at 20% pauses further entries for the remainder of the segment. Neither imposes a timed trade exit.

| Assumption | Base FX | Stress FX | Base crypto proxy | Stress crypto proxy |
|---|---|---|---|---|
| Spread | Observed bid/ask | Observed +1 pip | 10 bps total | 25 bps total |
| Round-trip commission | $7 / 100,000 base units | $10 / 100,000 base units | 10 bps notional | 20 bps notional |
| Slippage per side | 0.1 pip adverse | 0.4 pip adverse | 2 bps adverse | 5 bps adverse |
| Carry | 1 pip/calendar day | 2 pips/calendar day | 5% annual notional | 10% annual notional |
| Leverage | 100:1 proxy | Same | 2:1 proxy | Same |
| Minimum/step | 1,000 base units | Same | BTC 0.0001; ETH 0.001 | Same |

These assumptions are not verified user-broker settings. They were declared before outcomes were computed. Runtime must use the broker's actual volume grid, margin estimate, commission modes, quote/account currency conversion, and market hours. Two days of carry are reserved during sizing; actual modeled calendar-day carry is charged on exit. Actual swap conventions, triple rollover, corporate actions, liquidation and forced margin close behavior are not reproduced.

## Adaptive portfolio results — every segment

Each row is a separate hypothetical $200 start. The net column includes marked unresolved trades; PF, win rate, and EV use closed trades only. There is no meaningful total obtained by adding the repeated comparison accounts.

| Market / period | Cost | Fills / closed / open | Net equity $ | Wins % | PF | EV per close $ | Max drawdown % | Max fills/day |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| historical 2019-H1 | base | 165 / 165 / 0 | -39.41 | 27.88 | 0.651 | -0.239 | 20.49 | 19 |
| historical 2019-H1 | stress | 10 / 10 / 0 | -7.46 | 10.00 | 0.190 | -0.746 | 4.28 | 2 |
| historical 2019-H2 | base | 135 / 135 / 0 | -38.14 | 25.19 | 0.568 | -0.283 | 20.02 | 15 |
| historical 2019-H2 | stress | 7 / 7 / 0 | -7.42 | 0.00 | 0.000 | -1.059 | 3.71 | 1 |
| historical 2020-H1 | base | 218 / 218 / 0 | -33.29 | 31.19 | 0.753 | -0.153 | 20.15 | 21 |
| historical 2020-H1 | stress | 23 / 23 / 0 | -1.14 | 34.78 | 0.930 | -0.049 | 4.70 | 2 |
| historical 2020-H2 | base | 129 / 129 / 0 | -39.64 | 24.81 | 0.538 | -0.307 | 20.28 | 18 |
| historical 2020-H2 | stress | 7 / 7 / 0 | -3.87 | 14.29 | 0.318 | -0.553 | 2.31 | 1 |
| recent 2026-Jan-May | base | 129 / 129 / 0 | -39.87 | 24.81 | 0.541 | -0.309 | 20.21 | 19 |
| recent 2026-Jan-May | stress | 92 / 92 / 0 | -33.75 | 23.91 | 0.516 | -0.367 | 16.94 | 6 |
| recent 2026-Jun-Aug | base | 201 / 201 / 0 | -37.07 | 30.35 | 0.713 | -0.184 | 20.33 | 18 |
| recent 2026-Jun-Aug | stress | 37 / 37 / 0 | -12.85 | 24.32 | 0.560 | -0.347 | 7.24 | 4 |
| recent 2026-Sep-Dec11 | base | 178 / 178 / 0 | -36.14 | 29.21 | 0.682 | -0.203 | 20.21 | 21 |
| recent 2026-Sep-Dec11 | stress | 76 / 76 / 0 | -24.89 | 26.32 | 0.556 | -0.328 | 13.98 | 4 |
| crypto 2024-H1 | base | 176 / 176 / 0 | -28.49 | 29.55 | 0.772 | -0.162 | 20.62 | 4 |
| crypto 2024-H1 | stress | 42 / 42 / 0 | -14.65 | 23.81 | 0.542 | -0.349 | 7.72 | 4 |
| crypto 2024-H2 | base | 227 / 226 / 1 | -12.40 | 34.07 | 0.915 | -0.058 | 11.57 | 5 |
| crypto 2024-H2 | stress | 45 / 44 / 1 | -8.42 | 29.55 | 0.712 | -0.206 | 9.01 | 4 |
| crypto 2025-H1 | base | 206 / 206 / 0 | -39.14 | 28.64 | 0.713 | -0.190 | 20.04 | 6 |
| crypto 2025-H1 | stress | 82 / 82 / 0 | -21.21 | 26.83 | 0.634 | -0.259 | 11.39 | 6 |
| crypto 2025-H2 | base | 187 / 186 / 1 | -9.01 | 34.41 | 0.933 | -0.046 | 13.40 | 6 |
| crypto 2025-H2 | stress | 39 / 39 / 0 | -3.00 | 33.33 | 0.888 | -0.077 | 6.12 | 3 |

Stress costs can produce a smaller dollar loss by rejecting more candidates before entry; that is not evidence that higher trading costs improve the strategy. The candidate never approached 300 fills/day in these histories. The drawdown threshold is an entry pause, not a guaranteed maximum loss; gaps and existing open positions can move equity beyond it.

All six single-strategy alternatives, including losing outcomes and zero-trade outcomes, are included in [research_metrics.csv](research_metrics_initial.csv). The complete per-trade record and every rejection counter are in [research_results.json](research_results_initial.json.gz).

## Signal → sizing → simulated fill evidence

For the 2026 Sep–Dec 11 base-cost adaptive replay:

- 58,042 symbol/bar scans generated 4,616 candidate signals across the enabled arms.
- 178 candidates passed the production order planner and became 178 modeled fills; all 178 had closed by period end.
- Of the remaining candidates, 3,795 were blocked after the actual modeled peak-drawdown threshold was reached; 382 had an existing position in the same symbol; 163 could not fit the minimum volume within risk; 77 failed net reward/risk; 12 failed the net-target floor; nine were rejected by the causal weak-arm rule.
- In the stress replay, 1,138 candidates led to 76 modeled fills. Minimum-volume affordability rejected 826 candidates.

Every one of the 154 comparisons passed three accounting invariants: selected candidates equal accepted plus explicitly rejected candidates; fills equal closes plus unresolved positions; realized balance equals initial balance plus all closed net P&L. There were zero modeled FX weekend entries. These checks demonstrate an executable model path and explain its refusals; they do not prove that the broker accepted an order.

## Walk-forward and overfitting controls

The six strategy definitions and their thresholds were fixed before evaluating these outcomes. A strategy could qualify only if its immediately preceding training segment had at least 30 closes, positive net equity P&L, positive mean R, PF ≥1.05, and maximum modeled drawdown ≤20% under both base and stress costs. Among qualifiers the rule would select the best worst-profile mean R; none qualified. The later test segment therefore contains zero qualified-deployment orders in every fold. The exploratory all-strategy replays are reported separately and are not relabeled as a qualified walk-forward strategy.

| Dataset | Training | Later test | Qualified / selected |
|---|---|---|---|
| historical | 2019-H1 | 2019-H2 | None / None |
| historical | 2019-H2 | 2020-H1 | None / None |
| historical | 2020-H1 | 2020-H2 | None / None |
| recent | 2026-Jan-May | 2026-Jun-Aug | None / None |
| recent | 2026-Jun-Aug | 2026-Sep-Dec11 | None / None |
| crypto | 2024-H1 | 2024-H2 | None / None |
| crypto | 2024-H2 | 2025-H1 | None / None |
| crypto | 2025-H1 | 2025-H2 | None / None |

Only closed outcomes available before the cutoff enter selection and the online arm statistics. Unresolved trades remain marked separately; their later outcomes are not used to select a model. No post-test parameter adjustment was performed. Reuse of previously observed dates means this is not a certification of independent out-of-sample discovery. No feature crosses a candle-close boundary or uses an unfinished higher timeframe bar.

## Monte Carlo interpretation

Each eligible adaptive sample was resampled in circular blocks of ten consecutive closed-trade R values, with 2,000 paths and fixed seed 20261218. The synthetic paths compound a 0.75% nominal risk fraction from $200. This preserves some local dependence but does not reconstruct signals, leverage, correlation, future order rejection, open trades, or the original drawdown entry pause. It must not be read as a future-loss probability or as additional historical trades.

| Sample | Paths | P5 / median / P95 net $ | Median / P95 drawdown % | Losing resampled paths % |
|---|---:|---:|---:|---:|
| historical 2019-H1 base | 2000 | -70.11 / -47.72 / -19.73 | 26.20 / 36.44 | 99.50 |
| historical 2019-H2 base | 2000 | -68.54 / -47.54 / -21.15 | 26.02 / 35.32 | 99.80 |
| historical 2020-H1 base | 2000 | -64.98 / -39.82 / -8.15 | 23.43 / 34.24 | 97.75 |
| historical 2020-H2 base | 2000 | -63.67 / -46.98 / -27.49 | 24.82 / 32.59 | 100.00 |
| recent 2026-Jan-May base | 2000 | -67.08 / -46.97 / -22.66 | 25.29 / 34.36 | 99.85 |
| recent 2026-Jan-May stress | 2000 | -51.39 / -37.54 / -20.87 | 19.99 / 26.53 | 99.95 |
| recent 2026-Jun-Aug base | 2000 | -67.45 / -40.60 / -5.75 | 24.22 / 35.44 | 97.00 |
| recent 2026-Sep-Dec11 base | 2000 | -71.81 / -46.33 / -15.07 | 25.72 / 37.44 | 99.25 |
| recent 2026-Sep-Dec11 stress | 2000 | -41.85 / -27.01 / -9.53 | 14.92 / 21.83 | 99.45 |
| crypto 2024-H1 base | 2000 | -80.83 / -42.23 / 10.73 | 26.34 / 42.17 | 91.95 |
| crypto 2024-H2 base | 2000 | -57.75 / -18.83 / 34.42 | 19.53 / 32.45 | 74.15 |
| crypto 2025-H1 base | 2000 | -82.61 / -54.73 / -18.77 | 30.48 / 42.71 | 99.30 |
| crypto 2025-H1 stress | 2000 | -50.10 / -30.02 / -4.21 | 17.74 / 26.49 | 96.50 |
| crypto 2025-H2 base | 2000 | -61.22 / -11.61 / 51.73 | 19.64 / 34.52 | 62.60 |

## What remains unproven

The new code does not yet have a profitable strategy selected by this study. It has not been attached to this user's actual cTrader DEMO broker session, has no observed accepted orders, and has not run a native cTrader tick backtest. Crypto venue/quote differences remain substantial. Other asset classes have not received historical evaluation here. Economic event history, real broker rejects, live execution latency, swap rules, corporate actions, connection outages, cloud persistence, and margin liquidation need their corresponding data or runtime evidence. The current demo candidate is suitable for controlled engineering observation under the user's authorized DEMO experiment; the study does not justify promoting it to real-money use.

## Reproduction

See [research README](../research/README.md). Exact hashes, source references, all metrics, and every modeled trade are supplied. Do not compare only favorable slices, delete negative results, or overwrite the declared run manifest when investigating a later hypothesis.
