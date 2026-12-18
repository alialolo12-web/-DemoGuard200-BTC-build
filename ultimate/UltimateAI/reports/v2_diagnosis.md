# Why the archived V1 strategies lost, and what V2 changes

## Evidence boundary

This is a diagnosis of the already-completed study, not another backtest. It reads [the archived results](research_results.json.gz), [the existing performance report](research_performance.md), and the unchanged baseline `StrategyEngine` and `OrderPlanner` in [Core.cs](../Core.cs). The uncompressed JSON SHA-256 is `946d2b723feb36cfec045c82e0b519e48110ec11e3d66358a8208307a8c83dc3`. The exact summary can be reproduced with `python strategy-tests/diagnose_v1.py` from `ultimate/UltimateAI`; the helper accepts the compressed archive when the uncompressed copy is absent.

Unless explicitly stated otherwise, the calculations below select `profile=base` and `arm=ADAPTIVE_ALL`: 15 independently initialized comparison accounts, 2,564 modeled fills, 2,560 closed trades and four unresolved positions. The pooled trade statistics diagnose recurring behavior. Summed dollar P&L is **not** a continuous $200 account return, and these trades are not independent statistical observations. This excludes the six single-arm comparison accounts to avoid counting their alternative trades as extra evidence for the same adaptive portfolio.

All 15 base-cost adaptive comparisons ended with negative marked equity P&L. None of the 11 archived walk-forward training folds produced a qualifying strategy. The median maximum drawdown across the base adaptive comparisons was 19.80%; the strategy approached its entry-pause risk limit repeatedly. A drawdown entry pause does not cap the eventual loss of already-open positions or guarantee protection through gaps.

## 1. The realized payoff mix did not pay for the losses

| Pooled base adaptive diagnostic | Value |
|---|---:|
| Closed trades | 2,560 |
| Positive / negative closes | 761 / 1,799 |
| Win rate after modeled costs | 29.73% |
| Mean positive net close | $1.6117 |
| Mean negative net close, magnitude | $0.9175 |
| Realized average win/loss ratio | 1.7567 |
| Break-even win rate at those realized payoff sizes | 36.28% |
| Net profit factor | 0.7431 |
| Mean R per closed trade | -0.1504R |
| Mean net result per closed trade | -$0.1656 |
| Median holding time | 4.75 hours |

The break-even calculation is `meanLoss/(meanWin+meanLoss)`. It is descriptive: 36.28% would break even only if the same average win and loss sizes persisted. It is not a forecast, confidence interval, or required future hit rate under a different sizing policy. The archived 29.73% rate was materially below that level.

The four main continuation labels did not provide four independent economic edges. In the baseline source they share short moving-average/ATR features and higher-timeframe alignment; the old momentum measures six fast bars and the old breakout looks back 20 bars. Reweighting closely related losing entries, increasing the daily cap, or increasing risk does not establish a positive expected payoff. This motivates testing slower continuation and structurally distinct rejected-break/volatility-state patterns rather than merely renaming the old indicators.

## 2. Ordinary stop exits dominated; ambiguous bars were uncommon

| Recorded exit | Closed trades | Share | Pooled net P&L diagnostic |
|---|---:|---:|---:|
| Ordinary STOP | 1,780 | 69.53% | -$1,627.51 |
| GAP_STOP | 11 | 0.43% | -$15.95 |
| BOTH_TOUCHED_STOP_FIRST | 8 | 0.31% | -$7.07 |
| Ordinary TARGET | 756 | 29.53% | $1,219.82 |
| GAP_TARGET_CAPPED | 5 | 0.20% | $6.70 |

All stop-related exits together account for 70.27% of closes. Both-protection-hit ambiguity occurs in only eight closed trades. Thus the archives do not support blaming the broad failure on a large number of stop-first tie-break decisions. The simulator's conservative ordering and adverse gap handling should remain. The 11 gap stops averaged approximately -1.24R, illustrating that a stop-distance budget is not an absolute loss guarantee.

Widening a stop alone is not an improvement: it changes hit probabilities, reduces position size at fixed risk, changes target reachability, and may make the minimum volume unaffordable. V2 pairs any different stop geometry with a predeclared entry hypothesis and tests it unchanged. It never widens a stop merely to satisfy a broker minimum.

