// DemoGuardEURUSD100_StressV7: DEMO ONLY. Higher-risk DEMO stress experiment; V3 signal or optional V4 filter. No proven edge.
// Uses USD 100 virtual starting capital inside an isolated USD 200 demo account.
// No credentials, no live trading, no external service dependencies.
using System;
using System.Linq;
using cAlgo.API;
using cAlgo.API.Indicators;

namespace cAlgo.Robots
{
    [Robot(TimeZone = TimeZones.UTC, AccessRights = AccessRights.None)]
    public class DemoGuardEURUSD100_StressV7 : Robot
    {
        private const string Label = "DG_EURUSD100_STRESS_V7_DEMO";
        private const double ActualStart = 200.0;
        private const double VirtualStart = 100.0;
        private const int MaxDailyEntries = 20;
        private const int MaxDailyLosingTrades = 4;
        private const int MaxTotalEntries = 200;
        private double _observedPeak, _observedDrawdown;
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
        [Parameter("Total drawdown limit (%)", DefaultValue = 25.0, MinValue = 1.0, MaxValue = 25.0, Step = 0.5)]
        public double TotalLossPercent { get; set; }
        [Parameter("Daily loss limit (%)", DefaultValue = 10.0, MinValue = 0.5, MaxValue = 10.0, Step = 0.25)]
        public double DailyLossPercent { get; set; }
        [Parameter("Risk per trade (%)", DefaultValue = 5.0, MinValue = 0.25, MaxValue = 5.0, Step = 0.25)]
        public double RiskPercent { get; set; }

        [Parameter("Use stricter H1 quality filter", DefaultValue = false)]
        public bool UseH1Quality { get; set; }
        [Parameter("Allow reviewed demo restart", DefaultValue = false)]
        public bool AllowReviewedRestart { get; set; }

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
        private double DailyLimit { get { return V7RiskPolicy.DailyLimit(VirtualBalance - DailyClosed(), DailyLossPercent); } }
        private static bool Valid(double x) { return !double.IsNaN(x) && !double.IsInfinity(x); }
        private bool ParametersValid()
        {
            return Valid(TotalLossPercent) && TotalLossPercent >= 1 && TotalLossPercent <= 25 &&
                   Valid(DailyLossPercent) && DailyLossPercent >= 0.5 && DailyLossPercent <= 10 &&
                   Valid(RiskPercent) && RiskPercent >= 0.25 && RiskPercent <= 5 &&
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
        private double EquityFloor { get { return V7RiskPolicy.EquityFloor(PeakClosedBalance(), TotalLossPercent); } }

        private bool ClosedRiskBreach() => V7RiskPolicy.ClosedBreach(History.FindAll(Label, SymbolName).OrderBy(x => x.ClosingTime).Select(x => x.NetProfit), TotalLossPercent);
        private void TrackEquity()
        {
            if (!Valid(VirtualEquity)) return;
            _observedPeak = Math.Max(_observedPeak, VirtualEquity);
            if (_observedPeak > 0) _observedDrawdown = Math.Max(_observedDrawdown, 1 - VirtualEquity / _observedPeak);
        }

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
            var ownHistory = History.FindAll(Label, SymbolName);
            if (History.Count != ownHistory.Length) return false;
            double expected = ActualStart + ownHistory.Sum(x => x.NetProfit);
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
            _observedPeak = Math.Max(PeakClosedBalance(), VirtualEquity);
            TrackEquity();
            var history = History.FindAll(Label, SymbolName);
            bool prior = history.Length > 0 || Positions.FindAll(Label, SymbolName).Length > 0;
            if (ClosedRiskBreach() || (prior && !AllowReviewedRestart))
            {
                _hardStop = true;
                Print("RESTART BLOCK: prior closed risk breach or unreviewed prior history. Closing only own demo positions if any.");
            }
            if (prior && (Positions.FindAll(Label, SymbolName).Length > 0 || history.Any(t => t.EntryTime.Date == Server.Time.Date || t.ClosingTime.Date == Server.Time.Date)))
            {
                _pausedDay = Server.Time.Date;
                Print("RESTART PAUSE: no new entries this UTC day; floating stop latch from previous process cannot be recovered.");
            }
            Print("RISK: budget incl. estimated costs USD {0:F2}, daily cap USD {1:F2}, virtual equity floor USD {2:F2}, estimated margin cap 30%. Max 20 entries/day, 200 total, 5-minute entry cooldown, pause after 4 losing closes/day.", RiskBudget, DailyLimit, EquityFloor);
            Print("V7 DEMO EXPERIMENT: signal={0}; V3 and V4 historical research was negative. No proven edge; high risk stress experiment. No automatic news feed; manual UTC blackout only.", UseH1Quality ? "V4 H1 quality" : "V3 M5/M15");
            Print("Friday 20:00 UTC entry cutoff and close attempt; gaps/market closure may prevent fills. No martingale. Costs/slippage/gaps may exceed limits.");
            Print("Use separate fresh USD 200 demo. Never mix V3/V4/V6/V7 histories. Reviewed restart is opt-in; floating history is not persisted.");
            CheckRisk();
            if (_hardStop || _closing) return;
            PreviewSignals();
            Evaluate(false);
        }

