#!/usr/bin/env python3
"""Print a bounded per-class duration table from VSTest TRX files (log only).

Measurement aid for shard balancing: it writes to stdout, produces no artifact,
reads no secrets and never fails the build on a malformed file.
"""

from __future__ import annotations

import argparse
from collections import defaultdict
from dataclasses import dataclass
from datetime import datetime, timezone
from pathlib import Path
import re
import sys
import xml.etree.ElementTree as ET

MAX_TRX_FILES = 128
MAX_TRX_BYTES = 256 * 1024 * 1024
DURATION = re.compile(r"([0-9]{1,9}):([0-5][0-9]):([0-5][0-9])(?:\.([0-9]{1,9}))?")
TIMESTAMP = re.compile(
    r"[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}"
    r"(?:\.[0-9]{1,9})?(?:Z|[+-][0-9]{2}:[0-5][0-9])"
)
CLASS_NAME = re.compile(r"^[A-Za-z_][A-Za-z0-9_.+`]*$")


def _seconds(text: str | None) -> float | None:
    match = DURATION.fullmatch(text or "")
    if not match:
        return None
    hours, minutes, seconds, fraction = match.groups()
    return int(hours) * 3600 + int(minutes) * 60 + int(seconds) + (
        float(f"0.{fraction}") if fraction else 0.0
    )


def parse_duration(text: str | None) -> float:
    return _seconds(text) or 0.0


def _utc(text: str | None) -> datetime | None:
    if not text or not TIMESTAMP.fullmatch(text):
        return None
    try:
        # Normalize .NET tick precision for Python versions that require 3 or 6 fractional digits.
        if text[11:13] > "23" or (not text.endswith("Z") and text[-5:] > "14:00"):
            return None
        stamp = re.sub(r"\.([0-9]+)", lambda m: "." + m.group(1)[:6].ljust(6, "0"), text)
        return datetime.fromisoformat(stamp.replace("Z", "+00:00")).astimezone(timezone.utc)
    except (ValueError, OverflowError):
        return None


@dataclass
class Evidence:
    over_limit: int = 0
    oversize: int = 0
    unreadable: int = 0
    empty: int = 0
    invalid_duration: int = 0
    invalid_window: int = 0
    earliest: datetime | None = None
    latest: datetime | None = None

    @property
    def incomplete_files(self) -> bool:
        return bool(self.over_limit or self.oversize or self.unreadable or self.empty)

    def span(self) -> str:
        if self.incomplete_files or self.invalid_window or not self.earliest or not self.latest:
            return "unknown"
        return f"{(self.latest - self.earliest).total_seconds():.1f}"


def local(tag: str) -> str:
    return tag.rsplit("}", 1)[-1]


def _read_file(path: Path) -> tuple[dict[str, str], list[tuple[str, float | None]], Evidence]:
    # Publish nothing from this file until the entire XML has parsed.
    owner: dict[str, str] = {}
    durations: list[tuple[str, float | None]] = []
    info = Evidence()
    with path.open("rb") as source:
        events = ET.iterparse(source)
        for _, element in events:
            name = local(element.tag)
            if name == "UnitTest":
                test_id = element.get("id", "")
                for child in element.iter():
                    if local(child.tag) == "TestMethod":
                        owner[test_id] = child.get("className", "")
                element.clear()
            elif name == "UnitTestResult":
                # A data-driven parent aggregates its inner results. Count each leaf once.
                if any(local(child.tag) == "InnerResults" and
                       any(local(row.tag) == "UnitTestResult" for row in child) for child in element):
                    element.clear()
                    continue
                durations.append((element.get("testId", ""), _seconds(element.get("duration"))))
                start, end = _utc(element.get("startTime")), _utc(element.get("endTime"))
                if start is None or end is None or end < start:
                    info.invalid_window += 1
                else:
                    info.earliest = min(info.earliest or start, start)
                    info.latest = max(info.latest or end, end)
                element.clear()
        if local(events.root.tag) != "TestRun":
            raise ET.ParseError("Expected TestRun")
    return owner, durations, info


def collect(directory: Path, evidence: Evidence | None = None) -> dict[str, list[float]]:
    info = evidence if evidence is not None else Evidence()
    classes: dict[str, list[float]] = defaultdict(lambda: [0.0, 0.0])
    files = sorted(directory.rglob("*.trx"))
    info.over_limit = max(0, len(files) - MAX_TRX_FILES)
    for path in files[:MAX_TRX_FILES]:
        try:
            if path.stat().st_size > MAX_TRX_BYTES:
                info.oversize += 1
                continue
            owner, durations, window = _read_file(path)
        except (ET.ParseError, OSError, LookupError, ValueError):
            info.unreadable += 1
            continue
        if not durations:
            info.empty += 1
            continue
        info.invalid_window += window.invalid_window
        if window.earliest is not None and window.latest is not None:
            info.earliest = min(info.earliest or window.earliest, window.earliest)
            info.latest = max(info.latest or window.latest, window.latest)
        for test_id, seconds in durations:
            class_name = owner.get(test_id, "")
            if not CLASS_NAME.fullmatch(class_name):
                class_name = "(unknown)"
            if seconds is None:
                info.invalid_duration += 1
            classes[class_name][0] += 1
            classes[class_name][1] += seconds or 0.0
    return classes


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--trx-directory", required=True, type=Path)
    parser.add_argument("--label", required=True)
    parser.add_argument("--top", type=int, default=40)
    args = parser.parse_args()
    if not re.fullmatch(r"[A-Za-z0-9_.:/+-]{1,96}", args.label):
        args.label = "(unknown)"
    info = Evidence()
    try:
        classes = collect(args.trx_directory, info)
    except (ET.ParseError, OSError) as error:
        print(f"::warning::TRX duration summary skipped: {type(error).__name__}")
        return 0
    total_seconds = sum(value[1] for value in classes.values())
    total_tests = int(sum(value[0] for value in classes.values()))
    print(f"TRX-DURATIONS label={args.label} classes={len(classes)} tests={total_tests} sum_seconds={total_seconds:.1f}")
    print("(sum of per-test durations; tests may overlap in wall-clock time)")
    ranked = sorted(classes.items(), key=lambda item: (-item[1][1], item[0]))
    for class_name, (count, seconds) in ranked[: args.top]:
        print(f"TRX-DURATIONS {args.label} {seconds:9.1f}s {int(count):5d} {class_name}")
    if info.incomplete_files or info.invalid_duration or info.invalid_window or not total_tests:
        print("::warning::TRX duration report incomplete: skipped files, missing or invalid timing, or no results")
    print(
        f"TRX-MEASUREMENT over_limit={info.over_limit} oversize={info.oversize}"
        f" unreadable={info.unreadable} empty={info.empty} invalid_duration={info.invalid_duration}"
        f" invalid_window={info.invalid_window} observed_span_seconds={info.span()}"
    )
    print("(earliest test start to latest test end, assuming synchronized clocks, no run coverage guarantee)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