## 3. Losses appeared across strategy labels and market groups

These rows group trades inside the adaptive comparisons; they are not the standalone-arm experiments.

| Baseline strategy | Closes | Net PF | Mean R | Win rate | Median holding hours | Pooled net diagnostic |
|---|---:|---:|---:|---:|---:|---:|
| TREND | 840 | 0.736 | -0.146 | 28.45% | 4.00 | -$143.75 |
| BREAKOUT | 559 | 0.651 | -0.219 | 27.55% | 4.00 | -$132.54 |
| PULLBACK | 842 | 0.819 | -0.105 | 32.07% | 5.25 | -$97.55 |
| MEAN_REVERSION | 214 | 0.617 | -0.249 | 26.64% | 3.38 | -$48.76 |
| MOMENTUM | 105 | 0.977 | 0.012 | 39.05% | 11.00 | -$1.40 |

SCALP has no fills in these M15/H1 source configurations. That is lack of evidence for the scalp rule, not proof of profitable or unprofitable M1/M5 behavior. The new research explicitly includes a fixed FX range hypothesis on M1 and M5 where appropriately resolved source data are available.

MOMENTUM's small positive mean R coexists with negative total dollars because sizes/risk amounts vary. Selecting it solely on mean R would ignore an unfavorable dollar result, few trades, and the failed cross-cost qualification. Among 90 base single-arm/phase combinations, 75 had closes and only five had positive marked P&L; favorable isolated combinations do not override the absence of walk-forward qualifiers.

| Dataset group | Closes | Net PF | Mean R | Median holding hours |
|---|---:|---:|---:|---:|
| Historical FX | 538 | 0.572 | -0.244 | 1.75 |
| Recent FX | 623 | 0.745 | -0.128 | 1.75 |
| Crypto exchange proxy | 797 | 0.842 | -0.107 | 11.00 |
| Multi-asset CFD scenarios | 602 | 0.767 | -0.146 | 8.00 |

Every group has negative pooled net expectancy. The existing FX results are particularly weak and have short median holding times relative to the underlying 15-minute bars. This does not establish negative **gross** expectancy or prove that more holding time would help; the needed cost decomposition is missing, as described below.

## 4. Regime labels were not a ready-made profitable selector

| Recorded regime | Closes | Net PF | Mean R | Pooled net diagnostic |
|---|---:|---:|---:|---:|
| TREND | 1,504 | 0.748 | -0.141 | -$246.16 |
| TRANSITION | 566 | 0.678 | -0.195 | -$123.23 |
| RANGE | 395 | 0.710 | -0.189 | -$70.67 |
| MIXED | 95 | 1.333 | 0.123 | $16.06 |

The positive MIXED slice is a retrospective discovery from only 95 closes across comparison accounts. Switching the robot to MIXED-only after inspecting these outcomes would introduce a new fitted hypothesis. No such switch is activated. V2 uses distinct, explicit directional/range/volatility requirements, which are frozen before the fresh validation; a favorable retrospective label is not reused as a claimed independent result.

## 5. Cost and affordability constraints bound the usable opportunity set

The 765,358 archived adaptive symbol/bar scans produced 60,545 candidate signals across arms. The selected-candidate funnel reconciles exactly:

| Candidate disposition | Count | Share of candidates |
|---|---:|---:|
| Accepted modeled fill | 2,564 | 4.23% |
| Minimum volume exceeds risk | 40,510 | 66.91% |
| Existing position in the same symbol | 7,302 | 12.06% |
| Weak arm from already-closed outcomes | 7,159 | 11.82% |
| Net reward/risk too small | 2,128 | 3.51% |
| Net dollar target too small | 750 | 1.24% |
| Minimum volume exceeds margin | 56 | 0.09% |
| Price drift after signal | 48 | 0.08% |
| Portfolio/class/correlation budget | 27 | 0.04% |
| Margin budget | 1 | <0.01% |

The scan-level spread/ATR gate rejected 253,249 scans (33.09%) before candidate construction. These are a different denominator from the candidate table and must not be added to it. Under the higher stress costs, the adaptive portfolios made only 287 fills in total versus 2,564 under base costs. A smaller stress dollar loss can therefore reflect fewer accepted trades and a different sample; it does not mean that fees improve an identical trade path.

