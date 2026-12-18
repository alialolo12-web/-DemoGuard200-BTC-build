# Bounded V2 research — historical model only

This harness compiles the production Core.cs, StrategiesV2.cs and ExecutionPlanning.cs directly. It extends the corrected V1 execution replay, retaining its OrderPlanner, downward contract normalization, costs, gap/SL/TP logic and prohibition on ordinary timed exits. No broker account or order endpoint is used.

## Frozen scope

Public Dukascopy separate bid/ask candles cover 2021-01-01 inclusive to 2024-01-01 exclusive:

- USDJPY M1 is the only subhourly input and supports M1, M5, M15, M30, H1 and H4.
- XAUUSD, XAGUSD, LIGHTCMDUSD, USA500IDXUSD, AAPLUSUSD, BTCUSD and ETHUSD use H1 inputs and support H1/H4.
- Higher periods are shared with runtime: M1/M5/M15→H1, M30/H1→H4, H4→D1.
- A higher candle exists only when every constituent source candle is contiguous and complete. No interpolation or synthetic quote side is supplied.

A metadata-only check of 2021–2022 timestamps found AAPL had 17,096 H1 rows, 716 days with quotes, 692 complete 24-hour daily groups and 4,272 complete H4 groups. The remaining 24 days had 20 or 21 hours. Thus H4 equity history is not automatically unavailable: this provider includes many inactive/weekend candles. Flat candles do not establish the user's broker trading session or actual liquidity. Incomplete groups are skipped, and report eligibility states distinguish inadequate history, no applicable pattern, cost/risk rejection, open-only positions and modeled closes.

These are six asset classes represented by eight symbols, not every asset at every timeframe. M1 and M5 use the fixed FX range family where applicable; costs, signal conditions and contract affordability can legitimately leave zero trades.

EURUSD was excluded before outcomes because the repository already contains EURUSD 2021–2025 five-year and longer-horizon audits. Prior V10/V11 studies also accessed GBPUSD/AUDUSD 2023. The selected USDJPY and seven cross-asset 2021–2023 cells were not found in documented prior project inputs. This is not a certification of independence from all market knowledge or undocumented research. Source and prior-overlap evidence are recorded in protocol.json and v2_data_audit.json.

The quote acquisition is pinned to dukascopy-node@1.52.0. See acquire.yml and the published .github/workflows/uai-v2-public-data.yml. The actual data run is:

https://github.com/alialolo12-web/-DemoGuard200-BTC-build/actions/runs/50235066015

Raw CSV files remain excluded from Git. Download the eight uai-v2-* artifacts, placing USDJPY files in data/m1 and the other fourteen CSV files in data/h1. Preserve side names and verify SHA256. The complete frozen run requires exactly sixteen CSV files; a missing instrument is an error, never a silent universe reduction.

## Reproduce

Use .NET 6 and Python 3.10+ standard library. From the repository root:

~~~bash
dotnet build ultimate/UltimateAI/research-v2/ResearchV2.csproj -c Release
dotnet ultimate/UltimateAI/research-v2/bin/Release/net6.0/ResearchV2.dll --selftest
dotnet ultimate/UltimateAI/research-v2/bin/Release/net6.0/ResearchV2.dll --freeze ultimate/UltimateAI/research-v2
python3 ultimate/UltimateAI/research-v2/validate_data.py ultimate/UltimateAI/research-v2
dotnet ultimate/UltimateAI/research-v2/bin/Release/net6.0/ResearchV2.dll --fit ultimate/UltimateAI/research-v2
dotnet ultimate/UltimateAI/research-v2/bin/Release/net6.0/ResearchV2.dll --holdout ultimate/UltimateAI/research-v2
python3 ultimate/UltimateAI/research-v2/build_report.py ultimate/UltimateAI/research-v2
~~~

The executable refuses to replace an existing initial lock, completed fit result, fit selection or holdout result. It verifies all sixteen source CSV hashes and all linked strategy/execution/protocol hashes before each stage. Fit parsing stops before 2023 prices; 2023 is evaluated only after the fit result hash and deterministic selection are locked. Input structural validation may inspect frozen 2023 OHLC validity, timestamps and spreads but performs no signals, performance scoring or selection.

