// DemoGuardEURUSD100_SmartV4: DEMO ONLY. Closed M5/M15/H1 regime filters and bounded dynamic sizing. Research only.
// Uses USD 100 virtual starting capital inside an isolated USD 200 demo account.
// No credentials, no live trading, no external service dependencies.
using System;
using System.Linq;
using cAlgo.API;
using cAlgo.API.Indicators;

namespace cAlgo.Robots
{
    [Robot(TimeZone = TimeZones.UTC, AccessRights = AccessRights.None)]
    public class DemoGuardEURUSD100_SmartV4 : Robot
    {
        private const string Label = "DG_EURUSD100_SMART_V4_DEMO";
        private const double ActualStart = 200.0;
        private const double VirtualStart = 100.0;
        private const int MaxDailyEntries = 4;
        private const int MaxDailyLosingTrades = 2;
        private ExponentialMovingAverage _fast;
        private ExponentialMovingAverage _slow;
        private Bars _trendBars, _hourBars;
        private ExponentialMovingAverage _hourFast, _hourSlow;
        private ExponentialMovingAverage _trendFast, _trendSlow;
        private AverageTrueRange _atr;
        private bool _ready, _closing, _hardStop;
        private DateTime _pausedDay = DateTime.MinValue;
        private DateTime _blackoutFrom, _blackoutTo;
        private int _bars;
        private DateTime _lastCloseAttempt;

        [Parameter("Enable DEMO orders", DefaultValue = false)]
        public bool EnableDemoOrders { get; set; }
        [Parameter("Total drawdown limit (%)", DefaultValue = 5.0, MinValue = 1.0, MaxValue = 10.0, Step = 0.5)]
        public double TotalLossPercent { get; set; }
        [Parameter("Daily loss limit (%)", DefaultValue = 2.0, MinValue = 0.5, MaxValue = 2.0, Step = 0.25)]
        public double DailyLossPercent { get; set; }
        [Parameter("Risk per trade (%)", DefaultValue = 1.5, MinValue = 0.25, MaxValue = 2.0, Step = 0.25)]
        public double RiskPercent { get; set; }

        [Parameter("Manual blackout UTC start (optional)", DefaultValue = "")]
        public string BlackoutStartUtc { get; set; }
        [Parameter("Manual blackout UTC end (optional)", DefaultValue = "")]
        public string BlackoutEndUtc { get; set; }

        private bool BlackoutValid()
        {
            return SmartRules.ParseBlackout(BlackoutStartUtc, BlackoutEndUtc, out _blackoutFrom, out _blackoutTo);
        }
        private bool InBlackout() { return Server.Time >= _blackoutFrom && Server.Time < _blackoutTo; }

        private double VirtualBalance { get { return VirtualStart + Account.Balance - ActualStart; } }
        private double VirtualEquity { get { return VirtualStart + Account.Equity - ActualStart; } }
        private double Capital { get { return Math.Max(0, Math.Min(VirtualBalance, VirtualEquity)); } }
        private double RiskBudget { get { return Capital * RiskPercent / 100.0; } }
        private double DailyLimit { get { return Math.Max(0, VirtualBalance - DailyClosed()) * DailyLossPercent / 100.0; } }
        private static bool Valid(double x) { return !double.IsNaN(x) && !double.IsInfinity(x); }
        private bool ParametersValid()
        {
            return Valid(TotalLossPercent) && TotalLossPercent >= 1 && TotalLossPercent <= 10 &&
                   Valid(DailyLossPercent) && DailyLossPercent >= 0.5 && DailyLossPercent <= 2 &&
                   Valid(RiskPercent) && RiskPercent >= 0.25 && RiskPercent <= 2 &&
                   DailyLossPercent <= TotalLossPercent && RiskPercent <= DailyLossPercent;
        }

        private double PeakClosedBalance()
        {
            double running = VirtualStart, peak = VirtualStart;
            foreach (var trade in History.FindAll(Label, SymbolName).OrderBy(x => x.ClosingTime))
            {
                running += trade.NetProfit;
                peak = Math.Max(peak, running);
            }
            return peak;
        }
        private double EquityFloor { get { return PeakClosedBalance() * (1 - TotalLossPercent / 100.0); } }

