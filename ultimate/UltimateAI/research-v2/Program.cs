// Bounded V2 shared-source research. No broker API, no order endpoint, no ordinary timed exit.
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using cAlgo.Robots.UltimateAI;

CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
var json=new JsonSerializerOptions{WriteIndented=true,PropertyNamingPolicy=JsonNamingPolicy.CamelCase};
if(args.Length>0 && args[0]=="--selftest"){SelfTests.Run();return;}
if(args.Length<2)throw new ArgumentException("Usage: --freeze|--fit|--holdout <research-v2 folder>");
string mode=args[0],root=Path.GetFullPath(args[1]),reports=Path.GetFullPath(Path.Combine(root,"../reports"));
Directory.CreateDirectory(reports);
string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
var files=new[]{"Program.cs","Replay.cs","ResearchV2.csproj","protocol.json","../Core.cs","../StrategiesV2.cs","../ExecutionPlanning.cs"};
var codeHashes=files.ToDictionary(x=>x,x=>Hash(Path.Combine(root,x)));
var dataHashes=Directory.GetFiles(Path.Combine(root,"data"),"*.csv",SearchOption.AllDirectories).OrderBy(x=>x)
    .ToDictionary(x=>Path.GetRelativePath(root,x),x=>Hash(x));
if(dataHashes.Count!=16)throw new InvalidDataException("Exactly eight paired frozen source files required, not a partial universe.");
string lockPath=Path.Combine(reports,"v2_initial_lock.json"),selectionPath=Path.Combine(reports,"v2_selection_lock.json");
var configs=new[]{new ResearchConfig(),new ResearchConfig{Name="aggressive",RiskPercent=1.5,PortfolioRiskPercent=12,ClassRiskPercent=8,
    CorrelatedRiskPercent=6,MaximumPositions=12,DailyLossPercent=10,MaximumDrawdownPercent=30,UsedMarginPercent=60}};
if(mode=="--freeze")
{
    if(File.Exists(lockPath))throw new InvalidOperationException("Initial freeze exists; never silently replace it.");
    File.WriteAllText(lockPath,JsonSerializer.Serialize(new{schema=2,frozenUtc=DateTime.UtcNow,status="FROZEN_BEFORE_NEW_OUTCOMES",codeHashes,dataHashes,configs,
        sourcePolicy="2021/2022 fit; 2023 sealed until deterministic selection lock; no code/cost/threshold changes afterward",actualBrokerOrders=0},json)+"\n");
    Console.WriteLine("FROZEN "+lockPath);return;
}
if(mode!="--fit" && mode!="--holdout")throw new ArgumentException("Unknown mode");
string guardedOutput=Path.Combine(reports,mode=="--fit"?"v2_fit_results.json":"v2_holdout_results.json");
if(File.Exists(guardedOutput) || (mode=="--fit" && File.Exists(selectionPath)))
    throw new InvalidOperationException("This frozen stage already has results/selection. Refusing to overwrite or re-open outcomes; preserve evidence and declare a new experiment.");
