"""Regressions for diagnostic duration reporting, independent of pass/fail gates."""
import contextlib
import io
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tools" / "ci"))
import trx_durations as durations  # noqa: E402


def result(seconds="00:00:10", start="2026-12-26T10:00:00Z", end="2026-12-26T10:00:10Z"):
    field = f' duration="{seconds}"' if seconds is not None else ""
    return (f'<UnitTestResult testId="a" testName="SECRET_CASE"{field}'
            f' startTime="{start}" endTime="{end}"/>')


def run_xml(*results):
    return '<TestRun><Results>' + "".join(results) + '</Results></TestRun>'


class DurationEvidenceTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)

    def write(self, name, body):
        (self.root / name).write_text(body, encoding="utf-8")

    def report(self, label="pilot"):
        out = io.StringIO()
        args = ["report", "--trx-directory", str(self.root), "--label", label]
        with patch.object(sys, "argv", args), contextlib.redirect_stdout(out):
            self.assertEqual(durations.main(), 0)
        text = out.getvalue()
        for forbidden in ["SECRET_CASE", "SECRET_PATH", "SECRET_TEXT", str(self.root)]:
            self.assertNotIn(forbidden, text)
        return text

    def test_overlapping_tests_have_distinct_work_and_observed_span(self):
        self.write("1.trx", run_xml(result()))
        self.write("2.trx", run_xml(result(start="2026-12-26T13:00:02.5000000+03:00",
                                           end="2026-12-26T13:00:12.5000000+03:00")))
        text = self.report()
        self.assertIn("tests=2 sum_seconds=20.0", text)
        self.assertIn("observed_span_seconds=12.5", text)
        self.assertIn("invalid_duration=0", text)
        self.assertNotIn("::warning::", text)

    def test_one_truncated_file_does_not_erase_or_count_partial_results(self):
        self.write("a.trx", run_xml(result()))
        self.write("SECRET_PATH.trx", "<TestRun><Results>" + result("00:03:00") + "SECRET_TEXT")
        self.write("z.trx", run_xml(result()))
        text = self.report()
        self.assertIn("tests=2 sum_seconds=20.0", text)
        self.assertIn("unreadable=1", text)
        self.assertIn("::warning::", text)
        self.assertIn("observed_span_seconds=unknown", text)

    def test_file_limit_is_preserved_and_reported(self):
        self.assertEqual(durations.MAX_TRX_FILES, 128)
        for i in range(129):
            self.write(f"file-{i:03}.trx", run_xml(result()))
        text = self.report()
        self.assertIn("tests=128 sum_seconds=1280.0", text)
        self.assertIn("over_limit=1", text)
        self.assertIn("::warning::", text)
        self.assertIn("observed_span_seconds=unknown", text)

    def test_oversize_is_counted_separately(self):
        self.write("a.trx", run_xml(result()))
        self.write("SECRET_PATH.trx", run_xml(result(), result()))
        with patch.object(durations, "MAX_TRX_BYTES", len(run_xml(result()).encode())):
            text = self.report()
        self.assertIn("tests=1 sum_seconds=10.0", text)
        self.assertIn("oversize=1", text)
        self.assertIn("::warning::", text)

    def test_missing_invalid_and_zero_are_distinct(self):
        self.write("a.trx", run_xml(result("00:00:00"), result("00:60:00"),
                                   result("00:00:99"), result(None), result("bad")))
        text = self.report()
        self.assertIn("tests=5 sum_seconds=0.0", text)
        self.assertIn("invalid_duration=4", text)
        self.assertIn("::warning::", text)

    def test_oversized_hours_and_unknown_xml_encoding_do_not_crash(self):
        self.write("a.trx", run_xml(result("9" * 5000 + ":00:00")))
        self.write("b.trx", '<?xml version="1.0" encoding="SECRET_TEXT"?><TestRun/>')
        text = self.report()
        self.assertIn("invalid_duration=1", text)
        self.assertIn("unreadable=1", text)

    def test_naive_reversed_or_missing_dates_make_span_unknown(self):
        for bad in (result(start="2026-12-26T10:00:00"), result(end="2026-12-25T10:00:00Z"),
                    result(start=""), result(end="2026-12-26T10:00:10+01:71")):
            with self.subTest(bad=bad):
                self.write("a.trx", run_xml(result(), bad))
                self.assertIn("observed_span_seconds=unknown", self.report())

    def test_invalid_clock_offsets_warn_but_boundary_is_accepted(self):
        for offset in ("-17:00", "+14:01", "-14:01", "+23:00"):
            with self.subTest(offset=offset):
                self.write("a.trx", run_xml(result(start="2026-12-26T10:00:00" + offset,
                                                   end="2026-12-26T10:00:10" + offset)))
                text = self.report()
                self.assertIn("invalid_window=1 observed_span_seconds=unknown", text)
                self.assertIn("::warning::", text)
        self.write("a.trx", run_xml(result(start="2026-12-26T10:00:00+14:00",
                                           end="2026-12-26T10:00:10+14:00")))
        self.assertIn("invalid_window=0 observed_span_seconds=10.0", self.report())

    def test_nested_data_rows_do_not_double_count_parent(self):
        parent = result("00:00:20")[:-2] + "><InnerResults>" + result() * 2 + "</InnerResults></UnitTestResult>"
        self.write("a.trx", run_xml(parent, result()))
        self.assertIn("tests=3 sum_seconds=30.0", self.report())

    def test_label_cannot_write_extra_lines(self):
        self.write("a.trx", run_xml(result()))
        self.assertIn("label=(unknown)", self.report("a\nSECRET_TEXT"))

    def test_no_results_do_not_look_like_a_complete_run(self):
        self.write("a.trx", run_xml())
        text = self.report()
        self.assertIn("::warning::", text)
        self.assertIn("observed_span_seconds=unknown", text)


if __name__ == "__main__":
    unittest.main()
