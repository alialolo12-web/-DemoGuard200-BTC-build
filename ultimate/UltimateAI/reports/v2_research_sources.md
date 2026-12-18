# V2: predeclared strategy hypotheses and primary sources

Status: fixed hypotheses for prospective chronological validation; no profitability claim. This file and `StrategiesV2.cs` are written before the new evaluation outcomes are opened. The research runner must capture their SHA-256 hashes and freeze its universe, cost assumptions, selection gates and chronological splits before evaluating fresh outcomes. Any later logic correction must be disclosed and must not be represented as an untouched re-test.

## Scope and common contract

Public class: `cAlgo.Robots.UltimateAI.StrategiesV2`. Version: `UAI-2.0-fixed-hypotheses`. Both `Evaluate` overloads match the baseline `StrategyEngine`: completed fast/higher `MarketBar` lists, `AssetKind`, decision time, periods, spread, and optional `out string reason`; output is `IReadOnlyList<Candidate>`. Minimum history is 160 fast bars and 80 higher bars. `StrategyEngine` remains available as the unchanged benchmark.

Exactly four hypotheses are tested. There is no parameter grid, random search, test-period threshold fitting, new leverage choice inside the signal engine, learned confidence score, or fifth rescue hypothesis. Every signal is eligible only after the last candle closes. Lookbacks use completed trading observations, which can span scheduled session gaps. Every candle supplied must be valid, closed and strictly chronological. The latest fast interval must be consecutive; the first bar after a session gap is rejected. Stale fast/higher bars are rejected. Higher intervals must be strictly longer than, and integer multiples of, the fast interval, with a maximum of one day.

Let `TR_t = max(H_t-L_t, |H_t-C_(t-1)|, |L_t-C_(t-1)|)`. `ATR_N(t)` is the arithmetic mean of the last N true ranges; `SMA_N(t)` is the arithmetic mean of closes. `ER_64(t) = |C_t-C_(t-64)| / sum_(i=t-63..t)|C_i-C_(i-1)|`, or zero for a zero denominator. `A = ATR_20(t)`, `Aprev = ATR_20(t-1)`, `Along = ATR_80(t-1)`. Higher trend `T = (SMA_16(h)-SMA_64(h))/ATR_20(h)`; higher slope `S = (SMA_16(h)-SMA_16(h-4))/ATR_20(h)`. A prior N-bar channel includes bars `t-N` through `t-1`, excluding the trigger. Direction `d` is +1 for long and -1 for short. Short rules mirror long rules exactly.

Common gates: positive finite volatility, existing asset-profile maximum ATR/price, spread ≤ 0.12A, current TR ≤ 4Along, A ≤ 2.5Along. Every candidate requires stop ≥ 12 spreads, target ≥ 24 spreads, target/stop between 1.5 and 3.01, and stop ≤ 4max(A,Along). These are transparent price-level screening priors, not estimates of total transaction costs. Actual broker fee, carry, slippage, minimum-lot, minimum-protection, margin, net-dollar target and net reward/risk checks still occur in the existing shared `OrderPlanner`. No size or margin constraint is relaxed by a signal.

Candidate `Score = clamp(0.5 + 0.1 min(3,target/stop) - min(0.1,spread/A),0.1,1)` ranks geometry only; it is neither win probability nor a trained expected return. Ties are resolved by strategy name and direction. Exits are initial SL/TP only. There are no ordinary timed exits, opposite-signal closures, trailing-stop variants or favorable assumptions for ambiguous OHLC paths. Open positions must remain separately marked at a cutoff.

## Fixed applicability and timeframes

| Fast interval | Higher interval used by the shared runtime policy | Forex hypotheses | Crypto / metal / energy / index / equity hypotheses |
|---|---|---|---|
| M1 | H1 | FX range failure | None |
| M5 | H1 | FX range failure | None |
| M15 | H1 | FX range failure; trend pullback | Compression release; trend pullback |
| M30 | H4 | FX range failure; trend pullback | Channel trend; compression release; trend pullback |
| H1 | H4 | Channel trend; FX range failure; trend pullback | Channel trend; compression release; trend pullback |
| H4 | D1 | Channel trend; trend pullback | Channel trend; compression release; trend pullback |

