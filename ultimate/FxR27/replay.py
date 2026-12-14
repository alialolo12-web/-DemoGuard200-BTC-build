#!/usr/bin/env python3
"""R27 closed-bar research replay. Uses exact C# signal export, approximate quote execution.
Prior dates reused; no independent holdout or broker validation. No real orders."""
from pathlib import Path
import importlib.util,sys,datetime as dt,csv,json,math
from collections import Counter
spec=importlib.util.spec_from_file_location("r23",Path(__file__).resolve().parents[1]/"research-r23/lab.py")
sim=importlib.util.module_from_spec(spec);sys.modules[spec.name]=sim;spec.loader.exec_module(sim)
r=sim.r;v=sim.v;P=v.P;STEP=v.STEP;PAIRS=v.PAIRS;PIP=v.PIP
START=188.95;INITIAL_PEAK=200.;RISK=.015;TOTAL=.03;DAY=.03;DD=.10
ARM="R27_M15_RECOVERY";RR=1.5;POLICIES={"market":0.}
PHASES={"development":("2026-02-01","2026-07-01"),"check1":("2026-07-01","2026-10-01"),"check2":("2026-10-01","2026-12-01"),"recent":("2026-12-01","2026-12-12"),"continuous":("2026-02-01","2026-12-12")}
Position=sim.Position;conflicts=sim.conflicts;executable=sim.executable;limit_cross=sim.limit_cross;close_bar=sim.close_bar
def replay(times,q,sig,policy,profile,phase):
    slip,fee,markup,carry=v.PROFILES[profile]
    start,end=map(P,PHASES[phase])
    lo=next(i for i,t in enumerate(times) if t>=start);hi=next((i for i,t in enumerate(times) if t>=end),len(times))
    bal=START;peak=INITIAL_PEAK;maxdd=(peak-bal)/peak;intrabar_bound=maxdd
    active={};pending={};trades=[];last={};blocks=Counter();events=Counter();pairs=Counter()
    day=None;daystart=bal;daypaused=False;hard=False;emergency=False;daily_entries=daily_losses=0
    def pnl(p,px,t,exit_slip=True):
        # px is already executable side adjusted for spread markup.
        px=px-p.d*(slip*PIP[p.j] if exit_slip else 0)
        days=max(0,(t.date()-p.filled.date()).days)
        delta=p.d*(px-p.entry)-(fee+carry*days)*PIP[p.j]
        return v.usd_value(p.j,p.units,delta,px)
    def mark(i,field):
        return sum(pnl(p,float(executable(q,i,p.j,p.d,markup)[field]),times[i]) for p in active.values())
    def remove_pending(reason):
        events[reason]+=len(pending);pending.clear()
    def settle(j,px,t,why):
        nonlocal bal,peak,maxdd,daily_losses
        p=active.pop(j);x=pnl(p,px,t);bal+=x;peak=max(peak,bal)
        maxdd=max(maxdd,(peak-bal)/peak);trades.append((x,j,why));last[j]=t
        if x<0:daily_losses+=1
    def guard(eq):
        nonlocal maxdd,hard,daypaused,emergency
        maxdd=max(maxdd,(peak-eq)/peak)
        if eq<=peak*(1-DD):
            hard=True;emergency=bool(active);remove_pending("cancelled_account_floor")
        if eq<=daystart*(1-DAY):
            daypaused=True;remove_pending("cancelled_daily_pause")
    def fill(p,t):
        pending.pop(p.j,None);p.filled=t;active[p.j]=p;events["fills"]+=1;pairs[PAIRS[p.j]]+=1
    for i in range(lo,hi):
        t=times[i]
        if day!=t.date():
            day=t.date();daystart=bal;daypaused=False;daily_entries=daily_losses=0
            remove_pending("cancelled_day_boundary")
        # Known opening gaps on existing positions are processed before new entry.
        if emergency:
            for j,p in list(active.items()):settle(j,float(executable(q,i,j,p.d,markup)[0]),t,"ACCOUNT_EMERGENCY")
            emergency=False
        for j,p in list(active.items()):
            o=float(executable(q,i,j,p.d,markup)[0])
            if p.d*(o-p.sl)<=0:settle(j,o,t,"gap_stop")
            elif p.d*(o-p.tp)>=0:settle(j,p.tp,t,"target")
        for j,p in list(pending.items()):
            if t>=p.expires or t.weekday()>=5:
                del pending[j];events["expired_unfilled"]+=1
        eq=bal+mark(i,0);guard(eq)
        # All decisions occur at the known open. No high/low data used in sizing or submission.
        for _,j,d,stop in sig.get(i,{}).get(ARM,[]):
            events["signals"]+=1
            if hard or daypaused:blocks["account_pause"]+=1;continue
            if daily_entries>=6 or daily_losses>=2:blocks["daily_experiment_cap"]+=1;continue
            rows=list(active.values())+list(pending.values())
            if conflicts(j,d,rows):blocks["shared_USD_exposure"]+=1;continue
            if j in last and t<last[j]+dt.timedelta(minutes=30):blocks["cooldown"]+=1;continue
            bid=float(q[i,j,0,0]-markup*PIP[j]/2);ask=float(q[i,j,1,0]+markup*PIP[j]/2)
            spread=ask-bid
            if spread<0 or spread>min(.2*stop,1.5*PIP[j]):blocks["spread"]+=1;continue
            market=(ask if d>0 else bid)+d*slip*PIP[j]
            sl=market-d*stop;tp=market+d*RR*stop
            offset=POLICIES[policy]*stop
            # Same stop and target prices as the market-entry reference.
            entry=market-d*offset
            if offset and (d*(entry-(ask if d>0 else bid))>=0 or abs(entry-sl)<10*PIP[j]):
                blocks["limit_not_passive_or_stop_too_close"]+=1;continue
            avail=min(RISK*min(bal,eq),TOTAL*min(bal,eq)-sum(p.reserve for p in rows),
                      eq-peak*(1-DD)-sum(p.reserve for p in rows),
                      eq-daystart*(1-DAY)-sum(p.reserve for p in rows))
            # Risk reserve uses the original stop distance for ALL entry styles,
            # rather than increasing size merely because a limit is closer to the stop.
            selected=None
            session_end=r.session_open(t.astimezone(r.ZONES["new_york"]).date(),"new_york")+dt.timedelta(hours=4)
            expiry=min(t+3*STEP,session_end)
            for units in (1000,):
                reserve=abs(v.usd_value(j,units,stop+spread+(2*slip+fee+markup+carry)*PIP[j],max(1e-8,market-stop)))
                margin=float(units*(1 if v.USD[j]==1 else max(entry,market))/200)
                net=v.usd_value(j,units,abs(tp-entry)-(slip+fee+carry)*PIP[j],entry+stop)
                if reserve<=avail and net>=1 and net>=.5*reserve and sum(p.margin for p in rows)+margin<=.20*eq:
                    selected=Position(j,d,float(entry),float(sl),float(tp),units,reserve,margin,t,expiry);break
            if selected is None:blocks["min_lot_cost_risk_margin"]+=1;continue
            events["submitted"]+=1;daily_entries+=1
            if policy=="market":
                fill(selected,t);eq=bal+mark(i,0)
            else:pending[j]=selected
        # Existing pending orders have reserved full risk and margin, including
        # concentration. A through-quote fill is only a model, not broker evidence.
        just_limit=set()
        if not hard and not daypaused:
            for j,p in list(pending.items()):
                o,h,l,c=executable(q,i,j,p.d,markup,True)
                buffer=max(.2,slip)*PIP[j]
                if limit_cross(p.d,p.entry,o,h,l,buffer):
                    fill(p,t);just_limit.add(j)
        # Adverse extremes simultaneously across positions are a deliberately
        # pessimistic exposure bound, not proof they happened at the same time.
        adverse=bal
        for j,p in active.items():
            o,h,l,c=executable(q,i,j,p.d,markup)
            adverse+=pnl(p,float(l if p.d>0 else h),t)
        intrabar_bound=max(intrabar_bound,(peak-adverse)/peak)
        # No intrabar cross-pair optimistic re-entry. Stops win ambiguous bars.
        for j,p in list(active.items()):
            o,h,l,c=executable(q,i,j,p.d,markup)
            px,why=close_bar(p,o,h,l,j in just_limit)
            if px is not None:settle(j,px,t,why)
        eq=bal+mark(i,3);guard(eq)
    open_mark=mark(hi-1,3)
    vals=[x[0] for x in trades];n=len(vals);wins=sum(x>0 for x in vals);losses=sum(x<0 for x in vals)
    gp=sum(max(0,x) for x in vals);gl=-sum(min(0,x) for x in vals)
    assert events["fills"]==n+len(active)
    assert events["submitted"]==events["fills"]+len(pending)+sum(x for k,x in events.items() if k.startswith("cancelled_") or k=="expired_unfilled")
    return dict(n=n,wins=wins,losses=losses,winPct=round(100*wins/n,3) if n else None,
        pf=round(gp/gl,4) if gl else None,netUSD=round(bal+open_mark-START,4),endEquity=round(bal+open_mark,4),
        maxDDPct=round(100*maxdd,4),adverseExtremeBoundPct=round(100*intrabar_bound,4),
        hard=hard,open=len(active),pending=len(pending),openMark=round(open_mark,4),
        avgWinLoss=round((gp/wins)/(gl/losses),4) if wins and losses else None,
        fillPct=round(100*events["fills"]/events["submitted"],3) if events["submitted"] else None,
        events=dict(events),blocks=dict(blocks),entriesByPair=dict(pairs),exitReasons=dict(Counter(x[2] for x in trades)))

