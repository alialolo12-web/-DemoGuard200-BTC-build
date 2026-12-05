#!/usr/bin/env python3
"""Ultimate demo-only risk stress research; no broker API or orders."""
import argparse,datetime as dt,importlib.util,json,math,statistics,sys
from collections import defaultdict,Counter
from pathlib import Path
from period_score import period_score, selftest as period_selftest
root=Path(__file__).resolve().parent.parent.parent/"audit"
sys.path.insert(0,str(root/"v8-strategy-lab"))
from lab import load,parse_time
spec=importlib.util.spec_from_file_location("v11_regime",root/"v11-regime-lab"/"lab.py")
v11=importlib.util.module_from_spec(spec);spec.loader.exec_module(v11)
PIP=.0001
STEP=dt.timedelta(minutes=5)
START=100.
LEVERAGE=200.
MAX_UNITS=20000
STEP_UNITS=1000
PAIRS=v11.PAIRS
RULES=("M5-control","Regime-switch")
# Chosen diagnostic stress limits; percentages scale with virtual capital.
PROFILES=("fixed001","adaptive","adaptive_split")
def floor(peak):
    return max(75.,.75*peak,100.+.5*(peak-100.) if peak>=105 else 75.)
def size(balance,equity,day_start,day_net,floating,reserved,used_margin,stop,spread,entry,slip,fee,profile):
    vals=(balance,equity,day_start,day_net,floating,reserved,used_margin,stop,spread,entry,slip,fee)
    if not all(math.isfinite(x) for x in vals) or min(balance,equity,day_start,stop,entry)<=0 or min(reserved,used_margin,spread,slip,fee)<0:
        return 0,0.,0.
    if spread>min(1.5,.2*stop)+1e-8:return 0,0.,0.
    capital=min(balance,equity)
    # Risk is estimated from full original SL plus spread, round-trip slippage and commission.
    per_unit=(stop+spread+2*slip+fee)*PIP
    # Positive floating gains are not treated as capital for adding positions.
    per_trade=(.05 if profile=="adaptive_split" else .10)*capital
    remaining=max(0.,min(per_trade,.15*capital-reserved,.15*day_start+day_net+min(0.,floating)-reserved))
    margin_room=max(0.,.60*capital-used_margin)
    units=math.floor(max(0.,min(MAX_UNITS,remaining/per_unit,margin_room*LEVERAGE/entry))/STEP_UNITS+1e-9)*STEP_UNITS
    if profile=="fixed001":units=min(units,1000)
    return units,units*per_unit,units*entry/LEVERAGE
def allocate(balance,equity,peak,day_start,day_net,floating,reserved,used_margin,stop,spread,entry,slip,fee,profile):
    units,risk,margin=size(balance,equity,day_start,day_net,floating,reserved,used_margin,stop,spread,entry,slip,fee,profile)
    if units<=0:return 0,0.,0.
    # Leave enough estimated headroom to the peak drawdown/profit floor.
    room=max(0,equity-floor(peak)-reserved)
    per=risk/units
    units=min(units,math.floor(room/per/STEP_UNITS+1e-9)*STEP_UNITS)
    return units,units*per,units*entry/LEVERAGE
def reject_reason(balance,equity,peak,day_start,day_net,floating,reserved,margin,stop,spread,entry,slip,fee,profile):
    if spread>min(1.5,.2*stop)+1e-8:return "spread"
    capital=min(balance,equity)
    need=(stop+spread+2*slip+fee)*PIP*1000
    checks={"per_trade":(.05 if profile=="adaptive_split" else .10)*capital,
            "portfolio_risk":.15*capital-reserved,"daily_headroom":.15*day_start+day_net+min(0.,floating)-reserved,
            "floor_headroom":equity-floor(peak)-reserved}
    blocked=[k for k,v in checks.items() if v+1e-8<need]
    if .60*capital-margin+1e-8<1000*entry/LEVERAGE:blocked.append("margin")
    return "+".join(blocked) if blocked else "other_size_rejection"
