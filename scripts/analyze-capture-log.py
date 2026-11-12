#!/usr/bin/env python3
"""Summarize startup.log; elapsed_ms is backend time, never compositor timing."""

import argparse
import json
import re
from collections import defaultdict
from pathlib import Path
from statistics import mean


LINE = re.compile(r"^(\d+) pid=(\d+) (\S+)(.*)$")
FIELD = re.compile(r"(\w+)=([^\s]+)")


def analyze(lines):
    processes = {}
    captures = {}
    for line in lines:
        match = LINE.match(line)
        if not match:
            continue
        timestamp, pid, stage, rest = match.groups()
        timestamp = int(timestamp)
        if stage == "process.start":
            processes[pid] = {"start": timestamp, "version": "unknown"}
        process = processes.setdefault(pid, {"start": None, "version": "unknown"})
        if stage.startswith("build.version="):
            process["version"] = stage.partition("=")[2]
        fields = dict(FIELD.findall(rest))
        if "capture_id" not in fields:
            continue
        key = (pid, process["start"], process["version"], fields["capture_id"])
        capture = captures.setdefault(
            key,
            {
                "pid": int(pid),
                "process_start_ms": process["start"],
                "version": process["version"],
                "capture_id": int(fields["capture_id"]),
                "source": "unknown",
                "events": defaultdict(list),
            },
        )
        capture["events"][stage].append(fields)
        if stage == "capture.entry":
            capture["source"] = fields.get("source", "unknown")
            if "preflight_ms" in fields:
                capture["preflight_ms"] = int(fields["preflight_ms"])

    seen = set()
    rows = []
    for capture in captures.values():
        events = capture.pop("events")
        process = (capture["pid"], capture["process_start_ms"], capture["version"])
        capture["first_observed"] = process not in seen
        seen.add(process)
        capture["recovery"] = any(
            stage in events
            for stage in (
                "capture.wgc.device.lost", "capture.wgc.device.invalidated",
                "capture.wgc.device.create.begin", "capture.wgc.device.create.end",
            )
        )
        shown = events.get("capture.overlay.shown", [])
        capture["backend_start_to_shown_ms"] = (
            int(shown[-1]["elapsed_ms"]) if shown else None
        )
        for name, begin, end in (
            ("snapshot_ms", "capture.snapshot.begin", "capture.snapshot.end"),
            ("item_prepare_ms", "capture.wgc.start", "capture.wgc.item.ready"),
            ("overlay_ms", "capture.background.end", "capture.overlay.shown"),
            (
                "focus_to_bounds_ms",
                "capture.overlay.focus.requested",
                "capture.overlay.bounds.confirmed",
            ),
        ):
            starts, ends = events.get(begin, []), events.get(end, [])
            spans = [
                int(b["elapsed_ms"]) - int(a["elapsed_ms"])
                for a, b in zip(starts, ends)
            ]
            capture[name] = (
                sum(spans)
                if starts and len(starts) == len(ends) and min(spans) >= 0
                else None
            )
        # Local call_us totals distinguish native API cost from legacy stage intervals.
        capture["local_timings"] = {}
        for stage, entries in events.items():
            totals = defaultdict(int)
            for event in entries:
                for field, value in event.items():
                    if field.endswith(("_us", "_ms")) and field not in (
                        "elapsed_ms", "step_ms"
                    ):
                        totals[field] += int(value)
            if totals:
                capture["local_timings"][stage] = dict(totals)
        rows.append(capture)

    groups = defaultdict(list)
    for row in rows:
        if not row["first_observed"] and not row["recovery"]:
            if row["backend_start_to_shown_ms"] is not None:
                groups[(row["pid"], row["process_start_ms"], row["version"], row["source"])].append(row)
    summaries = []
    for (pid, process_start_ms, version, source), group in groups.items():
        summary = {
            "pid": pid, "process_start_ms": process_start_ms,
            "version": version, "source": source, "count": len(group)
        }
        for field in (
            "preflight_ms",
            "backend_start_to_shown_ms",
            "snapshot_ms",
            "item_prepare_ms",
            "overlay_ms",
            "focus_to_bounds_ms",
        ):
            values = [row[field] for row in group if row.get(field) is not None]
            if values:
                summary[field] = {"count": len(values), "mean": round(mean(values), 3)}
        summaries.append(summary)
    return {"captures": rows, "warm_summaries": summaries}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("log", type=Path, help="one chronological startup log")
    args = parser.parse_args()
    with args.log.open(encoding="utf-8-sig") as log:
        report = analyze(log)
    report["notes"] = [
        "Sources come only from capture.entry; missing source remains unknown.",
        "Warm summaries exclude each process/version's first observed capture and device initialization/recovery.",
        "A missing process_start_ms means the first observed capture may not be the cold start.",
        "All stage spans use elapsed_ms, so legacy wall timestamps may differ by rounding.",
        "Preflight excludes confirmation, but does not include capture IPC transit or actual presentation.",
        "The external native entry and confirmation wait are not included in preflight_ms.",
        "User selection time after overlay.shown is excluded; incomplete spans stay null.",
    ]
    print(json.dumps(report, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
