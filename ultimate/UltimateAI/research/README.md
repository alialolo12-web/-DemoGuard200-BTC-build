# Shared-source quantitative replay

This is a historical model, not native cTrader backtesting and not a broker account.
It compiles the production `../Core.cs` directly and compares all six fixed signal
families and the causal adaptive combination. Every result, including failures,
is retained in `../reports/research_results.json` and `research_metrics.csv`.

## Reproduce

Prerequisites: .NET 6 SDK, Python 3.10+, and historical input files below. No paid
API, subscription, credentials for trading, or order endpoint is used.

From the repository root:

```bash
dotnet run --project ultimate/UltimateAI/research/Research.csproj -c Release -- --selftest
python3 ultimate/UltimateAI/research/download_crypto.py
dotnet run --project ultimate/UltimateAI/research/Research.csproj -c Release -- ultimate/UltimateAI/research ultimate/UltimateAI/reports/research_results.json
python3 ultimate/UltimateAI/research/build_report.py
```

The 12 synthetic checks cover executable sizing/fill, adverse SL/TP ordering,
fees and slippage, unresolved positions, gap loss, minimum volume, daily cap,
empty training selection, same-bar duplicates, and the evidence distinction.
They do not contribute any historical-performance samples.

## Inputs

`data/historical` and `data/recent` must each contain seven symbol pairs of CSVs:
`audusd-bid.csv`, `audusd-ask.csv`, etc., for AUDUSD, EURUSD, GBPUSD, NZDUSD,
USDCAD, USDCHF, USDJPY. CSV columns are `timestamp,open,high,low,close`, timestamp
in Unix milliseconds. Historical data cover 2019-01-01 to 2021-01-01 exclusive;
recent data cover 2026-01-01 to 2026-12-12 exclusive. These are real separate
Dukascopy bid/ask M15 candles from the project's previous research, not fabricated
prices or the user's broker ticks.

The exact source artifact IDs and hashes are in `source_manifest.json`:

