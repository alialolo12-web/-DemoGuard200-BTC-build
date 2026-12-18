#!/usr/bin/env python3
"""Optional exact chart of all adaptive historical segments (requires matplotlib)."""
from pathlib import Path
import json
import gzip
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import numpy as np

root = Path(__file__).resolve().parents[1] / "reports"
path = root / "research_results.json"
if path.exists():
    data = json.loads(path.read_text())
else:
    with gzip.open(str(path) + ".gz", "rt") as f:
        data = json.load(f)
rows = [r for r in data["results"] if r["arm"] == "ADAPTIVE_ALL"]
fig, axes = plt.subplots(3, 1, figsize=(12, 11.5), gridspec_kw={"height_ratios": [1.2, 1, 1]}, layout="constrained")
for ax, datasets, title in [
    (axes[0], ("historical", "recent"), "FX: separate M15 bid/ask, H1 confirmation"),
    (axes[1], ("crypto",), "Crypto auxiliary: H1 Binance trade candles, modeled spread/costs"),
    (axes[2], ("crossasset",), "Crossasset: real H1 bid/ask, seven CFDs, declared contract proxies"),
]:
    subset = [r for r in rows if r["dataset"] in datasets]
    phases = list(dict.fromkeys(r["phase"] for r in subset))
    positions = np.arange(len(phases))
    for delta, profile, color in [(-.18, "base", "#27688f"), (.18, "stress", "#e18435")]:
        values = [next(r for r in subset if r["phase"] == phase and r["profile"] == profile) for phase in phases]
        bars = ax.bar(positions + delta, [r["equityPnl"] for r in values], width=.34, color=color, label=profile.capitalize())
        for bar, r in zip(bars, values):
            positive = bar.get_height() > 0
            ax.text(bar.get_x() + bar.get_width() / 2, bar.get_height() + (.8 if positive else -.8),
                    f"{r['closedTrades']} closes", ha="center", va="bottom" if positive else "top",
                    fontsize=7.4, rotation=90 if len(phases) > 5 and not positive else 0)
    ax.axhline(0, color="#25313e", linewidth=1)
    ax.set_xticks(positions, phases, fontsize=8.4)
    ax.set_ylabel("Net equity P&L ($)")
    ax.set_title(title, loc="left", fontweight="bold", fontsize=11)
    ax.set_ylim(-55, 5)
    ax.grid(axis="y", alpha=.2)
    ax.set_axisbelow(True)
    ax.legend(loc="lower left", ncol=2, frameon=False)
    for spine in ("top", "right"):
        ax.spines[spine].set_visible(False)
fig.suptitle("Shared-source historical model: no walk-forward strategy qualified\nEach period begins a separate hypothetical $200 account",
             fontweight="bold", fontsize=14)
fig.supxlabel("Model fills only • No actual broker orders • Stress costs may reduce activity • Not a forecast", fontsize=9)
fig.savefig(root / "research_performance.png", dpi=160, facecolor="white")
plt.close(fig)
