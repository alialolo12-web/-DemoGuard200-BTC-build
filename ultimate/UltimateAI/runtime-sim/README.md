# Production runtime with a simulated cTrader API

This runner **compile-links the actual production `Runtime.cs`, `Core.cs` and `ExecutionState.cs`**. It replaces only the cTrader host/API with `FakeCAlgo.cs`, a small in-memory test double. Its test subclass invokes the production `OnStart` and `OnTimer`; the production order method invokes the simulated `ExecuteMarketRangeOrder` and receives a simulated `TradeResult`.

The production `.algo` project explicitly lists its source files and does **not** include this shim or test runner. The official SDK build is a separate required verification.

```bash
dotnet run --project ultimate/UltimateAI/runtime-sim/RuntimeSim.csproj -c Release
```

Observed result on 2026-12-18: **93 checks passed**.

## What the simulation verifies

- The production default non-FX H1/H4 profile reaches the actual order call. Replacing both unfinished H1/H4 candles with extreme values leaves the submitted direction, size, SL, TP and token unchanged. The earlier M15/H1 fixtures explicitly select the configurable 15-minute non-FX profile; the Forex default remains M15/H1.
- A completed-bar candidate in the real runtime reaches `ExecuteMarketRangeOrder` with nonzero correctly gridded units, a bounded market range, SL, TP and the persisted request token.
- Seven constructed symbols cover the six asset classes: EURUSD, BTCUSD, ETHUSD, XAUUSD, WTI, US500 and AAPL. The non-default asset fixtures use the configurable aggressive risk setting to verify supported contract handling; this is not a promise that a real $200 account can afford its broker's minimum contract.
- A live-account flag stops the production runtime before any order or close call.
- Valid prior R30 history is included in account reconciliation and does not require a journal-attestation unlock.
- Definitive `NoMoney` responses produce bounded symbol backoff and return to the eligible order route. An uncertain timeout remains held until a matching active or closed broker receipt is observed.
- Active-position and same-bar deduplication prevent duplicate submissions; stopping and restarting with saved state retains protected broker positions.
- A temporary storage write failure before submission produces no broker call and recovers without a false unresolved-send latch.
- A broker fill with favorable price improvement is retained. Missing SL triggers the actual emergency-close path.
- Passing hours, days and broker market closures does not trigger a timed close.
- Delayed original account history holds entries against a known deposit, then resumes automatically when history reconciles.
- Current foreign positions are retained and prevent unmanaged additional exposure.
- A valid returned fill whose position has not yet appeared in the broker collection retains its portfolio reservation. The production runtime does not submit a second asset past a one-position cap while waiting for visibility. This test reproduced a real integration defect before the guard was added and passed after the fix.

## What this does not verify

The bars, broker metadata, quotes, balances, history, costs and callbacks are constructed. No cTrader server is contacted. No actual broker order is submitted. This runner does not establish achievable spreads, margin schedules, real callback timing, trading frequency, net profitability, a win rate, or execution on the user's broker account. It demonstrates the actual adapter's branch and dispatch behavior under controlled API outcomes; broker DEMO validation remains a separate evidence category.
