#!/usr/bin/env python3
"""Compare opening-data totals of the source systems with the ERP (DEC-MIG-002, W5-MIGRASYON/CUTOVER P2-a).

Both inputs are UTF-8 CSV files in the common totals shape of contracts/migration/opening-templates-v1.json:
`company,kind,key,measure,value`. The kind and measure must be named by the template contract; values are exact
decimal text. Every (company, kind, key, measure) present on either side is compared; a row present on one side
only is a difference. The default tolerance is zero; an optional tolerance file (`kind,measure,absolute`) loosens
named measures only, because the real tolerance is a human decision (Q-CUTOVER). The tool reads files only: it
never connects to a database or writes anything but its own report.

P2-e3 (SINAN-CEVAP 7655514554 item 3): an optional exceptions CSV (`company,kind,key,code,detail`) lists the ERP lines that
loaded with a reconciliation warning — e.g. a receivables `KarsiliksizEvrak` line without a matching opening bounced /
protested instrument (`opening_instrument_not_found`) or with a different amount or currency
(`opening_instrument_mismatch`). The codes a kind may list are its contract's `reconciliationExceptions`. They are listed in
the report under `exceptions` and never change the exit code (the lines are loaded; the totals decide).

Exit codes: 0 no difference beyond tolerance, 1 differences, 2 invalid input.
"""

from __future__ import annotations

import argparse
import csv
from decimal import Decimal, InvalidOperation
import json
from pathlib import Path
import re
import sys
from typing import Iterable, Sequence

CONTRACT = Path(__file__).resolve().parents[2] / "contracts" / "migration" / "opening-templates-v1.json"
TOTALS_COLUMNS = ["company", "kind", "key", "measure", "value"]
TOLERANCE_COLUMNS = ["kind", "measure", "absolute"]
EXCEPTION_COLUMNS = ["company", "kind", "key", "code", "detail"]
DECIMAL_PATTERN = re.compile(r"^-?(0|[1-9][0-9]{0,27})(\.[0-9]{1,18})?$")
MAXIMUM_ROWS = 2_000_000

Key = tuple[str, str, str, str]


class ReconciliationError(ValueError):
    """Raised for an input that cannot be compared exactly."""


def load_contract(path: Path = CONTRACT) -> dict[str, set[str]]:
    contract = json.loads(path.read_text(encoding="utf-8"))
    if contract.get("format") != "goymenerp.opening-templates.v1":
        raise ReconciliationError("The template contract is not v1.")
    return {kind["id"]: set(kind["reconciliation"]["measures"]) for kind in contract["kinds"]}


def load_exception_codes(path: Path = CONTRACT) -> dict[str, set[str]]:
    """The line warning codes each kind's reconciliation report lists (`reconciliationExceptions`, empty when absent)."""
    contract = json.loads(path.read_text(encoding="utf-8"))
    return {kind["id"]: set(kind.get("reconciliationExceptions", [])) for kind in contract["kinds"]}


def load_exceptions(path: Path | None, codes: dict[str, set[str]]) -> list[dict[str, str]]:
    if path is None:
        return []
    exceptions: list[dict[str, str]] = []
    seen: set[tuple[str, str, str, str]] = set()
    for number, row in _rows(path, EXCEPTION_COLUMNS):
        where = f"{path.name}:{number}"
        company, kind, key, code = (row["company"].strip(), row["kind"].strip(), row["key"].strip(), row["code"].strip())
        if not company or not key:
            raise ReconciliationError(f"{where}: company and key are required.")
        if kind not in codes or code not in codes[kind]:
            raise ReconciliationError(f"{where}: '{code}' is not a reconciliation exception of '{kind}'.")
        if (company, kind, key, code) in seen:
            raise ReconciliationError(f"{where}: duplicate exception.")
        seen.add((company, kind, key, code))
        exceptions.append({"company": company, "kind": kind, "key": key, "code": code, "detail": row["detail"].strip()})
    return sorted(exceptions, key=lambda item: (item["company"], item["kind"], item["key"], item["code"]))


def _decimal(text: str, where: str) -> Decimal:
    if not DECIMAL_PATTERN.fullmatch(text):
        raise ReconciliationError(f"{where}: '{text}' is not an exact decimal (dot separator, no exponent or grouping).")
    try:
        return Decimal(text)
    except InvalidOperation as error:  # pragma: no cover - the pattern already excludes these
        raise ReconciliationError(f"{where}: '{text}' is not a decimal.") from error