def price(q,d,side):
    b,a,_=q
    if side=="entry":return a[1] if d>0 else b[1]
    return b[1] if d>0 else a[1]
def simulate(data,rule,profile,cost,phase):
    slip,fee=v11.COSTS[cost]
    opens={};signals={};clock=set()
    for sym,(quotes,lo,hi,prepared) in data.items():
        qm={quotes[i][0][0]:quotes[i] for i in range(lo,hi)}
        opens[sym]=qm;clock.update(qm)
        sm={}
        for i,d,st,rr,life,trail in prepared[rule]:
            j=i+1
            if lo<=i<hi-1 and quotes[j][0][0]-quotes[i][0][0]==STEP:
                sm[quotes[j][0][0]]=(d,st,rr,life)
        signals[sym]=sm
    balance=peak=100.;equity_peak=100.;max_dd=0.;worst_bound=0.;day=None;day_start=100.;day_net=0.;paused=False;hard=False
    trades=[];positions={};marks={};entries=0;max_daily=0;max_open=0;max_units=0;max_risk=0.;max_margin=0.;rejected=Counter();lot_counts=Counter();daily_stops=0;stop_at=None;days=Counter()
    def pnl(p,px):return (p["d"]*(px-p["entry"])/PIP-slip-fee)*PIP*p["units"]
    def state():
        floating=sum(pnl(p,marks[s]) for s,p in positions.items())
        reserve=sum(max(p["reserve"],max(0.,pnl(p,marks[s])-pnl(p,p["sl"]))) for s,p in positions.items())
        margin=sum(p["margin"] for p in positions.values())
        return balance+floating,floating,reserve,margin
    def track():
        nonlocal equity_peak,max_dd
        eq,*_=state()
        equity_peak=max(equity_peak,eq)
        if equity_peak>0:max_dd=max(max_dd,1-eq/equity_peak)
        return eq
    def close(sym,t,px,reason):
        nonlocal balance,peak,day_net,hard,paused,stop_at,daily_stops
        p=positions.pop(sym);pl=pnl(p,px)
        balance+=pl;day_net+=pl;peak=max(peak,balance)
        trades.append((p["t"],t,pl,p["units"],sym,reason))
        if balance<=floor(peak)+1e-8:
            hard=True
            if stop_at is None:stop_at=t
        if day_net<=-.15*day_start+1e-8 and not paused:
            paused=True;daily_stops+=1
    for t in sorted(clock):
        if hard and not positions:break
        if day!=t.date():
            day=t.date();day_start=balance;day_net=0.;entries=0;paused=False
        current={s:opens[s][t] for s in PAIRS if t in opens[s]}
        # Process only opening quotes before new entries; intrabar extremes cannot fund another entry.
        closed_here=set()
        for s,p in list(positions.items()):
            if s not in current:continue
            q=current[s];px=price(q,p["d"],"exit");marks[s]=px
            cutoff=t.date()!=p["t"].date() or t.hour>=20 or (p["life"] and t-p["t"]>=p["life"]*STEP)
            gap_stop=p["d"]*(px-p["sl"])<=0
            gap_target=p["d"]*(px-p["tp"])>=0
            if gap_stop or cutoff or hard or paused:
                close(s,t,px,"gap-stop" if gap_stop else "risk-or-time");closed_here.add(s)
            elif gap_target:
                close(s,t,p["tp"],"gap-target-capped");closed_here.add(s)
        eq,floating,reserved,margin=state();track()
        if eq<=floor(peak)+1e-8:
            hard=True
            if stop_at is None:stop_at=t
        if day_net+min(0.,floating)<=-.15*day_start+1e-8 and not paused:paused=True;daily_stops+=1
        if hard or paused:
            for s,p in list(positions.items()):
                if s in current:close(s,t,price(current[s],p["d"],"exit"),"portfolio-risk");closed_here.add(s)
        candidates=[]
        if not hard and not paused and 7<=t.hour<19 and t.weekday()<5:
            for s,q in current.items():
                if t not in signals[s] or s in positions or s in closed_here:continue
                d,stop,rr,life=signals[s][t];spread=(q[1][1]-q[0][1])/PIP
                candidates.append((spread/stop,s,d,stop,rr,life,spread,q))
        # Fixed ex-ante tie-break; no future exit or P/L used to rank.
        for _,s,d,stop,rr,life,spread,q in sorted(candidates,key=lambda x:(x[0],x[1])):
            if entries>=20:rejected["daily20"]+=1;continue
            if len(positions)>=3:rejected["open3"]+=1;continue
            if any(x not in current for x in positions):rejected["missing_open_quote"]+=1;continue
            eq,floating,reserved,margin=state()
            e=price(q,d,"entry")+d*slip*PIP
            units,risk,mg=allocate(balance,eq,peak,day_start,day_net,floating,reserved,margin,stop,spread,e,slip,fee,profile)
            if units<1000:
                rejected[reject_reason(balance,eq,peak,day_start,day_net,floating,reserved,margin,stop,spread,e,slip,fee,profile)]+=1
                continue
            positions[s]={"d":d,"entry":e,"sl":e-d*stop*PIP,"tp":e+d*rr*stop*PIP,"units":units,"reserve":risk,"margin":mg,"t":t,"life":life}
            marks[s]=price(q,d,"exit");entries+=1;days[t.date()]+=1;lot_counts[f"{units/100000:.2f}"]+=1
            max_daily=max(max_daily,entries);max_open=max(max_open,len(positions));max_units=max(max_units,units)
            max_risk=max(max_risk,sum(p["reserve"] for p in positions.values()));max_margin=max(max_margin,sum(p["margin"] for p in positions.values()))
        # Conservative simultaneous adverse excursion (not a claimed observed synchronized tick DD).
        worst=balance
        for s,p in positions.items():
            if s not in current:worst+=pnl(p,marks[s]);continue
            x=current[s][0 if p["d"]>0 else 1]
            adverse=min(x[1],max(x[3],p["sl"])) if p["d"]>0 else max(x[1],min(x[2],p["sl"]))
            worst+=pnl(p,adverse)
        worst_bound=max(worst_bound,1-worst/max(equity_peak,1e-9))
        # Process intrabar protection, stop-first ambiguity, at most one closure per symbol.
        exits=[]
        for s,p in list(positions.items()):
            if s not in current:continue
            x=current[s][0 if p["d"]>0 else 1];px,reason=v11.exit_level(x,p["d"],p["sl"],p["tp"])
            if px is not None:exits.append((s,px,reason))
            else:marks[s]=x[4]
        # Do not use order of simultaneous exits to raise the profit floor: apply bar-close batch.
        for s,px,reason in sorted(exits,key=lambda x:x[0]):
            p=positions.pop(s);pl=pnl(p,px);balance+=pl;day_net+=pl;trades.append((p["t"],t,pl,p["units"],s,reason))
        peak=max(peak,balance)
        eq,floating,reserved,margin=state();track()
        if balance<=floor(peak)+1e-8 or eq<=floor(peak)+1e-8:
            hard=True
            if stop_at is None:stop_at=t
        if day_net+min(0.,floating)<=-.15*day_start+1e-8 and not paused:paused=True;daily_stops+=1
        # Bar-close risk breach latches until next available opening quote; not fictional intrabar liquidation.
    # Terminal liquidation with last observed mark, explicitly labeled.
    for s in list(positions):
        close(s,max(opens[s]),marks[s],"sample-end")
    profits=[z[2] for z in trades];wins=sum(x>0 for x in profits);g=sum(max(x,0) for x in profits);l=-sum(min(x,0) for x in profits)
    year=2023 if phase=="dev" else 2024
    periods=period_score(trades,dt.date(year,2,1),dt.date(year,7,1),START)
    assert abs(periods["totalNetUSD"]-sum(profits))<.011
    return dict(periods=periods,n=len(trades),winPct=round(100*wins/len(trades),2) if trades else 0,
        pf=round(g/l,4) if l else None,netUSD=round(sum(profits),2),end=round(balance,2),
        sampledEquityDD=round(max_dd*100,2),conservativeBarDD=round(max(max_dd,worst_bound)*100,2),maxDaily=max_daily,maxConcurrent=max_open,
        maxLot=round(max_units/100000,2),medianLot=round(statistics.median(z[3] for z in trades)/100000,3) if trades else None,tradingDays=len(days),lotCounts=dict(sorted(lot_counts.items())),maxInitialOpenRiskUSD=round(max_risk,2),maxEstimatedMarginUSD=round(max_margin,2),
        dailyPauses=daily_stops,hardStop=hard,stopUTC=stop_at.isoformat() if stop_at else None,rejected=dict(rejected))
