# Final engineering and research status — 18 December 2026

Base: R30 `33fc6460444af468f818305f3b16cec10b97925b`. Earlier source folders remain unchanged.
Delivery branch: `feat/ultimate-ai-demo-20261218`.

This is a DEMO-only engineering/research candidate, **not a financially qualified strategy**.
The official cTrader SDK compiles the executable. Local evidence contains 394 retained
regression assertions and 244 new execution, core-review, production-runtime API-simulation
and replay-sanity assertions. The release workflow reruns those checks and embeds its
commit and artifact SHA-256 in `BUILD_MANIFEST.json`; CI is the authority for publication.

The final historical study contains 765,358 real candle records, 210 comparisons and
11 walk-forward folds. No strategy qualified. All 15 base-cost adaptive portfolio periods
lost money. Some declared minimum gold, silver and oil contracts did not fit the $200
risk budget. All negative results and earlier fidelity-correction evidence are retained.

Verified broker trades: 0. Native cTrader backtests: 0. No broker session is connected.
The production runtime reaches its order API in a simulated host, which is distinct
from a real broker receipt. Actual symbol metadata, fees, margin and execution remain
subject to DEMO environment validation. The live-account gate is unconditional.

Read [Ultimate_AI_Trading_Report_AR.md](Ultimate_AI_Trading_Report_AR.md),
[research_performance.md](research_performance.md), [acceptance_matrix.md](acceptance_matrix.md)
and the release's build manifest and CI logs for final evidence and limits.
