using System;
using cAlgo.Robots;
class Tests
{
    static int n;
    static void T(bool ok,string msg){n++;if(!ok)throw new Exception("FAIL "+msg);Console.WriteLine("PASS "+msg);}
    static void Main()
    {
        var sat=new DateTime(2026,12,5,12,0,0,DateTimeKind.Utc);
        foreach(var p in CryptoPolicy.Pairs)T(CryptoPolicy.Binding(p,p,p,p,true),"exact independent series "+p);
        T(!CryptoPolicy.Binding("BTCUSD","BTCUSD","ETHUSD","BTCUSD",true),"wrong series");
        T(!CryptoPolicy.Binding("SOLUSD","SOLUSD.a","SOLUSD.a","SOLUSD.a",true),"unknown suffix");
        T(CryptoPolicy.SessionAllows(true,6)&&!CryptoPolicy.SessionAllows(true,5)&&!CryptoPolicy.SessionAllows(false,100),"broker session boundary");
        T(CryptoPolicy.MayEnter(false,true,false,true,false,false,true,0,0,0,0),"no weekend prohibition when market open");
        T(!CryptoPolicy.MayEnter(true,true,false,true,false,false,true,0,0,0,0),"live blocked");
        T(!CryptoPolicy.MayEnter(false,false,false,true,false,false,true,0,0,0,0),"disabled by default");
        T(!CryptoPolicy.MayEnter(false,true,true,true,false,false,true,0,0,0,0),"maintenance blocks");
        T(!CryptoPolicy.MayEnter(false,true,false,true,false,false,true,1,0,0,0),"one position across all pairs");
        T(!CryptoPolicy.MayEnter(false,true,false,true,false,false,true,0,1,0,0),"pending orders block");
        T(CryptoPolicy.MaxDaily==20&&CryptoPolicy.MaxWeekly==100,"agreed upper bounds");
        foreach(int count in new[]{0,2,4,19})
            T(CryptoPolicy.MayEnter(false,true,false,true,false,false,true,0,0,count,count),"below cap is eligible, not compulsory: "+count);
        foreach(int count in new[]{20,21})
            T(CryptoPolicy.EntryBlock(false,true,false,true,false,false,true,0,0,count,count)=="DAILY_CAP","daily cap "+count);
        T(CryptoPolicy.MayEnter(false,true,false,true,false,false,true,0,0,19,99),"last possible weekly entry");
        foreach(int count in new[]{100,101})
            T(CryptoPolicy.EntryBlock(false,true,false,true,false,false,true,0,0,0,count)=="WEEKLY_CAP","weekly cap "+count);
        T(!CryptoPolicy.MayEnter(false,true,false,true,false,false,true,0,0,-1,0),"invalid daily count");
        T(!CryptoPolicy.MayEnter(false,true,false,true,false,false,true,0,0,0,-1),"invalid weekly count");
        T(!CryptoPolicy.MayEnter(false,true,false,true,false,false,true,1,0,19,99),"one-position guard unchanged near caps");
        T(!CryptoPolicy.MayEnter(false,true,false,true,false,false,false,0,0,0,0),"market closed");
        T(CryptoPolicy.EntryBlock(false,false,false,true,false,false,true,0,0,0,0)=="ORDERS_DISABLED","disabled reason");
        T(CryptoPolicy.EntryBlock(false,true,false,true,false,true,true,0,0,0,0)=="DAY_PAUSED","day paused reason");
        T(CryptoPolicy.EntryBlock(false,true,false,true,false,false,true,0,0,0,0)=="CLEAR","entry clear reason");
        T(CryptoPolicy.PriceBlock(100,100.69,500,.01,1)=="SPREAD_OVER_15_BPS","observed wide SOL-like spread");
        T(CryptoPolicy.PriceBlock(100,100.14,0,.01,1)=="STOP_INVALID_OR_TOO_WIDE","invalid stop reason");
        T(CryptoPolicy.PriceBlock(100,100.14,20,.01,1)=="SPREAD_VS_STOP","spread stop reason");
        T(CryptoPolicy.PriceBlock(100,100.01,20,.01,0)=="RANGE_BELOW_TICK_OR_INVALID","range reason");
        T(CryptoPolicy.PriceBlock(100,100.01,20,.01,1)=="CLEAR","price clear");
        T(CryptoPolicy.MinimumBlock(.001,.01,4,50,2.034,40.688)=="RAW_VOLUME_BELOW_MINIMUM","minimum volume reason");
        T(CryptoPolicy.MinimumBlock(.02,.01,3,20,2.034,40.688)=="MINIMUM_RISK_EXCEEDS_BUDGET","minimum risk reason");
        T(CryptoPolicy.MinimumBlock(.02,.01,1,50,2.034,40.688)=="MINIMUM_MARGIN_EXCEEDS_ROOM","minimum margin reason");
        var quote=new CryptoQuoteGuard();T(quote.Status(0)=="WAITING_QUOTES","await initial quote");
        quote.Observe(sat,0,100,100.69);T(quote.Status(0)=="QUOTE_QUARANTINE","observed wide spread quarantine");
        // R5: simulate the reported three fills and a definitive SOL rejection.
        var sol=new CryptoRejectGate();var btc=new CryptoRejectGate();var eth=new CryptoRejectGate();
        bool clean=CryptoPolicy.DefinitiveNoFill(false,false,false,true,true,3,3,207.15,207.15);
        T(clean,"unchanged flat account after unsuccessful request");
        foreach(var code in new[]{"BadVolume","InvalidStopLossTakeProfit","MarketClosed","UnknownSymbol"})
            T(CryptoPolicy.RejectScope(code,clean)=="SYMBOL_COOLDOWN","local definitive reject "+code);
        foreach(var code in new[]{"Timeout","TechnicalError","Disconnected","InvalidRequest","NO_ERROR_CODE","EntityNotFound","Unexpected"})
            T(CryptoPolicy.RejectScope(code,clean)=="ACCOUNT_HARD","unknown or ambiguous reject "+code);
        T(CryptoPolicy.RejectScope("NoMoney",clean)=="ACCOUNT_DAY","funding reject remains global");
        T(CryptoPolicy.RejectScope("NoTradingPermission",clean)=="ACCOUNT_DAY","permission reject remains global");
        T(!CryptoPolicy.DefinitiveNoFill(true,false,false,true,true,3,3,207.15,207.15),"success without position is ambiguous");
        T(!CryptoPolicy.DefinitiveNoFill(false,true,false,true,true,3,3,207.15,207.15),"returned position cannot be local");
        T(!CryptoPolicy.DefinitiveNoFill(false,false,true,true,true,3,3,207.15,207.15),"returned pending cannot be local");
        T(!CryptoPolicy.DefinitiveNoFill(false,false,false,false,true,3,3,207.15,207.15),"nonflat account cannot be local");
        T(!CryptoPolicy.DefinitiveNoFill(false,false,false,true,false,3,3,207.15,207.15),"invalid ledger cannot be local");
        T(!CryptoPolicy.DefinitiveNoFill(false,false,false,true,true,3,4,207.15,207.15),"immediate close cannot be local");
        T(!CryptoPolicy.DefinitiveNoFill(false,false,false,true,true,3,3,207.15,207.14),"balance change cannot be local");
        T(CryptoPolicy.RejectScope("BadVolume",false)=="ACCOUNT_HARD","local code without no-fill proof is global");
        T(sol.Record(sat,"BadVolume",clean)&&sol.Blocked(sat)&&sol.Blocked(sat.AddMinutes(14)),"SOL cooldown");
        T(!btc.Blocked(sat)&&!eth.Blocked(sat),"BTC ETH unaffected by SOL-only rejection");
        T(!sol.Blocked(sat.AddMinutes(15)),"first local cooldown expires");
        T(sol.Record(sat.AddMinutes(15),"InvalidStopLossTakeProfit",clean)&&sol.Blocked(sat.Date.AddHours(23)),"second reject locks only SOL for UTC day");
        T(!sol.Blocked(sat.Date.AddDays(1)),"next UTC day after second reject");
        T(sol.Record(sat.Date.AddDays(1),"MarketClosed",clean)&&sol.Count==1,"new UTC day resets symbol count");
        T(!sol.Record(sat,"BadVolume",true),"backwards UTC date refused");
        T(!btc.Record(sat,"Timeout",clean)&&!btc.Blocked(sat),"ambiguous code not classified local");
        T(!eth.Record(sat,"BadVolume",false),"no-fill evidence required");
        var late=new CryptoRejectGate();
        var midnight=sat.Date.AddDays(1);
        T(late.Record(midnight.AddMinutes(-20),"BadVolume",true)&&late.Record(midnight.AddMinutes(-5),"BadVolume",true)&&late.Blocked(midnight.AddMinutes(9))&&!late.Blocked(midnight.AddMinutes(10)),"cooldown not truncated by midnight");
        T(CryptoPolicy.RestartDayPause(3,false,0),"same-day upgrade preserves conservative restart pause");
        T(CryptoPolicy.RestartDayPause(0,true,0)&&CryptoPolicy.RestartDayPause(0,false,1)&&!CryptoPolicy.RestartDayPause(0,false,0),"restart protection cases");
        var dayLedger=CryptoPolicy.Rebuild(Array.Empty<CryptoDeal>(),sat,203.44,true);
        T(!CryptoPolicy.DailyLossBreach(dayLedger,203.44,true)&&CryptoPolicy.DailyLossBreach(dayLedger,191,true),"floating daily loss protection preserved");
        T(CryptoPolicy.EntryBlock(false,true,false,true,false,true,true,0,0,3,3)=="DAY_PAUSED","global loss pause supersedes any symbol cooldown");
        T(CryptoPolicy.EntryBlock(false,true,false,true,false,false,true,0,0,4,4)=="CLEAR","old cap no longer blocks qualifying entry");
        // Rebuild from interleaved closed positions of all three instruments.
        var limitDay=sat.Date.AddHours(12);
        var limitHistory=new System.Collections.Generic.List<CryptoDeal>();
        for(int day=0;day<5;day++)
            for(int k=0;k<20;k++)
            {
                var entry=CryptoPolicy.Monday(limitDay).AddDays(day).AddHours(1).AddMinutes(k*2);
                limitHistory.Add(new CryptoDeal(day*20+k+1,CryptoPolicy.Pairs[k%3],entry,entry.AddMinutes(1),0,1));
            }
        var fullWeek=CryptoPolicy.Rebuild(limitHistory,limitDay,203.44,true);
        T(fullWeek.Valid&&fullWeek.Total==100&&fullWeek.Today==0&&fullWeek.Week==100,"shared weekly ledger across pairs");
        T(CryptoPolicy.EntryBlock(false,true,false,true,false,false,true,0,0,fullWeek.Today,fullWeek.Week)=="WEEKLY_CAP","week cap blocks even with fresh day");
        var lastFriday=limitDay.Date.AddDays(-1).AddHours(12);
        var fullDay=CryptoPolicy.Rebuild(limitHistory,lastFriday,203.44,true);
        T(fullDay.Valid&&fullDay.Today==20&&fullDay.Week==100,"shared day ledger across pairs");
        T(CryptoPolicy.EntryBlock(false,true,false,true,false,false,true,0,0,fullDay.Today,fullDay.Week)=="DAILY_CAP","day cap across all instruments");
        var nextMonday=CryptoPolicy.Rebuild(limitHistory,CryptoPolicy.Monday(limitDay).AddDays(7),203.44,true);
        T(nextMonday.Valid&&nextMonday.Today==0&&nextMonday.Week==0&&nextMonday.Total==100,"UTC Monday resets counters without deleting history");
        T(!CryptoPolicy.TimeExit(sat,sat.AddMinutes(-30),true,100),"Saturday hold allowed");
        T(!CryptoPolicy.TimeExit(sat.AddDays(1),sat.AddDays(1).AddMinutes(-30),true,100),"Sunday hold allowed");
        T(CryptoPolicy.TimeExit(sat,sat.AddMinutes(-120),true,100),"time exit");
        T(CryptoPolicy.TimeExit(sat,sat.AddMinutes(-30),true,2),"close before session break");
        T(CryptoPolicy.TimeExit(sat,sat.AddMinutes(-30),false,0),"closed session retains exit request");
        T(CryptoPolicy.TimeExit(sat.Date.AddHours(23).AddMinutes(55),sat.Date.AddHours(23),true,100),"UTC rollover exit");
        var prior=new CryptoDeal(100,"EURUSD",sat.AddDays(-2),sat.AddDays(-1),3.44,1000);
        T(CryptoPolicy.TryOpeningBaseline(200,new[]{prior},Array.Empty<DateTime>(),sat,out var opening,out var priorKey)&&Math.Abs(opening-203.44)<1e-8,"reuse reconciled prior DEMO profit");
        T(CryptoPolicy.Reconciled(opening,203.44),"existing account actual balance reconciles");
        T(CryptoPolicy.Reconciled(opening-1,202.44),"crypto loss retained against opening baseline");
        T(!CryptoPolicy.Reconciled(opening,202.44),"cannot hide crypto loss by resetting ledger");
        T(CryptoPolicy.TryOpeningBaseline(200,new[]{prior},new[]{sat.AddMinutes(-30)},sat,out var restarted,out var restartKey)&&restarted==opening&&restartKey==priorKey,"same baseline on restart after crypto entry");
        T(!CryptoPolicy.TryOpeningBaseline(200,new[]{prior},new[]{sat.AddDays(-1)},sat,out _,out _),"ambiguous overlapping prior close blocked");
        T(!CryptoPolicy.TryOpeningBaseline(200,new[]{prior},new[]{sat.AddDays(-1).AddHours(-1)},sat,out _,out _),"foreign trade after first crypto entry blocked");
        T(!CryptoPolicy.TryOpeningBaseline(200,new[]{prior,prior},Array.Empty<DateTime>(),sat,out _,out _),"ambiguous duplicate prior positions blocked");
        T(CryptoPolicy.TryOpeningBaseline(200,new[]{new CryptoDeal(100,"EURUSD",prior.Entry,prior.Close,4.44,1000)},Array.Empty<DateTime>(),sat,out _,out var changedKey)&&changedKey!=priorKey,"changed prior net detected by baseline signature");
        T(CryptoPolicy.TryOpeningBaseline(200,new[]{new CryptoDeal(101,"EURUSD",prior.Entry,prior.Close,-101,1000)},Array.Empty<DateTime>(),sat,out var smallOpening,out _)&&smallOpening==99,"positive small balance accepted");
        T(!CryptoPolicy.TryOpeningBaseline(200,new[]{new CryptoDeal(101,"EURUSD",prior.Entry,prior.Close,-200,1000)},Array.Empty<DateTime>(),sat,out _,out _),"nonpositive baseline blocked");
        T(!CryptoPolicy.TryOpeningBaseline(200,new[]{new CryptoDeal(101,"EURUSD",prior.Entry,sat.AddDays(1),1,1000)},Array.Empty<DateTime>(),sat,out _,out _),"future legacy close blocked");
        T(CryptoPolicy.TryOpeningBaseline(300,Array.Empty<CryptoDeal>(),Array.Empty<DateTime>(),sat,out var largerSeed,out _)&&largerSeed==300,"visible alternative original seed");
        var l=CryptoPolicy.Rebuild(Array.Empty<CryptoDeal>(),sat,100);
        T(l.Valid&&l.Balance==100&&CryptoPolicy.Budget(l,100,.01)==1,"fresh actual capital");
        foreach(double balance in new[]{.5,5,25,100,203.44,205,230,1000})
        {
            var x=CryptoPolicy.Rebuild(Array.Empty<CryptoDeal>(),sat,balance);
            T(x.Valid&&x.Balance==balance&&Math.Abs(CryptoPolicy.Budget(x,balance,.01)-.01*balance)<1e-8,"auto actual risk budget "+balance);
            T(Math.Abs(CryptoPolicy.Floor(x.Peak)-.9*balance)<1e-8,"scaled loss floor "+balance);
        }
        var a230=CryptoPolicy.Rebuild(Array.Empty<CryptoDeal>(),sat,230);
        T(Math.Abs(CryptoPolicy.Budget(a230,229,.01)-2.29)<1e-8,"lower equity reduces percentage budget");
        T(Math.Abs(CryptoPolicy.Budget(a230,225,.01)-1.90)<1e-8,"daily loss headroom is stricter than percentage budget");
        T(CryptoPolicy.Budget(a230,223,.01)==0,"no new risk after daily headroom exhausted");
        T(CryptoPolicy.MarginRoom(a230,230,1)==.4,"free margin constrains size");
        T(CryptoPolicy.InferredSeed(203.44,3.44)==200,"infer original seed from previous closed profit");
        T(CryptoPolicy.InferredSeed(230,0)==230,"no fixed seed when no deposit visible");
        T(!CryptoPolicy.Rebuild(Array.Empty<CryptoDeal>(),sat,0).Valid,"zero starting balance cannot trade");
        T(CryptoPolicy.Size(.005,.01,1,.01,.005,.1,v=>v,v=>v,v=>v)==0,"tiny balance no forced minimum order");
        T(CryptoPolicy.Budget(l,100,.03)==0,"normal risk above bound blocked");
        T(CryptoPolicy.Budget(l,100,.05,true)==5,"explicit DEMO test risk budget");
        T(CryptoPolicy.Budget(l,100,.051,true)==0,"test mode still capped at five percent");
        T(CryptoPolicy.Budget(l,100,.05,false)==0,"high risk not available outside test mode");
        var demo205=CryptoPolicy.Rebuild(Array.Empty<CryptoDeal>(),sat,205,true);
        T(Math.Abs(CryptoPolicy.Budget(demo205,205,.05,true)-10.25)<1e-8,"test budget scales actual capital");
        T(CryptoPolicy.Fits(.01,.01,1,8.1,22,CryptoPolicy.Budget(demo205,205,.05,true),CryptoPolicy.MarginRoom(demo205,205,205)),"BTC-like minimum fits raised diagnostic cap");
        T(!CryptoPolicy.Fits(.01,.01,1,8.1,22,CryptoPolicy.Budget(demo205,205,.01,true),CryptoPolicy.MarginRoom(demo205,205,205)),"same BTC-like minimum cannot fit old risk");
        T(CryptoPolicy.ProbePending(true,false)&&!CryptoPolicy.ProbePending(true,true)&&!CryptoPolicy.ProbePending(false,false),"one initial successful execution per symbol");
        T(CryptoPolicy.ProbeDirection(3,2,5,4,3.1)==1,"aligned probe buy");
        T(CryptoPolicy.ProbeDirection(2,3,4,5,1.9)==-1,"aligned probe sell");
        T(CryptoPolicy.ProbeDirection(3,2,4,5,3.1)==0,"opposing trend no probe");
        T(CryptoPolicy.ProbeDirection(3,2,5,4,2.9)==0,"price not aligned no probe");
        T(CryptoPolicy.ProbeDirection(double.NaN,2,5,4,3)==0,"invalid indicators no probe");
        T(CryptoPolicy.ProbeTimeExit(sat,sat.AddMinutes(-20),true)&&!CryptoPolicy.ProbeTimeExit(sat,sat.AddMinutes(-19),true)&&!CryptoPolicy.ProbeTimeExit(sat,sat.AddMinutes(-20),false),"probe intended 20-minute exit only");
        bool wide=CryptoPolicy.WideSolProbe("SOLUSD",true,true);
        T(wide&&!CryptoPolicy.WideSolProbe("SOLUSD",true,false)&&!CryptoPolicy.WideSolProbe("SOLUSD",false,true)&&!CryptoPolicy.WideSolProbe("BTCUSD",true,true),"wide cost only first SOL test");
        double solStop=CryptoPolicy.StopPips(100,100.69,.2,.01,wide);
        T(solStop>0&&CryptoPolicy.PriceBlock(100,100.69,solStop,.01,1,wide)=="CLEAR","SOL-like spread passes bounded demo probe");
        T(CryptoPolicy.PriceBlock(100,100.69,solStop,.01,1,false)=="SPREAD_OVER_15_BPS","normal SOL spread limit preserved");
        T(CryptoPolicy.PriceBlock(100,100.9,500,.01,1,true)=="SPREAD_OVER_75_BPS","high spread still blocked");
        T(CryptoPolicy.StopPips(100,100.69,4,.01,true)==0,"even test stop must fit four percent ceiling");
        var solFeed=new CryptoQuoteGuard();
        for(int i=0;i<=60;i++)solFeed.Observe(sat.AddSeconds(i),i,100,100.69,true);
        T(solFeed.Ready(60),"bounded stable SOL probe quote readiness");
        solFeed.Observe(sat.AddSeconds(61),61,100,100.69,false);
        T(!solFeed.Ready(61),"normal quarantine restored after probe");
        T(CryptoPolicy.Size(.005,.01,1,.01,10,40,v=>v,v=>v,v=>v)==0,"even high-risk probe cannot round up");
        T(!CryptoPolicy.MayEnter(true,true,false,true,false,false,true,0,0,0,0),"no live probe execution");
        T(CryptoPolicy.MarginRoom(l,100,200)==20,"margin bound");
        CryptoDeal D(int id,double net,DateTime close)=>new CryptoDeal(id,"BTCUSD",close.AddMinutes(-20),close,net,.01);
        l=CryptoPolicy.Rebuild(new[]{D(1,-3,sat.AddHours(-1))},sat,100);
        T(l.DayBreach&&CryptoPolicy.Budget(l,97,.01)==0,"daily loss latch");
        var testLoss=CryptoPolicy.Rebuild(new[]{D(1,-5,sat.AddHours(-1))},sat,100,true);
        T(!testLoss.DayBreach&&Math.Abs(CryptoPolicy.Budget(testLoss,95,.05,true)-1)<1e-8,"test daily headroom not renewed after loss");
        testLoss=CryptoPolicy.Rebuild(new[]{D(1,-6,sat.AddHours(-1))},sat,100,true);
        T(testLoss.DayBreach&&CryptoPolicy.Budget(testLoss,94,.05,true)==0,"test six percent daily latch");
        testLoss=CryptoPolicy.Rebuild(new[]{D(1,-11,sat.AddDays(-1))},sat,100,true);
        T(testLoss.Hard&&CryptoPolicy.Budget(testLoss,89,.05,true)==0,"ten percent capital floor unchanged");
        l=CryptoPolicy.Rebuild(new[]{D(1,-11,sat.AddDays(-1)),D(2,15,sat.AddHours(-1))},sat,100);
        T(l.Hard,"old capital breach cannot be reset by profit");
        T(!CryptoPolicy.Rebuild(new[]{D(1,1,sat),D(1,1,sat)},sat,100).Valid,"duplicate history blocked");
        T(!CryptoPolicy.Rebuild(new[]{new CryptoDeal(1,"EURUSD",sat,sat,1,1000)},sat,100).Valid,"foreign history blocked");
        T(CryptoPolicy.StopPips(90000,90010,100,.01)>0,"BTC price-scaled stop");
        T(CryptoPolicy.StopPips(3000,3001,5,.01)>0,"ETH price-scaled stop");
        T(CryptoPolicy.StopPips(100,100.02,.2,.001)>0,"SOL price-scaled stop");
        T(CryptoPolicy.StopPips(100,110,.2,.01)==0,"extreme stop blocked");
        T(CryptoPolicy.SpreadAllows(90000,90010,10000,.01),"relative spread no FX pip threshold");
        T(!CryptoPolicy.SpreadAllows(100,101,1000,.01),"wide spread blocked");
        T(CryptoPolicy.RangePips(90000,10000,.01,.01)>0&&CryptoPolicy.RangePips(1,.01,.01,.01)==0,"tick-aware range");
        double norm(double v)=>Math.Floor(v*100+1e-9)/100;
        double alloc=CryptoPolicy.Size(.08,.01,1,.01,1,20,norm,v=>v*20+.1,v=>v*200);
        T(alloc>=.01&&alloc<=.045&&alloc*20+.1<=1,"fractional volume allocation");
        T(CryptoPolicy.Size(.005,.01,1,.01,1,20,norm,v=>v,v=>v)==0,"no round up to min");
        T(CryptoPolicy.Size(.05,.01,1,.01,1,20,v=>v+.01,v=>v,v=>v)==0,"reject upward normalization");
        T(CryptoPolicy.Size(.05,.01,1,.01,1,20,norm,v=>v*200,v=>v)==0,"minimum exceeds risk");
        T(CryptoPolicy.Size(.05,.01,1,.01,1,20,norm,v=>v,v=>v*3000)==0,"minimum exceeds margin");
        T(CryptoPolicy.FillSafe("BTCUSD","BTCUSD",true,true,true,90000,90001,89901,90151,.01,.01,10000,200,.01,.01,5,20),"valid BTC fill");
        T(!CryptoPolicy.FillSafe("BTCUSD","ETHUSD",true,true,true,90000,90001,89901,90151,.01,.01,10000,200,.01,.01,5,20),"wrong filled symbol");
        T(!CryptoPolicy.FillSafe("BTCUSD","BTCUSD",true,true,true,90000,90005,89905,90155,.01,.01,10000,200,.01,.01,5,20),"adverse fill");
        T(!CryptoPolicy.FillSafe("BTCUSD","BTCUSD",true,true,true,90000,90001,null,90151,.01,.01,10000,200,.01,.01,5,20),"missing server stop");
        var g=new CryptoQuoteGuard();
        for(int i=0;i<=60;i++)g.Observe(sat.AddSeconds(i),i,90000,90010);
        T(g.Ready(60),"BTC healthy feed independent of pip size");
        T(!g.Ready(66)&&g.Outage(91),"stale feed and outage");
        g.Observe(sat.AddSeconds(100),100,90000,90010);T(!g.Ready(100),"gap quarantine");
        for(int i=101;i<=460;i++)g.Observe(sat.AddSeconds(i),i,90000,90010);
        T(g.Ready(460),"recovery warmup");
        g.Observe(sat.AddSeconds(461),461,91000,91010);T(!g.Ready(461),"relative quote shock");
        g.Observe(sat.AddSeconds(460),460,90000,90010);T(!g.Fresh(460),"clock fault");
        Console.WriteLine("ALL "+n+" crypto-policy synthetic tests passed; not broker execution or profitability.");
    }
}
