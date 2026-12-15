import io
import unittest

from process_report import METRICS, summarize


class ProcessReportTests(unittest.TestCase):
    header = "elapsed_ms," + ",".join(METRICS) + "\n"

    def test_windows_are_distinct_and_peak_includes_activity(self):
        rows = "".join(f'{i},"101,2",{v},2,3,4,5\n' for i, v in enumerate([2, 4, 100, 1, 3], 1))
        count, elapsed, stats = summarize(io.StringIO(self.header + rows), 2)
        self.assertEqual((count, elapsed), (5, 5))
        self.assertEqual(stats["working_set_bytes"], (3, 100, 2, -1))
        self.assertEqual(stats["cpu_percent_one_core"][1], 101.2)

    def test_invalid_samples_cannot_look_like_recovery(self):
        row = "1,0,1,2,3,4,5\n"
        for data in (row, row + row, row + "2,nan,1,2,3,4,5\n",
                     row + "2,0,1,2,3,4,-1\n", row + "2,0,1,2,3,4\n"):
            with self.subTest(data=data), self.assertRaises(ValueError):
                summarize(io.StringIO(self.header + data), 1)