def main():
    times,q,coverage=v.load();lookup={t:i for i,t in enumerate(times)};sig={};missing=0;counts=Counter()
    with open("r27-signals.csv",newline="") as f:
        for x in csv.DictReader(f):
            t=P(x["utc"]);j=PAIRS.index(x["pair"]);d=int(x["direction"]);stop=float(x["stop"])*PIP[j]
            i=lookup.get(t)
            if i is None:missing+=1;continue
            assert d in (-1,1) and 12*PIP[j]-1e-12<=stop<=25*PIP[j]+1e-12
            sig.setdefault(i,{}).setdefault(ARM,[]).append((0.,j,d,stop));counts[x["pair"]]+=1
    for z in sig.values():z[ARM].sort(key=lambda x:x[1])
    out={phase:{p:replay(times,q,sig,"market",p,phase) for p in v.PROFILES} for phase in PHASES}
    # Selection not performed; one frozen hypothesis. No claim of validated edge.
    def passed(z,p):return z["n"]>=30 and z["netUSD"]>0 and z["pf"] is not None and z["pf"]>=(1.2 if p=="raw" else 1.05) and z["maxDDPct"]<=8 and not z["hard"] and z["avgWinLoss"] is not None and z["avgWinLoss"]>=.5
    qualified=all(passed(out[phase][p],p) for phase in ("development","check1","check2") for p in v.PROFILES)
    target80=qualified and all(out[phase][p]["winPct"]>=80 for phase in ("check1","check2") for p in v.PROFILES)
    report=dict(status="UNVALIDATED_DEMO_EXPERIMENT",signalCounts=dict(counts),missing=missing,coverage=coverage,checks=out,positiveScreen=qualified,target80=target80)
    Path("r27-results.json").write_text(json.dumps(report,indent=2,allow_nan=False))
    print("R27_RESULT",json.dumps({k:x for k,x in report.items() if k!="coverage"},separators=(",",":"),allow_nan=False))
if __name__=="__main__":main()
