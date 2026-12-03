#!/usr/bin/env python3
"""Generate the Göymen ERP production schema package (W1-ORG/BOOTSTRAP, CANLI_ORTAM_KURULUM_REHBERI E2).

The package is one EF Core SQL script per DbContext, in the reviewed apply order, plus a manifest that binds
every file to the exact clean source commit by SHA-256. The scripts are review copies only: several migrations
use a column in the same batch that adds it, so a plain SQL script does not compile on SQL Server. The schema is
applied by the API built from the same commit with `dotnet GoymenERP.Api.dll database migrate --backup-confirmed`
(EF's runtime migrator, command by command), as KURULUM.md in the package describes. The generator builds the
API once and asks the pinned `dotnet-ef` for `migrations script`; it never connects to a database, applies a
migration, seeds data, reads a connection string or deploys anything. Applying the schema to a real database
stays a human gate (deployment / environment), after a fresh full backup and with RCSI on.

Fail-closed rules:
- the worktree must be clean (the manifest names one exact commit);
- the reviewed order must cover exactly the contexts that own migrations (one model snapshot each);
- every script must name every migration of its context;
- the output folder must be new or empty.

`--check <folder>` re-hashes an existing package against its manifest without .NET.
"""

from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path, PurePosixPath
import re
import subprocess
import sys
from dataclasses import dataclass
from typing import Callable, Sequence


PACKAGE_FORMAT = "goymenerp.production-schema-package.v1"
STARTUP_PROJECT = "src/backend/GoymenERP.Api/GoymenERP.Api.csproj"
TOOL_MANIFEST = "dotnet-tools.json"
GUIDE_TEMPLATES = (PurePosixPath("tools/production_package/KURULUM.md"),)
REVIEW_HEADER = ("-- INCELEME KOPYASI / REVIEW COPY: dogrudan uygulanmaz. Uygulama: "
                 "dotnet GoymenERP.Api.dll database migrate --backup-confirmed (KURULUM.md).\n")
MANIFEST_NAME = "manifest.json"
CHECKSUMS_NAME = "SHA256SUMS"
ORDER_NAME = "ORDER"
CONFIGURATION = "Release"

# The reviewed apply order (CANLI_ORTAM_KURULUM_REHBERI 4.2 and the development initialisation order in
# Program.cs): Organization first because the other modules' composite foreign keys reference its tables.
CONTEXT_ORDER: tuple[tuple[str, str], ...] = (
    ("OrganizationDbContext", "src/backend/Modules/Organization/GoymenERP.Modules.Organization.Infrastructure"),
    ("SettingsDbContext", "src/backend/Modules/Settings/GoymenERP.Modules.Settings.Infrastructure"),
    ("IdentityDbContext", "src/backend/Modules/Identity/GoymenERP.Modules.Identity.Infrastructure"),
    ("AuditDbContext", "src/backend/Modules/Audit/GoymenERP.Modules.Audit.Infrastructure"),
    ("SecurityEventsDbContext", "src/backend/Modules/SecurityEvents/GoymenERP.Modules.SecurityEvents.Infrastructure"),
    ("CommandExecutionDbContext", "src/backend/Modules/Idempotency/GoymenERP.Modules.Idempotency.Infrastructure"),
    ("CounterpartyDbContext", "src/backend/Modules/Counterparty/GoymenERP.Modules.Counterparty.Infrastructure"),
    ("InventoryDbContext", "src/backend/Modules/Inventory/GoymenERP.Modules.Inventory.Infrastructure"),
    ("ProductDbContext", "src/backend/Modules/Product/GoymenERP.Modules.Product.Infrastructure"),
    ("GroupSharedCommandDbContext", "src/backend/Modules/Idempotency/GoymenERP.Modules.Idempotency.Infrastructure"),
    ("ProductPriceListDbContext", "src/backend/Modules/Product/GoymenERP.Modules.Product.Infrastructure"),
    ("FinanceDbContext", "src/backend/Modules/Finance/GoymenERP.Modules.Finance.Infrastructure"),
    ("SalesDbContext", "src/backend/Modules/Sales/GoymenERP.Modules.Sales.Infrastructure"),
    ("ManufacturingDbContext", "src/backend/Modules/Manufacturing/GoymenERP.Modules.Manufacturing.Infrastructure"),
    ("LogisticsDbContext", "src/backend/Modules/Logistics/GoymenERP.Modules.Logistics.Infrastructure"),
    ("PurchasingDbContext", "src/backend/Modules/Purchasing/GoymenERP.Modules.Purchasing.Infrastructure"),
    ("AccountingDbContext", "src/backend/Modules/Accounting/GoymenERP.Modules.Accounting.Infrastructure"),
    ("WorkDbContext", "src/backend/Modules/Work/GoymenERP.Modules.Work.Infrastructure"),
    ("ReportingDbContext", "src/backend/Modules/Reporting/GoymenERP.Modules.Reporting.Infrastructure"),
    ("AiKnowledgeDbContext", "src/backend/Modules/AiKnowledge/GoymenERP.Modules.AiKnowledge.Infrastructure"),
    ("DocumentsDbContext", "src/backend/Modules/Documents/GoymenERP.Modules.Documents.Infrastructure"),
)

