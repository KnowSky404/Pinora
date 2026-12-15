"""Compare local sample-windows-process.ps1 traces without emitting paths or raw rows."""

import argparse
import csv
import math
import statistics

METRICS = ("cpu_percent_one_core", "working_set_bytes", "private_bytes",
           "handles", "gdi_objects", "user_objects")


def summarize(stream, window):
    if window < 1:
        raise ValueError("Window must be positive")
    reader = csv.DictReader(stream)
    if reader.fieldnames != ["elapsed_ms", *METRICS]:
        raise ValueError("Expected sample-windows-process.ps1 columns in order")
    series = {name: [] for name in METRICS}
    previous = 0
    for row in reader:
        if None in row or None in row.values():
            raise ValueError("Missing or extra columns")
        elapsed = float(row["elapsed_ms"].replace(",", "."))
        if not math.isfinite(elapsed) or elapsed <= previous:
            raise ValueError("Expected increasing elapsed_ms")
        previous = elapsed
        for name, values in series.items():
            value = float(row[name].replace(",", ".")) if name == METRICS[0] else int(row[name])
            if value < 0 or not math.isfinite(value):
                raise ValueError("Expected nonnegative, finite counters")
            values.append(value)
    count = len(series[METRICS[0]])
    if count < 2 * window:
        raise ValueError("Need separate starting and ending windows")
    stats = {}
    for name, values in series.items():
        start = statistics.median(values[:window])
        end = statistics.median(values[-window:])
        stats[name] = (start, max(values), end, end - start)
    return count, previous, stats


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("trace", help="CSV exported with PowerShell 7")
    parser.add_argument("--window", type=int, default=10, help="Samples in each idle window")
    args = parser.parse_args()
    try:
        with open(args.trace, encoding="utf-8-sig", newline="") as stream:
            count, elapsed, stats = summarize(stream, args.window)
    except (OSError, ValueError, OverflowError, csv.Error):
        parser.error("Check CSV format, counters and idle window length")
    print(f"{count} samples in {elapsed / 1000:.2f} s, {args.window} samples per idle window")
    print("| Metric | Start median | Peak | End median | Change |")
    print("| --- | ---: | ---: | ---: | ---: |")
    for name, values in stats.items():
        divisor = 1024 ** 2 if name.endswith("_bytes") else 1
        cells = " | ".join(f"{value / divisor:.2f}" for value in values)
        print(f"| {name.replace('_bytes', ' (MiB)')} | {cells} |")


if __name__ == "__main__":
    main()