The 18 synthetic fixtures are execution sanity checks, not historical samples. They cover fill acceptance, adverse ambiguous bars, costs, unresolved positions, gaps, minimum volume, limits, duplicate protection, exact cost attribution and the corrected stale-symbol marking/carry case. Separate strategy tests cover V2 formula causality and scale behavior.

Every year/cell starts an independent hypothetical $200 comparison account. There are 336 fit/confirmation result cells and 168 held-out diagnostic cells: seven arms × six timeframes × two risk presets × two cost profiles × three years. Do not add these accounts into one continuous return or reset an actual account based on them.

## Selection and multiple comparisons

Four frozen strategy families × six timeframes create 24 declared slots. Under the acquired universe only 13 are applicable: channel H1/H4; FX range M1/M5/M15/M30/H1; non-FX compression H1/H4; pullback M15/M30/H1/H4. The other 11 are unsupported combinations, not losing strategies. Keeping 24 in the multiplicity denominator is conservative. Only these fixed cells can qualify. The three adaptive controls are diagnostic benchmarks. There is no fitted parameter grid, per-symbol selection or risk-profile optimization.

Only the default preset selects. Each cell must separately pass both costs in 2021 and again in 2022:

- At least 100 closed trades and ten complete blocks of ten trades.
- Positive marked equity P/L and mean realized R.
- Profit factor at least 1.20 at base costs and 1.05 at stress costs.
- Maximum modeled drawdown at most 20%.
- MeanR − 3.30 × standard error of nonoverlapping ten-trade block means is positive.

The block bound is a conservative Gaussian screening approximation for the 48 family/timeframe/cost comparisons in each year. Dependence, nonnormal tails and all earlier project experiments prevent treating it as calibrated statistical proof.

2021 qualification is evaluated as an unchanged walk-forward choice in 2022. Final eligibility requires the same cell to pass separately in both years. Rank eligible cells by the minimum stress meanR across the two years, then strategy ordinal and timeframe ascending. If no cell passes, the selected strategy remains null and selected-policy holdout orders are zero. No losing holdout can select a fallback.

All predeclared 2023 diagnostic cells are retained. A post-holdout maximum is explicitly labeled descriptive and cannot replace the prelocked choice.

## Fixed risk, contracts and costs

Default/aggressive here label risk settings on separate common-timeframe comparison portfolios. H1/H4 combine eight assets at the same timeframe; production default FX M15 plus other assets H1 is a different mixed-timeframe portfolio and is not directly replayed here.

Default risk is 0.75% per trade, 6% total, 4% class, 3% correlated, eight positions, 5% daily-entry pause, 20% peak-drawdown-entry pause and 40% margin budget. Aggressive uses 1.5%, 12%, 8%, 6%, twelve positions, 10%, 30% and 60%. Existing asset risk scales and correlation policy remain in force. No 3% profile or upward volume relaxation is introduced.

Minimum and step units match the original model: FX 1,000; BTC 0.001; ETH 0.01; gold 1 ounce; silver 50 ounces; oil 10 barrels; index 0.1 USD/point; equity one share. Illustrative leverage is FX100, crypto2, gold20, silver10, oil10, index20, equity5. These are modeling proxies, not the user's broker metadata.

The previous exact cost formulas remain in Series:

- FX: observed bid/ask; round-trip $7/$10 per 100,000 units; adverse slippage 0.1/0.4 pip per side; carry 1/2 pip per calendar day; stress adds one pip spread.
- Crypto: observed bid/ask; 10/20 basis points round-trip fee; 2/5 basis points adverse slippage per side; 5%/10% annualized carry; stress adds 15 basis points spread.
- Other classes: observed bid/ask; stress adds two basis points spread; slippage is max(two ticks, 0.5/2 basis points); carry 8%/12% annualized.
- Equity round-trip fee is max($0.10, $0.02/share) base and max($0.20, $0.04/share) stress. Other noncrypto CFD classes use the previous spread-only commission assumption.
- Three calendar days of carry remain reserved at planning, minimum net target is $0.50 and minimum net reward/risk is 1. No target extension manufactures a trade.

