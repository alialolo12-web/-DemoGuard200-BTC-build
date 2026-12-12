using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using cAlgo.API;
using cAlgo.API.Internals;
using R26;
namespace cAlgo.Robots
{
    [Robot(TimeZone=TimeZones.UTC,AccessRights=AccessRights.None)]
    public class UltimateTradingRobot_FX_R26_TICK_RESEARCH_DEMO:Robot
    {
        // This build is structurally read-only. It cannot send, modify, or close orders.
        private const string OldLabel="ULTIMATE_FX_R13_DEMO";
        private Engine _engine;
        private readonly List<Symbol> _symbols=new List<Symbol>();
        private bool _ready;
        [Parameter("Summary interval minutes",DefaultValue=5,MinValue=1,MaxValue=15)]
        public int SummaryMinutes{get;set;}
        protected override void OnStart()
        {
            if(Account.IsLive||Account.Asset.Name!="USD"){Print("R26_BLOCK USD DEMO ONLY");Stop();return;}
            if(Positions.Count!=0||PendingOrders.Count!=0){Print("R26_BLOCK Start only when flat; prior trades not modified");Stop();return;}
            double balance=Account.Balance;
            var prior=History.Where(h=>h.Label==OldLabel).OrderBy(h=>h.ClosingTime).ToArray();
            double initial=balance-prior.Sum(h=>h.NetProfit),running=initial,peak=Math.Max(200,initial);
            foreach(var h in prior){running+=h.NetProfit;peak=Math.Max(peak,running);}
            peak=Math.Max(peak,balance);
            if(!double.IsFinite(balance)||balance<=0||!double.IsFinite(peak)||peak<balance){Print("R26_BLOCK invalid balance");Stop();return;}
            bool matched=prior.Length==History.Count&&Math.Abs(initial-200)<.01&&Math.Abs(running-balance)<.01;
            foreach(var name in Engine.Pairs)
            {
                try{var s=Symbols.GetSymbol(name);if(s==null||s.Name!=name||Math.Abs(s.PipSize-(name=="USDJPY"?.01:.0001))>1e-10){Print("R26_UNAVAILABLE {0}",name);continue;}_symbols.Add(s);}
                catch(Exception ex){Print("R26_UNAVAILABLE {0} {1}",name,ex.GetType().Name);}
            }
            if(_symbols.Count==0){Print("R26_BLOCK No supported FX quotes");Stop();return;}
            _engine=new Engine(_symbols.Select(s=>s.Name),balance,peak,false,log=>Print(log));
            Print("R26_START readOnly=True realOrders=0 balanceUSD={0:F2} virtualPeak={1:F2} virtualFloor={2:F2} priorClosed={3} priorLedgerMatches200={4} symbols={5}; no account changes; virtual stats reset on restart; no profitability certification",
                balance,peak,.90*peak,prior.Length,matched,string.Join(",",_symbols.Select(s=>s.Name)));
            if(!matched)Print("R26_LEDGER_WARNING peak reconstructed approximately; virtual research only; verify broker history");
            _ready=true;foreach(var s in _symbols)s.Tick+=OnQuote;
            Timer.Start(TimeSpan.FromMinutes(SummaryMinutes));
        }
        private void OnQuote(SymbolTickEventArgs e)
        {
            if(!_ready||Account.IsLive)return;
            _engine.Observe(new Quote(e.SymbolName,Server.Time,e.Bid,e.Ask));
        }
        protected override void OnTimer()
        {
            if(!_ready)return;
            if(Account.IsLive){Stop();return;}
            Print("R26_SUMMARY {0}",JsonSerializer.Serialize(_engine.Report()));
        }
        protected override void OnStop()
        {
            if(!_ready)return;_ready=false;Timer.Stop();
            foreach(var s in _symbols)s.Tick-=OnQuote;
            Print("R26_FINAL {0}",JsonSerializer.Serialize(_engine.Report()));
        }
    }
}
