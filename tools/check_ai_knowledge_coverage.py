#!/usr/bin/env python3
"""AI knowledge coverage gate (AI-D86, SINAN_KARARLARI_2026-12-14_AI_DIJITAL_EKIP.md).

AI-D86: every PR that adds a new screen or endpoint also updates the AI tool catalog and the release note; the check
runs in CI and a missing update turns the PR red. This tool is that check. It is deterministic: no clock, no network.

Inventory (what counts as a screen or an endpoint):

* endpoint = every operation (GET/POST/PUT/PATCH/DELETE + path) in ``contracts/openapi/goymen-erp-v1.json``; the
  committed contract is already drift-checked against the code by CI, so a new endpoint always appears here;
* screen = under ``src/frontend/goymen-erp-web/src``, every ``*Page``/``*Pages`` ``.tsx``/``.jsx`` file (any letter
  case, tests excluded) AND every ``.tsx``/``.jsx`` module that a route file (``*Routes.tsx``/``*Routes.ts``, the shell
  ``router.tsx``) imports, re-exports (``export ... from``) or lazy-loads (``import('./X')``) by a relative path
  (``./X``, ``../dir/X``, ``./X.tsx``, ``./dir`` -> ``index.tsx``; ``type``-only forms skipped): routed panels,
  workspaces and route components are screens too. A panel embedded inside an existing page is part of that screen;
  the endpoint it calls is still an inventory item. Known limits (helpers imported by a route file count as screens;
  ``@/`` aliases, lazy loads outside route files and barrel indirection are not followed) are left to review.

ASSUMPTION-AID86-1 (reversible implementation detail, AI-D86 "Uygulama ayrıntısı"): the gate checks that the row names
an EXISTING release note and an existing tool id, or ``-`` for an item that deliberately has no AI tool (AI-D25 closed
list, no-write rule); whether the note really describes the new item and the catalogue is current is checked by the PR
review, not by this tool.

Rules:

* an item listed in the frozen baseline ``docs/release-knowledge/KAPSAM_TABANI.txt`` existed before AI-D86 and needs
  nothing. The baseline is pinned by SHA-256 below, so growing it is a visible, reviewed change of this file;
* every other item needs one row in ``docs/release-knowledge/KAPSAM.csv`` (``tur,anahtar,not_kimligi,arac``):
  ``not_kimligi`` names an existing ``RK-*.md`` release note, ``arac`` names a ``toolId`` in
  ``contracts/ai/tool-catalog-v1.json`` or is ``-`` when the item deliberately has no AI tool;
* a row whose item no longer exists is an error (stale coverage), and so is a duplicate row.

Usage::

    python3 -I tools/check_ai_knowledge_coverage.py                    # exit 1 on a missing or stale row
    python3 -I tools/check_ai_knowledge_coverage.py --print-inventory  # current inventory, baseline format
"""

from __future__ import annotations

import argparse
import csv
import hashlib
import io
import json
import re
import sys
from pathlib import Path

REPOSITORY_ROOT = Path(__file__).resolve().parents[1]
OPENAPI_PATH = "contracts/openapi/goymen-erp-v1.json"
FRONTEND_ROOT = "src/frontend/goymen-erp-web/src"
TOOL_CATALOG_PATH = "contracts/ai/tool-catalog-v1.json"
NOTES_DIRECTORY = "docs/release-knowledge"
BASELINE_PATH = "docs/release-knowledge/KAPSAM_TABANI.txt"
COVERAGE_PATH = "docs/release-knowledge/KAPSAM.csv"
COVERAGE_HEADER = ["tur", "anahtar", "not_kimligi", "arac"]
KINDS = ("uc-nokta", "ekran")
HTTP_METHODS = ("get", "put", "post", "delete", "options", "head", "patch", "trace")
# OpenAPI 3 path item keys that are not operations; anything else (e.g. an upper-case method) fails closed.
PATH_ITEM_FIELDS = ("$ref", "summary", "description", "servers", "parameters")
SCREEN_SUFFIXES = (".tsx", ".jsx")
PAGE_NAME = re.compile(r"pages?\.(?:tsx|jsx)\Z", re.IGNORECASE)
TEST_NAME = re.compile(r"\.(?:test|spec)\.(?:tsx|jsx)\Z", re.IGNORECASE)
# Route tables: `*Routes.tsx`/`*Routes.ts` (and .jsx/.js) and the shell `router.tsx`.
ROUTE_FILE = re.compile(r"(?:routes|router)\.(?:tsx|ts|jsx|js)\Z", re.IGNORECASE)
_RELATIVE = r"""['"](\.{1,2}/[A-Za-z0-9_./-]+)['"]"""
# Value imports and re-exports (`import X from`, `export { X } from`, `export * from`; `type` forms skipped)
# and dynamic imports (`lazy(() => import('./X'))`).
RELATIVE_IMPORT = re.compile(
    r"""^\s*(?:import|export)\s+(?!type\b)[^'";]*?from\s+""" + _RELATIVE + r"""|\bimport\(\s*""" + _RELATIVE,
    re.MULTILINE,
)
NO_TOOL = "-"
NOTE_ID = re.compile(r"\ARK-[A-Z0-9]+(?:-[A-Z0-9]+)*\Z")

