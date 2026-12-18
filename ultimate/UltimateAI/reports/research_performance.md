# Ultimate AI DEMO — frozen quantitative evaluation

**Decision: the engineering candidate is not a validated profitable trading system. No strategy passed the declared walk-forward qualification rule. The adaptive portfolio lost money in all 15 base-cost segments. The stress scenarios contain 2 small positive segments and 2 zero-trade segments; those do not establish a stable edge. This report does not support 80% wins, 300 daily trades, or live-account use.**

## Evidence boundaries

| Evidence | Completed result |
|---|---|
| Simulator correctness | 12 deterministic synthetic execution checks passed; these are software checks, not market returns. |
| Historical replay | 765,358 historical candle records; 210 strategy/profile/period comparisons. |
| Data | 608,265 paired-side FX candle records across seven majors; 35,088 primary-exchange crypto trade candles; 122,005 additional paired-side CFD candle records across seven instruments. |
| Walk-forward | 11 preceding-segment training → later test folds; zero qualifying strategies. |
| Monte Carlo | 2,000 circular block bootstrap paths for each adaptive replay with ≥50 closed trades; this is sensitivity analysis, not prediction. |
| Native cTrader backtesting | Not executed. |
| Real broker DEMO executions observed in this task | Zero. Model fills below must not be presented as broker fills. |
| Additional asset-class coverage | Real H1 bid/ask history replayed for gold, silver, oil, US500, Apple, BTCUSD and ETHUSD. Gold/silver/oil had zero fills under the declared $200 contract/risk proxies, so no trade-return validation is claimed for them. |
| Scalping performance | Not tested: the shared SCALP rule requires M5 or faster; these histories use M15 and H1. |

The same production `Core.cs` is compiled directly into the replay: `StrategyEngine`, `OrderPlanner`, `ArmPerformance`, and `PortfolioMath`. This avoids a separate approximation of the trading signals. The cTrader adapter, broker order API, contract metadata, persistence, connectivity, market sessions, and actual fills are outside this simulator. Source and data hashes are pinned in [research_run_manifest.json](research_run_manifest.json), [source_manifest.json](../research/source_manifest.json), and [crypto_source_manifest.json](../research/crypto_source_manifest.json).

A fidelity correction aligned the simulator's adapter-side guards with production: higher-timeframe correlation at 0.70, min(balance,equity) sizing, remaining daily/peak loss headroom minus reserved open risk, the greater of initial/current stop risk, BID reference drift at 0.25 ATR, a three-day carry reserve, and a 90% free-margin reserve. Strategy definitions, dates, cost assumptions, and qualification rules were not optimized after results. The original uncorrected output remains in [research_results_initial.json](research_results_initial.json.gz), with its original [manifest](research_run_manifest_initial.json) and [report](research_performance_initial.md). Final figures below use the corrected model.

A subsequent coverage expansion added seven real bid/ask CFD histories using predeclared illustrative contract grids and costs. Every one of the preceding 154 FX/Binance results was checked to be exactly unchanged. The preceding corrected output remains in [research_results_fx_crypto_corrected.json](research_results_fx_crypto_corrected.json.gz). No initial unfavorable result was replaced by a favorable date or tuned strategy.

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
| Crossasset CFD replay | 2024–2025 | XAUUSD, XAGUSD, LIGHTCMDUSD, USA500IDXUSD, AAPLUSUSD, BTCUSD, ETHUSD | H1 / H4 | Real separate Dukascopy bid/ask candles; illustrative broker-contract proxies. |

