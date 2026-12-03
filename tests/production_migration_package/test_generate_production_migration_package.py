"""Unit tests for tools/generate_production_migration_package.py (W1-ORG/BOOTSTRAP).

The real repository is read only for discovery; generation runs against a synthetic source tree with a fake
`dotnet` runner, so no .NET, database or network is needed.
"""

from __future__ import annotations

import importlib.util
import json
from pathlib import Path
import sys
import tempfile
import unittest

REPOSITORY_ROOT = Path(__file__).resolve().parents[2]
GENERATOR = REPOSITORY_ROOT / "tools" / "generate_production_migration_package.py"
SPEC = importlib.util.spec_from_file_location("generate_production_migration_package", GENERATOR)
assert SPEC is not None and SPEC.loader is not None
package = importlib.util.module_from_spec(SPEC)
sys.modules[SPEC.name] = package
SPEC.loader.exec_module(package)

COMMIT = "0123456789abcdef0123456789abcdef01234567"


def _write(root: Path, relative: str, text: str) -> str:
    path = root / relative
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8")
    return relative


def _synthetic_tree(root: Path, drop: str | None = None, misplace: str | None = None) -> list[str]:
    """One snapshot and one generated migration per reviewed context, plus a shared folder like Idempotency's."""
    files = [_write(root, "dotnet-tools.json", json.dumps({"tools": {"dotnet-ef": {"version": "10.0.8"}}}))]
    files.append(_write(root, "tools/production_package/KURULUM.md", "# Kurulum\r\nsatir\r\n"))
    for index, (context, project) in enumerate(package.CONTEXT_ORDER):
        if context == drop:
            continue
        if context == misplace:
            project = project.replace("Modules/", "Modules/Elsewhere", 1)
        folder = f"{project}/Persistence/Migrations"
        files.append(_write(root, f"{folder}/{context}ModelSnapshot.cs", f"[DbContext(typeof({context}))]\npartial class S {{}}\n"))
        migration = f"2026010100{index:04d}_Initial{context}"
        files.append(_write(root, f"{folder}/{migration}.cs", "public partial class M : Migration {}\n"))
        files.append(_write(root, f"{folder}/{migration}.Designer.cs",
                            f'[DbContext(typeof({context}))]\n[Migration("{migration}")]\npartial class M {{}}\n'))
    # A hand-written migration keeps its attributes in the source and its id in a constant.
    folder = f"{package.CONTEXT_ORDER[0][1]}/Persistence/Migrations"
    files.append(_write(root, f"{folder}/20260202000000_HandWritten.cs",
                        f'[DbContext(typeof({package.CONTEXT_ORDER[0][0]}))]\n[Migration(MigrationId)]\nclass H {{ '
                        'const string MigrationId = "20260202000000_HandWritten"; }\n'))
    return files


class FakeDotnet:
    """Records commands; `migrations script` writes CRLF SQL naming every migration of the context (or not)."""

    def __init__(self, sources: dict[str, tuple[str, ...]], omit: str | None = None) -> None:
        self.sources = sources
        self.omit = omit
        self.commands: list[list[str]] = []

    def __call__(self, command, cwd) -> None:
        command = list(command)
        self.commands.append(command)
        if "script" in command:
            context = command[command.index("--context") + 1]
            output = Path(command[command.index("--output") + 1])
            ids = [migration for migration in self.sources[context] if migration != self.omit]
            output.write_bytes(("".join(f"INSERT ... VALUES (N'{migration}', N'10.0.8');\r\nGO\r\n" for migration in ids)).encode("utf-8"))


