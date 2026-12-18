# Ultimate AI DEMO V2 — autonomous development checkpoint

Date: 18 December 2026. Base verified with GitHub: `efa48595063e62d66fcdd8a8aa2bdec57391c697`.
Working branch: `feat/ultimate-ai-demo-v2-20261218`. V1 release remains intact.

## Scope and current truth

User authorized code, free public data acquisition, new strategy hypotheses, simulation of default/aggressive risk, continuous saves and a new GitHub release. DEMO-only runtime boundary, protected SL/TP exits, no forced timed exits, broker-aware sizing and no duplicate ambiguous orders remain mandatory. No broker session is connected; verified actual broker trades remain zero.

V1 results remain the baseline: 638 software checks; 765,358 candle records; 210 comparisons; 11 chronological selection folds; zero qualified strategies. All 15 base-cost adaptive portfolio periods lost. We will not relabel those outcomes as success.

## Work in progress

1. Execution: exact-money preflight before ranking, refreshed plan before sending, richer rejection reasons and explicit local broker-evidence exports with cloud log fallback.
2. Strategy: four new fixed causal hypotheses in `StrategiesV2.cs`, shared by production and replay. Preserve `Core.cs` and V1 strategy for comparison. Exact formulas and applicability will be committed before holdout evaluation.
3. Research: audit old source periods; prior EURUSD 2021–2025 analyses disqualify it as a new untouched sample. New public acquisition uses USDJPY M1 plus XAUUSD/XAGUSD/oil/US500/Apple/BTCUSD/ETHUSD H1, 2021–2023. Separate bid/ask, contract/fee assumptions explicit. Acquisition does not evaluate returns.
4. Reserve 2023 until formulas, cost models and chronological selection are frozen. Compare V1 vs V2, default vs aggressive, and source timeframes; do not optimize against holdout outcomes. Publish every result, including failures and zero-trade cells.
5. Produce a new official-SDK .algo, presets, report comparing V1/V2, checksums and a direct verified GitHub Release download.

## Recovery and evidence

The public-data workflow is `.github/workflows/uai-v2-public-data.yml`; no orders, credentials or broker private logs are involved. Artifacts contain source candles and SHA256. Local data stay ignored. Each research manifest must pin source/data and disclose prior access, gaps and modeling assumptions.

Next: finish fixed rules and source tests, retrieve data artifacts, run bounded predeclared evaluations, integrate runtime and export tests, then build/publish the best honest engineering candidate. A negative financial result remains negative; no 80% win rate or profitability guarantee will be claimed.
