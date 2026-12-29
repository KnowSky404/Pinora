"""Summarize sanitized Pinora-Native timings. No event payloads or file paths in output."""

import csv
import math
import statistics
import sys

LAYOUTS = ("1080p", "4k", "mixed")
MINIMUM = {"ColdStart": 10, "WarmStart": 10, "OverlayReady": 30,
           "CopyCompleted": 1, "SaveCompleted": 1, "PinCreated": 1}


def summarize(stream):
    reader = csv.reader(stream)
    if next(reader, None) != ["layout", "stage", "milliseconds"]:
        raise ValueError("Invalid header")
    samples = {(layout, stage): [] for layout in LAYOUTS for stage in MINIMUM}
    for layout, stage, value in reader:
        elapsed = float(value)
        if (layout, stage) not in samples or not math.isfinite(elapsed) or elapsed < 0:
            raise ValueError("Invalid sample")
        samples[layout, stage].append(elapsed)

    for (layout, stage), times in samples.items():
        times.sort()
        n = len(times)
        median = statistics.median(times) if times else None
        p95 = times[math.ceil(n * .95) - 1] if n >= 20 else None
        yield layout, stage, n, median, p95, n >= MINIMUM[stage]


def main():
    try:
        rows = list(summarize(sys.stdin))
    except (ValueError, csv.Error):
        print("Invalid timing CSV. Check columns, stages and durations.", file=sys.stderr)
        return 2
    writer = csv.writer(sys.stdout)
    writer.writerow(["layout", "stage", "count", "median_ms", "p95_ms", "sample_minimum_met"])
    writer.writerows(rows)
    return 0 if all(row[-1] for row in rows) else 1


if __name__ == "__main__":
    sys.exit(main())
