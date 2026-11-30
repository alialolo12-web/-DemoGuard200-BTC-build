// DemoGuardEURUSD100_TrendV3: DEMO ONLY. Closed M5 continuation/pullback, closed M15 EMA trend and ATR risk. Research only.
// Uses USD 100 virtual starting capital inside an isolated USD 200 demo account.
// No credentials, no live trading, no external service dependencies.
using System;
using System.Linq;
using cAlgo.API;
using cAlgo.API.Indicators;

namespace cAlgo.Robots
{
    [Robot(TimeZone = TimeZones.UTC, AccessRights = AccessRights.None)]
    public class DemoGuardEURUSD100_TrendV3 : Robot
    {
        private const string Label = "DG_EURUSD100_TREND_V3_DEMO";
        private const double ActualStart = 200.0;
        private const double VirtualStart = 100.0;
        private const int MaxDailyEntries = 2;
        private const int MaxTotalEntries = 50;
        private ExponentialMovingAverage _fast;
        private ExponentialMovingAverage _slow;
        private Bars _trendBars;
        private ExponentialMovingAverage _trendFast, _trendSlow;
        private AverageTrueRange _atr;
        private bool _ready, _closing;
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

        private double VirtualBalance { get { return VirtualStart + Account.Balance - ActualStart; } }
        private double VirtualEquity { get { return VirtualStart + Account.Equity - ActualStart; } }
        private double Capital { get { return Math.Max(0, Math.Min(VirtualBalance, VirtualEquity)); } }
        private double RiskBudget { get { return Capital * RiskPercent / 100.0; } }
        private double DailyLimit { get { return VirtualStart * DailyLossPercent / 100.0; } }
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
            if (!ParametersValid() || !Isolated() || Symbol.PipSize <= 0 ||
                Symbol.VolumeInUnitsMin <= 0 || Symbol.VolumeInUnitsStep <= 0 || Symbol.PipValue <= 0)
            { Print("BLOCKED: check risk settings, contract, and isolated USD 200 DEMO balance/history. No other trades/deposits."); Stop(); return; }
            _fast = Indicators.ExponentialMovingAverage(Bars.ClosePrices, 9);
            _slow = Indicators.ExponentialMovingAverage(Bars.ClosePrices, 20);
            _trendBars = MarketData.GetBars(cAlgo.API.TimeFrame.Minute15, SymbolName);
            _trendFast = Indicators.ExponentialMovingAverage(_trendBars.ClosePrices, 20);
            _trendSlow = Indicators.ExponentialMovingAverage(_trendBars.ClosePrices, 50);
            _atr = Indicators.AverageTrueRange(_trendBars, 14, MovingAverageType.WilderSmoothing);
            _ready = true;
            Positions.Closed += OnPositionClosed;
            Print("EURUSD DEMO ONLY: enabled={0}, actualBalance={1:F2}, virtualBalance={2:F2}, virtualEquity={3:F2}, minUnits={4}, step={5}, pipSize={6}, pipValue={7}",
                EnableDemoOrders, Account.Balance, VirtualBalance, VirtualEquity, Symbol.VolumeInUnitsMin, Symbol.VolumeInUnitsStep, Symbol.PipSize, Symbol.PipValue);
            Print("RISK: budget incl. estimated costs USD {0:F2}, daily USD {1:F2}, virtual equity floor USD {2:F2}, max estimated margin 10% of virtual capital. Max 2 entries/day, 50 total.", RiskBudget, DailyLimit, EquityFloor);
            Print("Observe first. Rule-based test, no proven profits. Costs/slippage/gaps may exceed stop estimates.");
            PreviewSignals();
            Evaluate(false);
        }

        private void OnPositionClosed(PositionClosedEventArgs args)
        {
            if (args.Position.Label == Label && args.Position.SymbolName == SymbolName)
                Print("DEMO CLOSED: net USD {0:F2}, virtual balance USD {1:F2}", args.Position.NetProfit, VirtualBalance);
        }

