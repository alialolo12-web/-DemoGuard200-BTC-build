using System;

namespace cAlgo.Robots.UltimateAI
{
    // Fixed, explicit bindings. A higher bar is still admitted only when its
    // complete period ended at or before the signal evaluation clock.
    public static class SignalTimeframes
    {
        public static bool Supported(int minutes) => minutes == 1 || minutes == 5 || minutes == 15 ||
            minutes == 30 || minutes == 60 || minutes == 240;
        public static int HigherMinutes(int minutes)
        {
            if (!Supported(minutes)) throw new ArgumentOutOfRangeException(nameof(minutes));
            return minutes <= 15 ? 60 : minutes <= 60 ? 240 : 1440;
        }
        public static string Label(int minutes) => minutes == 1440 ? "D1" : minutes >= 60 ? "H" + (minutes / 60) : "M" + minutes;
    }

    public static class OpportunityRanking
    {
        // This is an execution-priority heuristic, not a prediction of returns.
        // Only a fully costed, affordable, qualified plan receives a priority.
        // Dollar/contract price is never a proxy for affordability. Net target,
        // risk and margin are all denominated in the current account currency.
        public static double Priority(OrderPlan plan, double quality, double riskBudget, double marginRoom)
        {
            if (plan == null || !plan.Accepted || !MathEx.Positive(quality) || !MathEx.Positive(riskBudget) ||
                !MathEx.Positive(marginRoom) || !MathEx.Positive(plan.Units) || !MathEx.Positive(plan.Risk) ||
                !MathEx.Positive(plan.ExpectedNetTarget) || !MathEx.Finite(plan.Margin) || plan.Margin < 0 ||
                plan.Risk > riskBudget + 1e-8 || plan.Margin > marginRoom + 1e-8)
                return double.NegativeInfinity;
            double priority = quality * (plan.ExpectedNetTarget / plan.Risk) / (1 + plan.Margin / marginRoom);
            return MathEx.Positive(priority) ? priority : double.NegativeInfinity;
        }
    }
}
