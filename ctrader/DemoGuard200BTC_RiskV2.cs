// DemoGuard200BTC_RiskV2 — DEMO ONLY. No live-account execution.
// This is a rule-based experiment (EMA crossover + ATR), not self-learning AI.
// Percent-based risk limits on an isolated USD 200 demo account; 100 USD live accounts are blocked.
// Stops and loss limits are estimates; gaps, commissions and slippage can exceed them.
using System;
using System.Linq;
using cAlgo.API;
using cAlgo.API.Indicators;

namespace cAlgo.Robots
{
    [Robot(TimeZone = TimeZones.UTC, AccessRights = AccessRights.None)]
    public class DemoGuard200BTC_RiskV2 : Robot
    {
        private const string BotLabel = "DG200BTC_DEMO_RISK_V2";
        private const double DemoStartingCapital = 200.0;
        private const double MaxEstimatedMargin = 10.0; // Hold margin budget conservative
        private const int MaximumDailyEntries = 2;
        private const int MaximumLifetimeEntries = 20;
        private ExponentialMovingAverage _ema20;
        private ExponentialMovingAverage _ema50;
        private AverageTrueRange _atr;
        private int _bars;
        private bool _ready;
        private bool _halting;

        [Parameter("Enable DEMO orders", DefaultValue = false)]
        public bool EnableDemoOrders { get; set; }

        [Parameter("Total loss limit (%)", DefaultValue = 5.0, MinValue = 1.0, MaxValue = 7.5, Step = 0.5)]
        public double TotalLossPercent { get; set; }

        [Parameter("Daily loss limit (%)", DefaultValue = 1.0, MinValue = 0.25, MaxValue = 3.0, Step = 0.25)]
        public double DailyLossPercent { get; set; }

        [Parameter("Risk per trade (%)", DefaultValue = 0.25, MinValue = 0.10, MaxValue = 0.50, Step = 0.05)]
        public double TradeRiskPercent { get; set; }

        private double EquityStop
        {
            get { return DemoStartingCapital * (1.0 - TotalLossPercent / 100.0); }
        }
        private double MaxDailyClosedLoss
        {
            get { return DemoStartingCapital * DailyLossPercent / 100.0; }
        }
        // Reserve $0.10 for estimated trading frictions before sizing.
        private double MaxEstimatedStopRisk
        {
            get { return Math.Max(0.05, DemoStartingCapital * TradeRiskPercent / 100.0 - 0.10); }
        }

        protected override void OnStart()
        {
            // Always perform checks here AND immediately before each order.
            if (Account.IsLive)
            {
                Print("HARD BLOCK: this robot cannot trade any live account.");
                Stop();
                return;
            }

            if (TotalLossPercent < 1.0 || TotalLossPercent > 7.5 ||
                DailyLossPercent < 0.25 || DailyLossPercent > 3.0 ||
                TradeRiskPercent < 0.10 || TradeRiskPercent > 0.50)
            {
                Print("BLOCKED: risk parameters outside safety bounds.");
                Stop();
                return;
            }

            if (Account.Asset.Name != "USD" ||
                Account.Balance < EquityStop || Account.Balance > 250.0 ||
                Account.Equity <= EquityStop)
            {
                Print("BLOCKED: isolated USD 200 DEMO required. Equity stop={0:F2}, balance={1:F2}, equity={2:F2}",
                    EquityStop, Account.Balance, Account.Equity);
                Stop();
                return;
            }

            if (SymbolName != "BTCUSD" || TimeFrame != cAlgo.API.TimeFrame.Minute15)
            {
                Print("BLOCKED: select BTCUSD / m15 exactly.");
                Stop();
                return;
            }

            if (Symbol.PipSize <= 0 || Symbol.VolumeInUnitsMin <= 0 ||
                Symbol.VolumeInUnitsStep <= 0)
            {
                Print("BLOCKED: invalid symbol contract specifications.");
                Stop();
                return;
            }

            if (Positions.Count != Positions.FindAll(BotLabel, SymbolName).Length ||
                PendingOrders.Count != 0)
            {
                Print("BLOCKED: remove other positions/orders from DEMO, and stop other bots.");
                Stop();
                return;
            }

            _ema20 = Indicators.ExponentialMovingAverage(Bars.ClosePrices, 20);
            _ema50 = Indicators.ExponentialMovingAverage(Bars.ClosePrices, 50);
            _atr = Indicators.AverageTrueRange(14, MovingAverageType.WilderSmoothing);
            _ready = true;
            Positions.Closed += OnPositionClosed;

            Print("DEMO ONLY. enabled={0}, balance={1:F2}, equity={2:F2}, minUnits={3}, step={4}, pipSize={5}.",
                EnableDemoOrders, Account.Balance, Account.Equity, Symbol.VolumeInUnitsMin,
                Symbol.VolumeInUnitsStep, Symbol.PipSize);
            Print("Risk: totalLoss={0:F2}% => equity stop USD {1:F2}; dailyLoss={2:F2}% => USD {3:F2}; tradeRisk={4:F2}% => estimated stop risk cap USD {5:F2}; margin cap USD {6:F2}.",
                TotalLossPercent, EquityStop, DailyLossPercent, MaxDailyClosedLoss,
                TradeRiskPercent, MaxEstimatedStopRisk, MaxEstimatedMargin);
            Print("MAX 2 entries/day, 20 total. NO martingale. STOP and risk estimates cannot guarantee max losses under gaps, fees or slippage.");
            if (!EnableDemoOrders)
                Print("SAFE OBSERVE MODE: toggle Enable DEMO orders to TRUE only when ready for simulated orders.");
        }