def selftest():
    def sz(st,res=0,mg=0,b=100,eq=100,peak=100,prof="adaptive"):
        return allocate(b,eq,peak,100,0,eq-b,res,mg,st,.2,1.1,.25,.6,prof)
    u,r,m=sz(10);assert u==8000 and r<=10 and m<=60
    u,r,m=sz(5);assert u==10000 and r<=10 and m<=60
    assert sz(20)[0]==4000
    assert sz(10,res=10)[0]==4000
    assert sz(10,res=15)[0]==0
    assert sz(10,mg=59)[0]==0
    assert sz(10,b=76,eq=76,peak=100)[0]==0
    assert sz(10,prof="fixed001")[0]==1000
    assert sz(10,prof="adaptive_split")[0]==4000
    assert sz(5,prof="adaptive_split")[0]==7000
    assert sz(10,res=12,prof="adaptive_split")[0]==2000
    assert reject_reason(105,105,109.5,105,0,0,0,0,10,.2,1.1,.25,.6,"adaptive_split")=="floor_headroom"
    assert size(100,100,100,0,0,0,0,10,2,1.1,.25,.6,"adaptive")[0]==0
    assert floor(110)==105
    print("SELFTEST PASS: dynamic size, aggregate risk, margin, lot rounding, spread, drawdown floor, fixed control")
