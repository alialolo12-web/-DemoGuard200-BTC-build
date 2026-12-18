using System;
using System.Collections.Generic;
using cAlgo.Robots.UltimateAI;

internal static class Program
{
    private static int _passed;
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("Review regression failed: " + name);
        _passed++;
    }
    private static List<MarketBar> Bars(int count, int hours)
    {
        var result = new List<MarketBar>();
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        double price = 100;
        for (int i = 0; i < count; i++)
        {
            price *= Math.Exp(.001 * Math.Sin(i * .71) + .0003);
            result.Add(new MarketBar(start.AddHours(i * hours), price, price, price, price, 10));
        }
        return result;
    }
    private static void Main()
    {
        bool rejected = false;
        try { AssetClassifier.ParseOverrides("UNVERIFIED=99"); }
        catch (ArgumentException) { rejected = true; }
        Check(rejected, "undefined numeric asset kind rejected");
        Check(AssetClassifier.ParseOverrides("US500=Index")["US500"] == AssetKind.Index, "explicit valid asset class accepted");
        Check(AssetClassifier.Classify("US", "US", "USD") == AssetKind.Unknown, "ambiguous US is not silently a stock");
        Check(AssetClassifier.Classify("AAPL", "AAPL", "USD") == AssetKind.Equity, "curated equity preserved");

        var spec = new InstrumentSpec { Kind = (AssetKind)99, TickSize = .01, PipSize = .01, MinUnits = 1,
            MaxUnits = 100, StepUnits = 1, MoneyPerPriceUnit = 1 };
        Check(!spec.Valid, "undefined instrument kind rejected");
        spec.Kind = AssetKind.Equity;
        Check(spec.Valid, "valid broker contract accepted");
        Check(PortfolioMath.RiskGate(200, 200, 200, 100, 20) == "INVALID_ACCOUNT_RISK", "100 percent daily loss cannot disable protection");
        Check(PortfolioMath.RiskGate(200, 200, 200, 5, 101) == "INVALID_ACCOUNT_RISK", "drawdown percentage over 100 rejected");
        Check(PortfolioMath.RiskGate(200, 200, 200, 5, 20) == "CLEAR", "normal risk state preserved");
        Check(PortfolioMath.RiskGate(189, 200, 200, 5, 20) == "DAILY_LOSS", "valid daily loss still trips");

        var hourly = Bars(122, 1);
        double same = PortfolioMath.SignedCorrelation(hourly, hourly, 1, 1, out int samples);
        Check(samples == 121 && Math.Abs(same - 1) < 1e-12, "aligned intervals preserve perfect correlation");
        double hedge = PortfolioMath.SignedCorrelation(hourly, hourly, 1, -1, out samples);
        Check(Math.Abs(hedge + 1) < 1e-12, "signed direction applied");
        double mismatched = PortfolioMath.SignedCorrelation(hourly, Bars(61, 2), 1, 1, out samples);
        Check(double.IsNaN(mismatched) && samples == 0, "matching endpoints with different return durations excluded");

        var malformed = Bars(122, 1);
        var original = malformed[50];
        malformed[50] = new MarketBar(malformed[49].Time, original.Open, original.High, original.Low, original.Close, original.Volume);
        Check(double.IsNaN(PortfolioMath.SignedCorrelation(hourly, malformed, 1, 1, out _)), "duplicate timestamps fail correlation safely");
        var shortHistory = Bars(40, 1);
        Check(double.IsNaN(PortfolioMath.SignedCorrelation(shortHistory, shortHistory, 1, 1, out samples)) && samples == 39,
            "insufficient effective interval sample rejected");
        Console.WriteLine("PASS: " + _passed + " independent core review regressions (software correctness, not broker trades)");
    }
}