        private double DailyClosed()
        {
            return History.FindAll(Label, SymbolName)
                .Where(x => x.ClosingTime.Date == Server.Time.Date).Sum(x => x.NetProfit);
        }
        private double DailyRiskPnL()
        {
            return DailyClosed() + Positions.FindAll(Label, SymbolName).Sum(x => Math.Min(0.0, x.NetProfit));
        }
        private bool DailyBlocked()
        {
            var today = Server.Time.Date;
            if (_pausedDay == today) return true;
            double running = 0;
            int losing = 0;
            foreach (var t in History.FindAll(Label, SymbolName).Where(x => x.ClosingTime.Date == today).OrderBy(x => x.ClosingTime))
            {
                running += t.NetProfit;
                if (t.NetProfit < 0) losing++;
                if (running <= -DailyLimit || losing >= MaxDailyLosingTrades) return true;
            }
            return DailyRiskPnL() <= -DailyLimit;
        }

        private bool Isolated()
        {
            if (Positions.Count != Positions.FindAll(Label, SymbolName).Length || PendingOrders.Count != 0) return false;
            double expected = ActualStart + History.FindAll(Label, SymbolName).Sum(x => x.NetProfit);
            return Valid(expected) && Math.Abs(expected - Account.Balance) <= 0.02;
        }
        private int EntriesToday()
        {
            return History.FindAll(Label, SymbolName).Count(x => x.EntryTime.Date == Server.Time.Date)
                + Positions.FindAll(Label, SymbolName).Count(x => x.EntryTime.Date == Server.Time.Date);
        }

        protected override void OnStart()
        {
            if (Account.IsLive || Account.Asset.Name != "USD")
            { Print("BLOCKED: USD DEMO accounts only. Live trading forbidden."); Stop(); return; }
            if (SymbolName != "EURUSD" || TimeFrame != cAlgo.API.TimeFrame.Minute5)
            { Print("BLOCKED: choose EURUSD / m5. M15 confirmation is automatic."); Stop(); return; }
            if (!ParametersValid() || !BlackoutValid() || !Isolated() || Symbol.PipSize <= 0 ||
                Symbol.VolumeInUnitsMin <= 0 || Symbol.VolumeInUnitsStep <= 0 || Symbol.PipValue <= 0)
            { Print("BLOCKED: check risk settings, contract, and isolated USD 200 DEMO balance/history. No other trades/deposits."); Stop(); return; }
            _fast = Indicators.ExponentialMovingAverage(Bars.ClosePrices, 9);
            _slow = Indicators.ExponentialMovingAverage(Bars.ClosePrices, 20);
            _trendBars = MarketData.GetBars(cAlgo.API.TimeFrame.Minute15, SymbolName);
            _trendFast = Indicators.ExponentialMovingAverage(_trendBars.ClosePrices, 20);
            _trendSlow = Indicators.ExponentialMovingAverage(_trendBars.ClosePrices, 50);
            _atr = Indicators.AverageTrueRange(_trendBars, 14, MovingAverageType.WilderSmoothing);
            _hourBars = MarketData.GetBars(cAlgo.API.TimeFrame.Hour, SymbolName);
            _hourFast = Indicators.ExponentialMovingAverage(_hourBars.ClosePrices, 20);
            _hourSlow = Indicators.ExponentialMovingAverage(_hourBars.ClosePrices, 50);
            _ready = true;
            Positions.Closed += OnPositionClosed;
            Print("EURUSD DEMO ONLY: enabled={0}, actualBalance={1:F2}, virtualBalance={2:F2}, virtualEquity={3:F2}, minUnits={4}, step={5}, pipSize={6}, pipValue={7}",
                EnableDemoOrders, Account.Balance, VirtualBalance, VirtualEquity, Symbol.VolumeInUnitsMin, Symbol.VolumeInUnitsStep, Symbol.PipSize, Symbol.PipValue);
            Print("RISK: budget incl. estimated costs USD {0:F2}, daily USD {1:F2}, virtual equity floor USD {2:F2}, max estimated margin 10% of virtual capital. Max 4 entries/day, pause after 2 losing closes/day.", RiskBudget, DailyLimit, EquityFloor);
            Print("Observe first. V4 filters are heuristic, not win probabilities. No automatic news feed. Manual blackout accepts UTC yyyy-MM-dd HH:mm; blank means none.");
            Print("No proven profits. Costs/slippage/gaps may exceed stop estimates. Daily pause resets next UTC day; total loss or isolation failure stops instance.");
            Print("Use a separate fresh USD 200 demo for V4; do not mix V3 and V4 trade histories.");
            PreviewSignals();
            ReplayPreview();
            Evaluate(false);
        }

        private void OnPositionClosed(PositionClosedEventArgs args)
        {
            if (args.Position.Label == Label && args.Position.SymbolName == SymbolName)
            {
                var closed = History.FindAll(Label, SymbolName);
                int wins = closed.Count(x => x.NetProfit > 0);
                Print("DEMO CLOSED: net USD {0:F2}, virtual balance USD {1:F2}, history count={2}, wins={3}, net total={4:F2}, peak={5:F2}", args.Position.NetProfit, VirtualBalance, closed.Length, wins, closed.Sum(x => x.NetProfit), PeakClosedBalance());
            }
        }

