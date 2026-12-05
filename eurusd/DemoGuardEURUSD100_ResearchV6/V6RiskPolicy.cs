using System;
using System.Collections.Generic;
namespace cAlgo.Robots
{
    public static class V6RiskPolicy
    {
        public static double DailyLimit(double dayStart, double percent)
        {
            if (!double.IsFinite(dayStart) || !double.IsFinite(percent) || percent < 0 || percent > 2) return 0;
            return Math.Min(2.0, Math.Max(0, dayStart) * percent / 100.0);
        }
        public static double EquityFloor(double peak, double percent)
        {
            if (!double.IsFinite(peak) || !double.IsFinite(percent) || percent < 1 || percent > 10) return double.PositiveInfinity;
            peak = Math.Max(100, peak);
            double floor = Math.Max(90, peak * (1-percent/100.0));
            if (peak >= 105) floor = Math.Max(floor, 100 + (peak-100)*0.5);
            return floor;
        }
        public static bool ClosedBreach(IEnumerable<double> profits, double percent)
        {
            double balance = 100, peak = 100;
            foreach (double pl in profits)
            {
                if (!double.IsFinite(pl)) return true;
                balance += pl; peak = Math.Max(peak, balance);
                if (balance <= EquityFloor(peak, percent)) return true;
            }
            return false;
        }
        public static double Budget(double capital,double percent,double equity,double floor,double dailyLimit,double dailyPnL)
        {
            if (!double.IsFinite(capital)||!double.IsFinite(percent)||!double.IsFinite(equity)||!double.IsFinite(floor)||!double.IsFinite(dailyLimit)||!double.IsFinite(dailyPnL)||percent<0.25||percent>2||dailyLimit<=0||dailyLimit>2) return 0;
            return Math.Max(0,Math.Min(capital*percent/100.0,Math.Min(equity-floor,dailyLimit+dailyPnL)));
        }
        public static double VolumeCap(double brokerMax,bool lastLost,double lastUnits)
        {
            if (!double.IsFinite(brokerMax)||brokerMax<=0) return 0;
            if (!lastLost) return brokerMax;
            return double.IsFinite(lastUnits)&&lastUnits>0 ? Math.Min(brokerMax,lastUnits) : 0;
        }
        public static bool SessionClosed(DateTime utc) => utc.DayOfWeek == DayOfWeek.Saturday || utc.DayOfWeek == DayOfWeek.Sunday || (utc.DayOfWeek == DayOfWeek.Friday && utc.Hour >= 20);
    }
}