        private void OnPositionClosed(PositionClosedEventArgs e)
        {
            if (e.Position.Label == BotLabel && e.Position.SymbolName == SymbolName)
                Print("DEMO position {0} closed, net P/L={1:F2}, equity={2:F2}.",
                    e.Position.Id, e.Position.NetProfit, Account.Equity);
        }

        protected override void OnTick()
        {
            if (!_ready || _halting) return;
            if (Account.IsLive) { Print("HARD BLOCK LIVE."); Stop(); return; }

            double todayNet = DailyNetIncludingOpen();
            if (Account.Equity <= EquityStop || todayNet <= -MaxDailyClosedLoss)
            {
                Print("RISK STOP: equity={0:F2}, closed today={1:F2}; attempting to close ONLY this bot's positions.",
                    Account.Equity, todayNet);
                _halting = true;
                foreach (var position in Positions.FindAll(BotLabel, SymbolName))
                {
                    var result = ClosePosition(position);
                    Print("Risk stop closure {0}: success={1} error={2}",
                        position.Id, result.IsSuccessful, result.Error);
                }
                Stop();
            }
        }

        private double DailyClosedNetProfit()
        {
            return History.FindAll(BotLabel, SymbolName)
                .Where(x => x.ClosingTime.Date == Server.Time.Date)
                .Sum(x => x.NetProfit);
        }

        // Open P/L is included so a losing open position can trigger the daily stop.
        private double DailyNetIncludingOpen()
        {
            return DailyClosedNetProfit() +
                Positions.FindAll(BotLabel, SymbolName).Sum(x => x.NetProfit);
        }

        private int EntriesToday()
        {
            // History persists after cBot restarts; an open entry is counted separately.
            return History.FindAll(BotLabel, SymbolName)
                .Count(x => x.EntryTime.Date == Server.Time.Date) +
                Positions.FindAll(BotLabel, SymbolName)
                    .Count(x => x.EntryTime.Date == Server.Time.Date);
        }