# Pinned baseline (AI-D86). Change only with a reviewed baseline change; never to silence a new item.
EXPECTED_BASELINE_SHA256 = "1a6a65e829aded965f169d05190248cd0bc18a33b6a6f3d25c6b2f4ef2dc2f88"
EXPECTED_BASELINE_COUNT = 1283


class CoverageError(Exception):
    """The coverage sources cannot be read deterministically."""


def _read_text(path: Path) -> str:
    try:
        return path.read_bytes().decode("utf-8-sig").replace("\r\n", "\n")
    except FileNotFoundError as error:
        raise CoverageError(f"{path} bulunamadı") from error
    except UnicodeDecodeError as error:
        raise CoverageError(f"{path} UTF-8 değil") from error


def endpoint_items(root: Path) -> list[str]:
    try:
        contract = json.loads(_read_text(root / OPENAPI_PATH))
        paths = contract["paths"]
    except (json.JSONDecodeError, KeyError, TypeError) as error:
        raise CoverageError(f"{OPENAPI_PATH} okunamadı") from error
    if not isinstance(paths, dict) or not paths:
        raise CoverageError(f"{OPENAPI_PATH}: 'paths' boş olmayan bir nesne olmalı")
    items: list[str] = []
    for path, operations in paths.items():
        if not isinstance(operations, dict):
            raise CoverageError(f"{OPENAPI_PATH}: '{path}' değeri bir nesne olmalı")
        for key in operations:
            if key in HTTP_METHODS:
                items.append(f"uc-nokta {key.upper()} {path}")
            elif key not in PATH_ITEM_FIELDS and not key.startswith("x-"):
                raise CoverageError(f"{OPENAPI_PATH}: '{path}' altında tanınmayan anahtar '{key}'")
    return sorted(items)


def _module_files(directory: Path, module: str) -> list[Path]:
    """Screen files a relative specifier can name: `./X.tsx`, `./X` + suffix, or `./X/index` + suffix."""
    if module.lower().endswith(SCREEN_SUFFIXES):
        names = [module]
    else:
        names = [module + suffix for suffix in SCREEN_SUFFIXES]
        names += [f"{module}/index{suffix}" for suffix in SCREEN_SUFFIXES]
    found = []
    for name in names:
        candidate = (directory / name).resolve()
        if candidate.is_file() and not TEST_NAME.search(candidate.name):
            found.append(candidate)
    return found


def screen_items(root: Path) -> list[str]:
    base = root / FRONTEND_ROOT
    if not base.is_dir():
        raise CoverageError(f"{FRONTEND_ROOT} bulunamadı")
    screens: set[Path] = set()
    for path in base.rglob("*"):
        if not path.is_file() or "node_modules" in path.parts or TEST_NAME.search(path.name):
            continue
        if PAGE_NAME.search(path.name):
            screens.add(path)
        if ROUTE_FILE.search(path.name):
            for static, dynamic in RELATIVE_IMPORT.findall(_read_text(path)):
                for candidate in _module_files(path.parent, static or dynamic):
                    if candidate.is_relative_to(base.resolve()) and not ROUTE_FILE.search(candidate.name):
                        screens.add(base / candidate.relative_to(base.resolve()))
    return sorted(f"ekran {path.relative_to(base).as_posix()}" for path in screens)


def inventory(root: Path) -> list[str]:
    return sorted(endpoint_items(root) + screen_items(root))


def baseline_text(items: list[str]) -> str:
    header = (
        "# AI-D86 donmuş kapsam tabanı: bu listedeki ekran ve uç noktalar AI-D86'dan önce vardı.\n"
        "# Yeni öğe buraya değil, KAPSAM.csv'ye yazılır. Üretici: tools/check_ai_knowledge_coverage.py\n"
    )
    return header + "".join(item + "\n" for item in items)


