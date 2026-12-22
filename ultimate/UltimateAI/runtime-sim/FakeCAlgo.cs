// TEST DOUBLE ONLY. This file is excluded from the production .algo project.
// It exposes the subset of cTrader API used by the actual compile-linked Runtime.cs.
// Every order/price/history/commission value here is constructed; no network exists.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using cAlgo.API.Internals;

namespace cAlgo.API
{
    public enum AccessRights { None }
    public static class TimeZones { public const string UTC = "UTC"; }
    [AttributeUsage(AttributeTargets.Class)] public sealed class RobotAttribute : Attribute { public string TimeZone { get; set; } public AccessRights AccessRights { get; set; } }
    [AttributeUsage(AttributeTargets.Property)] public sealed class ParameterAttribute : Attribute
    { public ParameterAttribute(string name) { } public string Group { get; set; } public object DefaultValue { get; set; } public double MinValue { get; set; } public double MaxValue { get; set; } public double Step { get; set; } }
    public enum RunningMode { RealTime, SilentBacktesting, VisualBacktesting }
    public enum EnvironmentType { Desktop, Cloud, CLI }
    public sealed class FakeApplication { public EnvironmentType EnvironmentType { get; set; } = EnvironmentType.Desktop; }
    public enum TradeType { Buy, Sell }
    public enum ProtectionType { Absolute, Relative }
    public enum RoundingMode { Down, Up, ToNearest }
    public enum LocalStorageScope { Instance, Type, Device }
    public enum SymbolTradingMode { FullAccess, CloseOnly, Disabled }
    public enum SymbolCommissionType { UsdPerMillionUsdVolume, UsdPerOneLot, PercentageOfTradingVolume, QuoteCurrencyPerOneLot }
    public enum SymbolMinCommissionType { Asset, QuoteAsset }
    public enum SymbolSwapCalculationType { Pips, Points, Percentage }
    public enum SymbolMinDistanceType { Pips, Percentage }
    public enum TransactionType { Deposit, Withdrawal }
    public enum ErrorCode { NoMoney, MarketClosed, TechnicalError, Timeout, BadVolume, InvalidStopLossTakeProfit, NoTradingPermission, UnknownSymbol, InvalidRequest }
    public enum PositionCloseReason { StopLoss, TakeProfit, Closed }
    public sealed class LocalStorageException : Exception { public LocalStorageException(string message) : base(message) { } }
    public sealed class Asset { public string Name { get; set; } public Asset(string name) { Name = name; } }
    public sealed class FakeAccount
    {
        public bool IsLive { get; set; } public string BrokerName { get; set; } = "SIMULATED_BROKER";
        public long Number { get; set; } = 12345; public Asset Asset { get; set; } = new Asset("USD");
        public double Balance { get; set; } = 200; public double Equity { get; set; } = 200;
        public double Margin { get; set; } public double FreeMargin => Equity - Margin;
        public double? MarginLevel => Margin > 0 ? Equity / Margin * 100 : (double?)null;
        public double StopOutLevel { get; set; } = 50;
    }
    public sealed class FakeServer { public DateTime Time { get; set; } }
    public sealed class FakeTimer { public bool Started { get; private set; } public void Start(TimeSpan t) { Started = true; } public void Stop() { Started = false; } }
    public sealed class FakeStorage
    {
        public Dictionary<string, string> Values { get; } = new Dictionary<string, string>();
        public int Writes { get; private set; } public int FailOnWriteNumber { get; set; } = -1;
        public bool MissingThrows { get; set; }
        public Action AfterNextWrite { get; set; }
        public string GetString(string key, LocalStorageScope scope)
        { if (Values.TryGetValue(key, out var s)) return s; if (MissingThrows) throw new LocalStorageException("Key not found"); return null; }
        public void SetString(string key, string value, LocalStorageScope scope)
        { Writes++; if (Writes == FailOnWriteNumber) throw new LocalStorageException("Simulated disk write unavailable"); Values[key] = value; var callback = AfterNextWrite; AfterNextWrite = null; callback?.Invoke(); }
        public void Flush(LocalStorageScope scope) { }
    }
    public sealed class FakeAssetConverter
    {
        public Dictionary<string, double> UsdRates { get; } = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
        { ["USD"] = 1, ["EUR"] = 1.10, ["GBP"] = 1.30, ["JPY"] = .0067, ["CHF"] = 1.1 };
        public double Convert(double value, Asset from, Asset to) => Convert(value, from.Name, to.Name);
        public double Convert(double value, Asset from, string to) => Convert(value, from.Name, to);
        public double Convert(double value, string from, Asset to) => Convert(value, from, to.Name);
        public double Convert(double value, string from, string to) => value * UsdRates[from] / UsdRates[to];
    }
    public sealed class TimeFrame
    {
        public string Name { get; } private TimeFrame(string n) { Name = n; }
        public static readonly TimeFrame Minute = new TimeFrame("M1"), Minute5 = new TimeFrame("M5"), Minute15 = new TimeFrame("M15"),
            Minute30 = new TimeFrame("M30"), Hour = new TimeFrame("H1"), Hour4 = new TimeFrame("H4"), Daily = new TimeFrame("D1");
    }
    public sealed class Bars
    {
        public string SymbolName { get; set; } public List<DateTime> OpenTimes { get; } = new List<DateTime>();
        public List<double> OpenPrices { get; } = new List<double>(); public List<double> HighPrices { get; } = new List<double>();
        public List<double> LowPrices { get; } = new List<double>(); public List<double> ClosePrices { get; } = new List<double>(); public List<double> TickVolumes { get; } = new List<double>();
        public int Count => OpenTimes.Count; public int LoadMoreHistory() => 0;
        public void Add(DateTime time, double o, double h, double l, double c, double volume)
        { OpenTimes.Add(time); OpenPrices.Add(o); HighPrices.Add(h); LowPrices.Add(l); ClosePrices.Add(c); TickVolumes.Add(volume); }
    }
    public sealed class FakeMarketData
    {
        public Dictionary<string, Bars> Values { get; } = new Dictionary<string, Bars>();
        public Bars GetBars(TimeFrame frame, string name) => Values[name + "|" + frame.Name];
    }
    public sealed class FakeSymbols : IEnumerable<string>
    {
        public Dictionary<string, Symbol> Values { get; } = new Dictionary<string, Symbol>(StringComparer.OrdinalIgnoreCase);
        public Symbol GetSymbol(string name) => Values.TryGetValue(name, out var s) ? s : null;
        public IEnumerator<string> GetEnumerator() => Values.Keys.GetEnumerator(); IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
    public sealed class Position
    {
        public int Id { get; set; } public string SymbolName { get; set; } public string Label { get; set; } public string Comment { get; set; }
        public TradeType TradeType { get; set; } public double VolumeInUnits { get; set; } public double EntryPrice { get; set; }
        public double? StopLoss { get; set; } public double? TakeProfit { get; set; } public DateTime EntryTime { get; set; }
        public double Margin { get; set; } public double NetProfit { get; set; }
    }
    public sealed class PositionClosedEventArgs : EventArgs { public Position Position { get; set; } public PositionCloseReason Reason { get; set; } }
    public sealed class FakePositions : List<Position>
    { public event Action<PositionClosedEventArgs> Closed; public void RaiseClosed(Position p, PositionCloseReason reason) => Closed?.Invoke(new PositionClosedEventArgs { Position = p, Reason = reason }); }
    public sealed class HistoricalTrade
    {
        public int ClosingDealId { get; set; } public int PositionId { get; set; } public string SymbolName { get; set; } public string Label { get; set; } public string Comment { get; set; }
        public DateTime EntryTime { get; set; } public DateTime ClosingTime { get; set; }
        public double EntryPrice { get; set; } public double ClosingPrice { get; set; } public TradeType TradeType { get; set; }
        public double NetProfit { get; set; } public double GrossProfit { get; set; } public double Commissions { get; set; } public double Swap { get; set; } public double VolumeInUnits { get; set; }
    }
    public sealed class FakeHistory : List<HistoricalTrade> { public HistoricalTrade[] FindByPositionId(int id) => this.Where(x => x.PositionId == id).ToArray(); }
    public sealed class AccountTransaction { public TransactionType Type { get; set; } public double Amount { get; set; } public double Balance { get; set; } public DateTime Time { get; set; } }
    public sealed class TradeResult { public bool IsSuccessful { get; set; } public Position Position { get; set; } public object PendingOrder { get; set; } public ErrorCode? Error { get; set; } }
    public sealed class SubmittedOrder
    {
        public TradeType Side; public string Symbol; public double Units, RangePips, Price, StopPips, TargetPips;
        public string Label, Comment;
    }
    public abstract class Robot
    {
        public FakeAccount Account { get; set; } = new FakeAccount(); public FakeServer Server { get; set; } = new FakeServer();
        public FakeApplication Application { get; } = new FakeApplication();
        public FakeStorage LocalStorage { get; set; } = new FakeStorage(); public FakeTimer Timer { get; } = new FakeTimer();
        public FakeAssetConverter AssetConverter { get; } = new FakeAssetConverter(); public FakeMarketData MarketData { get; set; } = new FakeMarketData();
        public FakeSymbols Symbols { get; set; } = new FakeSymbols(); public FakePositions Positions { get; set; } = new FakePositions();
        public FakeHistory History { get; set; } = new FakeHistory(); public List<object> PendingOrders { get; } = new List<object>();
        public List<AccountTransaction> Transactions { get; set; } = new List<AccountTransaction>(); public RunningMode RunningMode { get; set; } = RunningMode.RealTime;
        public bool Stopped { get; private set; } public List<string> Logs { get; } = new List<string>();
        public List<SubmittedOrder> Submissions { get; } = new List<SubmittedOrder>(); public int CloseCalls { get; private set; }
        public int ModifyCalls { get; private set; } public bool RejectNextModify { get; set; }
        public ErrorCode? NextError { get; set; } public bool NextMissingStop { get; set; } public double FavorablePriceImprovement { get; set; }
        public bool DeferPositionVisibility { get; set; } public List<Position> DelayedPositions { get; } = new List<Position>();
        private int _nextId = 1000;
        protected virtual void OnStart() { } protected virtual void OnTimer() { } protected virtual void OnStop() { } protected virtual void OnException(Exception exception) { }
        public void Stop() { Stopped = true; OnStop(); }
        public void Print(string text, params object[] values) { Logs.Add(values.Length == 0 ? text : string.Format(CultureInfo.InvariantCulture, text, values)); }
        public TradeResult ExecuteMarketRangeOrder(TradeType side, string symbol, double units, double rangePips, double price,
            string label, double stopPips, double targetPips, string comment)
        {
            Submissions.Add(new SubmittedOrder { Side = side, Symbol = symbol, Units = units, RangePips = rangePips, Price = price,
                Label = label, StopPips = stopPips, TargetPips = targetPips, Comment = comment });
            if (NextError.HasValue) { var e = NextError; NextError = null; return new TradeResult { Error = e, IsSuccessful = false }; }
            var s = Symbols.GetSymbol(symbol); double fill = price + (side == TradeType.Buy ? -1 : 1) * FavorablePriceImprovement;
            var p = new Position { Id = _nextId++, SymbolName = symbol, Label = label, Comment = comment, TradeType = side, VolumeInUnits = units,
                EntryPrice = fill, StopLoss = NextMissingStop ? null : fill + (side == TradeType.Buy ? -1 : 1) * stopPips * s.PipSize,
                TakeProfit = fill + (side == TradeType.Buy ? 1 : -1) * targetPips * s.PipSize, EntryTime = Server.Time, Margin = s.GetEstimatedMargin(side, units) };
            if (DeferPositionVisibility) DelayedPositions.Add(p); else Positions.Add(p);
            Account.Margin += p.Margin; return new TradeResult { IsSuccessful = true, Position = p };
        }
        public TradeResult ModifyPosition(Position p,double? stopLoss,double? takeProfit,ProtectionType? protectionType)
        {
            ModifyCalls++;
            if(RejectNextModify){RejectNextModify=false;return new TradeResult{IsSuccessful=false,Error=ErrorCode.InvalidStopLossTakeProfit};}
            if(protectionType!=ProtectionType.Absolute||!Positions.Contains(p))return new TradeResult{IsSuccessful=false,Error=ErrorCode.InvalidRequest};
            p.StopLoss=stopLoss;p.TakeProfit=takeProfit;return new TradeResult{IsSuccessful=true,Position=p};
        }
        public TradeResult ClosePosition(Position p)
        { CloseCalls++; CloseAsBroker(p, PositionCloseReason.Closed, p.NetProfit); return new TradeResult { IsSuccessful = true, Position = p }; }
        public void CloseAsBroker(Position p, PositionCloseReason reason, double net)
        {
            History.Add(new HistoricalTrade { ClosingDealId = p.Id + 10000, PositionId = p.Id, SymbolName = p.SymbolName, Label = p.Label,
                Comment = p.Comment, EntryTime = p.EntryTime, ClosingTime = Server.Time, NetProfit = net, GrossProfit = net, VolumeInUnits = p.VolumeInUnits,
                EntryPrice = p.EntryPrice, ClosingPrice = p.EntryPrice + net / p.VolumeInUnits, TradeType = p.TradeType });
            Positions.Remove(p); Account.Margin -= p.Margin; Account.Balance += net; Account.Equity += net; Positions.RaiseClosed(p, reason);
        }
    }
}

namespace cAlgo.API.Internals
{
    using cAlgo.API;
    public sealed class SymbolTickEventArgs : EventArgs { public string SymbolName { get; set; } public double Bid { get; set; } public double Ask { get; set; } }
    public sealed class FuturesSettings { public DateTime LastTradeTime { get; set; } }
    public sealed class MarketHours { public bool Open { get; set; } = true; public bool IsOpened() => Open; }
    public sealed class Symbol
    {
        public string Name { get; set; } public string Description { get; set; } = ""; public Asset BaseAsset { get; set; } public Asset QuoteAsset { get; set; } = new Asset("USD");
        public bool IsTradingEnabled { get; set; } = true; public SymbolTradingMode TradingMode { get; set; } = SymbolTradingMode.FullAccess;
        public FuturesSettings FuturesSettings { get; set; } public MarketHours MarketHours { get; } = new MarketHours();
        public double TickSize { get; set; } public double PipSize { get; set; } public double TickValue { get; set; } public double LotSize { get; set; }
        public double VolumeInUnitsMin { get; set; } public double VolumeInUnitsMax { get; set; } public double VolumeInUnitsStep { get; set; }
        public double Bid { get; set; } public double Ask { get; set; } public double MoneyPerPriceUnit { get; set; } = 1;
        public double MarginPerUnit { get; set; } public int Digits { get; set; } = 5;
        public double Commission { get; set; } public SymbolCommissionType CommissionType { get; set; } = SymbolCommissionType.QuoteCurrencyPerOneLot;
        public double MinCommission { get; set; } public SymbolMinCommissionType MinCommissionType { get; set; } = SymbolMinCommissionType.Asset;
        public Asset MinCommissionAsset { get; set; } = new Asset("USD");
        public double SwapLong { get; set; } public double SwapShort { get; set; } public SymbolSwapCalculationType SwapCalculationType { get; set; } = SymbolSwapCalculationType.Pips;
        public double AdministrativeCharge { get; set; } public double PnLConversionFeeRate { get; set; }
        public double MinStopLossDistance { get; set; } public double MinTakeProfitDistance { get; set; } public SymbolMinDistanceType MinDistanceType { get; set; } = SymbolMinDistanceType.Pips;
        public event Action<SymbolTickEventArgs> Tick;
        public void Quote() => Tick?.Invoke(new SymbolTickEventArgs { SymbolName = Name, Bid = Bid, Ask = Ask });
        public double AmountRisked(double units, double pips) => units * pips * PipSize * MoneyPerPriceUnit;
        public double GetEstimatedMargin(TradeType side, double units) => units * MarginPerUnit;
        public double NormalizeVolumeInUnits(double units, RoundingMode rounding) => Math.Floor(units / VolumeInUnitsStep + 1e-8) * VolumeInUnitsStep;
    }
}