        private bool RiskBlocked()
        {
            return VirtualEquity <= EquityFloor || DailyBlocked() || !Isolated() || _hardStop;
        }
        private void CheckRisk()
        {
            if (!_ready) return;
            if (Account.IsLive) { Stop(); return; }
            var own = Positions.FindAll(Label, SymbolName);
            bool daily = DailyBlocked();
            bool hard = VirtualEquity <= EquityFloor || !Isolated() ||
                (!EnableDemoOrders && own.Length > 0) ||
                own.Any(p => !p.StopLoss.HasValue || !p.TakeProfit.HasValue);
            if (hard) _hardStop = true;
            if (daily && _pausedDay != Server.Time.Date)
            {
                _pausedDay = Server.Time.Date;
                Print("DAILY PAUSE: UTC day={0:yyyy-MM-dd}, P/L={1:F2}, limit={2:F2}. Reassess next UTC day.", _pausedDay, DailyRiskPnL(), DailyLimit);
            }
            if (!_closing && !_hardStop && !daily) return;
            if (own.Length == 0)
            {
                _closing = false;
                if (_hardStop) { Print("HARD STOP: virtual equity={0:F2}, floor={1:F2}.", VirtualEquity, EquityFloor); Stop(); }
                return;
            }
            if (!_closing)
            {
                _closing = true;
                Print("RISK CLOSE REQUEST: hard={0}, daily={1}, equity={2:F2}, floor={3:F2}", _hardStop, daily, VirtualEquity, EquityFloor);
            }
            if ((Server.Time - _lastCloseAttempt).TotalSeconds < 10) return;
            _lastCloseAttempt = Server.Time;
            foreach (var position in own)
            {
                var close = ClosePosition(position);
                Print("RISK CLOSE: success={0}, error={1}", close.IsSuccessful, close.Error);
            }
            if (Positions.FindAll(Label, SymbolName).Length == 0)
            {
                _closing = false;
                if (_hardStop) Stop();
            }
        }
        protected override void OnTick() { CheckRisk(); }
        protected override void OnBar()
        {
            if (!_ready || Account.IsLive) return;
            CheckRisk();
            if (_closing || _hardStop) return;
            _bars++;
            Evaluate(true);
        }

        private bool ReadSignal(int index, out int trendIndex, out int direction, out string reason, bool useQuality = true)
        {
            direction = 0;
            trendIndex = -1;
            reason = "insufficient or stale closed history";
            if (index < 100 || _trendBars == null || _trendBars.Count < 101) return false;
            DateTime t = Bars.OpenTimes[index];
            if (t - Bars.OpenTimes[index - 1] != TimeSpan.FromMinutes(5)) return false;
            DateTime decision = t.AddMinutes(5);
            trendIndex = TrendSignalRules.ClosedTrendIndex(_trendBars.Count, n => _trendBars.OpenTimes[n], decision);
            if (trendIndex < 100) return false;
            if (decision - _trendBars.OpenTimes[trendIndex].AddMinutes(15) >= TimeSpan.FromMinutes(15)) return false;
            direction = TrendSignalRules.Direction(
                _trendFast.Result[trendIndex], _trendSlow.Result[trendIndex], _trendBars.ClosePrices[trendIndex],
                _fast.Result[index], _slow.Result[index], _fast.Result[index - 1],
                Bars.OpenPrices[index], Bars.ClosePrices[index], Bars.ClosePrices[index - 1],
                Bars.HighPrices[index - 1], Bars.LowPrices[index - 1], out reason);
            if (!useQuality || direction == 0) return true;
            int h = SmartRules.ClosedIndex(_hourBars.Count, n => _hourBars.OpenTimes[n], decision, 60);
            if (h < 100 || decision - _hourBars.OpenTimes[h].AddHours(1) >= TimeSpan.FromHours(1))
            { direction = 0; reason = "H1 history insufficient or stale"; return true; }
            double median = SmartRules.Median(Enumerable.Range(trendIndex - 48, 48).Select(n => _atr.Result[n]).ToArray());
            string filter;
            if (!SmartRules.QualityAllows(direction, _hourFast.Result[h], _hourSlow.Result[h], _hourBars.ClosePrices[h],
                _trendFast.Result[trendIndex], _trendSlow.Result[trendIndex], _atr.Result[trendIndex], median,
                Bars.OpenPrices[index], Bars.ClosePrices[index], Bars.HighPrices[index], Bars.LowPrices[index], _fast.Result[index], out filter))
            { direction = 0; reason = filter; return true; }
            reason += "; H1/volatility/candle filters passed";
            return true;
        }

