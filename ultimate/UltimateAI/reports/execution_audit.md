# Execution and restart audit

Baseline: `fix/r30-all-session-demo`, commit `33fc6460444af468f818305f3b16cec10b97925b`.
Audit date: 2026-12-18. This document reports code inspection and synthetic regression checks. It does not report broker fills or investment performance.

## R30 findings

R30 already separates transient ledger snapshots from hard faults, removes the prior-journal requirement for a reconciled DEMO restart, and uses broker market hours rather than arbitrary UTC sessions. Those are useful existing improvements. The remaining restrictions below are visible in the baseline source, rather than inferred from unavailable broker logs.

| Existing path | Concrete restriction or failure mode | Replacement handling |
|---|---|---|
| `Ledger()` | Every historical row with another label returns `FOREIGN_HISTORY`. Valid prior bot/manual trades can disable entries. | Reconcile all valid account realized history. Preserve original cash baseline and high water. Current foreign positions require explicit portfolio accounting or an entry hold; never close them automatically. |
| `FxPortfolioPolicy.Rebuild()` | Uses `PositionId` as unique cash-row identity. Multiple legitimate partial closes of one position are rejected. | Use unique closing deal IDs for cash; distinct position IDs across open and closed rows for entry counts. |
| `FxRejectGate` | Second definitive symbol reject pauses that symbol until the next UTC date. | Per-symbol exponential retry delay, capped at 15 minutes. No midnight reset or arbitrary session shutdown. A new attempt still requires a valid current opportunity and all sizing/risk gates. |
| Rejection handling | Technical/ambiguous results permanently hard-latch the account in the running process. | Persist intent before submission. Reconcile the token against both active positions and closed history. A matching receipt releases the hold automatically. No receipt means unresolved execution; elapsed time alone never proves no fill. |
| `Scan()` / `EntryGate()` | A decision bar is consumed before temporary entry failures. The same eligible signal is not naturally reconsidered within its validity window. | Runtime must retain a candidate until its own expiry and use a durable signal key, with confirmed rejection retry and filled-signal deduplication. |
| FX universe/risk | Seven exact FX names, two open positions, 1,000-unit maximum, one USD direction, 30-minute close cooldown, fixed 12–25 pip M15 stop. | The new multi-asset engine must replace these constraints with broker contracts, configurable portfolio risk, exposure controls and strategy-specific exits. Old assumptions must not be reused for CFDs, crypto or stocks. |
| Target planning | `TryAdaptiveTarget` stretches a prior target toward 2.5R to satisfy fixed net floors. | Runtime should select structural/volatility target first, then reject if net economics are insufficient; no arbitrary target extension to manufacture a passing order. |

## Durable execution contract

`ExecutionState.cs` is broker-independent. The cTrader adapter is responsible for calling it with live broker snapshots and saving transitions.

1. Reconcile the complete account snapshot. Failed reads never replace the accepted origin, peak or history.
2. Apply strategy, market, cost, margin, risk and entry-count gates.
3. `TryBegin` creates a deterministic signal/attempt token. Save and flush this prepared state before invoking the broker API. If saving fails, do not submit.
4. Call the single protected order path with that token in its comment.
5. Record a verified returned position as filled. For explicit validation/session/capital rejection, record definitive no-fill and symbol backoff. For timeout, exception, disconnection or technical error, record ambiguity.
6. On every reconciliation, search both active own positions and closed own history for token receipts. A trade may have filled and reached SL/TP before the client reconnects.
7. A receipt for the same token and same position can appear multiple times after partial closes. Multiple distinct position IDs for one token are an integrity fault.
8. On `Positions.Closed`, preserve an expected close until a new final closing deal and matching account cash become visible. Prior partial-close rows do not satisfy this expectation.

`ExecutionCoordinator` never performs broker API operations and never triggers a close. It cannot guarantee execution, atomic server idempotency or a fill. Its role is preventing avoidable repeated submissions and preserving evidence across the adapter's available persistence.

## Restart and history safeguards

- Account identity is stored inside the state. State cannot be moved silently to another account.
- History from previous robot versions is accepted if its identities, times and values are consistent.
- The seed is frozen on the first reconciled snapshot, using a supplied valid original deposit or an explicitly marked inferred origin (`balance − total realized net`). An inferred origin assumes complete account history and no omitted cash adjustments.
- Missing history, stale account values, future broker timestamps, balance changes during a read and temporary close latency cause an entry hold. A later consistent snapshot resumes normally.
- New cash deposits/withdrawals do not silently become trading profit or reset drawdown. They require a reconciled cash baseline; an unsupported cash change remains an explicit reconciliation hold.
- A broker commission or swap correction may change a historical row's net amount. It is accepted only when immutable deal identity is unchanged and the original cash baseline reconciles with the account balance. It cannot reduce the stored realized peak.
- Same-position partial closes are valid. They contribute separate net cash amounts and only one entry toward daily/weekly ceilings.
- A receipt token cache reconstructs same-signal deduplication even when the original intent list is unavailable, provided broker comments/history and stable account identity are available.
- cTrader Cloud LocalStorage does not provide durable disk persistence. A missing state can be rebuilt from available broker history for many properties, but a pending request with no broker receipt cannot be reconstructed reliably after storage loss. Do not claim full restart durability in Cloud. Desktop persistence must be checked by the runtime.

## Verified regression coverage

Command:

```bash
dotnet run --project ultimate/UltimateAI/execution-tests/Tests.csproj -c Release
```

Observed result: **124 synthetic software checks passed**. Tests cover old realized history, a $200 inferred origin after losses, realized high water, account identity, partial closes, missing/delayed history, finalized net corrections, UTC week rollover, open+closed entry counts, pre-send reservations, hard live-account blocking, persisted ambiguous intents, matched receipt recovery, same-signal deduplication, per-symbol rejection recovery, daily/weekly caps, and true duplicate-fill integrity faults. A constructed integration routes completed historical bars through the actual shared strategy engine, cost-aware planner and execution coordinator to a fake broker call; it validates protected submission, definitive rejection/backoff and ambiguous-result handling. Six asset contracts (FX, crypto, metal, energy, index and equity) exercise fractional/integer units, minimum-volume risk and minimum margin rejection. This fake transport is separate from the cTrader broker adapter. A second runner at `runtime-sim/` compile-links the actual production cTrader adapter against a simulated API; its 93 checks passed, including real-runtime dispatch, confirmed-fill collection latency and default non-FX H1/H4 closed-candle isolation. Both runners are software evidence, not broker trades.

These checks use constructed broker DTOs. They do not demonstrate live cTrader callback ordering, actual broker execution, realized profitability, commission schedules or achieved trade frequency. The cTrader runtime and symbol adapters require their own integration and broker DEMO validation.

## Official API references

- [cTrader Automate ErrorCode](https://help.ctrader.com/ctrader-algo/references/Trading/ErrorCode/): timeout, disconnect and technical error descriptions do not specify an authoritative final no-fill guarantee.
- [cTrader Automate TradeResult](https://help.ctrader.com/ctrader-algo/references/Trading/TradeResult/): returned success, error and position must be inspected explicitly.
- [cTrader LocalStorage](https://help.ctrader.com/ctrader-algo/guides/local-storage/): adapter persistence must use the supported storage API and scopes.
- [cTrader Cloud requirements](https://help.ctrader.com/ctrader-algo/documentation/cbots/cloud-requirements/): Cloud storage limitations must be distinguished from Desktop state persistence.