class DiscoveryTests(unittest.TestCase):
    def test_the_real_repository_matches_the_reviewed_order_and_the_recovery_migration_count(self) -> None:
        sources = package.ordered_sources(package.discover(REPOSITORY_ROOT, package.tracked_files(REPOSITORY_ROOT)))
        self.assertEqual([name for name, _ in package.CONTEXT_ORDER], [source.context for source in sources])
        recovery = (REPOSITORY_ROOT / "tools" / "generate_recovery_surface_inventory.py").read_text(encoding="utf-8")
        expected = int(next(line for line in recovery.splitlines() if line.startswith("EXPECTED_MIGRATION_COUNT =")).split("=")[1])
        self.assertEqual(expected, sum(len(source.migrations) for source in sources))

    def test_a_context_missing_from_the_reviewed_order_or_a_moved_project_is_refused(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            files = _synthetic_tree(root, drop="ReportingDbContext")
            with self.assertRaisesRegex(package.PackageError, "unknown \\['ReportingDbContext'\\]"):
                package.ordered_sources(package.discover(root, files))
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            files = _synthetic_tree(root, misplace="WorkDbContext")
            with self.assertRaisesRegex(package.PackageError, "WorkDbContext lives in"):
                package.ordered_sources(package.discover(root, files))

    def test_two_contexts_in_one_folder_and_a_constant_migration_id_are_attributed_by_their_attributes(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            files = _synthetic_tree(root)
            shared = "src/backend/Modules/Organization/GoymenERP.Modules.Organization.Infrastructure/Persistence/Migrations"
            files.append(_write(root, f"{shared}/20260303000000_Foreign.cs", "class F {}\n"))
            files.append(_write(root, f"{shared}/20260303000000_Foreign.Designer.cs",
                                '[DbContext(typeof(SettingsDbContext))]\n[Migration("20260303000000_Foreign")]\n'))
            discovered = package.discover(root, files)
            self.assertIn("20260202000000_HandWritten", discovered["OrganizationDbContext"].migrations)
            self.assertIn("20260303000000_Foreign", discovered["SettingsDbContext"].migrations)
            self.assertNotIn("20260303000000_Foreign", discovered["OrganizationDbContext"].migrations)

    def test_a_migration_declaring_another_id_is_refused(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            files = _synthetic_tree(root)
            folder = f"{package.CONTEXT_ORDER[1][1]}/Persistence/Migrations"
            files.append(_write(root, f"{folder}/20260404000000_Wrong.cs",
                                '[DbContext(typeof(SettingsDbContext))]\n[Migration("20260404000000_Other")]\n'))
            with self.assertRaisesRegex(package.PackageError, "exactly its own migration id"):
                package.discover(root, files)


class GenerationTests(unittest.TestCase):
    def _generate(self, root: Path, files: list[str], output: Path, omit: str | None = None) -> tuple[dict, FakeDotnet]:
        discovered = package.discover(root, files)
        fake = FakeDotnet({name: source.migrations for name, source in discovered.items()}, omit)
        manifest = package.generate(root, output, runner=fake, files=files, commit=COMMIT)
        return manifest, fake

    def test_the_package_is_ordered_hash_bound_review_only_and_deterministic(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory) / "source"
            files = _synthetic_tree(root)
            first, fake = self._generate(root, files, Path(directory) / "a")
            second, _ = self._generate(root, files, Path(directory) / "b")
            self.assertEqual(["tool", "restore"], fake.commands[0][1:])
            self.assertEqual("build", fake.commands[1][1])
            scripts = [command for command in fake.commands if "script" in command]
            self.assertEqual(len(package.CONTEXT_ORDER), len(scripts))
            self.assertTrue(all("--no-build" in command and "--idempotent" not in command for command in scripts))
            self.assertEqual(COMMIT, first["sourceCommit"])
            self.assertEqual([name for name, _ in package.CONTEXT_ORDER], [item["context"] for item in first["contexts"]])
            self.assertEqual("dotnet GoymenERP.Api.dll database migrate --backup-confirmed", first["applyCommand"])
            for name in ["manifest.json", "SHA256SUMS", "ORDER", "01-OrganizationDbContext.sql", "KURULUM.md"]:
                self.assertEqual((Path(directory) / "a" / name).read_bytes(), (Path(directory) / "b" / name).read_bytes())
            sql = (Path(directory) / "a" / "01-OrganizationDbContext.sql").read_bytes()
            self.assertTrue(sql.startswith(package.REVIEW_HEADER.encode("utf-8")))
            self.assertNotIn(b"\r\n", sql)
            self.assertNotIn(b"\r\n", (Path(directory) / "a" / "KURULUM.md").read_bytes())
            self.assertEqual(first, package.check(Path(directory) / "a"))
            self.assertEqual(first, second)

    def test_a_script_that_omits_a_migration_or_a_non_empty_output_is_refused(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory) / "source"
            files = _synthetic_tree(root)
            with self.assertRaisesRegex(package.PackageError, "does not name 1 migration"):
                self._generate(root, files, Path(directory) / "a", omit="20260202000000_HandWritten")
            occupied = Path(directory) / "occupied"
            occupied.mkdir()
            (occupied / "old.sql").write_text("x", encoding="utf-8")
            with self.assertRaisesRegex(package.PackageError, "is not empty"):
                self._generate(root, files, occupied)

    def test_check_refuses_a_changed_extra_or_missing_file(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory) / "source"
            files = _synthetic_tree(root)
            output = Path(directory) / "a"
            self._generate(root, files, output)
            script = output / "02-SettingsDbContext.sql"
            original = script.read_bytes()
            script.write_bytes(original + b"-- edited\n")
            with self.assertRaisesRegex(package.PackageError, "does not match its checksum"):
                package.check(output)
            script.write_bytes(original)
            (output / "extra.sql").write_text("x", encoding="utf-8")
            with self.assertRaisesRegex(package.PackageError, "Unexpected or missing files"):
                package.check(output)
            (output / "extra.sql").unlink()
            (output / "ORDER").unlink()
            with self.assertRaisesRegex(package.PackageError, "Unexpected or missing files"):
                package.check(output)


if __name__ == "__main__":
    unittest.main()