        private void PreviewSignals()
        {
            int available = 0, buy = 0, sell = 0;
            for (int i = Math.Max(100, Bars.Count - 289); i <= Bars.Count - 2; i++)
            {
                int trendIndex, direction;
                string reason;
                if (!ReadSignal(i, out trendIndex, out direction, out reason)) continue;
                available++;
                if (direction > 0) buy++;
                if (direction < 0) sell++;
            }
            Print("HISTORY PREVIEW: eligible closed M5 bars={0}, buy signals={1}, sell signals={2}. Raw signals only; no fills, fees, P/L or backtest. No historical orders.", available, buy, sell);
        }

        private void ReplayPreview()
        {
            // Same already-loaded, closed M5 history for V3 and V4. No future signal inputs.
            // Fixed all-in cost assumption 2 pips, fractional sizes, no broker margin model.
            // Scenario results are research diagnostics, not broker backtests or a news filter.
            int first = Math.Max(100, Bars.Count - 2882);
            int last = Bars.Count - 2;
            if (last - first < 100) { Print("REPLAY: insufficient loaded history."); return; }
            var data = Enumerable.Range(first, last-first+1).Select(n =>
            {
                int t, v3, v4; string why;
                bool ok = ReadSignal(n, out t, out v3, out why, false);
                if (!ok) v3 = 0;
                double stop = ok ? Math.Max(5.0, 1.5 * _atr.Result[t] / Symbol.PipSize) : 0;
                if (!ReadSignal(n, out t, out v4, out why)) v4 = 0;
                return new ResearchBar(Bars.OpenTimes[n], Bars.OpenPrices[n], Bars.HighPrices[n], Bars.LowPrices[n], Bars.ClosePrices[n], v3, v4, stop);
            }).ToArray();
            Print("REPLAY ASSUMPTIONS: {0:yyyy-MM-dd HH:mm} to {1:yyyy-MM-dd HH:mm} UTC, {2} loaded M5 bars; next open entry, stop-first on ambiguous bars, 2 pips assumed costs, fractional sizes, NO margin/news/daily caps; stress only, not verified returns.", data[0].Time, data[data.Length-1].Time, data.Length);
            foreach (bool quality in new[] {false,true})
            {
                var outcomes = SmartRules.Replay(data, Symbol.PipSize, quality);
                Print("REPLAY {0}: closed={1}, wins={2}, losses={3}, netR={4:F2}", quality ? "V4" : "V3", outcomes.Length, outcomes.Count(x => x > 0), outcomes.Count(x => x < 0), outcomes.Sum());
                foreach (int profile in quality ? new[] {0,1,2,3} : new[] {0})
                {
                    var result = SmartRules.Stress(outcomes, profile);
                    Print("STRESS {0}/{1}: start=100, end={2:F2}, maxDD={3:P1}, trades={4}; simulation only", quality ? "V4" : "V3", SmartRules.ProfileName(profile), result.End, result.Drawdown, result.Trades);
                }
            }
        }