def read_baseline(root: Path, errors: list[str]) -> set[str]:
    text = _read_text(root / BASELINE_PATH)
    digest = hashlib.sha256(text.encode("utf-8")).hexdigest()
    items = [line for line in text.split("\n") if line and not line.startswith("#")]
    if digest != EXPECTED_BASELINE_SHA256:
        errors.append(f"{BASELINE_PATH} sabitlenmiş özetle uyuşmuyor: beklenen {EXPECTED_BASELINE_SHA256}, bulunan {digest}")
    if len(items) != EXPECTED_BASELINE_COUNT:
        errors.append(f"{BASELINE_PATH} öğe sayısı {len(items)}, beklenen {EXPECTED_BASELINE_COUNT}")
    if items != sorted(set(items)):
        errors.append(f"{BASELINE_PATH} sıralı ve tekil olmalı")
    return set(items)


def note_ids(root: Path) -> set[str]:
    directory = root / NOTES_DIRECTORY
    return {path.stem for path in directory.glob("RK-*.md") if NOTE_ID.match(path.stem)}


def tool_ids(root: Path) -> set[str]:
    try:
        catalog = json.loads(_read_text(root / TOOL_CATALOG_PATH))
        return {tool["toolId"] for tool in catalog["tools"]}
    except (json.JSONDecodeError, KeyError, TypeError) as error:
        raise CoverageError(f"{TOOL_CATALOG_PATH} okunamadı") from error


def read_coverage(root: Path, errors: list[str]) -> dict[str, tuple[str, str]]:
    rows = list(csv.reader(io.StringIO(_read_text(root / COVERAGE_PATH))))
    if not rows or rows[0] != COVERAGE_HEADER:
        errors.append(f"{COVERAGE_PATH} başlığı {','.join(COVERAGE_HEADER)} olmalı")
        return {}
    coverage: dict[str, tuple[str, str]] = {}
    for number, row in enumerate(rows[1:], start=2):
        if not row:
            continue
        if len(row) != len(COVERAGE_HEADER) or any(cell != cell.strip() or not cell for cell in row):
            errors.append(f"{COVERAGE_PATH}:{number} dört dolu ve kırpılmış hücre olmalı")
            continue
        kind, key, note, tool = row
        if kind not in KINDS:
            errors.append(f"{COVERAGE_PATH}:{number} tür '{kind}' bilinmiyor ({', '.join(KINDS)})")
            continue
        item = f"{kind} {key}"
        if item in coverage:
            errors.append(f"{COVERAGE_PATH}:{number} '{item}' ikinci kez yazılmış")
            continue
        coverage[item] = (note, tool)
    return coverage


def check(root: Path) -> list[str]:
    errors: list[str] = []
    current = set(inventory(root))
    baseline = read_baseline(root, errors)
    coverage = read_coverage(root, errors)
    notes = note_ids(root)
    tools = tool_ids(root)
    for item in sorted(current - baseline - set(coverage)):
        errors.append(
            f"AI-D86: yeni '{item}' için {COVERAGE_PATH} satırı yok "
            "(sürüm notu RK-*.md ve araç kataloğu toolId ya da '-' yazılmalı)"
        )
    for item, (note, tool) in sorted(coverage.items()):
        if item not in current:
            errors.append(f"{COVERAGE_PATH}: '{item}' artık yok; satır kaldırılmalı")
        if note not in notes:
            errors.append(f"{COVERAGE_PATH}: '{item}' için sürüm notu '{note}' {NOTES_DIRECTORY} altında yok")
        if tool != NO_TOOL and tool not in tools:
            errors.append(f"{COVERAGE_PATH}: '{item}' için araç '{tool}' {TOOL_CATALOG_PATH} içinde yok")
    return errors


def main(argv: list[str] | None = None, root: Path = REPOSITORY_ROOT) -> int:
    parser = argparse.ArgumentParser(description="AI-D86 bilgi kapsamı kapısı")
    parser.add_argument("--print-inventory", action="store_true", help="güncel envanteri taban biçiminde yaz")
    arguments = parser.parse_args(argv)
    try:
        if arguments.print_inventory:
            sys.stdout.write(baseline_text(inventory(root)))
            return 0
        errors = check(root)
    except CoverageError as error:
        print(f"HATA: {error}", file=sys.stderr)
        return 1
    if errors:
        for error in errors:
            print(f"HATA: {error}", file=sys.stderr)
        return 1
    print("AI-D86 bilgi kapsamı tamam.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