Actual modeled carry is still charged on elapsed calendar days, including gaps. No ordinary timed or boundary liquidation is added; unresolved positions remain open and affect equity separately from closed PF and balance.

## Pre-outcome execution correction

Independent review found an inherited V1 simulator issue before any new outcomes: when another instrument supplied the current synchronized frame, an absent symbol could be marked back at its old opening quote and its carry clock could stop at its last quote timestamp.

Both V1 and V2 in this experiment now use the last already-known close for absent instruments, current-frame open for instruments present, and the current valuation clock for carry. Reserved risk and margin use the same causal marks. A next-day absent-symbol fixture verifies the known close minus one day of carry. Old report files are preserved; their numbers are not rewritten.

## Attribution and controls

V1_ADAPTIVE_ORIGINAL_PRIORITY preserves the old quality/performance priority on the new data. V1_ADAPTIVE_READY_PRIORITY uses the same V1 signals with the new affordable-plan priority. V2_ADAPTIVE_READY_PRIORITY changes to the V2 signals with that same priority. All three share the corrected execution, costs, risk presets and data. This separates the priority effect from the signal-family effect.

The decomposition below is accounting for the actual modeled trades, not a rerun of a zero-cost strategy. Costs also affect which setups become trades, their size and their execution paths.

For each newly modeled trade:

- Executable gross includes actual modeled executable entry/exit prices and slippage.
- Gross before modeled slippage minus the recorded slippage effect equals executable gross.
- Executable gross minus commission and carry equals net.
- Entry half-spread is observed context already inside executable prices.
- Gap-open exit half-spread is observed; intrabar exit half-spread cannot be identified from separate candle extrema and remains null.

Do not subtract spread a second time. The old V1 result JSON lacked explicit gross/fee/carry telemetry; those missing fields are not invented. The new same-data V1/V2 controls provide the comparison.

## Outputs and limits

Reports include v2_fit_results.json.gz, v2_holdout_results.json.gz, v2_metrics.csv, v2_summary.json, v2_research_report.md, v2_initial_lock.json, v2_selection_lock.json, v2_data_audit.json and v2_run_manifest.json. Raw results contain all closed model trades, every failed/zero-trade cell, open counts, marked equity, funnel rejections, block statistics and eligible Monte Carlo diagnostics.

Monte Carlo uses 2,000 circular ten-trade-block paths and seed20261218 only with at least 100 realized closes for adaptive controls and any frozen selected holdout candidate. It compounds nominal risk, not the full actual contract/margin/entry-pause path, and excludes unresolved trades. It is a sensitivity diagnostic, not a forecast probability.

Third-party OHLC cannot reproduce native tick ordering, broker rejections, swaps/fees, economic news or intrabar synchronized account extremes. Stop-first and worse-open gap execution are conservative assumptions, not a guarantee. Margin stopout is not fully emulated. Risk limits pause entries and can be exceeded by gaps or existing exposure.

Actual broker orders and native cTrader backtests remain zero. These results do not establish an 80% win rate, guaranteed profits or permission to deploy.

## Permanent full outcome archives

The two complete result gzip files are permanent assets of [V2 release](https://github.com/alialolo12-web/-DemoGuard200-BTC-build/releases/tag/ultimate-ai-demo-v2-20261218) and are included under reports/ in its ZIP. Compact metrics, summaries, locks and digests are tracked in Git; raw quote CSVs and duplicate uncompressed outcomes are excluded. The release workflow restores exactly the frozen gzip bytes from CI artifact17199498819 and checks the archive and result SHA256 before packaging; it never repeats the financial experiment. BUILD_MANIFEST.json and PACKAGE_CONTENTS_SHA256.txt record final source and package identities. Reproduction scripts target the Git repository layout; the source/ project inside the ZIP can be built independently with .NET6 and the pinned official SDK.
