// DemoGuard200BTC_AutoDemo — DEMO ONLY. No live-account execution.
// This is a rule-based experiment (EMA crossover + ATR), not self-learning AI.
// $100-equivalent virtual risk budget inside an actual USD 200 demo account.
// Stops and loss limits are estimates; gaps, commissions and slippage can exceed them.
using System;
using System.Linq;
using cAlgo.API;
using cAlgo.API.Indicators;

namespace cAlgo.Robots
{
    [Robot(TimeZone = TimeZones.UTC, AccessRights = AccessRights.None)]
    public class DemoGuard200BTC_AutoDemo : Robot
    {
        private const string BotLabel = "DG200BTC_DEMO_V1";
        private const double EquityStop = 198.0; // No new risk after -$2 from the $200 demo baseline
        private const double MaxDailyClosedLoss = 1.0;
        private const double MaxEstimatedStopRisk = 0.40; // Leaves nominal buffer within $0.50
        private const double MaxEstimatedMargin = 10.0; // Relative to a hypothetical $100 budget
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

        protected override void OnStart()
        {
            // Always perform checks here AND immediately before each order.
            if (Account.IsLive)
            {
                Print("HARD BLOCK: this robot cannot trade any live account.");
                Stop();
                return;
            }

            if (Account.Asset.Name != "USD" ||
                Account.Balance < EquityStop || Account.Balance > 250.0 ||
                Account.Equity <= EquityStop)
            {
                Print("BLOCKED: expected isolated $200 USD DEMO account with equity above $198. Balance={0}; equity={1}",
                    Account.Balance, Account.Equity);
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

            Print("DEMO ONLY. Orders enabled={0}. Balance={1}, Equity={2}, MinUnits={3}, Step={4}, PipSize={5}. Risk/stop <= $0.40, estimated margin <= $10.",
                EnableDemoOrders, Account.Balance, Account.Equity, Symbol.VolumeInUnitsMin,
                Symbol.VolumeInUnitsStep, Symbol.PipSize);
            Print("MAX 2 entries/day, 20 total, closed P/L cutoff -$1/day, equity cutoff $198. NO recovery/martingale. These limits are not guaranteed against slippage or gaps.");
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

            double todayNet = DailyClosedNetProfit();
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
                    Account.Equity, DailyClosedNetProfit(), Positions.Count);

            if (Bars.Count < 100 || Positions.Count > 0 || PendingOrders.Count > 0)
                return;

            if (!EnableDemoOrders)
                return;

            if (Account.Balance < EquityStop || Account.Balance > 250.0 ||
                Account.Equity <= EquityStop || DailyClosedNetProfit() <= -MaxDailyClosedLoss)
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
            double volumeRaw = Symbol.VolumeForFixedRisk(0.35, stopPips);
            if (double.IsNaN(volumeRaw) || double.IsInfinity(volumeRaw) ||
                volumeRaw <= 0) return;

            double volume = Symbol.NormalizeVolumeInUnits(volumeRaw, RoundingMode.Down);
            if (volume < Symbol.VolumeInUnitsMin || volume > Symbol.VolumeInUnitsMax)
            {
                Print("SKIP: smallest allowed BTCUSD volume incompatible with $100-equivalent risk. min={0}, calculated={1}",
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
                Print("SKIP: size/margin check. volume={0}, stopRisk={1:F2}, margin={2:F2}, maxStopRisk=0.40, maxMargin=10.00",
                    volume, estimatedStopRisk, margin);
                return;
            }

            // Check again just before issuing an order.
            if (Account.IsLive || Positions.Count > 0 || PendingOrders.Count > 0 ||
                Account.Equity <= EquityStop || EntriesToday() >= MaximumDailyEntries)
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