SNAPSHOT_PATTERN = re.compile(r"^src/backend/.+/[A-Za-z0-9]+ModelSnapshot\.cs$")
SNAPSHOT_CONTEXT_PATTERN = re.compile(r"\[DbContext\(typeof\(([A-Za-z_][A-Za-z0-9_.]*)\)\)\]")
MIGRATION_FILE_PATTERN = re.compile(r"^(\d{14}_[A-Za-z_][A-Za-z0-9_]*)\.cs$")
MIGRATION_ID_PATTERN = re.compile(r"\[Migration\(\"([^\"]+)\"\)\]")
COMMIT_PATTERN = re.compile(r"^[0-9a-f]{40}$")


class PackageError(RuntimeError):
    """Raised when an exact, complete package cannot be proven."""


@dataclass(frozen=True)
class ContextSource:
    context: str
    project: str
    migrations: tuple[str, ...]


Runner = Callable[[Sequence[str], Path], None]


def _git(root: Path, *args: str) -> str:
    completed = subprocess.run(["git", *args], cwd=root, check=True, capture_output=True, text=True)
    return completed.stdout


def tracked_files(root: Path) -> list[str]:
    return [line for line in _git(root, "ls-files", "-z").split("\0") if line]


def require_clean(root: Path) -> str:
    status = _git(root, "status", "--porcelain", "--untracked-files=all")
    if status.strip():
        raise PackageError("The worktree has tracked or untracked changes; the package binds one exact commit.")
    commit = _git(root, "rev-parse", "HEAD").strip()
    if not COMMIT_PATTERN.fullmatch(commit):
        raise PackageError("HEAD is not a full commit id.")
    return commit


def _context_of(text: str, path: str) -> str:
    names = SNAPSHOT_CONTEXT_PATTERN.findall(text)
    if len(names) != 1:
        raise PackageError(f"{path} must name exactly one DbContext.")
    return names[0].rsplit(".", 1)[-1]


def discover(root: Path, files: Sequence[str]) -> dict[str, ContextSource]:
    """Every tracked model snapshot names one context and its project; every migration's designer file names its
    context and id (two contexts can share one migrations folder, so the folder alone does not decide)."""
    projects: dict[str, str] = {}
    migrations: dict[str, list[str]] = {}
    tracked = set(files)
    for path in sorted(files):
        name = PurePosixPath(path).name
        if SNAPSHOT_PATTERN.fullmatch(path):
            context = _context_of((root / path).read_text(encoding="utf-8-sig"), path)
            if context in projects:
                raise PackageError(f"{context} has more than one model snapshot.")
            folder = PurePosixPath(path).parent
            project = next((str(parent) for parent in [folder, *folder.parents] if parent.name.endswith(".Infrastructure")), None)
            if project is None:
                raise PackageError(f"{path} is not inside an Infrastructure project.")
            projects[context] = project
        elif path.startswith("src/backend/") and (match := MIGRATION_FILE_PATTERN.fullmatch(name)):
            # A generated migration keeps its attributes in the designer file; a hand-written one in the source itself.
            migration = match.group(1)
            designer = str(PurePosixPath(path).with_name(migration + ".Designer.cs"))
            text = (root / path).read_text(encoding="utf-8-sig")
            if designer in tracked:
                text += "\n" + (root / designer).read_text(encoding="utf-8-sig")
            # The id is the canonical file stem (the recovery inventory enforces file/class/id agreement); the attribute
            # may carry it as a literal or through a constant, so the literal must appear and the attribute must exist.
            if "[Migration(" not in text or f'"{migration}"' not in text \
                    or any(other != migration for other in MIGRATION_ID_PATTERN.findall(text)):
                raise PackageError(f"{path} must declare exactly its own migration id.")
            migrations.setdefault(_context_of(text, path), []).append(migration)
    orphans = sorted(set(migrations) - set(projects))
    if orphans:
        raise PackageError(f"Migrations without a model snapshot: {orphans}.")
    empty = sorted(set(projects) - set(migrations))
    if empty:
        raise PackageError(f"Model snapshots without migrations: {empty}.")
    return {context: ContextSource(context, project, tuple(sorted(migrations[context])))
            for context, project in projects.items()}


