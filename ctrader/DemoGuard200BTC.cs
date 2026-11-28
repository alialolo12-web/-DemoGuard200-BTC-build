// Demo-only diagnostic prototype. No trade orders are ever submitted.
// A successful build does not demonstrate a profitable strategy.
using System;
using cAlgo.API;
using cAlgo.API.Indicators;
namespace cAlgo.Robots
{
    [Robot(TimeZone = TimeZones.UTC, AccessRights = AccessRights.None)]
    public class DemoGuard200BTC : Robot
    {
        private ExponentialMovingAverage _fast;
        private ExponentialMovingAverage _slow;
        private AverageTrueRange _atr;
        private bool _ready;
        private DateTime _last;
        protected override void OnStart()
        {
            if (Account.IsLive) { Print("BLOCKED: Live accounts forbidden."); Stop(); return; }
            if (Account.Asset.Name != "USD" || Math.Abs(Account.Balance - 200.0) > 0.01)
            { Print("BLOCKED: requires exactly USD 200 DEMO account."); Stop(); return; }
            if (SymbolName != "BTCUSD" || TimeFrame != cAlgo.API.TimeFrame.Minute15)
            { Print("BLOCKED: BTCUSD / m15 required."); Stop(); return; }
            if (Positions.Count != 0 || PendingOrders.Count != 0)
            { Print("BLOCKED: account must have no open positions or orders."); Stop(); return; }
            _fast = Indicators.ExponentialMovingAverage(Bars.ClosePrices, 20);
            _slow = Indicators.ExponentialMovingAverage(Bars.ClosePrices, 50);
            _atr = Indicators.AverageTrueRange(14, MovingAverageType.WilderSmoothing);
            _ready = true;
            Print("DIAGNOSTIC ONLY: minUnits={0}, step={1}, pipSize={2}, pipValue={3}, leverage={4}, balance={5}",
                Symbol.VolumeInUnitsMin, Symbol.VolumeInUnitsStep,
                Symbol.PipSize, Symbol.PipValue, Account.PreciseLeverage, Account.Balance);
            Print("No trading orders in this version. No guarantee of profit.");
        }
        protected override void OnBar()
        {
            if (!_ready || Account.IsLive) { Stop(); return; }
            if (Bars.Count < 100) return;
            bool buy = _fast.Result.Last(2) <= _slow.Result.Last(2)
                && _fast.Result.Last(1) > _slow.Result.Last(1);
            bool sell = _fast.Result.Last(2) >= _slow.Result.Last(2)
                && _fast.Result.Last(1) < _slow.Result.Last(1);
            if (!buy && !sell) return;
            var atr = _atr.Result.Last(1);
            if (atr <= 0 || Symbol.PipSize <= 0 || Symbol.PipValue <= 0) return;
            var stopPips = Math.Max(10.0, 2.0 * atr / Symbol.PipSize);
            var spreadPips = Math.Max(0.0, (Symbol.Ask-Symbol.Bid)/Symbol.PipSize);
            var minimumRisk = Symbol.VolumeInUnitsMin *
                (stopPips + 2 * spreadPips + 1) * Symbol.PipValue + 0.20;
            if ((Server.Time - _last).TotalMinutes < 10) return;
            _last = Server.Time;
            Print("{0} SIGNAL ONLY: minUnits={1}, estimatedRiskUSD={2:F2}, riskBudgetUSD=0.50, spreadPips={3:F2}; orders disabled.",
                buy ? "BUY" : "SELL", Symbol.VolumeInUnitsMin, minimumRisk, spreadPips);
            if (minimumRisk > 0.50)
                Print("BLOCKED: minimum contract exceeds estimated risk budget.");
        }
    }
}