At the stated $200 balance and representative contracts, gold, silver and oil had zero base fills across the four CFD segments, with 1,733, 671 and 849 minimum-risk rejections respectively. The index and Apple had only 33 and 22 fills. These figures come from the archived per-symbol funnels and existing performance report. They establish affordability/data limitations under those modeled contracts, not universal claims about every broker's minimum size.

For that reason the new signal engine cannot create affordability by shrinking below a broker minimum, discarding commissions, hiding carry, boosting risk after a losing run, or manufacturing a farther target. Wider stops can further reduce fill feasibility. This is a tradeoff the new comparison must report, including zero-trade results.

## 6. Gross expectancy versus fees cannot be recovered honestly from this archive

Each archived closed-trade record contains `symbol`, `strategy`, `regime`, `entry`, `exit`, `net`, `r`, and `reason`. It does not retain units, execution prices, gross price P&L, commission, carry, spread drag or slippage drag separately. The cost-model configuration states how fees were modeled, but without per-trade units/prices it does not determine the realized aggregate cost.

Consequently this diagnosis **cannot** quantify how much of the -$424.00 pooled closed-net diagnostic came from weak gross price prediction versus fees, spread, slippage or carry. It would be misleading to state either that fees explain all losses or that gross trading was negative. Reconstructing that would require another full replay or a more detailed archived ledger; this task intentionally avoids repeating the known full backtests. The new runner should retain gross, commission and carry totals and state which spread/slippage effects are already embedded in fill prices so those costs are not subtracted twice.

There is also no claim that adding more trades will meet a dollar profit target. A minimum *planned net target* is a geometry and affordability condition, not positive expected value: expected value additionally depends on the unknown distribution of outcomes.

## V2 design response and what remains to be tested

The [predeclared research design](v2_research_sources.md) describes exactly four new signal families and their primary sources: 64/128-bar channel continuation, FX range rejection, volatility-compression release, and a contained trend pullback. They have specialized applicability across M1, M5, M15, M30, H1 and H4; use only closed bars; preserve the shared order planner; and close normally only through initial SL/TP. An optional hourly/daily horizon is not treated as a free fix for fees because it can increase carry and the risk of gaps.

No online/ridge ML gate is activated. The old `ArmPerformance` logic records closed-trade R and applies a simple confidence-bound weakness rule; that is an adaptive statistical heuristic, not a new trained predictive model. Sparse class samples, overlapping positions and fill-selection bias would make an immediate ML gate difficult to validate. A later ML experiment would need shadow outcomes for all prospective candidates, strictly delayed labels and a frozen comparison with the ungated rule. The present effort instead spends its limited testing budget on four explicit alternatives and honest fresh chronological evaluation.

The new shared source passed **165 focused engineering checks** on its first compiled test run: all four long/short synthetic triggers, price-scale invariance, six timeframe applicability boundaries, invalid/unfinished/stale history, quote rejection and exact `OrderPlanner` acceptance/refusal behavior. The artificial fixtures are for software correctness only. They are not extra market trades and supply no profitability evidence. The frozen `StrategiesV2.cs` SHA-256 is `ec8eccea29b244c2e086f5a473bbb7662c741c8cff3be4b8688490892e52ada8`; no signal formula was adjusted to pass a market outcome.

Financial acceptance remains an open empirical question at this design checkpoint. It belongs to the separately frozen development/confirmation/held-out comparison under base and stress costs, with the unchanged V1 baseline and all unfavorable results retained.

### Workspace interruption note

The strategy and 165-check C# test suite were saved and executed successfully before the local executor became unavailable. This diagnosis was drafted from the already-inspected archive during that interruption and preserved through repository blob creation; its analytical helper was reconstructed for reproducibility. After local access resumed, the helper executed successfully and reconciled the archive hash, 2,564 fills / 2,560 closes / four unresolved positions, zero walk-forward qualifiers, and all 60,545 selected-candidate dispositions. The archive statistics themselves were computed successfully before the interruption. No financial outcome is claimed for an unfinished run.