def ordered_sources(discovered: dict[str, ContextSource]) -> list[ContextSource]:
    reviewed = [name for name, _ in CONTEXT_ORDER]
    if len(set(reviewed)) != len(reviewed):
        raise PackageError("The reviewed order names a context twice.")
    missing = sorted(set(discovered) - set(reviewed))
    unknown = sorted(set(reviewed) - set(discovered))
    if missing or unknown:
        raise PackageError(f"The reviewed order does not match the contexts with migrations: missing {missing}, unknown {unknown}.")
    result = []
    for name, project in CONTEXT_ORDER:
        source = discovered[name]
        if source.project != project:
            raise PackageError(f"{name} lives in {source.project}, not the reviewed {project}.")
        result.append(source)
    return result


def dotnet_ef_version(root: Path) -> str:
    manifest = json.loads((root / TOOL_MANIFEST).read_text(encoding="utf-8"))
    version = manifest["tools"]["dotnet-ef"]["version"]
    if not re.fullmatch(r"\d+\.\d+\.\d+", version):
        raise PackageError("dotnet-ef is not pinned to an exact version.")
    return version


def _subprocess_runner(command: Sequence[str], cwd: Path) -> None:
    completed = subprocess.run(list(command), cwd=cwd, capture_output=True, text=True)
    if completed.returncode != 0:
        tail = "\n".join((completed.stdout + completed.stderr).splitlines()[-20:])
        raise PackageError(f"Command failed ({completed.returncode}): {' '.join(command)}\n{tail}")