- [Historical run 48938548782](https://github.com/alialolo12-web/-DemoGuard200-BTC-build/actions/runs/48938548782): `r24-quotes-*`.
- [Recent run 48928804836](https://github.com/alialolo12-web/-DemoGuard200-BTC-build/actions/runs/48928804836): `r21-quotes-*`.

The files were recovered from these authenticated GitHub Actions artifacts and
each downloaded ZIP SHA256 matched GitHub's recorded digest. Artifact URLs can
expire. While retained, an authenticated `gh` user can run:

```bash
gh run download 48938548782 --repo alialolo12-web/-DemoGuard200-BTC-build --pattern 'r24-quotes-*' --dir ultimate/UltimateAI/research/data/historical
gh run download 48928804836 --repo alialolo12-web/-DemoGuard200-BTC-build --pattern 'r21-quotes-*' --dir ultimate/UltimateAI/research/data/recent
```

Flatten the seven downloaded artifact folders into each destination so the CSVs
sit directly inside `historical`/`recent`; preserve filenames and verify their
hashes against the manifest. To recreate source data after artifact expiry, the
original workflows pin `dukascopy-node@1.52.0`; run once per pair and side:

```bash
npx --yes dukascopy-node@1.52.0 -i eurusd -from 2019-01-01 -to 2021-01-01 -t m15 -p bid -f csv -dir historical -fn eurusd-bid
```

Use `ask` for the other side, all seven symbols, and the recent period for the
other dataset. Provider revisions may change hashes; record them as a new data
version rather than claiming they match this frozen run. Direct Dukascopy data
requests from this workspace returned HTTP 429 during this task, so cached
verified artifacts were reused instead of repeatedly retrying the source.

`download_crypto.py` downloads the primary [Binance public archives](https://github.com/binance/binance-public-data)
for BTCUSDT and ETHUSDT, H1, every month in 2024 and 2025. It checks every exchange
CHECKSUM and requires complete hourly coverage before producing
`data/crypto/{btcusdt,ethusdt}-trade.csv`. These are spot last-trade candles, not
bid/ask. Spread, fees, leverage, and carry are explicitly modeled proxies.
Crypto source URLs and digests are pinned in `crypto_source_manifest.json`.

`data/crossasset` contains seven additional paired bid/ask H1 series covering
2024-01-01 through 2025-12-31: `aaplususd`, `btcusd`, `ethusd`, `lightcmdusd`,
`usa500idxusd`, `xagusd`, `xauusd`, each with `-bid.csv` and `-ask.csv`. They were
retrieved by the public [crossasset workflow run 50231491041](https://github.com/alialolo12-web/-DemoGuard200-BTC-build/actions/runs/50231491041),
artifacts `uai-crossasset-*`, and verified against all seven GitHub ZIP digests.
Exact file hashes are in `crossasset_source_manifest.json`; illustrative minimum
contracts, leverage and costs fixed before evaluation are in
`crossasset_model_manifest.json`. Source retrieval is pinned as:

```bash
npx --yes dukascopy-node@1.52.0 -i xauusd -from 2024-01-01 -to 2026-01-01 -t h1 -p bid -f csv -dir data -fn xauusd-bid
```

Repeat per instrument and quote side, then place the CSVs directly inside
`data/crossasset`. These use H1/H4 signals. Several provider series contain flat
inactive-session candles; counts and date bounds are disclosed per instrument.
They are not a substitute for a native broker tick history or its contract specs.

Raw histories and build intermediates are excluded from Git. The report contains
all trades and statistics but cannot reconstruct source prices from the report
alone. Neither data retrieval path uses a trading API.

## Causality and execution

Only bars closed at the decision time enter the shared signal engine. Higher
bars require all constituent fast bars; incomplete aggregations are skipped.
Windows are bounded to 160 fast and 100 higher bars. All symbols at one timestamp
are evaluated before any future high/low at that timestamp is examined. Entries
use the executable ask for buys and bid for sells, plus adverse slippage. Exits
use the opposite quote side. Ambiguous bars use SL first. Stops gap to the worse
open, while targets receive no favorable gap improvement.

The production order planner uses the declared research contract specs and
downward normalization. Stops and targets come from the signal; the replay never
extends a target to force a trade. One open position per symbol prevents opposite
or duplicate exposure. Currency conversion is made at the corresponding entry
or exit price. Fees, slippage, carry, margin budget, total/class/correlation risk,
and daily/weekly upper limits are modeled. Daily and peak-loss limits pause
entries; open positions remain protected by their modeled SL/TP. There is no
ordinary time-based close, including at the test segment boundary. Unresolved
positions are shown as open and marked separately from realized balance/PF.

Previous-segment training qualification is frozen before its later test. The
later segment never changes thresholds or selects a fallback when no strategy
qualifies. The separate exploratory `ADAPTIVE_ALL` portfolio learns only from
past closes and never increases risk to recover a loss.

Every segment begins a hypothetical $200 account to compare configurations.
This research reset is not a change to the actual account. Results from the
different comparison accounts must not be summed as a continuous return.

## Limitations

The seven FX histories had already been accessed by prior research; they are not
an independently blind holdout. Binance crypto is another venue and quote
currency from the broker. Metals, energy, indices and equity have additional
Dukascopy H1/H4 signal/cost replays, but gold/silver/oil produce no fills under the
declared $200/minimum-contract scenario. Their trade returns are not validated.
This study does not test M5 scalping, economic news, native cTrader tick order
sequence, commissions for a specific user account, actual swap conventions,
forced liquidations, account
history latency, persistence, broker rejection, or live orders. The same pure
signal/risk source is used, but this is not a full emulator of the runtime adapter.

Monte Carlo resamples ten-trade blocks from observed closed R and compounds
0.75% nominal risk for 2,000 paths using seed 20261218. It does not reproduce
future market regimes or the original strategy's drawdown-entry pause, margin,
position overlap, or unresolved trades. Its loss percentages describe only those
resampled paths and are not calibrated forecasts.