def main():
    p=argparse.ArgumentParser();p.add_argument("--data",required=True);a=p.parse_args();selftest();period_selftest();allres={}
    for phase in ("dev","check"):
        data={}
        for sym in PAIRS:
            prefix=("train" if phase=="dev" else "cal") if sym=="eurusd" else f"{phase}-{sym}"
            q=v11.pair(load(Path(a.data)/f"{prefix}-bid.csv"),load(Path(a.data)/f"{prefix}-ask.csv"))
            lo,hi=v11.bounds(q,phase);data[sym]=(q,lo,hi,v11.prepare(q))
            print("PERIOD",phase,sym,hi-lo)
        allres[phase]={}
        for rule in RULES:
            allres[phase][rule]={}
            for cost in ("base","stress"):
                allres[phase][rule][cost]={}
                for profile in PROFILES:
                    r=simulate(data,rule,profile,cost,phase);allres[phase][rule][cost][profile]=r
                    print("RESULT",phase,rule,cost,profile,json.dumps({k:v for k,v in r.items() if k!="periods"},separators=(",",":")))
                    p=r["periods"]
                    print("PERIOD_SCORE",phase,rule,cost,profile,json.dumps({k:v for k,v in p.items() if k not in ("days","weeks")},separators=(",",":")))
    for rule in RULES:
        for profile in PROFILES:
            runs=[allres[phase][rule][cost][profile] for phase in ("dev","check") for cost in ("base","stress")]
            passed=all(r["periods"]["weeklyTargetMet"] and r["n"]>=100 and r["end"]>100 and r["conservativeBarDD"]<=30 for r in runs)
            print("WEEKLY_RESEARCH_GATE",rule,profile,passed,"requires every phase/cost: >=80% profitable complete weeks, >=100 closed trades, net profit, <=30% modeled DD; not deployment approval")
    Path("portfolio-stress-results.json").write_text(json.dumps(allres,indent=2))
    print("DEMO STRESS ONLY: no new cBot, no profitability or deployment approval.")
if __name__=="__main__":main()