        private void OnPositionClosed(PositionClosedEventArgs args)
        {
            if (args.Position.Label == Label && args.Position.SymbolName == SymbolName)
            {
                var closed = History.FindAll(Label, SymbolName);
                int wins = closed.Count(x => x.NetProfit > 0);
                TrackEquity();
                Print("DEMO CLOSED: net USD {0:F2}, virtual balance USD {1:F2}, history count={2}, wins={3}, net total={4:F2}, peak={5:F2}, observed tick drawdown={6:P2}", args.Position.NetProfit, VirtualBalance, closed.Length, wins, closed.Sum(x => x.NetProfit), PeakClosedBalance(), _observedDrawdown);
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
            TrackEquity();
            var own = Positions.FindAll(Label, SymbolName);
            bool daily = DailyBlocked();
            bool session = V7RiskPolicy.SessionClosed(Server.Time);
            bool hard = VirtualEquity <= EquityFloor || ClosedRiskBreach() || !Isolated() ||
                (!EnableDemoOrders && own.Length > 0) ||
                own.Any(p => !p.StopLoss.HasValue || !p.TakeProfit.HasValue);
            if (hard) _hardStop = true;
            if (daily && _pausedDay != Server.Time.Date)
            {
                _pausedDay = Server.Time.Date;
                Print("DAILY PAUSE: UTC day={0:yyyy-MM-dd}, P/L={1:F2}, limit={2:F2}. Reassess next UTC day.", _pausedDay, DailyRiskPnL(), DailyLimit);
            }
            if (!_closing && !_hardStop && !daily && !session) return;
            if (own.Length == 0)
            {
                _closing = false;
                if (_hardStop) { Print("HARD STOP: virtual equity={0:F2}, floor={1:F2}.", VirtualEquity, EquityFloor); Stop(); }
                return;
            }
            if (!_closing)
            {
                _closing = true;
                Print("RISK CLOSE REQUEST: hard={0}, daily={1}, session={2}, equity={3:F2}, floor={4:F2}", _hardStop, daily, session, VirtualEquity, EquityFloor);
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
            if (h < 150 || decision - _hourBars.OpenTimes[h].AddHours(1) >= TimeSpan.FromHours(1))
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
                if (!ReadSignal(i, out trendIndex, out direction, out reason, UseH1Quality)) continue;
                available++;
                if (direction > 0) buy++;
                if (direction < 0) sell++;
            }
            Print("HISTORY PREVIEW: eligible closed M5 bars={0}, buy signals={1}, sell signals={2}. Raw signals only; no fills, fees, P/L or backtest. No historical orders.", available, buy, sell);
        }

        private void Evaluate(bool mayTrade)
        {
            if (Account.IsLive || !_ready || _closing || _hardStop) return;
            if (Bars.Count < 102) { Print("WAIT: insufficient M5 history."); return; }
            int i = Bars.Count - 2, trendIndex, signal;
            string reason;
            if (!ReadSignal(i, out trendIndex, out signal, out reason, UseH1Quality))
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
            double marginCap = Capital * 0.30;
            if (!mayTrade || _bars == 1 || _bars % 3 == 0)
                Print("CHECK: minUnits={0}, stopPips={1:F2}, spreadPips={2:F2}, minEstimatedRisk={3:F2}, budget={4:F2}, minMarginBuy={5:F2}, minMarginSell={6:F2}, marginCap={7:F2}; virtualEquity={8:F2}",
                    minVol, stop, spread, minRisk, RiskBudget, minBuyMargin, minSellMargin, marginCap, VirtualEquity);
            Print("SCAN: M5={0:HH:mm}, M15={1:HH:mm}, signal={2}, reason={3}; minRisk={4:F2}, riskBudget={5:F2}.",
                Bars.OpenTimes[i], _trendBars.OpenTimes[trendIndex], signal > 0 ? "BUY" : signal < 0 ? "SELL" : "NONE", reason, minRisk, RiskBudget);
            if (!mayTrade) return;
            if (!EnableDemoOrders) { Print("OBSERVE: demo orders disabled."); return; }
            if (InBlackout() || V7RiskPolicy.SessionClosed(Server.Time)) { Print("WAIT: manual blackout or weekend cutoff."); return; }
            if (RiskBlocked() || Positions.Count != 0 || PendingOrders.Count != 0)
            { Print("WAIT: risk block or existing positions/orders."); return; }
            if (signal == 0) { Print("WAIT: {0}", reason); return; }
            bool buy = signal > 0;
            var history = History.FindAll(Label, SymbolName);
            if (EntriesToday() >= MaxDailyEntries || history.Length >= MaxTotalEntries)
            { Print("SKIP: pilot daily or total trade count limit."); return; }
            var last = history.OrderByDescending(t => t.EntryTime).FirstOrDefault();
            if (last != null && (Server.Time - last.EntryTime).TotalMinutes < 5)
            { Print("SKIP: 5-minute entry cooldown."); return; }

            double budget = V7RiskPolicy.Budget(Capital, RiskPercent, VirtualEquity, EquityFloor, DailyLimit, DailyRiskPnL());
            var direction = buy ? TradeType.Buy : TradeType.Sell;
            double minMargin = buy ? minBuyMargin : minSellMargin;
            if (!TrendSignalRules.RiskAllows(budget, minRisk, minMargin, marginCap, spread, stop))
            { Print("SKIP: signal exists. minRisk={0:F2}, budget={1:F2}, minMargin={2:F2}, marginCap={3:F2}, spread={4:F2}, spreadCap={5:F2}", minRisk, budget, minMargin, marginCap, spread, Math.Min(1.5, stop * 0.2)); return; }
            // Largest supported step within BOTH limits; never round up or widen budget.
            double RiskAt(double v) => Symbol.AmountRisked(v, stop + spread + 1.0) + 0.10 * v / 1000.0;
            double MarginAt(double v) => Symbol.GetEstimatedMargin(direction, v);
            double availableMargin = Math.Min(marginCap, 0.49 * Account.FreeMargin);
            double maxVolume = V7RiskPolicy.VolumeCap(Symbol.VolumeInUnitsMax, last != null && last.NetProfit < 0, last == null ? 0 : last.VolumeInUnits);
            double volume = SmartRules.Size(minVol, maxVolume, Symbol.VolumeInUnitsStep, budget, availableMargin, RiskAt, MarginAt);
            if (volume <= 0) { Print("SKIP: no valid dynamic volume."); return; }
            volume = Symbol.NormalizeVolumeInUnits(volume, RoundingMode.Down);
            double actualRisk = RiskAt(volume), actualMargin = MarginAt(volume);
            if (volume < minVol || volume > maxVolume ||
                !TrendSignalRules.RiskAllows(budget, actualRisk, actualMargin, availableMargin, spread, stop) ||
                Account.IsLive || !EnableDemoOrders || RiskBlocked() || InBlackout() || V7RiskPolicy.SessionClosed(Server.Time) || Positions.Count != 0 || PendingOrders.Count != 0) return;
            Print("SIZE: capital={0:F2}, units={1}, estimated risk={2:F2}, budget={3:F2}, margin={4:F2}, margin cap={5:F2}", Capital, volume, actualRisk, budget, actualMargin, availableMargin);
            var result = ExecuteMarketOrder(direction, SymbolName, volume, Label, stop, target, "EURUSD V7 DEMO research only");
            if (!result.IsSuccessful || result.Position == null)
            { Print("DEMO order rejected: {0}", result.Error); return; }
            Print("DEMO EXECUTED: {0}, units={1}, stop={2:F2} pips, target={3:F2} pips, estimated risk={4:F2}, margin={5:F2}", direction, volume, stop, target, actualRisk, actualMargin);
            if (!result.Position.StopLoss.HasValue || !result.Position.TakeProfit.HasValue) CheckRisk();
        }

        protected override void OnStop()
        {
            Positions.Closed -= OnPositionClosed;
            Print("DEMO STOPPED. Observed tick drawdown this instance={0:P2}. Check Positions: stopping the instance does not automatically close trades.", _observedDrawdown);
        }
    }
}