M1 uses the same FX rejection formula and thresholds as M5 through H1. It is included as a falsifiable feasibility test, not disabled by assumption. Coarse source data cannot support claims about sub-hourly fills: obtain that resolution or report the cell as unavailable. A $200 account may produce no economically feasible trade for some contract minima; preserve and explain those refusals.

## H1 — `V2_CHANNEL_TREND`: slower continuation after a new channel break

Long setup: T ≥ 0.50, S > 0, ER_64 ≥ 0.25, and C_t-C_(t-128) ≥ 2A. Close must exceed the previous 64-bar high by more than 0.10A and at most A; body C_t-O_t ≥ 0.25A; close lies in the upper 30% of the current range. To avoid firing on every consecutive new high, the preceding close must be at or below the 64-bar high calculated as of t-2. Short setup is symmetric. Stop = 2.5A; target = 7.5A (3R).

Economic rationale: look for continuation across two distinct horizons while avoiding repeated entries on an already-running short candle impulse. This is an extrapolation of broader trend evidence and conditional-order mechanisms, not a replication of monthly time-series momentum. Fixed longer lookbacks and wider protection reduce noise sensitivity relative to the old six-bar momentum/20-bar channel; whether they improve net expectancy is left to validation. Applies to Forex H1/H4 and the other known classes M30/H1/H4.

## H2 — `V2_FX_RANGE_FAILURE`: rejection of a range boundary

Forex only, M1/M5/M15/M30/H1. Require ER_64 ≤ 0.25 and |T| ≤ 0.65. Prior 48-bar channel width must be between 4A and 16A. Previous close is inside that channel. For a long, the trigger low sweeps at least 0.10A below the previous low; its close recovers at least 0.20A inside the old band but remains within its lower 40%; body ≥ 0.10A. Stop = max(1.25A, close-trigger-low+0.25A), capped at 2.5A. Target is the prior channel midpoint; reject if target < 1.5 stop or the common cost/geometry gates fail. Short rule mirrors this at the old high.

Economic rationale: a rejected excursion is different from buying any negative z-score. It explicitly demands failure to remain outside a previously observed range, then requires enough room to the midpoint after costs. Published support/resistance evidence concerns supplied market levels, not this rolling-extreme proxy; applying it here is an explicitly unproven inference. The same normalized formula handles JPY quotes without hardcoded pip sizes.

## H3 — `V2_COMPRESSION_RELEASE`: expansion after a contracted state

Non-Forex known classes only, M15/M30/H1/H4. Require ATR_10(t-1) ≤ 0.75Along and prior 20-bar channel width ≤ 6Along. For a long, the higher close must be at or above its SMA_64; the current close must break the prior 20-bar high by >0.10Aprev and ≤1.25Along, with no breakout on the immediately preceding close relative to its own prior 20-bar channel. Current TR is between 1.2Aprev and 3Along. Body is at least half the current range and close is in its upper quarter. Stop = 2.25Along; target = 6.75Along (3R). Shorts mirror these conditions.

Economic rationale: normalize risk to a longer pre-breakout volatility estimate so a quiet window cannot create an artificially tiny stop. A compression state does not forecast direction by itself; direction comes only from the observed break and higher close. Volatility persistence research motivates conditioning on volatility, but does not establish profitability for this particular pattern or justify forecasting expansion from every quiet period.

## H4 — `V2_TREND_PULLBACK`: contained retracement followed by a reclaim

All known classes at M15/M30/H1/H4. Long requirements: T ≥ 0.75, S > 0, ER_64 ≥ 0.30, fast SMA_16-SMA_64 ≥ 0.50A, and close > SMA_64. The preceding close is at/below its SMA_16; current close reclaims current SMA_16. The last three-bar pullback must move at least 0.50A against the trend (C_(t-1)-C_(t-4) ≤ -0.50A), and ATR_6(t-1) ≤ 1.15Aprev. Trigger body is between 0.20A and 1.5A. Stop = max(1.75A, distance from entry reference to the previous three-bar extreme + 0.25A), capped at 3.5A. Target = 2.5 stop. Short rule mirrors the long.

Economic rationale: buy a recovery within an already-established trend rather than the first large impulse. Unlike the channel rule, this requires an adverse retracement and a fresh reclaim; unlike range failure, it requires a strong higher trend. There is no claim that the cited literature specifically validates this exact pullback construction.

## Primary sources and what they establish