def _sha256(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def _normalized(data: bytes) -> bytes:
    """LF line ends so the same commit gives the same bytes on Windows and Linux."""
    return data.replace(b"\r\n", b"\n")


def _file_name(index: int, context: str) -> str:
    return f"{index:02d}-{context}.sql"


def generate(root: Path, output: Path, dotnet: str = "dotnet", runner: Runner = _subprocess_runner,
             files: Sequence[str] | None = None, commit: str | None = None) -> dict:
    commit = commit if commit is not None else require_clean(root)
    sources = ordered_sources(discover(root, files if files is not None else tracked_files(root)))
    if output.exists() and any(output.iterdir()):
        raise PackageError(f"{output} is not empty.")
    output.mkdir(parents=True, exist_ok=True)
    runner([dotnet, "tool", "restore"], root)
    runner([dotnet, "build", STARTUP_PROJECT, "--configuration", CONFIGURATION], root)
    contexts = []
    checksums: list[tuple[str, str]] = []
    for index, source in enumerate(sources, start=1):
        name = _file_name(index, source.context)
        target = output / name
        runner([dotnet, "tool", "run", "dotnet-ef", "migrations", "script", "--no-build",
                "--configuration", CONFIGURATION, "--context", source.context, "--project", source.project,
                "--startup-project", STARTUP_PROJECT, "--output", str(target)], root)
        if not target.is_file():
            raise PackageError(f"dotnet-ef did not write {name}.")
        text = _normalized(target.read_bytes()).decode("utf-8-sig")
        absent = [migration for migration in source.migrations if f"N'{migration}'" not in text]
        if absent:
            raise PackageError(f"{name} does not name {len(absent)} migration(s) of {source.context}, first {absent[0]}.")
        data = (REVIEW_HEADER + text).encode("utf-8")
        target.write_bytes(data)
        digest = _sha256(data)
        checksums.append((digest, name))
        contexts.append({
            "order": index, "context": source.context, "project": source.project, "file": name,
            "sha256": digest, "bytes": len(data), "migrationCount": len(source.migrations),
            "migrations": list(source.migrations),
        })
    guides = []
    for template in GUIDE_TEMPLATES:
        data = _normalized((root / template).read_bytes())
        (output / template.name).write_bytes(data)
        digest = _sha256(data)
        checksums.append((digest, template.name))
        guides.append({"file": template.name, "sha256": digest, "bytes": len(data)})
    order = "".join(context["file"] + "\n" for context in contexts).encode("utf-8")
    (output / ORDER_NAME).write_bytes(order)
    checksums.append((_sha256(order), ORDER_NAME))
    manifest = {
        "format": PACKAGE_FORMAT,
        "sourceCommit": commit,
        "dotnetEf": dotnet_ef_version(root),
        "configuration": CONFIGURATION,
        "startupProject": STARTUP_PROJECT,
        "contextCount": len(contexts),
        "migrationCount": sum(context["migrationCount"] for context in contexts),
        "contexts": contexts,
        "guides": guides,
        "applyCommand": "dotnet GoymenERP.Api.dll database migrate --backup-confirmed",
        "notice": "Review copies of the schema only; not applied directly. No seed, role, grant, company or secret. "
                  "Apply with applyCommand from the same sourceCommit after a fresh full backup with RCSI on; "
                  "applying is a human deployment gate.",
    }
    manifest_bytes = (json.dumps(manifest, ensure_ascii=False, indent=2, sort_keys=False) + "\n").encode("utf-8")
    (output / MANIFEST_NAME).write_bytes(manifest_bytes)
    checksums.append((_sha256(manifest_bytes), MANIFEST_NAME))
    (output / CHECKSUMS_NAME).write_bytes("".join(f"{digest}  {name}\n" for digest, name in checksums).encode("utf-8"))
    return manifest


def check(folder: Path) -> dict:
    """Re-hash every file named by the manifest and the checksum list; refuse extra or missing files."""
    manifest_path = folder / MANIFEST_NAME
    sums_path = folder / CHECKSUMS_NAME
    if not manifest_path.is_file() or not sums_path.is_file():
        raise PackageError("The folder has no manifest or checksum list.")
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    if manifest.get("format") != PACKAGE_FORMAT or not COMMIT_PATTERN.fullmatch(str(manifest.get("sourceCommit", ""))):
        raise PackageError("The manifest is not a v1 package bound to a full commit.")
    expected: dict[str, str] = {}
    for line in sums_path.read_text(encoding="utf-8").splitlines():
        digest, _, name = line.partition("  ")
        if not re.fullmatch(r"[0-9a-f]{64}", digest) or not name or name in expected or "/" in name or "\\" in name:
            raise PackageError(f"Malformed checksum line: {line!r}")
        expected[name] = digest
    named = [context["file"] for context in manifest["contexts"]] + [guide["file"] for guide in manifest["guides"]]
    if set(expected) != set(named) | {ORDER_NAME, MANIFEST_NAME}:
        raise PackageError("The checksum list and the manifest name different files.")
    present = {path.name for path in folder.iterdir() if path.is_file()} - {CHECKSUMS_NAME}
    if present != set(expected):
        raise PackageError(f"Unexpected or missing files: {sorted(present ^ set(expected))}")
    for name, digest in expected.items():
        if _sha256((folder / name).read_bytes()) != digest:
            raise PackageError(f"{name} does not match its checksum.")
    for item in [*manifest["contexts"], *manifest["guides"]]:
        if expected[item["file"]] != item["sha256"]:
            raise PackageError(f"{item['file']} differs between the manifest and the checksum list.")
    order = (folder / ORDER_NAME).read_text(encoding="utf-8").splitlines()
    if order != [context["file"] for context in sorted(manifest["contexts"], key=lambda item: item["order"])]:
        raise PackageError("ORDER does not list the scripts in manifest order.")
    return manifest


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    group = parser.add_mutually_exclusive_group(required=True)
    group.add_argument("--output", type=Path, help="New or empty folder for the package.")
    group.add_argument("--check", type=Path, help="Verify an existing package against its manifest.")
    parser.add_argument("--dotnet", default="dotnet", help="dotnet executable (default: dotnet on PATH).")
    args = parser.parse_args(argv)
    root = Path(__file__).resolve().parents[1]
    try:
        if args.check is not None:
            manifest = check(args.check)
            print(f"OK {manifest['sourceCommit']} {manifest['contextCount']} contexts {manifest['migrationCount']} migrations")
        else:
            manifest = generate(root, args.output, args.dotnet)
            print(f"Wrote {args.output} for {manifest['sourceCommit']}: {manifest['contextCount']} contexts, "
                  f"{manifest['migrationCount']} migrations")
    except PackageError as error:
        print(f"production schema package refused: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