        private bool RiskBlocked()
        {
            return VirtualEquity <= EquityFloor || DailyRiskPnL() <= -DailyLimit || !Isolated();
        }
        private void CheckRisk()
        {
            if (!_ready) return;
            if (Account.IsLive) { Stop(); return; }
            var own = Positions.FindAll(Label, SymbolName);
            if (!_closing && !RiskBlocked() && (EnableDemoOrders || own.Length == 0) &&
                own.All(p => p.StopLoss.HasValue && p.TakeProfit.HasValue)) return;
            if (!_closing)
            {
                _closing = true;
                Print("RISK STOP: virtual equity={0:F2}, floor={1:F2}, daily P/L={2:F2}. Attempting to close only own demo positions.", VirtualEquity, EquityFloor, DailyRiskPnL());
            }
            if ((Server.Time - _lastCloseAttempt).TotalSeconds < 10) return;
            _lastCloseAttempt = Server.Time;
            foreach (var position in own)
            {
                var close = ClosePosition(position);
                Print("RISK CLOSE: success={0}, error={1}", close.IsSuccessful, close.Error);
            }
            if (Positions.FindAll(Label, SymbolName).Length == 0) Stop();
        }
        protected override void OnTick() { CheckRisk(); }
        protected override void OnBar()
        {
            if (!_ready || _closing || Account.IsLive) return;
            CheckRisk();
            if (_closing) return;
            _bars++;
            Evaluate(true);
        }

        private bool ReadSignal(int index, out int trendIndex, out int direction, out string reason)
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

        private void Evaluate(bool mayTrade)
        {
            if (Account.IsLive || !_ready || _closing) return;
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
            if (RiskBlocked() || Positions.Count != 0 || PendingOrders.Count != 0)
            { Print("WAIT: risk block or existing positions/orders."); return; }
            if (signal == 0) { Print("WAIT: {0}", reason); return; }
            bool buy = signal > 0;
            if (History.FindAll(Label, SymbolName).Length >= MaxTotalEntries || EntriesToday() >= MaxDailyEntries)
            { Print("SKIP: trade count limit."); return; }
            var last = History.FindAll(Label, SymbolName).OrderByDescending(t => t.EntryTime).FirstOrDefault();
            if (last != null && (Server.Time - last.EntryTime).TotalMinutes < 60)
            { Print("SKIP: cooldown."); return; }

            double budget = Math.Min(RiskBudget, Math.Min(VirtualEquity - EquityFloor, DailyLimit + DailyRiskPnL()));
            var direction = buy ? TradeType.Buy : TradeType.Sell;
            double minMargin = buy ? minBuyMargin : minSellMargin;
            if (!TrendSignalRules.RiskAllows(budget, minRisk, minMargin, marginCap, spread, stop))
            { Print("SKIP: signal exists. minRisk={0:F2}, budget={1:F2}, minMargin={2:F2}, marginCap={3:F2}, spread={4:F2}, spreadCap={5:F2}", minRisk, budget, minMargin, marginCap, spread, Math.Min(1.5, stop * 0.2)); return; }
            // Sizing is deliberately capped at the minimum broker volume for this first trial.
            // Never round a below-minimum requested order upward.
            double volume = minVol;
            if (volume > Symbol.VolumeInUnitsMax || minMargin >= 0.5 * Account.FreeMargin ||
                Account.IsLive || !EnableDemoOrders || RiskBlocked() || Positions.Count != 0 || PendingOrders.Count != 0) return;
            var result = ExecuteMarketOrder(direction, SymbolName, volume, Label, stop, target, "EURUSD M5/M15 DEMO research only");
            if (!result.IsSuccessful || result.Position == null)
            { Print("DEMO order rejected: {0}", result.Error); return; }
            Print("DEMO EXECUTED: {0}, units={1}, stop={2:F2} pips, target={3:F2} pips, estimated risk={4:F2}, margin={5:F2}", direction, volume, stop, target, minRisk, minMargin);
            if (!result.Position.StopLoss.HasValue || !result.Position.TakeProfit.HasValue) CheckRisk();
        }

        protected override void OnStop()
        {
            Positions.Closed -= OnPositionClosed;
            Print("DEMO STOPPED. Check Positions: stopping the instance does not automatically close trades.");
        }
    }
}
