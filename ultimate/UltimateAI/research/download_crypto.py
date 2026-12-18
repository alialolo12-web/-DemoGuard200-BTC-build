#!/usr/bin/env python3
"""Download fixed Binance spot trade-candle proxies; never broker quotes/fills.

Data are public primary-venue archives. SHA256 is compared with the venue's
CHECKSUM file. Binance timestamps switch to microseconds in January 2025.
No exchange credentials or live trading endpoint is used.
"""
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import csv
import datetime as dt
import hashlib
import io
import json
import os
import ssl
import urllib.request
import zipfile

ROOT = Path(__file__).resolve().parent
DEST = ROOT / "data" / "crypto"
CONTEXT = ssl.create_default_context(cafile=os.environ.get("SSL_CERT_FILE"))
BASE = "https://data.binance.vision/data/spot/monthly/klines"


def read(url):
    with urllib.request.urlopen(url, timeout=40, context=CONTEXT) as response:
        return response.read()


def download(key):
    symbol, year, month = key
    name = f"{symbol}-1h-{year}-{month:02d}.zip"
    url = f"{BASE}/{symbol}/1h/{name}"
    archive = read(url)
    expected = read(url + ".CHECKSUM").decode().split()[0].lower()
    actual = hashlib.sha256(archive).hexdigest()
    if actual != expected:
        raise ValueError(f"source SHA256 mismatch: {name}")
    with zipfile.ZipFile(io.BytesIO(archive)) as z:
        text = z.read(name[:-4] + ".csv").decode()
    rows = []
    for row in csv.reader(io.StringIO(text)):
        ts = int(row[0])
        if ts > 10**14:
            ts //= 1000
        if ts % 3600000:
            raise ValueError(f"off-grid candle: {name}")
        rows.append((ts, *map(float, row[1:6])))
    return symbol, rows, {"url": url, "sha256": actual, "rows": len(rows)}


def main():
    DEST.mkdir(parents=True, exist_ok=True)
    keys = [(s, y, m) for s in ("BTCUSDT", "ETHUSDT")
            for y in (2024, 2025) for m in range(1, 13)]
    with ThreadPoolExecutor(max_workers=6) as pool:
        results = list(pool.map(download, keys))
    manifest = {"provider": "Binance public spot archives",
                "data_kind": "historical last-trade OHLCV, no bid/ask",
                "period": "2024-01-01 through 2025-12-31 UTC",
                "broker_metadata": False, "archives": []}
    for symbol in ("BTCUSDT", "ETHUSDT"):
        rows = sorted(r for s, rs, _ in results if s == symbol for r in rs)
        expected = int((dt.datetime(2026, 1, 1) - dt.datetime(2024, 1, 1)).total_seconds() / 3600)
        if len(rows) != expected or any(rows[i][0] - rows[i-1][0] != 3600000 for i in range(1, len(rows))):
            raise ValueError(f"incomplete/duplicate hourly history: {symbol}")
        path = DEST / f"{symbol.lower()}-trade.csv"
        with path.open("w", newline="") as f:
            writer = csv.writer(f)
            writer.writerow(("timestamp", "open", "high", "low", "close", "volume"))
            writer.writerows(rows)
        manifest.setdefault("files", []).append({"name": path.name, "rows": len(rows),
                                                  "sha256": hashlib.sha256(path.read_bytes()).hexdigest()})
        print(symbol, len(rows), "verified hourly last-trade candles")
    manifest["archives"] = [m for _, _, m in results]
    (ROOT / "crypto_source_manifest.json").write_text(json.dumps(manifest, indent=2) + "\n")


if __name__ == "__main__":
    main()