1. **Moskowitz, Ooi and Pedersen (2012), “Time series momentum,” Journal of Financial Economics.** [Published paper](https://www.sciencedirect.com/science/article/pii/S0304405X11002613), [authors' original-paper data at AQR](https://www.aqr.com/insights/datasets/time-series-momentum-original-paper-data). Finds time-series persistence over one to twelve months across 58 futures/forward instruments. This is a rationale to investigate slower trend behavior, not direct evidence for intraday retail CFD profitability or the constants above.
2. **Carol Osler (2000), “Support for Resistance: Technical Analysis and Intraday Exchange Rates,” Federal Reserve Bank of New York.** [Official paper page](https://www.newyorkfed.org/research/epr/00v06n2/0007osle.html). Tests support/resistance levels supplied by six firms and finds predictive information about intraday trend interruptions, varying by firm and currency. It does not establish that a rolling channel earns profits after current broker costs.
3. **Carol Osler (2001; published 2003), “Currency Orders and Exchange-Rate Dynamics,” Federal Reserve Bank of New York staff report 125.** [Official paper page](https://www.newyorkfed.org/research/staff_reports/sr125.html). Uses bank orders to explain both reversal near levels and continuation after levels are crossed. This supports treating rejected breaks and accepted breaks as different hypotheses; the robot does not observe the underlying order book.
4. **Neely and Weller (2003), “Intraday technical trading in the foreign exchange market.”** [Published primary study](https://www.sciencedirect.com/science/article/pii/S0261560602001018), [Federal Reserve working paper](https://s3.amazonaws.com/real.stlouisfed.org/wp/1999/99-016.pdf). Finds no excess returns for its learned intraday rules after realistic costs and hours, despite some predictability. This motivates cost-sensitive acceptance and preserving negative M1/M5 outcomes; it is not a proof that every future intraday strategy fails.
5. **Robert Engle (2003), “Risk and Volatility: Econometric Models and Financial Practice,” Nobel lecture.** [Official lecture](https://www.nobelprize.org/uploads/2018/06/engle-lecture.pdf). Describes conditional volatility estimation from past data. Used only to motivate state-dependent risk normalization, not to assert that a quiet period necessarily breaks out or that ATR is an estimated ARCH model.
6. **Bailey, Borwein, López de Prado and Zhu (2017), “The Probability of Backtest Overfitting.”** [Author university repository](https://scholarworks.wmich.edu/math_pubs/42/), [UC repository](https://escholarship.org/uc/item/4w1110bb). Explains why selecting among many backtests can create false discoveries and why ordinary holdouts can be unreliable after repeated strategy search. This research uses a bounded hypothesis count and a frozen chronological decision rule; it does not claim that one new holdout eliminates overfitting risk.

Sources were looked up directly from the journals, author/university repositories and official institutions during this design pass. No source supplies a guaranteed-return strategy, and no formula above is represented as verbatim published trading code.

## Online/ridge ML decision: not activated

The archived baseline has no profitable walk-forward qualifier, a limited number of independent trades in several classes, correlated trades, and labels revealed only at SL/TP closure. Fitting a ridge gate to those selected fills would learn on a censored sample (the engine and affordability gates decided which setups could become trades); fitting on every prospective signal would require independently tracked shadow outcomes and overlap-aware validation. An online update must never use an unresolved trade's eventual outcome before it closes.

Ridge regularization can reduce coefficient variance; it does not provide a missing economic edge or remove selection bias, nonstationarity and costs. Adding it now creates another model family and tuning choices before a simpler causal signal has passed an independent comparison. Therefore no ML gate, synthetic training set, LLM prediction, or “AI confidence” is activated in V2. A later study would need a predeclared feature/label set, strictly delayed labels, training-only normalization, a fixed regularization rule, and an ablation against the same ungated strategy on untouched dates, after all costs. The existing online selector's closed-trade statistics should be described accurately as adaptive heuristics, not presented as a newly trained predictive model.

## Interpretation boundary

Full financial acceptance belongs to the separate, predeclared chronological evaluation. Record all four families, unavailable timeframe cells, zero-trade scenarios, base/stress costs, observed gross/fee/carry decomposition, and unresolved positions. A better historical result, a passing software test, or an order accepted by a demo broker does not establish future profitability. No threshold in this file may be silently edited after inspecting fresh outcomes.
