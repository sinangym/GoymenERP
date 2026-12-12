"""Unit tests for tools/migration/reconcile_opening_totals.py and the opening template contract (P2-a). SENTETIK."""

from __future__ import annotations

import importlib.util
import json
from pathlib import Path
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location("reconcile_opening_totals", ROOT / "tools" / "migration" / "reconcile_opening_totals.py")
assert SPEC is not None and SPEC.loader is not None
tool = importlib.util.module_from_spec(SPEC)
sys.modules[SPEC.name] = tool
SPEC.loader.exec_module(tool)


def _csv(directory: Path, name: str, lines: list[str]) -> Path:
    path = directory / name
    path.write_text("\n".join(lines) + "\n", encoding="utf-8")
    return path


HEADER = "company,kind,key,measure,value"


class ContractTests(unittest.TestCase):
    def test_every_kind_carries_the_source_identity_and_names_its_key_columns_and_measures(self) -> None:
        contract = json.loads((ROOT / "contracts" / "migration" / "opening-templates-v1.json").read_text(encoding="utf-8"))
        self.assertEqual("goymenerp.opening-templates.v1", contract["format"])
        ids = [kind["id"] for kind in contract["kinds"]]
        self.assertEqual(len(ids), len(set(ids)))
        self.assertTrue({"receivables", "payables", "cheques-notes", "stock-opening-count"} <= set(ids))
        for kind in contract["kinds"]:
            names = [column["name"] for column in kind["columns"]]
            # DEC-MIG-001; a kind whose data comes from no source system names the user decision that exempts it.
            if "sourceIdentityExempt" in kind:
                self.assertIn("Sinan", kind["sourceIdentityExempt"], kind["id"])
                self.assertNotIn("sourceId", names, kind["id"])
            else:
                self.assertEqual(["sourceSystem", "sourceId"], names[:2], kind["id"])
            self.assertEqual(len(names), len(set(names)), kind["id"])
            self.assertTrue(set(kind["reconciliation"]["key"]) <= set(names), kind["id"])
            self.assertTrue(kind["reconciliation"]["measures"], kind["id"])
            self.assertTrue(kind["decisions"], kind["id"])


