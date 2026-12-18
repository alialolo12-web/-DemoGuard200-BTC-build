# Ultimate AI DEMO: research sources and implementation constraints

Research date: 18 December 2026. This file records primary documentation, research evidence and engineering inferences. It does not establish broker execution, profitable performance, or an 80% win rate. Compatibility with the pinned `cTrader.Automate` package must additionally be established by compilation; current web documentation can include APIs newer than the pinned package.

The restored `cTrader.Automate` **1.0.21** `lib/net6.0/cAlgo.API.xml` was independently inspected during this task. It confirms the referenced commission/minimum/swap enum names, `Application.EnvironmentType`, frozen tick-value wording, `BaseAsset`/`QuoteAsset`, and `LotSize`. Its `Symbol` members do not expose a category/group/asset-class property. Its `IAccount` members do not expose an `IsSwapFree` flag. This inspection is API compatibility evidence; it does not supply the connected broker's actual values.

## 1. Instrument discovery and classification

The cBot `Symbols` collection exposes symbol names, lookup and broker symbol objects. The current `Symbol` reference exposes identifiers/descriptions, `BaseAsset`, `QuoteAsset`, contract/volume/price information, trading status and sessions. Neither inspected reference exposes a native asset-class/category/group property. The `Asset` reference exposes a name and digits, not an asset-class enum. This is a documented API limitation, not evidence that every unknown symbol is a stock.