FX archive ZIP SHA256 digests were verified. All 48 Binance monthly archive digests matched the exchange's published CHECKSUM files. Each crypto series contains 17,544 consecutive hourly bars. Binance's 2025 microsecond timestamps were converted to milliseconds before parsing; no future candle values enter the signal engine. [Binance archive documentation](https://github.com/binance/binance-public-data).

All seven new CFD artifact digests matched GitHub's SHA256 values from [crossasset data run 50231491041](https://github.com/alialolo12-web/-DemoGuard200-BTC-build/actions/runs/50231491041). Per-file hashes and provenance are in [crossasset_source_manifest.json](../research/crossasset_source_manifest.json). The source includes flat candles during inactive sessions; row counts are not tick counts or tradable opportunities. Each series exposes its flat-candle count and exact start/end timestamps in the results. This provider's candle/session construction can differ from native cTrader histories.

Every segment starts a hypothetical $200 account solely to compare alternatives. Account currency is USD. Per-trade risk is 0.75% times the asset risk scale; total risk is capped at 6%, same-class risk at 4%, and positively correlated risk at 3%. The model allows at most eight concurrent positions and at most 40% of equity in margin. Daily/weekly limits are 300/1,500 upper bounds. Estimated net target must be at least $0.50 and at least 1× modeled risk. Daily loss at 5% pauses new entries for that day; peak drawdown at 20% pauses further entries for the remainder of the segment. Neither imposes a timed trade exit.

| Assumption | Base FX | Stress FX | Base crypto proxy | Stress crypto proxy |
|---|---|---|---|---|
| Spread | Observed bid/ask | Observed +1 pip | 10 bps total | 25 bps total |
| Round-trip commission | $7 / 100,000 base units | $10 / 100,000 base units | 10 bps notional | 20 bps notional |
| Slippage per side | 0.1 pip adverse | 0.4 pip adverse | 2 bps adverse | 5 bps adverse |
| Carry | 1 pip/calendar day | 2 pips/calendar day | 5% annual notional | 10% annual notional |
| Leverage | 100:1 proxy | Same | 2:1 proxy | Same |
| Minimum/step | 1,000 base units | Same | BTC 0.0001; ETH 0.001 | Same |

These assumptions are not verified user-broker settings. They were declared before outcomes were computed. Runtime must use the broker's actual volume grid, margin estimate, commission modes, quote/account currency conversion, and market hours. Three days of carry are reserved during sizing; actual modeled calendar-day carry is charged on exit. Actual swap conventions, triple rollover, corporate actions, liquidation and forced margin close behavior are not reproduced. The simulator's fixed adverse slippage is a stress assumption; it does not reproduce the adapter's live ATR-based market-range acceptance or actual broker rejection probability.

### Additional CFD contract scenarios

The following assumptions were fixed in [crossasset_model_manifest.json](../research/crossasset_model_manifest.json) before outcomes were evaluated. They are representative scenarios, not a claim about the user's broker:

| Instrument | Unit represented by price | Minimum / step units | Leverage proxy |
|---|---|---:|---:|
| XAUUSD | Troy ounce | 1 | 20:1 |
| XAGUSD | Troy ounce | 50 | 10:1 |
| LIGHTCMDUSD | Barrel | 10 | 10:1 |
| USA500IDXUSD | USD per index point | 0.1 | 20:1 |
| AAPLUSUSD | Share | 1 | 5:1 |
| BTCUSD | Coin | 0.001 | 2:1 |
| ETHUSD | Coin | 0.01 | 2:1 |

Base spread uses the source's actual bid/ask. Stress adds 2 bps of price for metals/oil/index/equity and 15 bps for crypto. Noncrypto adverse slippage is max(2 ticks,0.5 bps price) per side in base and max(2 ticks,2 bps) in stress. Crypto remains 2/5 bps. Metals, oil and the index are modeled as spread-only; Apple round-trip commission is max($0.10,$0.02/share) in base and max($0.20,$0.04/share) in stress. Crypto round-trip commission is 10/20 bps. Noncrypto annual carry is 8%/12%, crypto 5%/10%, with a three-day sizing reserve. Zero explicit commission is a declared spread-only scenario, not a verified fee waiver at the broker.

## Adaptive portfolio results — every segment

Each row is a separate hypothetical $200 start. The net column includes marked unresolved trades; PF, win rate, and EV use closed trades only. There is no meaningful total obtained by adding the repeated comparison accounts.

| Market / period | Cost | Fills / closed / open | Net equity $ | Wins % | PF | EV per close $ | Max drawdown % | Max fills/day |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| historical 2019-H1 | base | 130 / 130 / 0 | -39.76 | 24.62 | 0.562 | -0.306 | 19.88 | 11 |
| historical 2019-H1 | stress | 0 / 0 / 0 | 0.00 | — | — | — | 0.00 | 0 |
| historical 2019-H2 | base | 124 / 124 / 0 | -39.34 | 24.19 | 0.546 | -0.317 | 19.88 | 10 |
| historical 2019-H2 | stress | 0 / 0 / 0 | 0.00 | — | — | — | 0.00 | 0 |
| historical 2020-H1 | base | 202 / 202 / 0 | -39.17 | 28.71 | 0.701 | -0.194 | 19.80 | 14 |
| historical 2020-H1 | stress | 1 / 1 / 0 | -0.97 | 0.00 | 0.000 | -0.971 | 0.49 | 1 |
| historical 2020-H2 | base | 82 / 82 / 0 | -39.46 | 17.07 | 0.346 | -0.481 | 19.73 | 15 |
| historical 2020-H2 | stress | 1 / 1 / 0 | -0.84 | 0.00 | 0.000 | -0.840 | 0.42 | 1 |
| recent 2026-Jan-May | base | 200 / 200 / 0 | -39.37 | 29.50 | 0.694 | -0.197 | 19.88 | 13 |
| recent 2026-Jan-May | stress | 16 / 16 / 0 | -8.47 | 18.75 | 0.381 | -0.530 | 4.72 | 2 |
| recent 2026-Jun-Aug | base | 184 / 184 / 0 | -33.33 | 29.89 | 0.720 | -0.181 | 19.89 | 12 |
| recent 2026-Jun-Aug | stress | 9 / 9 / 0 | -0.83 | 33.33 | 0.870 | -0.093 | 2.96 | 2 |
| recent 2026-Sep-Dec11 | base | 239 / 239 / 0 | -28.51 | 31.80 | 0.810 | -0.119 | 19.84 | 16 |
| recent 2026-Sep-Dec11 | stress | 11 / 11 / 0 | 0.64 | 36.36 | 1.092 | 0.058 | 1.56 | 2 |
| crypto 2024-H1 | base | 173 / 173 / 0 | -27.10 | 29.48 | 0.778 | -0.157 | 19.97 | 4 |
| crypto 2024-H1 | stress | 42 / 42 / 0 | -14.13 | 23.81 | 0.551 | -0.336 | 7.45 | 4 |
| crypto 2024-H2 | base | 227 / 226 / 1 | -12.10 | 34.07 | 0.916 | -0.057 | 11.47 | 5 |
| crypto 2024-H2 | stress | 45 / 44 / 1 | -8.14 | 29.55 | 0.719 | -0.200 | 8.94 | 4 |
| crypto 2025-H1 | base | 212 / 212 / 0 | -38.13 | 29.25 | 0.727 | -0.180 | 19.95 | 6 |
| crypto 2025-H1 | stress | 82 / 82 / 0 | -20.67 | 26.83 | 0.639 | -0.252 | 11.13 | 6 |
| crypto 2025-H2 | base | 187 / 186 / 1 | -7.81 | 34.41 | 0.942 | -0.040 | 13.10 | 6 |
| crypto 2025-H2 | stress | 39 / 39 / 0 | -2.90 | 33.33 | 0.890 | -0.074 | 6.00 | 3 |
| crossasset 2024-H1 | base | 164 / 164 / 0 | -18.94 | 31.71 | 0.798 | -0.115 | 14.50 | 4 |
| crossasset 2024-H1 | stress | 5 / 5 / 0 | -3.23 | 20.00 | 0.215 | -0.646 | 2.17 | 1 |
| crossasset 2024-H2 | base | 174 / 174 / 0 | -21.07 | 30.46 | 0.784 | -0.121 | 11.90 | 5 |
| crossasset 2024-H2 | stress | 13 / 13 / 0 | -4.92 | 23.08 | 0.472 | -0.378 | 3.12 | 2 |
| crossasset 2025-H1 | base | 107 / 106 / 1 | -13.96 | 31.13 | 0.783 | -0.126 | 9.26 | 4 |
| crossasset 2025-H1 | stress | 12 / 12 / 0 | 0.30 | 41.67 | 1.043 | 0.025 | 2.79 | 1 |
| crossasset 2025-H2 | base | 159 / 158 / 1 | -26.15 | 28.48 | 0.704 | -0.166 | 16.49 | 4 |
| crossasset 2025-H2 | stress | 11 / 11 / 0 | -2.80 | 27.27 | 0.650 | -0.255 | 3.13 | 2 |

### Per-instrument evidence in the added CFD scenarios

Counts below combine the four independently initialized half-year comparisons, not a continuous account return. 'Fills' means modeled fills. Zero fills does not establish the strategy's profitability or unprofitability for that instrument.

| Instrument | Class | Source bars | Base candidates | Base fills | Base minimum-risk rejections | Stress fills |
|---|---|---:|---:|---:|---:|---:|
| AAPLUSUSD | Equity | 17,162 | 312 | 22 | 253 | 0 |
| BTCUSD | Crypto | 17,526 | 1,886 | 219 | 1,145 | 0 |
| ETHUSD | Crypto | 17,526 | 1,449 | 330 | 133 | 41 |
| LIGHTCMDUSD | Energy | 17,448 | 850 | 0 | 849 | 0 |
| USA500IDXUSD | Index | 17,447 | 1,666 | 33 | 1,448 | 0 |
| XAGUSD | Metal | 17,448 | 671 | 0 | 671 | 0 |
| XAUUSD | Metal | 17,448 | 1,739 | 0 | 1,733 | 0 |

The gold, silver and oil candidates were not converted into trades by shrinking below the declared contract minimum or raising the risk cap. At a $200 balance, these illustrative minimum sizes and financing reserves could not fit the permitted risk. The actual broker may offer a different minimum contract, leverage or fee schedule; the runtime checks those live values and prints the minimum risk/margin responsible for a rejection. Index and Apple coverage remains limited (33 and 22 modeled base fills respectively across four separate accounts); it is not broad broker validation.

Stress costs can produce a smaller dollar loss by rejecting more candidates before entry; that is not evidence that higher trading costs improve the strategy. The candidate never approached 300 fills/day in these histories. The drawdown threshold is an entry pause, not a guaranteed maximum loss; gaps and existing open positions can move equity beyond it.

All six single-strategy alternatives, including losing outcomes and zero-trade outcomes, are included in [research_metrics.csv](research_metrics.csv). The complete per-trade record and every rejection counter are in [research_results.json](research_results.json.gz).

## Signal → sizing → simulated fill evidence

For the 2026 Sep–Dec 11 base-cost adaptive replay:

- 58,042 symbol/bar scans generated 4,616 candidate signals across the enabled arms.
- 239 candidates passed the production order planner and became 239 modeled fills; all 239 had closed by period end.
- Of the remaining candidates, 578 had an existing position in the same symbol; 3,287 could not fit the minimum volume within the available risk budget; 411 failed net reward/risk; and 101 failed the net-target floor. The available risk budget includes remaining loss headroom, so near the drawdown floor even an otherwise normal minimum lot can correctly become unaffordable.
- In the stress replay, 1,138 candidates led to 11 modeled fills. Minimum-volume affordability rejected 847 candidates.

Every one of the 210 comparisons passed three accounting invariants: selected candidates equal accepted plus explicitly rejected candidates; fills equal closes plus unresolved positions; realized balance equals initial balance plus all closed net P&L. There were zero modeled FX weekend entries. These checks demonstrate an executable model path and explain its refusals; they do not prove that the broker accepted an order.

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
| crossasset | 2024-H1 | 2024-H2 | None / None |
| crossasset | 2024-H2 | 2025-H1 | None / None |
| crossasset | 2025-H1 | 2025-H2 | None / None |

Only closed outcomes available before the cutoff enter selection and the online arm statistics. Unresolved trades remain marked separately; their later outcomes are not used to select a model. No post-test parameter adjustment was performed. Reuse of previously observed dates means this is not a certification of independent out-of-sample discovery. No feature crosses a candle-close boundary or uses an unfinished higher timeframe bar.

## Monte Carlo interpretation

Each eligible adaptive sample was resampled in circular blocks of ten consecutive closed-trade R values, with 2,000 paths and fixed seed 20261218. The synthetic paths compound a 0.75% nominal risk fraction from $200. This preserves some local dependence but does not reconstruct signals, leverage, correlation, future order rejection, open trades, or the original drawdown entry pause. It must not be read as a future-loss probability or as additional historical trades.

| Sample | Paths | P5 / median / P95 net $ | Median / P95 drawdown % | Losing resampled paths % |
|---|---:|---:|---:|---:|
| historical 2019-H1 base | 2000 | -63.50 / -43.58 / -22.53 | 23.75 / 32.62 | 99.95 |
| historical 2019-H2 base | 2000 | -59.78 / -44.78 / -27.46 | 23.71 / 30.63 | 100.00 |
| historical 2020-H1 base | 2000 | -63.88 / -44.54 / -22.72 | 24.21 / 33.16 | 100.00 |
| historical 2020-H2 base | 2000 | -53.39 / -44.02 / -35.08 | 22.43 / 26.86 | 100.00 |
| recent 2026-Jan-May base | 2000 | -72.52 / -41.72 / -5.11 | 24.89 / 38.14 | 96.80 |
| recent 2026-Jun-Aug base | 2000 | -62.89 / -35.64 / -4.26 | 21.43 / 32.86 | 96.80 |
| recent 2026-Sep-Dec11 base | 2000 | -63.06 / -33.74 / 1.81 | 21.69 / 34.13 | 93.70 |
| crypto 2024-H1 base | 2000 | -79.31 / -41.18 / 9.45 | 25.81 / 41.77 | 90.85 |
| crypto 2024-H2 base | 2000 | -57.36 / -18.70 / 34.11 | 19.38 / 32.20 | 74.10 |
| crypto 2025-H1 base | 2000 | -80.35 / -52.24 / -15.00 | 29.40 / 41.69 | 98.70 |
| crypto 2025-H1 stress | 2000 | -49.80 / -29.81 / -4.23 | 17.65 / 26.32 | 96.50 |
| crypto 2025-H2 base | 2000 | -60.78 / -11.44 / 51.46 | 19.48 / 34.27 | 62.45 |
| crossasset 2024-H1 base | 2000 | -62.03 / -26.54 / 15.40 | 19.66 / 34.03 | 86.05 |
| crossasset 2024-H2 base | 2000 | -62.14 / -36.03 / -2.75 | 21.97 / 32.61 | 96.05 |
| crossasset 2025-H1 base | 2000 | -42.63 / -18.02 / 9.22 | 13.36 / 23.42 | 87.60 |
| crossasset 2025-H2 base | 2000 | -74.23 / -45.12 / -2.31 | 26.47 / 38.54 | 95.90 |

## What remains unproven

The new code does not yet have a profitable strategy selected by this study. It has not been attached to this user's actual cTrader DEMO broker session, has no observed accepted orders, and has not run a native cTrader tick backtest. Crypto venue/quote differences remain substantial. Gold, silver and oil have historical signal/cost checks but zero modeled fills at the declared $200 contract limits; therefore their profitable execution has not been demonstrated. Economic event history, real broker rejects, live execution latency, swap rules, corporate actions, connection outages, cloud persistence, and margin liquidation need their corresponding data or runtime evidence. The current demo candidate is suitable for controlled engineering observation under the user's authorized DEMO experiment; the study does not justify promoting it to real-money use.

## Reproduction

See [research README](../research/README.md). Exact hashes, source references, all metrics, and every modeled trade are supplied. Do not compare only favorable slices, delete negative results, or overwrite the declared run manifest when investigating a later hypothesis.