class CompareTests(unittest.TestCase):
    def test_equal_totals_pass_and_a_changed_missing_or_extra_row_is_a_difference(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            folder = Path(directory)
            source = _csv(folder, "source.csv", [HEADER, "SNT-A,stock-opening-count,L1|P1,kg,1250.500",
                                                 "SNT-A,stock-opening-count,L1|P1,labels,3", "SNT-A,receivables,C1|TRY,outstandingAmount,100.00"])
            same = _csv(folder, "same.csv", [HEADER, "SNT-A,receivables,C1|TRY,outstandingAmount,100", "SNT-A,stock-opening-count,L1|P1,labels,3",
                                             "SNT-A,stock-opening-count,L1|P1,kg,1250.5"])
            self.assertEqual(0, tool.main(["--source", str(source), "--erp", str(same), "--report", str(folder / "r.json")]))
            changed = _csv(folder, "changed.csv", [HEADER, "SNT-A,stock-opening-count,L1|P1,kg,1250.499", "SNT-A,stock-opening-count,L1|P1,labels,3",
                                                   "SNT-A,payables,S1|TRY,outstandingAmount,5"])
            self.assertEqual(1, tool.main(["--source", str(source), "--erp", str(changed), "--report", str(folder / "r.json")]))
            report = json.loads((folder / "r.json").read_text(encoding="utf-8"))
            by_kind = {(item["kind"], item["measure"]): item for item in report["differences"]}
            self.assertEqual("-0.001", by_kind[("stock-opening-count", "kg")]["difference"])
            self.assertIsNone(by_kind[("receivables", "outstandingAmount")]["erp"])
            self.assertIsNone(by_kind[("payables", "outstandingAmount")]["source"])
            self.assertEqual(3, len(report["differences"]))

    def test_a_named_tolerance_loosens_only_its_measure(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            folder = Path(directory)
            source = _csv(folder, "s.csv", [HEADER, "SNT-A,stock-opening-count,L1|P1,kg,10.000", "SNT-A,stock-opening-count,L1|P1,labels,2"])
            erp = _csv(folder, "e.csv", [HEADER, "SNT-A,stock-opening-count,L1|P1,kg,10.002", "SNT-A,stock-opening-count,L1|P1,labels,3"])
            tolerance = _csv(folder, "t.csv", ["kind,measure,absolute", "stock-opening-count,kg,0.005"])
            self.assertEqual(1, tool.main(["--source", str(source), "--erp", str(erp), "--tolerances", str(tolerance),
                                           "--report", str(folder / "r.json")]))
            report = json.loads((folder / "r.json").read_text(encoding="utf-8"))
            self.assertEqual([("stock-opening-count", "labels")], [(d["kind"], d["measure"]) for d in report["differences"]])

    def test_inexact_unknown_or_duplicate_input_is_refused(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            folder = Path(directory)
            good = _csv(folder, "good.csv", [HEADER, "SNT-A,credits,K1|TRY,principalOutstanding,1.5"])
            for name, lines in {
                "comma.csv": [HEADER, "SNT-A,credits,K1|TRY,principalOutstanding,\"1,5\""],
                "exponent.csv": [HEADER, "SNT-A,credits,K1|TRY,principalOutstanding,1e3"],
                "kind.csv": [HEADER, "SNT-A,orders,K1,count,1"],
                "measure.csv": [HEADER, "SNT-A,credits,K1|TRY,amount,1"],
                "duplicate.csv": [HEADER, "SNT-A,credits,K1|TRY,principalOutstanding,1", "SNT-A,credits,K1|TRY,principalOutstanding,1"],
                "header.csv": ["company,kind,key,value", "SNT-A,credits,K1|TRY,1"],
            }.items():
                bad = _csv(folder, name, lines)
                self.assertEqual(2, tool.main(["--source", str(good), "--erp", str(bad), "--report", str(folder / "r.json")]), name)

    def test_unmatched_dishonoured_instrument_lines_are_listed_without_changing_the_result(self) -> None:
        # P2-e3 (SINAN-CEVAP 7655514554 item 3): a KarsiliksizEvrak line without a matching opening instrument is listed.
        with tempfile.TemporaryDirectory() as directory:
            folder = Path(directory)
            totals = _csv(folder, "t.csv", [HEADER, "SNT-A,receivables,C1|KarsiliksizEvrak|TRY,outstandingAmount,750"])
            exceptions = _csv(folder, "x.csv", ["company,kind,key,code,detail",
                                                "SNT-A,receivables,C1|SNT-CEK-78,opening_instrument_mismatch,tutar farkli",
                                                "SNT-A,receivables,C1|SNT-CEK-77,opening_instrument_not_found,"])
            self.assertEqual(0, tool.main(["--source", str(totals), "--erp", str(totals), "--exceptions", str(exceptions),
                                           "--report", str(folder / "r.json")]))
            report = json.loads((folder / "r.json").read_text(encoding="utf-8"))
            self.assertEqual([("C1|SNT-CEK-77", "opening_instrument_not_found"), ("C1|SNT-CEK-78", "opening_instrument_mismatch")],
                             [(item["key"], item["code"]) for item in report["exceptions"]])
            self.assertEqual([], report["differences"])
            for name, lines in {
                "payables.csv": ["company,kind,key,code,detail", "SNT-A,payables,S1|X,opening_instrument_not_found,"],
                "code.csv": ["company,kind,key,code,detail", "SNT-A,receivables,C1|X,unknown_code,"],
                "twice.csv": ["company,kind,key,code,detail", "SNT-A,receivables,C1|X,opening_instrument_not_found,",
                              "SNT-A,receivables,C1|X,opening_instrument_not_found,"],
            }.items():
                bad = _csv(folder, name, lines)
                self.assertEqual(2, tool.main(["--source", str(totals), "--erp", str(totals), "--exceptions", str(bad),
                                               "--report", str(folder / "r.json")]), name)

    def test_the_receivables_exception_codes_are_the_finance_line_warnings(self) -> None:
        codes = tool.load_exception_codes()
        self.assertEqual({"opening_instrument_not_found", "opening_instrument_mismatch"}, codes["receivables"])
        self.assertEqual(set(), codes["payables"])


if __name__ == "__main__":
    unittest.main()
