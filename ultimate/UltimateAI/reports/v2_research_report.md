# Ultimate AI V2 frozen research results

**Qualified fit cells: 0/24. Frozen selected cell: NONE. Selected-policy holdout fills: 0. Actual broker orders: 0; native cTrader backtests: 0.**

This is a historical model using public Dukascopy bid/ask candles and declared contract/cost proxies. Every failed cell and trade is retained. There is no ordinary timed exit; unresolved positions remain open and are marked separately. A green build is software evidence only.

## Protocol and data

Eight fixed instruments,2021-01-01 inclusive through 2024-01-01 exclusive: 1,505,637 valid paired source candles. 2021 is the screen; 2022 is a separate confirmation; 2023 is opened only after the source/config/data hashes and deterministic selection are locked.

| Signal timeframe | Higher timeframe | Instruments | Aggregated candles |
|---|---|---|---:|
| M1 | M60 | USDJPY | 1,322,995 |
| M5 | M60 | USDJPY | 264,595 |
| M15 | M60 | USDJPY | 88,195 |
| M30 | M240 | USDJPY | 44,095 |
| M60 | M240 | USDJPY, AAPLUSUSD, BTCUSD, ETHUSD, LIGHTCMDUSD, USA500IDXUSD, XAGUSD, XAUUSD | 204,687 |
| M240 | M1440 | USDJPY, AAPLUSUSD, BTCUSD, ETHUSD, LIGHTCMDUSD, USA500IDXUSD, XAGUSD, XAUUSD | 51,101 |

M1/M5/M15/M30 cover USDJPY only. H1/H4 cover USDJPY, XAUUSD, XAGUSD, LIGHTCMDUSD, USA500IDXUSD, AAPLUSUSD, BTCUSD, ETHUSD. No claims of complete class/timeframe coverage.

EURUSD was deliberately excluded from new fit data because the repository already contained 2021–2025 five-year/longer-horizon audits. GBPUSD/AUDUSD 2023 had also been examined. No documented prior project access was found for the selected symbol/year cells, but this cannot certify independence from all market knowledge.