def _rows(path: Path, columns: Sequence[str]) -> Iterable[tuple[int, dict[str, str]]]:
    with path.open(encoding="utf-8-sig", newline="") as handle:
        reader = csv.DictReader(handle)
        if reader.fieldnames != list(columns):
            raise ReconciliationError(f"{path.name}: the header must be exactly {','.join(columns)}.")
        for number, row in enumerate(reader, start=2):
            if number - 1 > MAXIMUM_ROWS:
                raise ReconciliationError(f"{path.name}: more than {MAXIMUM_ROWS} rows.")
            if None in row or any(value is None for value in row.values()):
                raise ReconciliationError(f"{path.name}:{number}: wrong number of cells.")
            yield number, {name: row[name] for name in columns}


def load_totals(path: Path, contract: dict[str, set[str]]) -> dict[Key, Decimal]:
    totals: dict[Key, Decimal] = {}
    for number, row in _rows(path, TOTALS_COLUMNS):
        where = f"{path.name}:{number}"
        company, kind, key, measure = (row["company"].strip(), row["kind"].strip(), row["key"].strip(), row["measure"].strip())
        if not company or not key:
            raise ReconciliationError(f"{where}: company and key are required.")
        if kind not in contract:
            raise ReconciliationError(f"{where}: unknown kind '{kind}'.")
        if measure not in contract[kind]:
            raise ReconciliationError(f"{where}: '{measure}' is not a reconciliation measure of '{kind}'.")
        identity = (company, kind, key, measure)
        if identity in totals:
            raise ReconciliationError(f"{where}: duplicate row for {identity}.")
        totals[identity] = _decimal(row["value"].strip(), where)
    return totals


def load_tolerances(path: Path | None, contract: dict[str, set[str]]) -> dict[tuple[str, str], Decimal]:
    if path is None:
        return {}
    tolerances: dict[tuple[str, str], Decimal] = {}
    for number, row in _rows(path, TOLERANCE_COLUMNS):
        where = f"{path.name}:{number}"
        kind, measure = row["kind"].strip(), row["measure"].strip()
        if kind not in contract or measure not in contract[kind]:
            raise ReconciliationError(f"{where}: unknown kind or measure.")
        value = _decimal(row["absolute"].strip(), where)
        if value < 0 or (kind, measure) in tolerances:
            raise ReconciliationError(f"{where}: a tolerance is non-negative and named once.")
        tolerances[(kind, measure)] = value
    return tolerances


def compare(source: dict[Key, Decimal], erp: dict[Key, Decimal],
            tolerances: dict[tuple[str, str], Decimal], exceptions: list[dict[str, str]] | None = None) -> dict:
    differences = []
    for identity in sorted(set(source) | set(erp)):
        company, kind, key, measure = identity
        left, right = source.get(identity), erp.get(identity)
        allowed = tolerances.get((kind, measure), Decimal(0))
        if left is None or right is None or abs(left - right) > allowed:
            differences.append({
                "company": company, "kind": kind, "key": key, "measure": measure,
                "source": None if left is None else str(left), "erp": None if right is None else str(right),
                "difference": None if left is None or right is None else str(right - left),
                "tolerance": str(allowed),
            })
    return {
        "format": "goymenerp.opening-reconciliation-report.v1",
        "compared": len(set(source) | set(erp)),
        "sourceRows": len(source), "erpRows": len(erp),
        "differences": differences,
        "tolerances": {f"{kind}:{measure}": str(value) for (kind, measure), value in sorted(tolerances.items())},
        "exceptions": list(exceptions or []),
    }


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--source", type=Path, required=True, help="Source-system totals CSV.")
    parser.add_argument("--erp", type=Path, required=True, help="ERP totals CSV.")
    parser.add_argument("--tolerances", type=Path, help="Optional kind,measure,absolute CSV (default: exact).")
    parser.add_argument("--exceptions", type=Path,
                        help="Optional company,kind,key,code,detail CSV of ERP lines loaded with a reconciliation warning.")
    parser.add_argument("--report", type=Path, help="Write the JSON report here (default: stdout).")
    args = parser.parse_args(argv)
    try:
        contract = load_contract()
        report = compare(load_totals(args.source, contract), load_totals(args.erp, contract),
                         load_tolerances(args.tolerances, contract), load_exceptions(args.exceptions, load_exception_codes()))
    except (ReconciliationError, OSError, json.JSONDecodeError, KeyError) as error:
        print(f"opening reconciliation refused: {error}", file=sys.stderr)
        return 2
    text = json.dumps(report, ensure_ascii=False, indent=2) + "\n"
    if args.report is not None:
        args.report.write_text(text, encoding="utf-8")
    else:
        sys.stdout.write(text)
    print(f"{report['compared']} compared, {len(report['differences'])} different, "
          f"{len(report['exceptions'])} listed exceptions", file=sys.stderr)
    return 1 if report["differences"] else 0


if __name__ == "__main__":
    sys.exit(main())
