using System;
using System.Collections.Generic;
using System.Linq;

namespace cAlgo.Robots.UltimateAI
{
    public enum AssetKind { Unknown, Forex, Crypto, Metal, Energy, Index, Equity }
    public static class MathEx
    {
        public static bool Finite(double x) => !double.IsNaN(x) && !double.IsInfinity(x);
        public static bool Positive(double x) => Finite(x) && x > 0;
        public static double Clamp(double x, double lo, double hi) => Math.Max(lo, Math.Min(hi, x));
        public static double Up(double x, double step) => Positive(x) && Positive(step) ? Math.Ceiling(x / step - 1e-10) * step : double.NaN;
        public static double Down(double x, double step) => Positive(x) && Positive(step) ? Math.Floor(x / step + 1e-10) * step : 0;
        public static DateTime Utc(DateTime t) => DateTime.SpecifyKind(t, DateTimeKind.Utc);
    }
    // Time is the OPEN time. Only Time + period <= decision time is eligible.
    public readonly struct MarketBar
    {
        public DateTime Time { get; }
        public double Open { get; } public double High { get; } public double Low { get; } public double Close { get; } public double Volume { get; }
        public MarketBar(DateTime time, double open, double high, double low, double close, double volume = 0)
        { Time = time; Open = open; High = high; Low = low; Close = close; Volume = volume; }
        public bool Valid => Time.Kind != DateTimeKind.Local && MathEx.Positive(Open) && MathEx.Positive(High) && MathEx.Positive(Low) && MathEx.Positive(Close) &&
            High >= Math.Max(Open, Close) && Low <= Math.Min(Open, Close) && High >= Low && MathEx.Finite(Volume) && Volume >= 0;
    }
    public sealed class AssetProfile
    {
        public AssetKind Kind { get; set; }
        public double StopAtr { get; set; }
        public double MaxSpreadAtr { get; set; }
        public double RiskScale { get; set; }
        public double MaxAtrFraction { get; set; }
        public static AssetProfile For(AssetKind kind)
        {
            // Research priors, not fitted claims. Sizing always uses actual broker contract metadata.
            switch (kind)
            {
                case AssetKind.Forex: return new AssetProfile { Kind = kind, StopAtr = 1.45, MaxSpreadAtr = .18, RiskScale = 1, MaxAtrFraction = .02 };
                case AssetKind.Crypto: return new AssetProfile { Kind = kind, StopAtr = 1.9, MaxSpreadAtr = .20, RiskScale = .75, MaxAtrFraction = .10 };
                case AssetKind.Metal: return new AssetProfile { Kind = kind, StopAtr = 1.65, MaxSpreadAtr = .18, RiskScale = .85, MaxAtrFraction = .04 };
                case AssetKind.Energy: return new AssetProfile { Kind = kind, StopAtr = 1.9, MaxSpreadAtr = .18, RiskScale = .70, MaxAtrFraction = .08 };
                case AssetKind.Index: return new AssetProfile { Kind = kind, StopAtr = 1.6, MaxSpreadAtr = .18, RiskScale = .85, MaxAtrFraction = .04 };
                case AssetKind.Equity: return new AssetProfile { Kind = kind, StopAtr = 1.8, MaxSpreadAtr = .15, RiskScale = .65, MaxAtrFraction = .08 };
                default: return new AssetProfile { Kind = AssetKind.Unknown, StopAtr = 0, MaxSpreadAtr = 0, RiskScale = 0, MaxAtrFraction = 0 };
            }
        }
    }
    public static class AssetClassifier
    {
        private static readonly HashSet<string> Fiat = new HashSet<string>("USD EUR GBP JPY CHF CAD AUD NZD SEK NOK DKK SGD HKD ZAR MXN PLN CZK HUF TRY CNH CNY AED SAR QAR KWD BHD OMR INR BRL KRW THB IDR MYR PHP TWD RUB ILS RON CLP COP PEN ARS VND UAH ISK KZT EGP PKR BDT LKR KES NGN GHS MAD TND DZD JOD IQD JMD XAF XOF XPF BGN RSD GEL AMD AZN UZS BYN BOB UYU CRC DOP GTQ HNL NIO PYG VES BMD BSD BBD BZD FJD MUR SCR MVR MNT NPR BND LAK KHR MMK MOP ZMW UGX TZS RWF".Split(' '), StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> Crypto = new HashSet<string>("BTC XBT ETH SOL XRP ADA LTC BCH DOGE DOT AVAX LINK BNB UNI XLM EOS ETC TRX TON SUI APT NEAR ATOM HBAR ALGO XMR ZEC DASH FIL ICP AAVE MKR SKY POL MATIC ARB OP STX IMX INJ TIA SEI RUNE FTM SONIC SHIB PEPE WIF BONK FLOKI BOME PENGU BRETT DOGS NOT 1INCH COMP CRV SNX LDO JUP PYTH DYDX GRT FET ASI RENDER RNDR TAO WLD ENA ONDO KAS KAVA EGLD VET THETA GALA SAND MANA AXS CHZ BAT ZRX ENS QNT LRC ZIL NEO IOTA MIOTA NKN QTUM ZK STRK JTO BSV XTZ XDC KSM MINA ROSE CFX CAKE CRO OKB HYPE BGB BTT HOT CELR OSMO AERO ATH FARTCOIN VIRTUAL GLMR USDT USDC DAI FDUSD TUSD USDE PYUSD EURC".Split(' '), StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> Metals = new HashSet<string>("XAU XAG XPT XPD GOLD SILVER PLATINUM PALLADIUM".Split(' '), StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> Energy = new HashSet<string>("WTI BRENT XTI XBR XNG USOIL UKOIL NATGAS NGAS NATURALGAS CRUDEOIL".Split(' '), StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> Indices = new HashSet<string>("US500 SPX500 SP500 SPX USTEC US100 NAS100 NASDAQ100 NDX US30 DJ30 DJI GER40 DE40 DAX40 DAX GER30 DE30 UK100 FTSE100 FRA40 F40 CAC40 EU50 STOXX50 JP225 JPN225 NIKKEI225 HK50 HSI AUS200 AU200 ESP35 ES35 IT40 CH20".Split(' '), StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> Equities = new HashSet<string>("AAPL MSFT NVDA AMZN GOOG GOOGL META TSLA BRK.B JPM V MA TSM AVGO ORCL NFLX AMD INTC IBM DIS BABA BA KO PEP XOM CVX WMT COST NKE MCD UNH JNJ PFE CSCO QCOM UBER SHOP SAP ASML SONY HSBC".Split(' '), StringComparer.OrdinalIgnoreCase);
        // Broker base/quote metadata is authoritative for FX/crypto/metals. Named CFDs use an explicit catalog.
        // Unknown contracts are not silently treated as FX or stocks; an exact user override can enable them.
        public static AssetKind Classify(string symbol, string baseAsset, string quoteAsset, IReadOnlyDictionary<string, AssetKind> overrides = null)
        {
            if (overrides != null && overrides.TryGetValue(symbol ?? "", out var selected)) return selected;
            var b = (baseAsset ?? "").ToUpperInvariant(); var q = (quoteAsset ?? "").ToUpperInvariant(); var s = (symbol ?? "").ToUpperInvariant();
            if (Fiat.Contains(b) && Fiat.Contains(q) && b != q) return AssetKind.Forex;
            if (b != q && Crypto.Contains(b) && (Fiat.Contains(q) || Crypto.Contains(q))) return AssetKind.Crypto;
            if (Metals.Contains(b) && Fiat.Contains(q)) return AssetKind.Metal;
            if (Energy.Contains(b) || Energy.Contains(s)) return AssetKind.Energy;
            if (Indices.Contains(b) || Indices.Contains(s)) return AssetKind.Index;
            if ((Equities.Contains(b) || Equities.Contains(s)) && Fiat.Contains(q)) return AssetKind.Equity;
            return AssetKind.Unknown;
        }
        // Broker descriptions can establish new cryptocurrency listings without treating
        // every unknown USD CFD or stock ticker as a cryptocurrency.
        public static AssetKind ClassifyBroker(string symbol, string baseAsset, string quoteAsset, string description,
            IReadOnlyDictionary<string, AssetKind> overrides = null)
        {
            if(overrides!=null&&overrides.TryGetValue(symbol??"",out var explicitKind))return explicitKind;
            var b = (baseAsset ?? "").Trim().ToUpperInvariant();
            var q = (quoteAsset ?? "").Trim().ToUpperInvariant();
            var d = (description ?? "").ToUpperInvariant();
            var classified = Classify(symbol,baseAsset,quoteAsset,overrides);
            // Explicit stock descriptions resolve overlapping equity/coin tickers.
            if(classified==AssetKind.Crypto&&(d.Contains("COMMON STOCK")||d.Contains("EQUITY CFD")||d.Contains("SHARE CFD"))&&Fiat.Contains(q))
                return AssetKind.Equity;
            if (classified != AssetKind.Unknown) return classified;
            bool explicitCrypto = d.Contains("CRYPTOCURRENCY") || d.Contains("CRYPTO CURRENCY") ||
                d.Contains("CRYPTO CFD") || d.Contains("CRYPTO ASSET") || d.Contains("DIGITAL CURRENCY") || d.Contains("DIGITAL ASSET CFD");
            return explicitCrypto && b.Length > 0 && b != q && !Fiat.Contains(b) &&
                (Fiat.Contains(q) || Crypto.Contains(q)) ? AssetKind.Crypto : AssetKind.Unknown;
        }
        // Source: Pepperstone UAE cryptocurrency CFD market hours and global
        // crypto spreads tables (reviewed 2026-12-24). The exact aliases are
        // scoped to Pepperstone; no arbitrary unknown USD instrument is traded.
        private static readonly HashSet<string> PepperstoneCrypto = new HashSet<string>(
            "AAVUSD ATMUSD FLOUSD NERUSD ONDUSD PEPUSD SHBUSD BNKUSD MANUSD SANUSD CRYPTO10 CRYPTO20 CRYPTO30".Split(' '),
            StringComparer.OrdinalIgnoreCase);
        public static AssetKind ClassifyV6(string broker,string symbol,string baseAsset,string quoteAsset,string description,
            IReadOnlyDictionary<string, AssetKind> overrides = null)
        {
            if(overrides!=null&&overrides.TryGetValue(symbol??"",out var explicitKind))return explicitKind;
            var d=(description??"").Trim().ToUpperInvariant();
            var b=(baseAsset??"").Trim().ToUpperInvariant();
            var q=(quoteAsset??"").Trim().ToUpperInvariant();
            string name=(symbol??"").Trim();
            int dot=name.IndexOf('.');
            string canonical=dot>0?name.Substring(0,dot):name;
            bool stock=d.Contains("COMMON STOCK")||d.Contains("EQUITY CFD")||d.Contains("SHARE CFD")||d.Contains("EXCHANGE TRADED FUND");
            if(stock&&Fiat.Contains(q))return AssetKind.Equity;
            if((broker??"").IndexOf("Pepperstone",StringComparison.OrdinalIgnoreCase)>=0&&
                PepperstoneCrypto.Contains(canonical)&&Fiat.Contains(q))return AssetKind.Crypto;
            var kind=ClassifyBroker(name,b,q,d,overrides);
            if(kind!=AssetKind.Unknown)return kind;
            if(b.Length>0&&q.Length>0&&b!=q&&
                (d.Contains("FOREIGN EXCHANGE")||d.Contains("FOREX PAIR")||d.Contains("FX PAIR")))
                return AssetKind.Forex;
            // Explicit broker crypto descriptions may describe new cross pairs.
            if(b.Length>0&&q.Length>0&&b!=q&&!Fiat.Contains(b)&&
                (d.Contains("CRYPTOCURRENCY")||d.Contains("CRYPTO CFD")||d.Contains("CRYPTO ASSET")||
                 d.Contains("DIGITAL CURRENCY")||d.Contains("DIGITAL ASSET CFD")||d.Contains("CRYPTO INDEX")))
                return AssetKind.Crypto;
            return AssetKind.Unknown;
        }
        public static Dictionary<string, AssetKind> ParseOverrides(string text)
        {
            var result = new Dictionary<string, AssetKind>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in (text ?? "").Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var p = item.Split('=');
                if (p.Length != 2 || string.IsNullOrWhiteSpace(p[0]) || !Enum.TryParse<AssetKind>(p[1].Trim(), true, out var kind) ||
                    !Enum.IsDefined(typeof(AssetKind), kind) || kind == AssetKind.Unknown)
                    throw new ArgumentException("Override must be exactSymbol=Forex/Crypto/Metal/Energy/Index/Equity: " + item);
                if (result.ContainsKey(p[0].Trim())) throw new ArgumentException("Duplicate symbol override");
                result.Add(p[0].Trim(), kind);
            }
            return result;
        }
    }
    public sealed class Candidate
    {
        public string Strategy { get; set; } = "";
        public string Regime { get; set; } = "";
        public int Direction { get; set; }
        public DateTime SignalTime { get; set; }
        public double ReferencePrice { get; set; }
        public double StopDistance { get; set; }
        public double TargetDistance { get; set; }
        public double Score { get; set; }
        public double Atr { get; set; }
        public double Efficiency { get; set; }
        public string Key(string symbol) => symbol + "|" + SignalTime.Ticks + "|" + Strategy + "|" + Direction;
    }
    public static class StrategyEngine
    {
        public const string Version = "UAI-1.0-research";
        public static readonly string[] Strategies = { "TREND", "MOMENTUM", "BREAKOUT", "PULLBACK", "MEAN_REVERSION", "SCALP" };
        public const int FastWarmup = 80, HigherWarmup = 60;
        private static double Mean(IReadOnlyList<MarketBar> x, int end, int n) { double s = 0; for (int i = end - n + 1; i <= end; i++) s += x[i].Close; return s / n; }
        private static double Atr(IReadOnlyList<MarketBar> x, int end, int n)
        { double sum = 0; for (int i = end - n + 1; i <= end; i++) sum += Math.Max(x[i].High - x[i].Low, Math.Max(Math.Abs(x[i].High - x[i - 1].Close), Math.Abs(x[i].Low - x[i - 1].Close))); return sum / n; }
        private static double Efficiency(IReadOnlyList<MarketBar> x, int end, int n)
        { double path = 0; for (int i = end - n + 1; i <= end; i++) path += Math.Abs(x[i].Close - x[i - 1].Close); return path > 0 ? Math.Abs(x[end].Close - x[end - n].Close) / path : 0; }
        private static bool ClosedSeries(IReadOnlyList<MarketBar> bars, TimeSpan period, DateTime now, int min)
        {
            if (bars == null || bars.Count < min || period <= TimeSpan.Zero) return false;
            for (int i = 0; i < bars.Count; i++)
                if (!bars[i].Valid || bars[i].Time + period > now || (i > 0 && bars[i].Time <= bars[i - 1].Time)) return false;
            return true;
        }
        public static IReadOnlyList<Candidate> Evaluate(IReadOnlyList<MarketBar> fast, IReadOnlyList<MarketBar> higher, AssetKind kind, DateTime now,
            TimeSpan fastPeriod, TimeSpan higherPeriod, double spread)
        {
            return Evaluate(fast, higher, kind, now, fastPeriod, higherPeriod, spread, out _);
        }
        public static IReadOnlyList<Candidate> Evaluate(IReadOnlyList<MarketBar> fast, IReadOnlyList<MarketBar> higher, AssetKind kind, DateTime now,
            TimeSpan fastPeriod, TimeSpan higherPeriod, double spread, out string reason)
        {
            var result = new List<Candidate>(); reason = "HISTORY_WARMUP_OR_INVALID";
            if (now.Kind == DateTimeKind.Local || kind == AssetKind.Unknown || !MathEx.Finite(spread) || spread < 0 || higherPeriod < fastPeriod ||
                !ClosedSeries(fast, fastPeriod, now, FastWarmup) || !ClosedSeries(higher, higherPeriod, now, HigherWarmup)) return result;
            int n = fast.Count - 1, h = higher.Count - 1;
            if (now - (fast[n].Time + fastPeriod) > fastPeriod || now - (higher[h].Time + higherPeriod) > higherPeriod)
            { reason = "STALE_BAR"; return result; }
            for (int i = n - 3; i <= n; i++)
                if (fast[i].Time - fast[i - 1].Time != fastPeriod) { reason = "RECENT_SESSION_GAP"; return result; }
            double atr = Atr(fast, n, 14), slowAtr = Atr(fast, n, 60), price = fast[n].Close, higherAtr = Atr(higher, h, 14);
            var profile = AssetProfile.For(kind);
            if (!MathEx.Positive(atr) || !MathEx.Positive(higherAtr) || atr / price > profile.MaxAtrFraction)
            { reason = "VOLATILITY_INVALID_OR_EXTREME"; return result; }
            if (spread > profile.MaxSpreadAtr * atr) { reason = "SPREAD_TO_VOLATILITY"; return result; }
            double er = Efficiency(fast, n, 20), shortMean = Mean(fast, n, 8), mean = Mean(fast, n, 20), longMean = Mean(fast, n, 50);
            double higherTrend = (Mean(higher, h, 20) - Mean(higher, h, 50)) / higherAtr;
            double slope = (mean - Mean(fast, n - 4, 20)) / atr;
            double high = double.MinValue, low = double.MaxValue;
            for (int i = n - 20; i < n; i++) { high = Math.Max(high, fast[i].High); low = Math.Min(low, fast[i].Low); }
            double body = (fast[n].Close - fast[n].Open) / atr, range = (fast[n].High - fast[n].Low) / atr;
            double momentum = (price - fast[n - 6].Close) / atr;
            double variance = 0; for (int i = n - 19; i <= n; i++) variance += Math.Pow(fast[i].Close - mean, 2);
            double sd = Math.Sqrt(variance / 20), z = sd > 0 ? (price - mean) / sd : 0;
            double volumeMedian = 0;
            var vols = Enumerable.Range(n - 20, 20).Select(i => fast[i].Volume).Where(v => v > 0).OrderBy(v => v).ToArray();
            if (vols.Length >= 10) volumeMedian = vols[vols.Length / 2];
            // Tick activity is only a feed liquidity proxy, not exchange order-book liquidity.
            if (volumeMedian > 0 && fast[n].Volume < .10 * volumeMedian) { reason = "THIN_TICK_ACTIVITY"; return result; }
            if (range > 3.5 || atr > 2.8 * slowAtr) { reason = "VOLATILITY_SHOCK"; return result; }
            bool trending = er >= .26 && Math.Abs(higherTrend) >= .12;
            bool ranging = er <= .30 && Math.Abs(higherTrend) <= .65;
            string regime = trending && ranging ? "MIXED" : trending ? "TREND" : ranging ? "RANGE" : "TRANSITION";
            void Add(string strategy, int d, double stop, double target, double score)
            {
                if (!MathEx.Positive(stop) || !MathEx.Positive(target) || stop > atr * 3.5 || target < stop * .9 || target > atr * 8) return;
                result.Add(new Candidate { Strategy = strategy, Regime = regime, Direction = d, SignalTime = MathEx.Utc(fast[n].Time + fastPeriod),
                    ReferencePrice = price, StopDistance = stop, TargetDistance = target, Score = MathEx.Clamp(score, .1, 1), Atr = atr, Efficiency = er });
            }
            foreach (int d in new[] { 1, -1 })
            {
                bool hAligned = d * higherTrend >= .10;
                double stop = profile.StopAtr * atr;
                // Fresh continuation trigger; persistent trend alone never generates one entry on every timer tick.
                if (trending && hAligned && d * slope > .06 && d * body > .12 && d * (price - longMean) > 0 &&
                    d * (fast[n - 1].Close - fast[n - 2].Close) <= 0 && d * (price - fast[n - 1].Close) > .12 * atr)
                    Add("TREND", d, stop, stop * 2.2, .54 + .22 * er + .05 * Math.Min(2, Math.Abs(higherTrend)));
                if (hAligned && er > .30 && d * momentum > 1.15 && d * momentum < 3.2 && d * body > .35 &&
                    d * (price - fast[n - 1].Close) > .15 * atr && Math.Abs(price - shortMean) < 1.7 * atr)
                    Add("MOMENTUM", d, stop, stop * 1.8, .52 + .20 * er);
                double breakout = d > 0 ? price - high : low - price;
                if (hAligned && breakout > .06 * atr && breakout < .9 * atr && d * body > .20 && er > .20)
                    Add("BREAKOUT", d, stop, stop * 2.0, .58 + .18 * er + .05 * Math.Min(1, breakout / atr));
                bool touch = d > 0 ? Math.Min(fast[n - 1].Low, fast[n].Low) <= shortMean + .15 * atr : Math.Max(fast[n - 1].High, fast[n].High) >= shortMean - .15 * atr;
                if (hAligned && d * (mean - longMean) > .08 * atr && d * (fast[n - 1].Close - fast[n - 3].Close) < -.15 * atr &&
                    touch && d * body > .14 && d * (price - fast[n - 1].Close) > .12 * atr && d * (price - shortMean) > -.10 * atr)
                    Add("PULLBACK", d, stop, stop * 2.0, .60 + .16 * er);
                if (ranging && d * z < -1.25 && d * body > .10 && d * (price - fast[n - 1].Close) > .02 * atr)
                {
                    double extreme = d > 0 ? Math.Min(fast[n - 1].Low, fast[n].Low) : Math.Max(fast[n - 1].High, fast[n].High);
                    double mrStop = Math.Max(.9 * atr, d * (price - extreme) + .20 * atr);
                    double target = d * (mean - price);
                    if (target >= mrStop * 1.15) Add("MEAN_REVERSION", d, mrStop, target, .55 + .04 * Math.Min(Math.Abs(z), 3));
                }
                // Scalping requires unusually low spread/ATR and confirmed HTF direction. No tick guessing.
                if (fastPeriod <= TimeSpan.FromMinutes(5) && hAligned && er > .35 && er < .80 && spread <= .06 * atr &&
                    d * body > .18 && d * body < .75 && d * (price - shortMean) > 0 && d * (fast[n - 1].Close - Mean(fast, n - 1, 8)) <= 0)
                    Add("SCALP", d, 1.05 * atr, 1.55 * atr, .50 + .22 * er);
            }
            reason = result.Count == 0 ? "NO_QUALIFIED_PATTERN" : "CANDIDATE";
            return result.OrderByDescending(x => x.Score).ThenBy(x => x.Strategy, StringComparer.Ordinal).ToArray();
        }
    }
    // All values are in account currency except explicitly named price distances/units.
    public sealed class InstrumentSpec
    {
        public string Symbol { get; set; } = "";
        public AssetKind Kind { get; set; }
        public double TickSize { get; set; } public double PipSize { get; set; }
        public double MinUnits { get; set; } public double MaxUnits { get; set; } public double StepUnits { get; set; }
        public double MoneyPerPriceUnit { get; set; }
        public double MinStopDistance { get; set; } public double MinTargetDistance { get; set; }
        public bool Valid => Enum.IsDefined(typeof(AssetKind), Kind) && Kind != AssetKind.Unknown && new[] { TickSize, PipSize, MinUnits, MaxUnits, StepUnits, MoneyPerPriceUnit }.All(MathEx.Positive) &&
            MaxUnits >= MinUnits && MathEx.Finite(MinStopDistance) && MathEx.Finite(MinTargetDistance) && MinStopDistance >= 0 && MinTargetDistance >= 0;
    }
    public sealed class OrderPlan
    {
        public bool Accepted { get; set; } public string Reason { get; set; } = "UNPLANNED";
        public double Units { get; set; } public double StopDistance { get; set; } public double TargetDistance { get; set; }
        public double Risk { get; set; } public double ExpectedNetTarget { get; set; } public double Margin { get; set; }
        public double RoundTripFees { get; set; } public double SlippageReserve { get; set; }
        public double MinimumVolumeRisk { get; set; } public double MinimumVolumeMargin { get; set; }
    }
    public static class OrderPlanner
    {
        public static OrderPlan Plan(InstrumentSpec spec, Candidate signal, double bid, double ask, double budget, double marginRoom,
            double minNetTarget, double minNetRewardRisk, double slippageDistance, double carryReservePerUnit,
            Func<double, double> roundTripFees, Func<double, double> estimatedMargin)
        {
            var r = new OrderPlan();
            if (spec == null || !spec.Valid || signal == null || (signal.Direction != 1 && signal.Direction != -1) ||
                !new[] { bid, ask, budget, marginRoom, minNetTarget, minNetRewardRisk }.All(MathEx.Positive) || ask < bid ||
                !MathEx.Finite(slippageDistance) || slippageDistance < 0 || !MathEx.Finite(carryReservePerUnit) || carryReservePerUnit < 0)
            { r.Reason = "INVALID_CONTRACT_QUOTE_OR_BUDGET"; return r; }
            r.StopDistance = MathEx.Up(signal.StopDistance, spec.TickSize);
            r.TargetDistance = MathEx.Up(signal.TargetDistance, spec.TickSize);
            // Broker minima can add tick rounding only; they cannot manufacture a new trading thesis.
            if (r.StopDistance < spec.MinStopDistance || r.TargetDistance < spec.MinTargetDistance)
            { r.Reason = "BROKER_PROTECTION_MINIMUM"; return r; }
            if (!MathEx.Positive(r.StopDistance) || !MathEx.Positive(r.TargetDistance) || r.TargetDistance / r.StopDistance > 8)
            { r.Reason = "INVALID_SIGNAL_PROTECTION"; return r; }
            double riskPerUnit = (r.StopDistance + 2 * slippageDistance) * spec.MoneyPerPriceUnit + carryReservePerUnit;
            if (!MathEx.Positive(riskPerUnit)) { r.Reason = "INVALID_RISK_VALUE"; return r; }
            double UnitsAt(long index) => spec.MinUnits + index * spec.StepUnits;
            bool Costs(double units, out double risk, out double margin, out double fees)
            {
                fees = roundTripFees(units); margin = estimatedMargin(units); risk = units * riskPerUnit + fees;
                return MathEx.Finite(fees) && fees >= 0 && MathEx.Finite(margin) && margin >= 0 && MathEx.Positive(risk);
            }
            if (!Costs(spec.MinUnits, out var minRisk, out var minMargin, out _)) { r.Reason = "COST_OR_MARGIN_UNAVAILABLE"; return r; }
            r.MinimumVolumeRisk = minRisk; r.MinimumVolumeMargin = minMargin;
            if (minRisk > budget + 1e-8) { r.Reason = "MIN_VOLUME_EXCEEDS_RISK"; return r; }
            if (minMargin > marginRoom + 1e-8) { r.Reason = "MIN_VOLUME_EXCEEDS_MARGIN"; return r; }
            double rawMax = Math.Min(spec.MaxUnits, budget / riskPerUnit);
            double steps = Math.Floor((rawMax - spec.MinUnits) / spec.StepUnits + 1e-8);
            if (!MathEx.Finite(steps) || steps > long.MaxValue / 4 || steps < 0) { r.Reason = "VOLUME_RANGE_INVALID"; return r; }
            long lo = 0, hi = (long)steps, best = 0;
            while (lo <= hi)
            {
                long m = lo + (hi - lo) / 2;
                if (!Costs(UnitsAt(m), out var risk, out var margin, out _)) { r.Reason = "COST_OR_MARGIN_UNAVAILABLE"; return r; }
                if (risk <= budget + 1e-8 && margin <= marginRoom + 1e-8) { best = m; lo = m + 1; } else hi = m - 1;
            }
            r.Units = UnitsAt(best);
            if (!Costs(r.Units, out var finalRisk, out var finalMargin, out var finalFees)) { r.Reason = "COST_OR_MARGIN_UNAVAILABLE"; return r; }
            r.Risk = finalRisk; r.Margin = finalMargin; r.RoundTripFees = finalFees;
            r.SlippageReserve = r.Units * 2 * slippageDistance * spec.MoneyPerPriceUnit;
            // Broker SL/TP are relative to the executable fill. Spread is already paid through price paths,
            // so it is not subtracted twice here. Signal spread/ATR gate applies separately.
            r.ExpectedNetTarget = r.Units * r.TargetDistance * spec.MoneyPerPriceUnit - finalFees - r.SlippageReserve - r.Units * carryReservePerUnit;
            if (r.ExpectedNetTarget < minNetTarget) { r.Reason = "NET_TARGET_TOO_SMALL"; return r; }
            if (r.ExpectedNetTarget < minNetRewardRisk * r.Risk) { r.Reason = "NET_REWARD_RISK_TOO_SMALL"; return r; }
            r.Accepted = true; r.Reason = "READY"; return r;
        }
    }
    // V4 profit protection uses broker-observed net money, not the original
    // TP target. A stop is tightened on the broker price grid only.
    public static class ProfitLockPolicy
    {
        public static double Activation(double initialRisk, double minimumNet, double riskFraction)
        {
            if(!MathEx.Positive(minimumNet)||!MathEx.Finite(initialRisk)||initialRisk<0||
                !MathEx.Finite(riskFraction)||riskFraction<0)return double.NaN;
            return Math.Max(minimumNet,initialRisk*riskFraction);
        }
        public static double Floor(double peak,double retainedFraction)
        {
            if(!MathEx.Finite(peak)||peak<0||!MathEx.Positive(retainedFraction)||retainedFraction>=1)return double.NaN;
            return peak*retainedFraction;
        }
        public static bool TryStop(int direction,double market,double currentAdjustedNet,double floor,
            double moneyPerPrice,double tick,double minimumDistance,double oldStop,double takeProfit,
            out double newStop,out double estimatedNetAtStop)
        {
            newStop=estimatedNetAtStop=0;
            if((direction!=1&&direction!=-1)||!new[]{market,floor,moneyPerPrice,tick,oldStop,takeProfit}.All(MathEx.Positive)||
                !MathEx.Finite(currentAdjustedNet)||currentAdjustedNet<=floor||
                !MathEx.Finite(minimumDistance)||minimumDistance<0)return false;
            double distance=Math.Max((currentAdjustedNet-floor)/moneyPerPrice,minimumDistance+tick);
            double raw=market-direction*distance;
            double rounded=direction>0?MathEx.Down(raw,tick):MathEx.Up(raw,tick);
            if(!MathEx.Positive(rounded)||direction*(rounded-oldStop)<tick*.5||
                direction*(market-rounded)<Math.Max(minimumDistance,tick)||direction*(takeProfit-rounded)<tick*.5)return false;
            double estimate=currentAdjustedNet-direction*(market-rounded)*moneyPerPrice;
            if(!MathEx.Positive(estimate))return false;
            newStop=rounded;estimatedNetAtStop=estimate;return true;
        }
    }
    public sealed class ArmPerformance
    {
        public string Key { get; set; } = ""; public int Count { get; set; } public double SumR { get; set; } public double SumSquaredR { get; set; }
        public DateTime LastClose { get; set; }
        public void Observe(double netR, DateTime close)
        {
            if (!MathEx.Finite(netR) || close.Kind == DateTimeKind.Local || close < LastClose) throw new ArgumentException("Noncausal outcome");
            netR = MathEx.Clamp(netR, -5, 5); Count++; SumR += netR; SumSquaredR += netR * netR; LastClose = close;
        }
        // Shrink small samples. Performance adjusts ranking, never doubles risk after losses.
        public double Weight => MathEx.Clamp(1 + .35 * SumR / (Count + 30), .5, 1.15);
        public bool Weak
        {
            get
            {
                if (Count < 40) return false;
                double mean = SumR / Count, var = Math.Max(0, SumSquaredR / Count - mean * mean);
                return mean + 1.64 * Math.Sqrt(var / Count) < -.03;
            }
        }
    }
    // V6 recent NET results are reconstructed from completed broker positions,
    // not from a win-rate prediction. Small samples shrink towards neutral.
    public sealed class RecentPerformance
    {
        private readonly Queue<(double Net,DateTime Closed)> _rows=new Queue<(double Net,DateTime Closed)>();
        public void Observe(double net,DateTime close)
        {
            if(!MathEx.Finite(net)||close.Kind==DateTimeKind.Local||close==DateTime.MinValue||
                (_rows.Count>0&&close<_rows.Last().Closed))throw new ArgumentException("Invalid recent result");
            _rows.Enqueue((net,close));if(_rows.Count>12)_rows.Dequeue();
        }
        public int Count=>_rows.Count;
        public int Wins=>_rows.Count(x=>x.Net>0);
        public int Losses=>_rows.Count(x=>x.Net<0);
        public double GrossWin=>_rows.Where(x=>x.Net>0).Sum(x=>x.Net);
        public double GrossLoss=>-_rows.Where(x=>x.Net<0).Sum(x=>x.Net);
        public double Net=>GrossWin-GrossLoss;
        public int ConsecutiveLosses=>_rows.Reverse().TakeWhile(x=>x.Net<0).Count();
        public DateTime LastClose=>Count==0?DateTime.MinValue:_rows.Last().Closed;
        public double Weight
        {
            get
            {
                double absolute=GrossWin+GrossLoss;
                if(absolute<=0)return 1;
                return MathEx.Clamp(1+.5*(Net/absolute)*Count/(Count+6.0),.6,1.15);
            }
        }
        public double RiskScale=>Math.Min(1,Weight);
        public bool CoolingDown(DateTime now,TimeSpan barPeriod)
        {
            if(Count<2||ConsecutiveLosses<2||Net>=0||barPeriod<=TimeSpan.Zero||now<LastClose)return false;
            return now-LastClose<TimeSpan.FromTicks(barPeriod.Ticks*(ConsecutiveLosses>=3?4:2));
        }
    }
    public static class EntryQualityPolicy
    {
        // Reject only clear completed-bar reversal/exhaustion evidence. Not a
        // claim of calibrated probability or an optimization on 35 recent trades.
        public static bool ReversalRisk(IReadOnlyList<MarketBar> bars,Candidate signal)
        {
            if(bars==null||bars.Count<13||signal==null||Math.Abs(signal.Direction)!=1||!MathEx.Positive(signal.Atr))return false;
            var last=bars[bars.Count-1];var prev=bars[bars.Count-2];
            if(!last.Valid||!prev.Valid)return true;
            int d=signal.Direction;double a=signal.Atr;
            double signedBody=d*(last.Close-last.Open),signedChange=d*(last.Close-prev.Close);
            if(signedBody<-.35*a&&signedChange<-.40*a)return true;
            bool trend=signal.Strategy=="V3_TREND_CONTINUATION"||signal.Strategy=="V2_CHANNEL_TREND"||signal.Strategy=="V2_TREND_PULLBACK";
            if(!trend)return false;
            double mean=bars.Skip(bars.Count-13).Take(12).Average(x=>x.Close);
            double wick=d>0?last.High-Math.Max(last.Open,last.Close):Math.Min(last.Open,last.Close)-last.Low;
            double location=d>0?last.Close-last.Low:last.High-last.Close;
            double range=last.High-last.Low;
            return d*(last.Close-mean)>1.75*a&&wick>.5*a&&range>0&&location/range<.55;
        }
    }
    // Directional factor buckets prevent six different pairs from expressing
    // the same underlying currency bet. Opposite positions do not offset caps.
    public static class CurrencyFactorPolicy
    {
        private static string Code(string x)=>(x??"").Trim().ToUpperInvariant();
        private static string Coin(string x)
        {
            switch(Code(x))
            {
                case "XBT":return "BTC"; case "SHB":return "SHIB";
                case "PEP":return "PEPE"; case "AAV":return "AAVE";
                case "ATM":return "ATOM"; case "FLO":return "FLOKI";
                case "NER":return "NEAR"; case "OND":return "ONDO";
                case "BNK":return "BONK"; case "MAN":return "MANA";
                case "SAN":return "SAND"; default:return Code(x);
            }
        }
        public static string[] Keys(AssetKind kind,string baseAsset,string quoteAsset,int direction)
        {
            string b=Code(baseAsset),q=Code(quoteAsset);
            if(Math.Abs(direction)!=1||b.Length==0||q.Length==0||b==q)return Array.Empty<string>();
            if(kind==AssetKind.Forex)return new[]{"FX|"+b+"|"+direction,"FX|"+q+"|"+(-direction)};
            if(kind!=AssetKind.Crypto)return Array.Empty<string>();
            b=Coin(b);q=Coin(q);
            if(b==q)return Array.Empty<string>();
            var keys=new List<string>{"COIN|"+b+"|"+direction};
            // A crypto/fiat (or stablecoin) CFD shares broad directional market
            // risk. A relative coin/coin pair instead has two coin legs.
            if(AssetClassifier.Classify("",q,"USD")==AssetKind.Forex||q=="USD"||
                new[]{"USDT","USDC","DAI","FDUSD","TUSD","USDE","PYUSD","EURC"}.Contains(q))
                keys.Add("CRYPTO_MARKET|"+direction);
            else keys.Add("COIN|"+q+"|"+(-direction));
            return keys.ToArray();
        }
        public static int Limit(string key,int forexLimit,int cryptoMarketLimit)=>
            key.StartsWith("FX|",StringComparison.Ordinal)?forexLimit:
            key.StartsWith("CRYPTO_MARKET|",StringComparison.Ordinal)?cryptoMarketLimit:1;
        public static string Blocked(IEnumerable<string> candidate,IEnumerable<string[]> open,IEnumerable<string[]> recent,int forexLimit,int cryptoMarketLimit)
        {
            var o=open.ToArray();var r=recent.ToArray();
            foreach(var key in candidate)
            {
                int limit=Limit(key,forexLimit,cryptoMarketLimit);
                if(o.Count(x=>x.Contains(key,StringComparer.Ordinal))>=limit)return "V7_FACTOR_OPEN_CAP:"+key;
                if(r.Count(x=>x.Contains(key,StringComparer.Ordinal))>=limit)return "V7_FACTOR_RECENT_CAP:"+key;
            }
            return "CLEAR";
        }
    }
    public static class ThesisRiskPolicy
    {
        // Only confirmed adverse closed candles after entry can tighten a loss
        // stop. The original take-profit and already tighter stops remain intact.
        public static bool Adverse(IReadOnlyList<MarketBar> bars,DateTime entry,DateTime now,TimeSpan period,int direction,out double atr)
        {
            atr=0;
            if(bars==null||bars.Count<22||period<=TimeSpan.Zero||Math.Abs(direction)!=1)return false;
            int n=bars.Count-1;var last=bars[n];var prev=bars[n-1];
            if(last.Time<entry||last.Time+period>now||now-(last.Time+period)>period||last.Time-prev.Time!=period)return false;
            double sum=0;
            for(int i=n-20;i<n;i++)
            {
                var x=bars[i];var p=bars[i-1];
                if(!x.Valid||!p.Valid||x.Time<=p.Time)return false;
                sum+=Math.Max(x.High-x.Low,Math.Max(Math.Abs(x.High-p.Close),Math.Abs(x.Low-p.Close)));
            }
            atr=sum/20;
            if(!last.Valid||!MathEx.Positive(atr))return false;
            bool breaks=direction>0?last.Close<prev.Low-.1*atr:last.Close>prev.High+.1*atr;
            return breaks&&direction*(last.Close-last.Open)<=-.5*atr&&direction*(last.Close-prev.Close)<=-.6*atr;
        }
        public static bool TryTighten(int direction,double market,double oldStop,double takeProfit,double atr,double minimumDistance,double tick,out double stop)
        {
            stop=0;
            if(Math.Abs(direction)!=1||!new[]{market,oldStop,takeProfit,atr,tick}.All(MathEx.Positive)||
                !MathEx.Finite(minimumDistance)||minimumDistance<0)return false;
            double dist=Math.Max(.30*atr,minimumDistance+tick);
            double raw=market-direction*dist;
            double rounded=direction>0?MathEx.Down(raw,tick):MathEx.Up(raw,tick);
            if(!MathEx.Positive(rounded)||direction*(rounded-oldStop)<tick*.99||
                direction*(market-rounded)<minimumDistance||direction*(takeProfit-rounded)<tick*.5)return false;
            stop=rounded;return true;
        }
    }
    public static class PortfolioMath
    {
        public static double SignedCorrelation(IReadOnlyList<MarketBar> a, IReadOnlyList<MarketBar> b, int directionA, int directionB, out int samples)
        {
            samples = 0;
            if (a == null || b == null || Math.Abs(directionA) != 1 || Math.Abs(directionB) != 1) return double.NaN;
            // A return is an interval, not just its ending time. Different trading sessions must not
            // compare an overnight equity return with one intraday FX bar ending at the same time.
            var ra = new Dictionary<(DateTime Start, DateTime End), double>();
            for (int i = Math.Max(1, a.Count - 121); i < a.Count; i++)
            {
                if (!a[i].Valid || !a[i - 1].Valid || a[i].Time <= a[i - 1].Time) return double.NaN;
                ra[(a[i - 1].Time, a[i].Time)] = Math.Log(a[i].Close / a[i - 1].Close);
            }
            var xs = new List<double>(); var ys = new List<double>();
            for (int i = Math.Max(1, b.Count - 121); i < b.Count; i++)
            {
                if (!b[i].Valid || !b[i - 1].Valid || b[i].Time <= b[i - 1].Time) return double.NaN;
                if (ra.TryGetValue((b[i - 1].Time, b[i].Time), out var x))
                { xs.Add(x); ys.Add(Math.Log(b[i].Close / b[i - 1].Close)); }
            }
            samples = xs.Count; if (samples < 40) return double.NaN;
            double mx = xs.Average(), my = ys.Average(), vx = 0, vy = 0, cov = 0;
            for (int i = 0; i < xs.Count; i++) { double dx = xs[i] - mx, dy = ys[i] - my; vx += dx * dx; vy += dy * dy; cov += dx * dy; }
            return vx > 0 && vy > 0 ? MathEx.Clamp(cov / Math.Sqrt(vx * vy) * directionA * directionB, -1, 1) : double.NaN;
        }
        public static string RiskGate(double equity, double peak, double dayStart, double dayLossPercent, double maxDrawdownPercent)
        {
            if (!new[] { equity, peak, dayStart, dayLossPercent, maxDrawdownPercent }.All(MathEx.Positive) ||
                dayLossPercent >= 100 || maxDrawdownPercent >= 100) return "INVALID_ACCOUNT_RISK";
            if (equity <= peak * (1 - maxDrawdownPercent / 100)) return "MAX_DRAWDOWN";
            if (equity <= dayStart * (1 - dayLossPercent / 100)) return "DAILY_LOSS";
            return "CLEAR";
        }
    }
}
