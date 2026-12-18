using System;
using System.Collections.Generic;
using cAlgo.Robots.UltimateAI;

// Deterministic artificial OHLC paths for engineering tests only. They are not
// market samples, training data, simulated financial evidence or fitted prices.
public sealed class StrategyFixture
{
    public List<MarketBar> Fast = new List<MarketBar>();
    public List<MarketBar> Higher = new List<MarketBar>();
    public DateTime Now = new DateTime(2021, 6, 1, 0, 0, 0, DateTimeKind.Utc);
    public TimeSpan FastPeriod, HigherPeriod;
    public AssetKind Kind;
    public double Spread = .001;
}

public static class StrategyFixtures
{
    public static StrategyFixture Create(string strategy, int fastMinutes = 60)
    {
        var f = new StrategyFixture { FastPeriod = TimeSpan.FromMinutes(fastMinutes),
            HigherPeriod = TimeSpan.FromMinutes(fastMinutes <= 15 ? 60 : fastMinutes <= 60 ? 240 : 1440),
            Kind = strategy == "V2_COMPRESSION_RELEASE" ? AssetKind.Crypto : AssetKind.Forex };
        const int count = 200;
        for (int i = 0; i < count; i++)
        {
            double c, o, high, low;
            if (strategy == "V2_FX_RANGE_FAILURE")
            {
                c = 100 + .5 * Math.Sin(2 * Math.PI * (i - 198) / 32 - Math.PI / 2);
                o = 100 + .5 * Math.Sin(2 * Math.PI * (i - 199) / 32 - Math.PI / 2);
                high = Math.Max(o, c) + .02; low = Math.Min(o, c) - .02;
                if (i == 199) { o = 99.49; c = 99.60; high = 99.62; low = 99.44; }
            }
            else if (strategy == "V2_CHANNEL_TREND")
            {
                c = 100 + i * .035; o = c - .03; high = c + .04; low = o - .03;
                if (i == 199) { o = 100 + 198 * .035 + .01; c = o + .13; high = c + .01; low = o - .01; }
            }
            else if (strategy == "V2_COMPRESSION_RELEASE")
            {
                c = 100 + (i >= 179 ? .02 : .12) * Math.Sin(i * .6);
                o = c; double wick = i >= 179 ? .02 : .10;
                high = c + wick; low = c - wick;
                if (i == 199) { o = 100; c = 100.12; high = 100.13; low = 99.99; }
            }
            else if (strategy == "V2_TREND_PULLBACK")
            {
                c = 100 + i * .05;
                if (i == 196) c = 109.60;
                if (i == 197) c = 109.42;
                if (i == 198) c = 109.15;
                o = c; high = c + .30; low = c - .30;
                if (i == 199) { o = 109.15; c = 109.55; high = 109.65; low = 109.05; }
            }
            else throw new ArgumentException("Unknown fixture strategy", nameof(strategy));
            f.Fast.Add(new MarketBar(f.Now - TimeSpan.FromTicks(f.FastPeriod.Ticks * (count - i)), o, high, low, c, 100));
        }
        for (int i = 0; i < 100; i++)
        {
            bool trend = strategy == "V2_CHANNEL_TREND" || strategy == "V2_TREND_PULLBACK";
            double c = trend ? 100 + i * .05 : 100;
            f.Higher.Add(new MarketBar(f.Now - TimeSpan.FromTicks(f.HigherPeriod.Ticks * (100 - i)), c, c + .05, c - .05, c, 100));
        }
        return f;
    }

    public static StrategyFixture Transform(StrategyFixture original, double scale, bool mirror)
    {
        var f = new StrategyFixture { Now = original.Now, Kind = original.Kind,
            FastPeriod = original.FastPeriod, HigherPeriod = original.HigherPeriod, Spread = original.Spread * scale };
        MarketBar Convert(MarketBar b)
        {
            double Price(double value) => scale * (mirror ? 220 - value : value);
            return new MarketBar(b.Time, Price(b.Open), Price(mirror ? b.Low : b.High), Price(mirror ? b.High : b.Low), Price(b.Close), b.Volume);
        }
        foreach (var b in original.Fast) f.Fast.Add(Convert(b));
        foreach (var b in original.Higher) f.Higher.Add(Convert(b));
        return f;
    }
}