        private void Evaluate(bool mayTrade)
        {
            if (Account.IsLive || !_ready || _closing || _hardStop) return;
            if (Bars.Count < 102) { Print("WAIT: insufficient M5 history."); return; }
            int i = Bars.Count - 2, trendIndex, signal;
            string reason;
            if (!ReadSignal(i, out trendIndex, out signal, out reason))
            { Print("WAIT: {0}", reason); return; }
            if (mayTrade && Bars.OpenTimes.LastValue - Bars.OpenTimes[i] != TimeSpan.FromMinutes(5))
            { Print("WAIT: session gap; no stale entries."); return; }
            double atr = _atr.Result[trendIndex] / Symbol.PipSize;
            double spread = (Symbol.Ask - Symbol.Bid) / Symbol.PipSize;
            if (!Valid(atr) || atr <= 0 || !Valid(spread) || spread < 0) return;
            // The minimum stop is a research assumption; never shrink it to force a trade.
            double stop = Math.Max(5.0, 1.5 * atr);
            double target = stop * 1.5;
            double minVol = Symbol.VolumeInUnitsMin;
            // Conservative allowance: spread + 1 pip slippage + $0.10 per 1,000 units for fees.
            // Actual broker fees and execution can differ; verify them before interpreting results.
            double minRisk = Symbol.AmountRisked(minVol, stop + spread + 1.0) + 0.10 * minVol / 1000.0;
            double minBuyMargin = Symbol.GetEstimatedMargin(TradeType.Buy, minVol);
            double minSellMargin = Symbol.GetEstimatedMargin(TradeType.Sell, minVol);
            double marginCap = Capital * 0.10;
            if (!mayTrade || _bars == 1 || _bars % 3 == 0)
                Print("CHECK: minUnits={0}, stopPips={1:F2}, spreadPips={2:F2}, minEstimatedRisk={3:F2}, budget={4:F2}, minMarginBuy={5:F2}, minMarginSell={6:F2}, marginCap={7:F2}; virtualEquity={8:F2}",
                    minVol, stop, spread, minRisk, RiskBudget, minBuyMargin, minSellMargin, marginCap, VirtualEquity);
            Print("SCAN: M5={0:HH:mm}, M15={1:HH:mm}, signal={2}, reason={3}; minRisk={4:F2}, riskBudget={5:F2}.",
                Bars.OpenTimes[i], _trendBars.OpenTimes[trendIndex], signal > 0 ? "BUY" : signal < 0 ? "SELL" : "NONE", reason, minRisk, RiskBudget);
            if (!mayTrade) return;
            if (!EnableDemoOrders) { Print("OBSERVE: demo orders disabled."); return; }
            if (InBlackout()) { Print("WAIT: manual UTC blackout."); return; }
            if (RiskBlocked() || Positions.Count != 0 || PendingOrders.Count != 0)
            { Print("WAIT: risk block or existing positions/orders."); return; }
            if (signal == 0) { Print("WAIT: {0}", reason); return; }
            bool buy = signal > 0;
            if (EntriesToday() >= MaxDailyEntries)
            { Print("SKIP: pilot daily trade count limit."); return; }

            double budget = Math.Min(RiskBudget, Math.Min(VirtualEquity - EquityFloor, DailyLimit + DailyRiskPnL()));
            var direction = buy ? TradeType.Buy : TradeType.Sell;
            double minMargin = buy ? minBuyMargin : minSellMargin;
            if (!TrendSignalRules.RiskAllows(budget, minRisk, minMargin, marginCap, spread, stop))
            { Print("SKIP: signal exists. minRisk={0:F2}, budget={1:F2}, minMargin={2:F2}, marginCap={3:F2}, spread={4:F2}, spreadCap={5:F2}", minRisk, budget, minMargin, marginCap, spread, Math.Min(1.5, stop * 0.2)); return; }
            // Largest supported step within BOTH limits; never round up or widen budget.
            double RiskAt(double v) => Symbol.AmountRisked(v, stop + spread + 1.0) + 0.10 * v / 1000.0;
            double MarginAt(double v) => Symbol.GetEstimatedMargin(direction, v);
            double availableMargin = Math.Min(marginCap, 0.49 * Account.FreeMargin);
            double volume = SmartRules.Size(minVol, Symbol.VolumeInUnitsMax, Symbol.VolumeInUnitsStep, budget, availableMargin, RiskAt, MarginAt);
            if (volume <= 0) { Print("SKIP: no valid dynamic volume."); return; }
            volume = Symbol.NormalizeVolumeInUnits(volume, RoundingMode.Down);
            double actualRisk = RiskAt(volume), actualMargin = MarginAt(volume);
            if (volume < minVol || volume > Symbol.VolumeInUnitsMax ||
                !TrendSignalRules.RiskAllows(budget, actualRisk, actualMargin, availableMargin, spread, stop) ||
                Account.IsLive || !EnableDemoOrders || RiskBlocked() || InBlackout() || Positions.Count != 0 || PendingOrders.Count != 0) return;
            Print("SIZE: capital={0:F2}, units={1}, estimated risk={2:F2}, budget={3:F2}, margin={4:F2}, margin cap={5:F2}", Capital, volume, actualRisk, budget, actualMargin, availableMargin);
            var result = ExecuteMarketOrder(direction, SymbolName, volume, Label, stop, target, "EURUSD M5/M15/H1 DEMO research only");
            if (!result.IsSuccessful || result.Position == null)
            { Print("DEMO order rejected: {0}", result.Error); return; }
            Print("DEMO EXECUTED: {0}, units={1}, stop={2:F2} pips, target={3:F2} pips, estimated risk={4:F2}, margin={5:F2}", direction, volume, stop, target, actualRisk, actualMargin);
            if (!result.Position.StopLoss.HasValue || !result.Position.TakeProfit.HasValue) CheckRisk();
        }

        protected override void OnStop()
        {
            Positions.Closed -= OnPositionClosed;
            Print("DEMO STOPPED. Check Positions: stopping the instance does not automatically close trades.");
        }
    }
}
