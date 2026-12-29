import io
import unittest
from beta_latency import LAYOUTS, MINIMUM, summarize


class LatencyTests(unittest.TestCase):
    header = "layout,stage,milliseconds\n"

    def test_each_layout_needs_its_own_samples(self):
        data = self.header + "".join(f"4k,OverlayReady,{i}\n" for i in range(30, 0, -1))
        rows = list(summarize(io.StringIO(data)))
        self.assertIn(("4k", "OverlayReady", 30, 15.5, 29, True), rows)
        self.assertIn(("mixed", "OverlayReady", 0, None, None, False), rows)

    def test_minimum_samples_and_small_groups(self):
        data = self.header + "".join(f"{layout},{stage},4\n" * count
                                     for layout in LAYOUTS for stage, count in MINIMUM.items())
        rows = list(summarize(io.StringIO(data)))
        self.assertTrue(all(row[-1] for row in rows))
        self.assertIn(("1080p", "ColdStart", 10, 4, None, True), rows)

    def test_reject_malformed_or_non_timing_data(self):
        for line in ("4k,OverlayReady,nan", "4k,OverlayReady,-1", "mixed,CopyCompleted,inf",
                     "unknown,OverlayReady,1", "4k,OperationFailed,4", "4k,ColdStart,1,extra"):
            with self.assertRaises(ValueError):
                list(summarize(io.StringIO(self.header + line)))
