import importlib.util
from pathlib import Path
import unittest


SPEC = importlib.util.spec_from_file_location(
    "capture_log", Path(__file__).with_name("analyze-capture-log.py")
)
capture_log = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(capture_log)


class CaptureLogTest(unittest.TestCase):
    def test_sources_cold_start_pairing_and_local_measurements(self):
        report = capture_log.analyze(
            """100 pid=1 process.start
100 pid=1 build.version=0.2.3
101 pid=1 capture.request capture_id=1 elapsed_ms=1 step_ms=1
110 pid=1 capture.overlay.shown capture_id=1 elapsed_ms=10 step_ms=9
120 pid=1 external_capture.requested
121 pid=1 capture.request capture_id=2 elapsed_ms=0 step_ms=0
122 pid=1 capture.snapshot.begin capture_id=2 elapsed_ms=1 step_ms=1
123 pid=1 capture.wgc.start capture_id=2 elapsed_ms=2 step_ms=1
125 pid=1 capture.wgc.item.ready capture_id=2 elapsed_ms=4 step_ms=2
126 pid=1 capture.wgc.start capture_id=2 elapsed_ms=5 step_ms=1
129 pid=1 capture.wgc.item.ready capture_id=2 elapsed_ms=8 step_ms=3
130 pid=1 capture.snapshot.end capture_id=2 elapsed_ms=9 step_ms=1
131 pid=1 capture.wgc.item.timings create_us=3000 capture_id=2 elapsed_ms=10 step_ms=1
140 pid=1 capture.overlay.shown capture_id=2 elapsed_ms=19 step_ms=9
141 pid=2 process.start
141 pid=2 build.version=0.2.3
142 pid=2 capture.request capture_id=1 elapsed_ms=0 step_ms=0
143 pid=2 capture.entry source=button preflight_ms=7 capture_id=1 elapsed_ms=1 step_ms=1
150 pid=2 capture.overlay.shown capture_id=1 elapsed_ms=8 step_ms=7
""".splitlines()
        )
        first, warm, other = report["captures"]
        self.assertTrue(first["first_observed"])
        self.assertEqual(first["backend_start_to_shown_ms"], 10)
        self.assertEqual(warm["source"], "unknown")
        self.assertEqual(warm["item_prepare_ms"], 5)
        self.assertEqual(warm["snapshot_ms"], 8)
        self.assertEqual(
            warm["local_timings"]["capture.wgc.item.timings"], {"create_us": 3000}
        )
        self.assertTrue(other["first_observed"])
        self.assertEqual(other["source"], "button")
        self.assertEqual(report["warm_summaries"][0]["count"], 1)

    def test_reused_pid_keeps_process_runs_separate(self):
        lines = []
        for start in (100, 200):
            lines.extend((
                f"{start} pid=1 process.start",
                f"{start} pid=1 build.version=0.2.3",
            ))
            for capture_id in (1, 2):
                lines.append(
                    f"{start + capture_id} pid=1 capture.overlay.shown "
                    f"capture_id={capture_id} elapsed_ms={capture_id * 10}"
                )
        report = capture_log.analyze(lines)
        self.assertEqual(len(report["captures"]), 4)
        self.assertEqual(
            [row["process_start_ms"] for row in report["warm_summaries"]], [100, 200]
        )
        self.assertEqual([row["count"] for row in report["warm_summaries"]], [1, 1])

    def test_missing_spans_and_recovery_are_not_successful_warm_samples(self):
        report = capture_log.analyze(
            """1 pid=1 capture.request capture_id=4 elapsed_ms=0
2 pid=1 capture.wgc.start capture_id=4 elapsed_ms=1
3 pid=1 capture.overlay.shown capture_id=4 elapsed_ms=2
4 pid=1 capture.request capture_id=5 elapsed_ms=0
5 pid=1 capture.wgc.device.invalidated capture_id=5 elapsed_ms=1
6 pid=1 capture.overlay.shown capture_id=5 elapsed_ms=2
7 pid=1 capture.request capture_id=6 elapsed_ms=0
8 pid=1 capture.failed capture_id=6 elapsed_ms=1
9 pid=1 capture.request capture_id=7 elapsed_ms=0
10 pid=1 capture.wgc.device.create.begin capture_id=7 elapsed_ms=1
11 pid=1 capture.wgc.device.create.end capture_id=7 elapsed_ms=2
12 pid=1 capture.overlay.shown capture_id=7 elapsed_ms=3
""".splitlines()
        )
        self.assertIsNone(report["captures"][0]["item_prepare_ms"])
        self.assertIsNone(report["captures"][0]["process_start_ms"])
        self.assertTrue(report["captures"][3]["recovery"])
        self.assertEqual(report["warm_summaries"], [])


if __name__ == "__main__":
    unittest.main()
