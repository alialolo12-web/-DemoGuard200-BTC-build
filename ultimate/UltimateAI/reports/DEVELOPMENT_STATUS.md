# Engineering checkpoint — 18 December 2026

Base: R30 33fc6460444af468f818305f3b16cec10b97925b. All earlier folders unchanged.

This branch adds an executable DEMO research engine, not a certified profitable model.
Official cTrader.Automate 1.0.21 compilation has succeeded. Independent execution, history,
pricing and causal-data checks are in progress. Historical model comparisons have negative
outcomes; no profitability, 80% win rate or broker fills are claimed. No broker account is
connected to this development environment.

New live-account gate is unconditional. New entries are constrained by actual contract units,
fees, quote conversion, margin, stop risk, correlation and economic feasibility. Prior valid
history no longer causes a label-specific hard latch. Broker-rejected no-fill orders use
per-symbol retry delays; ambiguous acknowledgements wait for broker receipts to prevent duplicates.

Final results and deliverable status will supersede this checkpoint.