[Public quote acquisition run 50235066015](https://github.com/alialolo12-web/-DemoGuard200-BTC-build/actions/runs/50235066015). Exact source hashes and structural checks are in v2_initial_lock.json and v2_data_audit.json. Complete contiguous aggregation is required; missing bars are not interpolated.

Provider timestamps include inactive/weekend candles; a metadata-only check before evaluation found AAPL 2021–2022 has 17,096 H1 rows, 692 complete 24-hour daily groups and 4,272 complete H4 groups. H4 is therefore not automatically unsupported, but flat bars do not certify broker session liquidity. Incomplete groups are skipped. Summary eligibility states distinguish unavailable history or no applicable pattern from cost/risk rejection, open-only positions and actual model closes.

## Bounded selection and walk-forward

Four fixed families × six timeframes give 24 declared slots, of which 13 are applicable to the acquired universe; the other 11 are unavailable combinations, not losing strategies. All 24 remain in the conservative multiplicity denominator. There is no parameter grid or per-symbol selection. Only the default risk profile can select a candidate. Each year and each cost profile separately requires 100 closes, positive marked equity and meanR, PF>=1.20 base/1.05 stress, DD<=20%, ten complete 10-trade blocks and MeanR−3.30×block standard error>0. The lower bound is a conservative Gaussian screening approximation, not calibrated proof after all prior research.

2021-qualified cells are tested unchanged in 2022. The final cell must pass both years; it is ranked by the worst stress meanR, then strategy and timeframe. If no cell passes, no holdout strategy is selected and no fallback is created. All predeclared 2023 diagnostics are still disclosed. Independent comparison accounts must never be summed into a continuous return.

| Family | Minutes | Applicable symbols |2021 pass|2022 pass|Both pass|Worst stress meanR|
|---|---:|---:|---|---|---|---:|
| V2_CHANNEL_TREND | 1 | 0 | False | False | False | -999.000 |
| V2_CHANNEL_TREND | 5 | 0 | False | False | False | -999.000 |
| V2_CHANNEL_TREND | 15 | 0 | False | False | False | -999.000 |
| V2_CHANNEL_TREND | 30 | 0 | False | False | False | -999.000 |
| V2_CHANNEL_TREND | 60 | 8 | False | False | False | -999.000 |
| V2_CHANNEL_TREND | 240 | 8 | False | False | False | -999.000 |
| V2_FX_RANGE_FAILURE | 1 | 1 | False | False | False | -999.000 |
| V2_FX_RANGE_FAILURE | 5 | 1 | False | False | False | -999.000 |
| V2_FX_RANGE_FAILURE | 15 | 1 | False | False | False | -999.000 |
| V2_FX_RANGE_FAILURE | 30 | 1 | False | False | False | -999.000 |
| V2_FX_RANGE_FAILURE | 60 | 1 | False | False | False | -999.000 |
| V2_FX_RANGE_FAILURE | 240 | 0 | False | False | False | -999.000 |
| V2_COMPRESSION_RELEASE | 1 | 0 | False | False | False | -999.000 |
| V2_COMPRESSION_RELEASE | 5 | 0 | False | False | False | -999.000 |
| V2_COMPRESSION_RELEASE | 15 | 0 | False | False | False | -999.000 |
| V2_COMPRESSION_RELEASE | 30 | 0 | False | False | False | -999.000 |
| V2_COMPRESSION_RELEASE | 60 | 7 | False | False | False | -999.000 |
| V2_COMPRESSION_RELEASE | 240 | 7 | False | False | False | -999.000 |
| V2_TREND_PULLBACK | 1 | 0 | False | False | False | -999.000 |
| V2_TREND_PULLBACK | 5 | 0 | False | False | False | -999.000 |
| V2_TREND_PULLBACK | 15 | 1 | False | False | False | -999.000 |
| V2_TREND_PULLBACK | 30 | 1 | False | False | False | -999.000 |
| V2_TREND_PULLBACK | 60 | 8 | False | False | False | -999.000 |
| V2_TREND_PULLBACK | 240 | 8 | False | False | False | -999.000 |

These labels refer to risk settings. H1/H4 research portfolios place the eight assets on one common signal timeframe. The production default mixes FX M15 with other assets H1, so its complete mixed-timeframe portfolio is not directly validated by these runs.

Default risk settings: 0.75% per-trade risk, 6% aggregate, 8 positions, 5% daily-entry pause, 20% peak drawdown-entry pause, 40% margin budget. Aggressive: 1.5%, 12%, 12 positions, 10%, 30%, 60%. Asset risk scales, class/correlation budgets, minimum contracts and three-day carry reserve remain unchanged. Aggressive results are sensitivity, not selected multipliers.

## Same-data 2023 comparison

V1 original→V1 ready changes only entry priority; V1 ready→V2 ready changes the signal families with the same readiness priority, execution, costs, contracts, data and risk profile. Net below is marked equity P/L from a fresh hypothetical $200 account for each cell. Closed net is in the CSV; PF excludes unresolved positions.

| Minutes | Risk | Cost | Engine/priority | Closed | Open | Net$ | PF | Win% | MaxDD% |
|---:|---|---|---|---:|---:|---:|---:|---:|---:|
| 1 | default | base | V1 original | 274 | 0 | -29.085 | 0.812 | 30.7 | 19.88 |
| 1 | default | base | V1 ready | 274 | 0 | -28.816 | 0.815 | 30.7 | 19.75 |
| 1 | default | base | V2 ready | 12 | 0 | -3.109 | 0.547 | 25.0 | 2.15 |
| 1 | default | stress | V1 original | 0 | 0 | 0.000 | n/a | n/a | 0.00 |
| 1 | default | stress | V1 ready | 0 | 0 | 0.000 | n/a | n/a | 0.00 |
| 1 | default | stress | V2 ready | 0 | 0 | 0.000 | n/a | n/a | 0.00 |
| 1 | aggressive | base | V1 original | 162 | 0 | -40.417 | 0.805 | 30.2 | 29.79 |
| 1 | aggressive | base | V1 ready | 170 | 0 | -40.621 | 0.811 | 30.6 | 29.88 |
| 1 | aggressive | base | V2 ready | 12 | 0 | -6.100 | 0.649 | 25.0 | 5.09 |
| 1 | aggressive | stress | V1 original | 89 | 0 | -5.137 | 0.943 | 34.8 | 11.09 |
| 1 | aggressive | stress | V1 ready | 89 | 0 | -5.137 | 0.943 | 34.8 | 11.09 |
| 1 | aggressive | stress | V2 ready | 0 | 0 | 0.000 | n/a | n/a | 0.00 |
| 5 | default | base | V1 original | 277 | 0 | -18.568 | 0.896 | 32.9 | 19.89 |
| 5 | default | base | V1 ready | 277 | 0 | -18.392 | 0.897 | 32.9 | 19.87 |
| 5 | default | base | V2 ready | 18 | 0 | 1.538 | 1.156 | 38.9 | 2.55 |
| 5 | default | stress | V1 original | 1 | 0 | -0.802 | 0.000 | 0.0 | 0.60 |
| 5 | default | stress | V1 ready | 1 | 0 | -0.802 | 0.000 | 0.0 | 0.60 |
| 5 | default | stress | V2 ready | 0 | 0 | 0.000 | n/a | n/a | 0.00 |
| 5 | aggressive | base | V1 original | 275 | 0 | -25.266 | 0.932 | 34.2 | 29.90 |
| 5 | aggressive | base | V1 ready | 277 | 0 | -26.566 | 0.930 | 34.3 | 30.54 |
| 5 | aggressive | base | V2 ready | 25 | 0 | 4.462 | 1.154 | 40.0 | 5.95 |
| 5 | aggressive | stress | V1 original | 266 | 0 | -4.151 | 0.985 | 35.3 | 19.69 |
| 5 | aggressive | stress | V1 ready | 253 | 0 | -13.147 | 0.951 | 34.4 | 20.92 |
| 5 | aggressive | stress | V2 ready | 0 | 0 | 0.000 | n/a | n/a | 0.00 |
| 15 | default | base | V1 original | 126 | 0 | -39.636 | 0.555 | 24.6 | 19.89 |
| 15 | default | base | V1 ready | 126 | 0 | -39.636 | 0.555 | 24.6 | 19.89 |
| 15 | default | base | V2 ready | 15 | 0 | -9.724 | 0.292 | 13.3 | 4.86 |
| 15 | default | stress | V1 original | 5 | 0 | 0.828 | 1.268 | 40.0 | 1.52 |
| 15 | default | stress | V1 ready | 5 | 0 | 0.828 | 1.268 | 40.0 | 1.52 |
| 15 | default | stress | V2 ready | 0 | 0 | 0.000 | n/a | n/a | 0.00 |
| 15 | aggressive | base | V1 original | 151 | 0 | -50.414 | 0.738 | 28.5 | 29.71 |
| 15 | aggressive | base | V1 ready | 149 | 0 | -50.503 | 0.734 | 28.2 | 29.75 |
| 15 | aggressive | base | V2 ready | 29 | 0 | -12.062 | 0.707 | 27.6 | 8.80 |
| 15 | aggressive | stress | V1 original | 138 | 0 | -54.320 | 0.686 | 26.8 | 29.47 |
| 15 | aggressive | stress | V1 ready | 138 | 0 | -54.180 | 0.687 | 26.8 | 29.40 |
| 15 | aggressive | stress | V2 ready | 5 | 0 | 2.063 | 1.351 | 40.0 | 1.93 |
| 30 | default | base | V1 original | 171 | 0 | -19.110 | 0.832 | 31.6 | 14.93 |
| 30 | default | base | V1 ready | 170 | 0 | -18.418 | 0.837 | 31.8 | 14.67 |
| 30 | default | base | V2 ready | 5 | 0 | 0.484 | 1.159 | 40.0 | 1.58 |
| 30 | default | stress | V1 original | 0 | 0 | 0.000 | n/a | n/a | 0.00 |
| 30 | default | stress | V1 ready | 0 | 0 | 0.000 | n/a | n/a | 0.00 |
| 30 | default | stress | V2 ready | 0 | 0 | 0.000 | n/a | n/a | 0.00 |
| 30 | aggressive | base | V1 original | 147 | 0 | -57.906 | 0.687 | 28.6 | 29.74 |
| 30 | aggressive | base | V1 ready | 146 | 0 | -58.217 | 0.682 | 28.8 | 29.89 |
| 30 | aggressive | base | V2 ready | 14 | 0 | 13.309 | 1.916 | 50.0 | 3.33 |
| 30 | aggressive | stress | V1 original | 61 | 0 | -55.443 | 0.391 | 18.0 | 29.70 |
| 30 | aggressive | stress | V1 ready | 61 | 0 | -55.441 | 0.392 | 18.0 | 29.70 |
| 30 | aggressive | stress | V2 ready | 4 | 0 | 3.807 | 1.932 | 50.0 | 1.70 |
| 60 | default | base | V1 original | 183 | 0 | -19.998 | 0.811 | 31.7 | 11.81 |
| 60 | default | base | V1 ready | 183 | 0 | -19.920 | 0.814 | 31.7 | 11.77 |
| 60 | default | base | V2 ready | 3 | 0 | -0.369 | 0.773 | 33.3 | 1.58 |
| 60 | default | stress | V1 original | 2 | 0 | -1.938 | 0.000 | 0.0 | 0.97 |
| 60 | default | stress | V1 ready | 2 | 0 | -1.938 | 0.000 | 0.0 | 0.97 |
| 60 | default | stress | V2 ready | 0 | 0 | 0.000 | n/a | n/a | 0.00 |
| 60 | aggressive | base | V1 original | 129 | 0 | -57.704 | 0.602 | 28.7 | 29.83 |
| 60 | aggressive | base | V1 ready | 127 | 0 | -57.650 | 0.600 | 28.3 | 29.81 |
| 60 | aggressive | base | V2 ready | 47 | 0 | 10.657 | 1.168 | 34.0 | 7.34 |
| 60 | aggressive | stress | V1 original | 92 | 0 | -58.203 | 0.499 | 23.9 | 30.84 |
| 60 | aggressive | stress | V1 ready | 92 | 0 | -58.203 | 0.499 | 23.9 | 30.84 |
| 60 | aggressive | stress | V2 ready | 7 | 0 | -0.955 | 0.900 | 42.9 | 3.51 |
| 240 | default | base | V1 original | 61 | 1 | -16.570 | 0.555 | 24.6 | 10.33 |
| 240 | default | base | V1 ready | 61 | 1 | -16.285 | 0.563 | 24.6 | 10.19 |
| 240 | default | base | V2 ready | 0 | 0 | 0.000 | n/a | n/a | 0.00 |
| 240 | default | stress | V1 original | 3 | 0 | -2.819 | 0.000 | 0.0 | 1.41 |
| 240 | default | stress | V1 ready | 3 | 0 | -2.819 | 0.000 | 0.0 | 1.41 |
| 240 | default | stress | V2 ready | 0 | 0 | 0.000 | n/a | n/a | 0.00 |
| 240 | aggressive | base | V1 original | 119 | 1 | -45.317 | 0.665 | 27.7 | 26.26 |
| 240 | aggressive | base | V1 ready | 119 | 1 | -45.005 | 0.667 | 27.7 | 26.26 |
| 240 | aggressive | base | V2 ready | 6 | 0 | -3.906 | 0.470 | 16.7 | 1.95 |
| 240 | aggressive | stress | V1 original | 52 | 0 | -22.948 | 0.639 | 30.8 | 11.47 |
| 240 | aggressive | stress | V1 ready | 52 | 0 | -22.948 | 0.639 | 30.8 | 11.47 |
| 240 | aggressive | stress | V2 ready | 0 | 0 | 0.000 | n/a | n/a | 0.00 |

## Cost and asset attribution

This is an accounting decomposition of actual modeled trades, not a separate zero-cost strategy rerun; costs also affect eligibility, size and the resulting price path. Exact modeled closed net=executable gross−commission−carry. Gross before modeled slippage−known entry/exit slippage equals executable gross. Observed entry half-spread is explanatory context already inside executable prices. An intrabar exit spread cannot be recovered from separate OHLC extrema and is left unknown; gap-open spreads are observed. No spread is subtracted twice.

| Minutes | Cost | Symbol | V2 closes | Closed net$ | Exec gross$ | Fees$ | Carry$ | Slip$ | Leading rejection |
|---:|---|---|---:|---:|---:|---:|---:|---:|---|
| 60 | base | AAPLUSUSD | 2 | 0.591 | 0.900 | 0.200 | 0.109 | 0.080 | PREFLIGHT_PLAN_MIN_VOLUME_EXCEEDS_RISK:6 |
| 60 | base | BTCUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | none |
| 60 | base | ETHUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | none |
| 60 | base | LIGHTCMDUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | PREFLIGHT_PLAN_MIN_VOLUME_EXCEEDS_RISK:16 |
| 60 | base | USA500IDXUSD | 1 | -0.960 | -0.960 | 0.000 | 0.000 | 0.045 | PREFLIGHT_PLAN_MIN_VOLUME_EXCEEDS_RISK:67 |
| 60 | base | USDJPY | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | PREFLIGHT_PLAN_MIN_VOLUME_EXCEEDS_RISK:57 |
| 60 | base | XAGUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | none |
| 60 | base | XAUUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | PREFLIGHT_PLAN_MIN_VOLUME_EXCEEDS_RISK:35 |
| 60 | stress | AAPLUSUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | PREFLIGHT_PLAN_MIN_VOLUME_EXCEEDS_RISK:1 |
| 60 | stress | BTCUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | none |
| 60 | stress | ETHUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | none |
| 60 | stress | LIGHTCMDUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | PREFLIGHT_PLAN_MIN_VOLUME_EXCEEDS_RISK:5 |
| 60 | stress | USA500IDXUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | PREFLIGHT_PLAN_MIN_VOLUME_EXCEEDS_RISK:5 |
| 60 | stress | USDJPY | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | PREFLIGHT_PLAN_MIN_VOLUME_EXCEEDS_RISK:49 |
| 60 | stress | XAGUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | none |
| 60 | stress | XAUUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | none |
| 240 | base | AAPLUSUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | PREFLIGHT_PLAN_MIN_VOLUME_EXCEEDS_RISK:3 |
| 240 | base | BTCUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | PREFLIGHT_PLAN_MIN_VOLUME_EXCEEDS_RISK:1 |
| 240 | base | ETHUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | none |
| 240 | base | LIGHTCMDUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | PREFLIGHT_PLAN_MIN_VOLUME_EXCEEDS_RISK:6 |
| 240 | base | USA500IDXUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | PREFLIGHT_PLAN_MIN_VOLUME_EXCEEDS_RISK:18 |
| 240 | base | USDJPY | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | PREFLIGHT_PLAN_MIN_VOLUME_EXCEEDS_RISK:17 |
| 240 | base | XAGUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | none |
| 240 | base | XAUUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | PREFLIGHT_PLAN_MIN_VOLUME_EXCEEDS_RISK:12 |
| 240 | stress | AAPLUSUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | PREFLIGHT_PLAN_MIN_VOLUME_EXCEEDS_RISK:2 |
| 240 | stress | BTCUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | none |
| 240 | stress | ETHUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | none |
| 240 | stress | LIGHTCMDUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | PREFLIGHT_PLAN_MIN_VOLUME_EXCEEDS_RISK:5 |
| 240 | stress | USA500IDXUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | PREFLIGHT_PLAN_MIN_VOLUME_EXCEEDS_RISK:4 |
| 240 | stress | USDJPY | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | PREFLIGHT_PLAN_MIN_VOLUME_EXCEEDS_RISK:17 |
| 240 | stress | XAGUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | none |
| 240 | stress | XAUUSD | 0 | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | PREFLIGHT_PLAN_MIN_VOLUME_EXCEEDS_RISK:6 |

Zero fills are reported as unvalidated trading performance, not zero risk or proof of profitability. Blocked contracts are not resized upward or made artificially cheaper. Asset/regime details for all three comparison engines and both costs remain in v2_summary.json.

## Monte Carlo and diagnostic maxima

80 eligible adaptive/selected runs have 2,000 circular 10-trade-block paths, seed 20261218, with at least 100 realized closes. These paths resample observed R and compound nominal risk; they do not reproduce signal selection, actual volume grids, margin, simultaneous positions, equity-entry pauses or unresolved positions. They are sensitivity diagnostics, not forecast probabilities.

Any highest raw 2023 cells below are reported because all outcomes must remain visible. They were identified after the holdout was opened and cannot replace the prelocked selection.

| Family | Minutes | Risk | Cost | Closed | Marked net$ | PF | MaxDD% |
|---|---:|---|---|---:|---:|---:|---:|
| V2_CHANNEL_TREND | 60 | aggressive | base | 39 | 18.037 | 1.364 | 7.21 |
| V2_TREND_PULLBACK | 30 | aggressive | base | 4 | 9.971 | 5.117 | 1.99 |
| V2_FX_RANGE_FAILURE | 5 | aggressive | base | 25 | 4.462 | 1.154 | 5.95 |
| V2_TREND_PULLBACK | 30 | aggressive | stress | 1 | 4.239 | n/a | 0.40 |
| V2_COMPRESSION_RELEASE | 240 | aggressive | base | 1 | 3.458 | n/a | 0.38 |

## Evidence limits and artifacts

No actual account was connected. Broker fills, minimum grids, commissions, swaps, rejections, native tick order, economic news and forward execution remain unvalidated. Loss limits pause new entries; gaps and existing positions can exceed them. There is no 80% win-rate claim, profit guarantee or deployment approval.

Complete machine-readable outputs: v2_fit_results.json.gz, v2_holdout_results.json.gz, v2_metrics.csv, v2_summary.json, v2_initial_lock.json, v2_selection_lock.json, v2_data_audit.json, v2_run_manifest.json. Failed and zero-trade cells remain included. Old V1 results and source were preserved.

## Reproduce

Use the research-v2 README and pinned quote acquisition workflow. Run the C#18-fixture execution sanity check, then --freeze, independent input validation, --fit, --holdout, and this report generator. Never silently overwrite an initial or selection lock. A new dataset/revision requires a new declared experiment.