        protected override void OnBar()
        {
            if (!_ready || _halting || Account.IsLive) return;
            _bars++;
            if (_bars == 1 || _bars % 24 == 0)
                Print("HEARTBEAT: mode={0}, equity={1:F2}, closedToday={2:F2}, positions={3}",
                    EnableDemoOrders ? "DEMO ORDERS" : "OBSERVE",
                    Account.Equity, DailyNetIncludingOpen(), Positions.Count);

            if (Bars.Count < 100 || Positions.Count > 0 || PendingOrders.Count > 0)
                return;

            if (!EnableDemoOrders)
                return;

            if (Account.Balance < EquityStop || Account.Balance > 250.0 ||
                Account.Equity <= EquityStop || DailyNetIncludingOpen() <= -MaxDailyClosedLoss)
                return;

            var trades = History.FindAll(BotLabel, SymbolName);
            if (trades.Length >= MaximumLifetimeEntries ||
                EntriesToday() >= MaximumDailyEntries)
                return;

            // Use CLOSED bars only to avoid reacting to an unfinished candle.
            bool buy = _ema20.Result.Last(2) <= _ema50.Result.Last(2) &&
                       _ema20.Result.Last(1) > _ema50.Result.Last(1);
            bool sell = _ema20.Result.Last(2) >= _ema50.Result.Last(2) &&
                        _ema20.Result.Last(1) < _ema50.Result.Last(1);
            if (buy == sell) return;

            var lastEntry = trades.OrderByDescending(x => x.EntryTime).FirstOrDefault();
            if (lastEntry != null && (Server.Time - lastEntry.EntryTime).TotalMinutes < 60)
                return;

            double atr = _atr.Result.Last(1);
            if (double.IsNaN(atr) || double.IsInfinity(atr) ||
                atr <= 0 || Symbol.PipSize <= 0) return;
            double stopPips = Math.Max(20.0, 2.0 * atr / Symbol.PipSize);
            double takePips = stopPips * 1.5;
            double spreadPips = (Symbol.Ask - Symbol.Bid) / Symbol.PipSize;

            if (double.IsNaN(spreadPips) || spreadPips < 0 ||
                spreadPips > 0.15 * stopPips)
            {
                Print("SKIP: spread too large relative to stop.");
                return;
            }

            var direction = buy ? TradeType.Buy : TradeType.Sell;
            // VolumeForFixedRisk is an estimate, NOT a guaranteed maximum loss.
            double volumeRaw = Symbol.VolumeForFixedRisk(Math.Max(0.05, MaxEstimatedStopRisk - 0.05), stopPips);
            if (double.IsNaN(volumeRaw) || double.IsInfinity(volumeRaw) ||
                volumeRaw <= 0) return;

            double volume = Symbol.NormalizeVolumeInUnits(volumeRaw, RoundingMode.Down);
            if (volume < Symbol.VolumeInUnitsMin || volume > Symbol.VolumeInUnitsMax)
            {
                Print("SKIP: smallest allowed BTCUSD volume incompatible with percentage risk. min={0}, calculated={1}",
                    Symbol.VolumeInUnitsMin, volume);
                return;
            }

            double estimatedStopRisk = Symbol.AmountRisked(volume, stopPips);
            double margin = Symbol.GetEstimatedMargin(direction, volume);
            if (double.IsNaN(estimatedStopRisk) || double.IsInfinity(estimatedStopRisk) ||
                double.IsNaN(margin) || double.IsInfinity(margin) ||
                estimatedStopRisk <= 0 || estimatedStopRisk > MaxEstimatedStopRisk ||
                margin <= 0 || margin > MaxEstimatedMargin ||
                margin >= 0.5 * Account.FreeMargin)
            {
                Print("SKIP: size/margin. volume={0}, stopRisk={1:F2}, margin={2:F2}, maxStopRisk={3:F2}, maxMargin={4:F2}",
                    volume, estimatedStopRisk, margin, MaxEstimatedStopRisk, MaxEstimatedMargin);
                return;
            }

            // Check again just before issuing an order.
            if (Account.IsLive || Positions.Count > 0 || PendingOrders.Count > 0 ||
                Account.Balance < EquityStop || Account.Equity <= EquityStop ||
                DailyNetIncludingOpen() <= -MaxDailyClosedLoss ||
                EntriesToday() >= MaximumDailyEntries)
                return;

            var order = ExecuteMarketOrder(direction, SymbolName, volume,
                BotLabel, stopPips, takePips, "DEMO ONLY - fixed stop & target");
            if (!order.IsSuccessful || order.Position == null)
            {
                Print("DEMO order rejected: error={0}", order.Error);
                return;
            }

            Print("DEMO order executed. id={0}, {1}, units={2}, SL={3:F1} pips, TP={4:F1} pips, estimatedStopRisk={5:F2}, estimatedMargin={6:F2}",
                order.Position.Id, direction, volume, stopPips, takePips,
                estimatedStopRisk, margin);

            if (!order.Position.StopLoss.HasValue || !order.Position.TakeProfit.HasValue)
            {
                Print("EMERGENCY: missing server-side stop/target, attempt to close position.");
                var closing = ClosePosition(order.Position);
                Print("Emergency close success={0}, error={1}", closing.IsSuccessful, closing.Error);
                _halting = true;
                Stop();
            }
        }

        protected override void OnStop()
        {
            Print("DEMO ROBOT STOPPED. Check the Positions screen: stopping an instance does not by itself close any remaining trades.");
        }
    }
}