using(var locked=JsonDocument.Parse(File.ReadAllText(lockPath)))
{
    foreach(var (key,value)in codeHashes)if(locked.RootElement.GetProperty("codeHashes").GetProperty(key).GetString()!=value)throw new InvalidDataException("Source changed after freeze: "+key);
    foreach(var (key,value)in dataHashes)if(locked.RootElement.GetProperty("dataHashes").GetProperty(key).GetString()!=value)throw new InvalidDataException("Data changed after freeze: "+key);
}
SelectionLock? lockedSelection=null;
if(mode=="--holdout")
{
    lockedSelection=JsonSerializer.Deserialize<SelectionLock>(File.ReadAllText(selectionPath),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
    if(lockedSelection.InitialLockSha256!=Hash(lockPath))throw new InvalidDataException("Selection does not bind current initial freeze");
    if(lockedSelection.FitResultsSha256!=Hash(Path.Combine(reports,"v2_fit_results.json")))throw new InvalidDataException("Fit results changed after selection");
    Console.WriteLine("HOLDOUT_UNSEALED selected="+(lockedSelection.SelectedArm??"NONE")+" timeframe="+lockedSelection.SelectedMinutes);
}
var source=SourceSet.Load(root,new DateTime(mode=="--fit"?2023:2024,1,1,0,0,0,DateTimeKind.Utc));
var phases=mode=="--fit"?new[]{new Phase("2021","2021-01-01","2022-01-01"),new Phase("2022","2022-01-01","2023-01-01")}:
    new[]{new Phase("2023","2023-01-01","2024-01-01")};
var arms=StrategiesV2.Strategies.Concat(new[]{"V2_ADAPTIVE_READY_PRIORITY","V1_ADAPTIVE_ORIGINAL_PRIORITY","V1_ADAPTIVE_READY_PRIORITY"}).ToArray();
var results=new List<ReplayResult>();var descriptions=new List<object>();
foreach(int minutes in new[]{1,5,15,30,60,240})
{
    var data=Dataset.Build(source,minutes);descriptions.Add(data.Description());
    foreach(var phase in phases)
    {
        data.Prepare(phase);
        foreach(var cfg in configs)
        foreach(var profile in new[]{"base","stress"})
        foreach(var arm in arms)
        {
            var r=Replay.Run(data,phase,profile,arm,cfg);results.Add(r);
            if(mode=="--holdout" && lockedSelection!.SelectedArm==arm && lockedSelection.SelectedMinutes==minutes && r.ClosedTrades>=100)
                r.MonteCarlo=Replay.Bootstrap(r.Trades,cfg);
            Console.WriteLine($"REPLAY V2 {phase.Name} M{minutes} {cfg.Name} {profile} {arm} fills={r.SimulatedFills} closed={r.ClosedTrades} open={r.OpenAtEnd} net={r.EquityPnl:F4} PF={r.ProfitFactor:F4} DD={r.MaximumDrawdownPercent:F3} gross={r.ExecutableGross:F4} fees={r.Commission:F4} carry={r.Carry:F4}");
        }
        data.Frames.Clear();GC.Collect();GC.WaitForPendingFinalizers();
    }
    data.Series.Clear();GC.Collect();
}
string output=Path.Combine(reports,mode=="--fit"?"v2_fit_results.json":"v2_holdout_results.json");
File.WriteAllText(output,JsonSerializer.Serialize(new{schema=2,status="HISTORICAL_MODEL_NOT_NATIVE_BROKER_VALIDATION",mode,generatedUtc=DateTime.UtcNow,
    initialLockSha256=Hash(lockPath),engine=StrategiesV2.Version,sourceQuality=source.Sources.Select(s=>s.Quality).ToArray(),datasets=descriptions,configs,
    results,selectedBeforeHoldout=lockedSelection,actualBrokerOrders=0,nativeCTraderBacktests=0,
    limitations=new[]{"Third-party executable-side candle replay; contract/fees/carry/leverage proxies, not user-broker execution.",
        "M1-M30 cover USDJPY only. H1/H4 use fixed eight-symbol universe; cannot infer full class/timeframe coverage.",
        "Every cell/year starts a separate hypothetical USD200 account. Results may not be added as a continuous compounded account.",
        "No timed or end-of-segment exit. Unresolved positions remain open and affect equity but not closed-trade PF or net.",
        "Margin stopout and intrabar synchronized portfolio extrema are not fully simulated. Risk pauses do not guarantee a loss ceiling.",
        "Source timestamps and bid/ask OHLC do not identify tick order. Same-bar stop-first is adverse; gap stops may exceed planned risk.",
        "Exact modeled net equals executable gross less fees and carry. Slippage effects are known; total intrabar exit spread is not observable.",
        "2023 is sealed relative to this frozen project experiment, not certified independent of all prior market knowledge.",
        "24 family/timeframe cells and two costs are predeclared. Aggressive preset and adaptive benchmarks are diagnostics, not selection candidates.",
        "Trade-block Gaussian lower bound is a conservative screening approximation. Dependence, nonnormal tails, overlapping strategies and prior project experimentation invalidate naive significance claims.",
        "Block Monte Carlo preserves some local trade dependence but omits alternative signal paths, margin/overlap rules, equity-entry pauses and unresolved positions; not a forecast.",
        "No economic news history, native broker ticks, forward DEMO account or real broker orders are present."}},json)+"\n");
if(mode=="--fit")
{
    var candidates=(from arm in StrategiesV2.Strategies from minutes in new[]{1,5,15,30,60,240} select new {arm,minutes}).ToArray();
    var screens=candidates.Select(c=>
    {
        var rows=results.Where(r=>r.Arm==c.arm && r.TimeframeMinutes==c.minutes && r.RiskProfile=="default").ToArray();
        bool first=rows.Where(r=>r.Phase=="2021").All(Qualifies) && rows.Count(r=>r.Phase=="2021")==2;
        bool confirmation=rows.Where(r=>r.Phase=="2022").All(Qualifies) && rows.Count(r=>r.Phase=="2022")==2;
        return new CandidateScreen{Arm=c.arm,TimeframeMinutes=c.minutes,Screen2021=first,Confirmation2022=confirmation,
            Qualified=first&&confirmation,WorstStressMeanR=rows.Where(r=>r.Profile=="stress").Min(r=>r.MeanR??-999),
            Cells=rows.Select(r=>new GateCell{Year=r.Phase,Cost=r.Profile,Closed=r.ClosedTrades,EquityPnl=r.EquityPnl,ProfitFactor=r.ProfitFactor,
                MeanR=r.MeanR,MaximumDrawdownPercent=r.MaximumDrawdownPercent,CompleteBlocks=r.CompleteTradeBlocks,
                FamilywiseLowerMeanR=r.FamilywiseLowerMeanR,Reasons=Failures(r)}).ToArray()};
    }).ToArray();
    var chosen=screens.Where(x=>x.Qualified).OrderByDescending(x=>x.WorstStressMeanR).ThenBy(x=>x.Arm,StringComparer.Ordinal).ThenBy(x=>x.TimeframeMinutes).FirstOrDefault();
    var firstChoice=screens.Where(x=>x.Screen2021).OrderByDescending(x=>x.Cells.Where(c=>c.Year=="2021"&&c.Cost=="stress").First().MeanR??-999)
        .ThenBy(x=>x.Arm,StringComparer.Ordinal).ThenBy(x=>x.TimeframeMinutes).FirstOrDefault();
    var selection=new SelectionLock{FrozenUtc=DateTime.UtcNow,InitialLockSha256=Hash(lockPath),FitResultsSha256=Hash(output),
        SelectedArm=chosen?.Arm,SelectedMinutes=chosen?.TimeframeMinutes,QualifiedCells=screens.Count(x=>x.Qualified),Screens=screens,
        WalkForward2021To2022=new{selectedArm=firstChoice?.Arm,selectedMinutes=firstChoice?.TimeframeMinutes,
            testResults=firstChoice==null?Array.Empty<ReplayResult>():results.Where(r=>r.Phase=="2022"&&r.Arm==firstChoice.Arm&&r.TimeframeMinutes==firstChoice.TimeframeMinutes).ToArray(),
            status=firstChoice==null?"NO_TRAINING_QUALIFIER_NO_SELECTED_POLICY_ORDERS":"FROZEN_2021_CHOICE_TESTED_UNCHANGED_IN_2022"}};
    File.WriteAllText(selectionPath,JsonSerializer.Serialize(selection,json)+"\n");
    Console.WriteLine("SELECTION_LOCK qualified="+selection.QualifiedCells+" chosen="+(selection.SelectedArm??"NONE"));
}
Console.WriteLine("WROTE "+output+" cells="+results.Count);

static bool Qualifies(ReplayResult r)=>Failures(r).Length==0;
static string[] Failures(ReplayResult r)
{
    var reasons=new List<string>();
    if(r.ClosedTrades<100)reasons.Add("FEWER_THAN_100_CLOSED_TRADES");
    if(r.EquityPnl<=0)reasons.Add("NONPOSITIVE_MARKED_EQUITY_PNL");
    if(!r.ProfitFactor.HasValue || r.ProfitFactor<(r.Profile=="base"?1.20:1.05))reasons.Add("PROFIT_FACTOR_BELOW_FIXED_THRESHOLD");
    if(!r.MeanR.HasValue || r.MeanR<=0)reasons.Add("NONPOSITIVE_MEAN_R");
    if(r.MaximumDrawdownPercent>20)reasons.Add("DRAWDOWN_OVER_20_PERCENT");
    if(r.CompleteTradeBlocks<10)reasons.Add("FEWER_THAN_10_COMPLETE_DEPENDENCE_BLOCKS");
    if(!r.FamilywiseLowerMeanR.HasValue || r.FamilywiseLowerMeanR<=0)reasons.Add("MULTITRIAL_BLOCK_LOWER_BOUND_NOT_POSITIVE");
    return reasons.ToArray();
}
sealed class GateCell
{
    public string Year{get;set;}="";public string Cost{get;set;}="";public int Closed{get;set;}public double EquityPnl{get;set;}
    public double? ProfitFactor{get;set;}public double? MeanR{get;set;}public double MaximumDrawdownPercent{get;set;}
    public int CompleteBlocks{get;set;}public double? FamilywiseLowerMeanR{get;set;}public string[] Reasons{get;set;}=Array.Empty<string>();
}
sealed class CandidateScreen
{
    public string Arm{get;set;}="";public int TimeframeMinutes{get;set;}public bool Screen2021{get;set;}public bool Confirmation2022{get;set;}
    public bool Qualified{get;set;}public double WorstStressMeanR{get;set;}public GateCell[] Cells{get;set;}=Array.Empty<GateCell>();
}
sealed class SelectionLock
{
    public DateTime FrozenUtc{get;set;}public string InitialLockSha256{get;set;}="";public string FitResultsSha256{get;set;}="";
    public string? SelectedArm{get;set;}public int? SelectedMinutes{get;set;}public int QualifiedCells{get;set;}
    public string Status{get;set;}="FIXED_DEFAULT_PRESET_SELECTION_BEFORE_2023_HOLDOUT";
    public CandidateScreen[] Screens{get;set;}=Array.Empty<CandidateScreen>();public object? WalkForward2021To2022{get;set;}
}