- [Symbols collection](https://help.ctrader.com/ctrader-algo/references/MarketData/Symbols/Symbols/)
- [Symbol metadata](https://help.ctrader.com/ctrader-algo/references/MarketData/Symbols/Symbol/)
- [Asset](https://help.ctrader.com/ctrader-algo/references/MarketData/Assets/Asset/)

The separate cTrader Open API has `ProtoOALightSymbol.symbolCategoryId` and `ProtoOASymbolCategory.assetClassId`. Those are not properties of the Automate `Symbol` interface and cannot be referenced in a standalone cBot as though they were available there. A separate authenticated Open API integration would be additional engineering and is not implied by a cBot compiling.

- [Open API model messages](https://help.ctrader.com/open-api/model-messages/)

Recommended discovery policy (engineering decision): enumerate the actual broker symbols, classify supported fiat pairs/crypto/metals through explicit asset metadata sets, and use a reviewed exact symbol-to-class map for additional CFDs. Name aliases are a fallback inference and must be identified as such. Unknown instruments should remain unknown until an explicit map is supplied; never infer that all unknown symbols are equities. Preserve exact broker names, including suffixes, when requesting data or submitting orders. Log every included/excluded symbol and the reason.

Instrument classes may select volatility, cost and allocation constraints, but contract arithmetic must always use each symbol's own broker metadata. An asset class is not a substitute for `LotSize`, `TickSize`, `PipSize`, volume minimum/maximum/step, commission or margin data.

## 2. Account identity and durable state

`Account.IsLive` identifies live versus demo. `BrokerName`, `Number`, `Asset.Name` and `UserId` identify the account context; `Switched` signals account changes. Reject live accounts at startup and immediately before an order, and check that the current account identity still matches the initialized state.

- [IAccount](https://help.ctrader.com/ctrader-algo/references/Account/IAccount/)
- [IAccount.IsLive](https://help.ctrader.com/ctrader-algo/references/Account/IAccount/IsLive/)

On desktop, explicit `LocalStorageScope.Type` shares state among instances of the same algorithm. `Instance` is instance-specific; `Device` is shared by all algorithms on the device. Reads without a scope search several scopes, so use explicit scopes. Flush critical writes instead of depending on the periodic save. Reload can discard unflushed changes. Backtests use in-memory storage, which is not a test of disk durability.

- [Local storage guide](https://help.ctrader.com/ctrader-algo/guides/local-storage/)
- [LocalStorageScope](https://help.ctrader.com/ctrader-algo/references/Localstorage/LocalStorageScope/)

Storage keys have a maximum of 50 characters and allow only alphanumerics and internal spaces. Colons, underscores, hyphens and arbitrary broker names are unsuitable directly. Recommended account key: a short alphanumeric schema prefix plus a fixed-length hex digest of a canonical broker/account/currency/demo identity. Keep the full identity inside the serialized value as well. Validate schema, checksum and account identity when loading. A checksum detects accidental corruption; it is not a security guarantee.

- [LocalStorage.SetString](https://help.ctrader.com/ctrader-algo/references/Localstorage/LocalStorage/SetString/)
- [LocalStorage.GetObject](https://help.ctrader.com/ctrader-algo/references/Localstorage/LocalStorage/GetObject/)

**Cloud limitation:** cTrader Cloud local storage is in-memory for the current run. `Flush`/`Reload` do not persist it; stopping, restarting or deleting the instance loses it. A missing key may report a `LocalStorageException`. HTTP requests are not sent, and ordinary file APIs do not provide persistent files. A desktop persistence implementation must not be advertised as cloud restart durability. Broker history can reconstruct realized activity and existing protections, but cannot recover an unrecorded historical floating-equity peak. Document the deployed environment and this limitation explicitly.

- [Cloud cBot requirements](https://help.ctrader.com/ctrader-algo/documentation/cbots/cloud-requirements/)
- [LocalStorage environment behavior](https://help.ctrader.com/ctrader-algo/references/Localstorage/LocalStorage/)

Current documentation also imposes a maximum seven-day runtime on demo cloud instances, after which the instance stops and can be restarted; broker rules may differ. This is a platform limit, not a daily bot trading window. Indefinite demo-cloud operation must not be promised. `Application.EnvironmentType` distinguishes Desktop, Cloud and CLI in APIs since cTrader 5.2; verify availability in the pinned SDK before using it.

- [Cloud features and demo runtime limits](https://help.ctrader.com/ctrader-algo/documentation/cloud-features/)
- [EnvironmentType](https://help.ctrader.com/ctrader-algo/references/Application/EnvironmentType/)

Persistence is not an atomic cross-instance order lock. One unified runtime instance is the supported deployment unless multi-instance mutual exclusion is implemented and verified. Separate temporary history lag from genuine corrupted or inconsistent risk state; do not turn a recoverable delay into an irreversible latch.

For post-send failures, the Automate error reference describes `TechnicalError`, `Disconnected` and `Timeout` without an explicit final no-fill guarantee. `TradeResult.IsSuccessful = false` reports an error; an empty position snapshot alone does not prove that an uncertain request was never accepted, since its protected trade might already have closed. Preserve the request token and reconcile both active positions and closed history before resending. The separate Open API `TIMEOUT_ERROR` description is not evidence of an exact mapping to Automate `ErrorCode.Timeout`. Definite parameter/volume/margin refusals can use a fresh signal and bounded backoff after correcting the condition.

- [Automate ErrorCode](https://help.ctrader.com/ctrader-algo/references/Trading/ErrorCode/)
- [TradeResult](https://help.ctrader.com/ctrader-algo/references/Trading/TradeResult/)
- [Open API common errors](https://help.ctrader.com/open-api/common-model-messages/)

## 3. Price value, volume and margin

`PipValue` and `TickValue` are initialized with the algorithm and remain constant. The official examples use them as monetary values per unit of trade volume. `AssetConverter` supplies conversion between currencies/assets and can use historical rates during backtesting. A frozen account-currency tick value therefore needs special care for a long-running cross-currency bot.

- [Symbol.PipValue](https://help.ctrader.com/ctrader-algo/references/MarketData/Symbols/Symbol/PipValue/)
- [Symbol.TickValue](https://help.ctrader.com/ctrader-algo/references/MarketData/Symbols/Symbol/TickValue/)
- [Currency conversion](https://help.ctrader.com/ctrader-algo/guides/currency-conversion/)

For supported **linear payoff** instruments, the following is a derived engineering approach that preserves the broker's per-unit contract multiplier rather than guessing it:

```text
q0 = account-currency value of one quote-currency unit at initialization
quoteValuePerPriceUnit = initialTickValue / (TickSize * q0)
currentValuePerPriceUnit = quoteValuePerPriceUnit * currentQuoteToAccountRate
modeledGrossPnL = signedPriceChange * volumeUnits * currentValuePerPriceUnit
```

All inputs must be finite and positive. Do not multiply `LotSize` again into this per-unit P/L formula. `LotSize` is used when converting units into lots, including per-lot commission. Validate the model against broker risk calculations and observed demo P/L. An unverified inverse/nonlinear/custom instrument should not be treated as supported merely because it has a price.

`VolumeForFixedRisk` supports downward rounding. Normalize proposed volume down and respect broker minimum/maximum/step. If the minimum exceeds the risk budget, reject with a numerical diagnostic; do not silently raise volume. `GetEstimatedMargin(side, volume)` is the symbol-specific estimate and should replace universal leverage assumptions.

- [VolumeForFixedRisk](https://help.ctrader.com/ctrader-algo/references/MarketData/Symbols/Symbol/VolumeForFixedRisk/)
- [NormalizeVolumeInUnits](https://help.ctrader.com/ctrader-algo/references/MarketData/Symbols/Symbol/NormalizeVolumeInUnits/)
- [GetEstimatedMargin](https://help.ctrader.com/ctrader-algo/references/MarketData/Symbols/Symbol/GetEstimatedMargin/)

`MinStopLossDistance` and `MinTakeProfitDistance` use `MinDistanceType`: `Pips` or `Percentage`. Convert percentage distance using the relevant execution-side price, then align protection prices to tick size. These distance units have no relation to the minimum commission enum.

- [SymbolMinDistanceType](https://help.ctrader.com/ctrader-algo/references/MarketData/Symbols/SymbolMinDistanceType/)
- [MinStopLossDistance](https://help.ctrader.com/ctrader-algo/references/MarketData/Symbols/Symbol/MinStopLossDistance/)
- [MinTakeProfitDistance](https://help.ctrader.com/ctrader-algo/references/MarketData/Symbols/Symbol/MinTakeProfitDistance/)

## 4. Commission and other trading costs

Exact `SymbolCommissionType` enum names and meanings:

| Enum | Value | Fee basis |
| --- | ---: | --- |
| `UsdPerMillionUsdVolume` | 0 | USD per million USD notional |
| `UsdPerOneLot` | 1 | USD per symbol lot |
| `PercentageOfTradingVolume` | 2 | Percentage of traded notional |
| `QuoteCurrencyPerOneLot` | 3 | Quote currency per symbol lot |

For a supported linear contract, derive notional using its per-unit price multiplier and convert it to the currency required by the commission mode. Per-lot modes use `volumeUnits / LotSize`. A percentage value is divided by 100. Estimate opening and closing fees separately at their respective prices. These formulas are engineering interpretations of the documented fee bases and must be reconciled with actual broker deal fees.

- [SymbolCommissionType](https://help.ctrader.com/ctrader-algo/references/MarketData/Symbols/SymbolCommissionType/)
- [Trading conditions](https://help.ctrader.com/trading-with-ctrader/conditions/)

`SymbolMinCommissionType` contains `Asset = 0` and `QuoteAsset = 1`. Convert the minimum from `MinCommissionAsset` or the symbol quote asset as appropriate; apply the minimum to the relevant fee estimate. There is **no Pips minimum-commission mode**. Do not treat the minimum's currency as necessarily USD or account currency.

- [SymbolMinCommissionType](https://help.ctrader.com/ctrader-algo/references/MarketData/Symbols/SymbolMinCommissionType/)
- [MinCommissionAsset](https://help.ctrader.com/ctrader-algo/references/MarketData/Symbols/Symbol/MinCommissionAsset/)

Spread is already represented in executable-side entry/exit prices when a replay buys ask and sells bid; adding another full spread would double count it. Midpoint-only tests require a separate spread model. Include slippage, adverse gaps, commissions and documented carry assumptions. `PnLConversionFeeRate` is a further broker field, distinct from the conversion rate; its documentation does not specify a detailed universal formula, so validate its interpretation rather than inventing precision.

- [PnLConversionFeeRate](https://help.ctrader.com/ctrader-algo/references/MarketData/Symbols/Symbol/PnLConversionFeeRate/)
- [Trade Watch: opening/closing fees and realized P/L](https://help.ctrader.com/ctrader/interface/trade-watch/)

### 4.1 Carry reserve without invented broker charges

The pinned API has `SymbolSwapCalculationType.Pips`, `.Percentage`, and `.Points`, plus `SwapLong`, `SwapShort`, `Swap3DaysRollover`, `AdministrativeCharge`, `GracePeriod`, and `AdministrativeCharge3DaysRollover`. Its symbol interface does not expose the full server swap schedule or weekend/period settings. The account interface also does not identify a swap-free account directly.

The Spotware server-model reference defines ordinary-account annual percentage swaps using **365** days. Per-unit quote-currency daily formulas are: pips times `PipSize`; percentage times bid divided by 100 and 365; points times `10^(-Digits)`. A price point need not equal `TickSize` for every instrument. The source also describes administration charges as USD per lot for swap-free accounts. Protocol integer scaling belongs to that protocol and must not be reapplied blindly to Automate's `double` properties.

- [SymbolSwapCalculationType](https://help.ctrader.com/ctrader-algo/references/MarketData/Symbols/SymbolSwapCalculationType/)
- [Spotware server swap and administrative-charge model](https://help.ctrader.com/plugins/developers/all-apps/sdk-references/public-server-model/)

Use actual broker rates, choose the appropriate charging mode explicitly, and label the assumed reserve horizon. Excluding positive swap credits is conservative. Account for the broker's triple-charge day when calculating the reserve. Without an exit time and the full schedule, no finite reserve guarantees every future carry charge. Do not introduce a time-based close to make the estimate exact. Reconcile realized `Position.Swap`/history costs and report differences. A broker override for an unavailable schedule is an assumption, not verified data.

- [Position.Swap](https://help.ctrader.com/ctrader-algo/references/Trading/Positions/Position/Swap/)

## 5. Operating continuously and building a real artifact

Use `MarketHours.IsOpened()` for each broker symbol and keep scheduling active while some markets are closed. `MarketData.GetBars(timeFrame, symbolName)` supports independent series for multi-symbol/multi-timeframe strategies. Warmup and freshness are per series; only completed information at the decision timestamp may affect a decision. A closed weekend market is different from an imposed daily time limit.

- [MarketHours.IsOpened](https://help.ctrader.com/ctrader-algo/references/MarketData/Symbols/MarketHours/IsOpened/)
- [MarketData.GetBars](https://help.ctrader.com/ctrader-algo/references/MarketData/MarketData/GetBars/)

The official NuGet package builds `.algo` files from projects using the .NET SDK. `AlgoName` sets the `.algo` filename; `AlgoBuild` enables packaging; `AlgoPublish` controls copying into the user Documents area. Set the requested output name and disable runner-side publication. A successful `.algo` build establishes packaging, not profitability or actual broker acceptance.

- [Compile/build settings](https://help.ctrader.com/ctrader-algo/documentation/all-algos/compiling/)
- [External IDE and .NET CLI usage](https://help.ctrader.com/ctrader-algo/documentation/visual-studio-ides/)

The authenticated cTrader CLI supports historical backtests, account selection, tick data, specified starting balance/commission/spread and report output. Current documentation includes precise historical conversions. Version-check available flags and protect password files. Without a connected authenticated account, no native broker-data backtest or actual demo trade may be claimed.

- [cTrader CLI cBot operations](https://help.ctrader.com/ctrader-cli/cbots/)
- [CLI authentication and date conventions](https://help.ctrader.com/ctrader-cli/use-commands/)
- [BacktestingSettings](https://help.ctrader.com/ctrader-algo/references/Plugin/Backtesting/BacktestingSettings/)

## 6. Quantitative foundations and limits of the evidence

Time-series momentum research supports testing diversified trend hypotheses across asset classes. The original widely cited study examines 58 liquid instruments and horizons around one to twelve months. It is not evidence that a five-minute scalper will work, that 80% of trades will win, or that a $200 account can profitably support 300 daily trades.

- [Moskowitz, Ooi, Pedersen: Time Series Momentum](https://pages.stern.nyu.edu/~lpederse/papers/TimeSeriesMomentum.pdf)
- [Hurst, Ooi, Pedersen: A Century of Evidence on Trend Following Investing](https://www.aqr.com/Insights/Research/Journal-Article/A-Century-of-Evidence-on-Trend-Following-Investing)
- [Trends Everywhere](https://www.aqr.com/Insights/Research/Journal-Article/Trends-Everywhere)

Adaptive timing adds a hypothesis that needs testing. Published work on changing factor premia finds that apparent timing gains can disappear when lags and transaction costs are handled correctly. The backtest-overfitting literature explains why selecting the best among many trials undermines naive holdout confidence. Keep all attempted configurations, freeze selection chronologically and report failed candidates alongside successes.

- [How Do Factor Premia Vary Over Time?](https://www.aqr.com/Insights/Research/Journal-Article/How-Do-Factor-Premia-Vary-Over-Time-A-Century-of-Evidence)
- [Bailey et al.: The Probability of Backtest Overfitting](https://www.davidhbailey.com/dhbpapers/backtest-prob.pdf)
- [Frazzini, Israel, Moskowitz: Trading Costs of Asset Pricing Anomalies](https://papers.ssrn.com/sol3/papers.cfm?abstract_id=2294498)

Engineering implications: keep a small causal candidate set, treat scores as scores rather than promised probabilities, update adaptation only from reconciled closed net outcomes, shrink small samples, avoid loss-driven risk increases, and compare with simple frozen baselines. Use chronological train/select/test folds, purge overlapping labels, report unresolved positions, and apply block resampling plus execution-cost stress. A synthetically generated market is useful for correctness tests but is not a historical profitability backtest.

Open-source implementations provide useful execution-model references, without requiring paid services:

- [QuantConnect LEAN](https://github.com/QuantConnect/Lean): separate fill, fee, slippage and buying-power models.
- [LEAN FillModel source](https://github.com/QuantConnect/Lean/blob/master/Common/Orders/Fills/FillModel.cs): stale-price and adverse stop-fill handling.
- [NautilusTrader backtesting](https://nautilustrader.io/docs/latest/concepts/backtesting/): event-driven replay and explicit execution models.
- [NautilusTrader fill models](https://nautilustrader.io/docs/latest/concepts/backtesting/fill-models/): configurable reproducible execution assumptions.

## 7. Existing project evidence that must be preserved

The restored R30 README in `ultimate/FxR27/README.md` calls that version an unvalidated actual-order experiment. It documents seven exact Forex majors, two simultaneous positions, maximum 1000 units, a $1 estimated net target floor and existing risk latches. These are candidate throughput bottlenecks, not proof of the only causes of blocked orders.

The R22-R25 research README files document failed earlier candidates. R25 used chronological pooled logistic/gradient-boosting research, but subsequent comparisons reused periods already studied in R21/R24. Those periods may be described as out-of-fit chronological checks; they are not untouched independent holdouts. V12 tick research explicitly distinguishes actual historical quotes from actual broker fills and contains older timed exits that should not be imported into this SL/TP-only release.

Reusing those data and audit mechanisms saves work. Reporting their historical negative results is necessary; neither more indicators nor a renamed artifact establishes a profitable strategy.

## 8. Additional data catalog references

The `dukascopy-node` author documents symbol IDs for `btcusd`, `ethusd`, `xauusd`, `xagusd`, `lightcmdusd`, `usa500idxusd`, and `aaplususd`. Its crypto pages currently mark minute bars as unavailable while hour bars and ticks are listed. This is a tool-author catalog, not an endorsement from Dukascopy Bank or proof of the user's broker feed. Preserve download version, range, side, hashes, omissions and timestamp validation.

- [BTC](https://www.dukascopy-node.app/instrument/btcusd), [ETH](https://www.dukascopy-node.app/instrument/ethusd)
- [Gold](https://www.dukascopy-node.app/instrument/xauusd), [Silver](https://www.dukascopy-node.app/instrument/xagusd)
- [Light crude](https://www.dukascopy-node.app/instrument/lightcmdusd), [US500](https://www.dukascopy-node.app/instrument/usa500idxusd), [Apple](https://www.dukascopy-node.app/instrument/aaplususd)
- [Downloader CLI](https://www.dukascopy-node.app/config/cli)
