#!/usr/bin/env python3
"""Summarize the archived V1 evidence without rerunning or refitting a backtest."""
import collections
import datetime as dt
import hashlib
import gzip
import json
from pathlib import Path
import statistics
import sys

source = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parents[1] / "reports/research_results.json"
if not source.exists() and source.suffix != ".gz":
    source = source.with_suffix(source.suffix + ".gz")
raw = source.read_bytes()
if source.suffix == ".gz":
    raw = gzip.decompress(raw)
archive = json.loads(raw)
runs = [r for r in archive["results"] if r["profile"] == "base" and r["arm"] == "ADAPTIVE_ALL"]
trades = [dict(t, dataset=r["dataset"], phase=r["phase"]) for r in runs for t in r["trades"]]


def summary(rows):
    wins = [t["net"] for t in rows if t["net"] > 0]
    losses = [-t["net"] for t in rows if t["net"] < 0]
    mean_win = statistics.mean(wins) if wins else None
    mean_loss = statistics.mean(losses) if losses else None
    return {
        "closed": len(rows), "net": sum(t["net"] for t in rows),
        "winPercent": 100 * len(wins) / len(rows) if rows else None,
        "profitFactor": sum(wins) / sum(losses) if losses else None,
        "meanR": statistics.mean(t["r"] for t in rows) if rows else None,
        "averageWin": mean_win, "averageLossMagnitude": mean_loss,
        "breakEvenWinPercentAtRealizedPayoff": 100 * mean_loss / (mean_win + mean_loss) if mean_loss and mean_win else None,
        "medianHours": statistics.median(
            (dt.datetime.fromisoformat(t["exit"].replace("Z", "+00:00")) - dt.datetime.fromisoformat(t["entry"].replace("Z", "+00:00"))).total_seconds() / 3600
            for t in rows) if rows else None,
        "exitReasons": dict(collections.Counter(t["reason"] for t in rows)),
    }


output = {
    "source": str(source), "sha256": hashlib.sha256(raw).hexdigest(),
    "filter": {"profile": "base", "arm": "ADAPTIVE_ALL"},
    "independentlyInitializedRuns": len(runs),
    "interpretation": "Pooled diagnostic trades across distinct comparison accounts, not a continuous account return or independent sample.",
    "simulatedFills": sum(r["simulatedFills"] for r in runs),
    "openAtEnd": sum(r["openAtEnd"] for r in runs),
    "grossVsFeesAvailable": False,
    "tradeFields": sorted(set.intersection(*(set(t) for t in trades)) - {"dataset", "phase"}),
    "pooled": summary(trades),
    "by": {},
}
for field in ("strategy", "regime", "dataset", "symbol", "reason"):
    groups = collections.defaultdict(list)
    for trade in trades:
        groups[trade[field]].append(trade)
    output["by"][field] = {key: summary(value) for key, value in sorted(groups.items())}
funnel = collections.Counter()
for run in runs:
    funnel.update(run["funnel"])
output["funnel"] = dict(funnel)
output["walkForwardQualifiers"] = sum(bool(f["qualifiedStrategies"]) for f in archive["walkForward"])
print(json.dumps(output, indent=2, allow_nan=False))
