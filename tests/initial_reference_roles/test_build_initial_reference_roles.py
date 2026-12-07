"""Unit tests for tools/build_initial_reference_roles.py (Sinan 2026-12-06, Issue #1189 7464560189). SENTETIK fixture."""

from __future__ import annotations

import importlib.util
import io
import json
from pathlib import Path
import re
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location("build_initial_reference_roles", ROOT / "tools" / "build_initial_reference_roles.py")
assert SPEC is not None and SPEC.loader is not None
tool = importlib.util.module_from_spec(SPEC)
sys.modules[SPEC.name] = tool
SPEC.loader.exec_module(tool)

FIXTURE = Path(__file__).resolve().parent / "fixture_roles.csv"
PERMISSIONS_SOURCE = ROOT / "src" / "backend" / "BuildingBlocks" / "GoymenERP.BuildingBlocks" / "Security" / "ErpPermissions.cs"


def _run(*arguments: str) -> tuple[int, str, str]:
    stdout, stderr = io.StringIO(), io.StringIO()
    code = tool.main(list(arguments), stdout=stdout, stderr=stderr)
    return code, stdout.getvalue(), stderr.getvalue()


def _by_code(roles: list[dict[str, object]]) -> dict[str, dict[str, object]]:
    return {str(role["code"]): role for role in roles}


def _catalogue() -> set[str]:
    source = PERMISSIONS_SOURCE.read_text(encoding="utf-8")
    return set(re.findall(r'public\s+const\s+string\s+\w+\s*=\s*"([^"]+)"\s*;', source))


class FixtureRuleTests(unittest.TestCase):
    def test_plus_and_k_grant_and_ik_grants_only_in_the_rol_d43_d44_columns(self) -> None:
        code, out, err = _run("--csv", str(FIXTURE))
        self.assertEqual(0, code, err)
        roles = _by_code(json.loads(out))
        expected = {
            "GM": ["sentetik.alpha.read", "sentetik.beta.approve", "sentetik.delta.read"],
            "SAT": ["sentetik.alpha.read"],  # 'IK' excluded outside IK_INCLUDED_COLUMNS
            "SATM": ["sentetik.alpha.read", "sentetik.beta.approve"],
            "FIN": ["sentetik.alpha.read", "sentetik.gamma.propose"],  # 'IK' included (ROL-D44)
            "FINM": ["sentetik.alpha.read", "sentetik.beta.approve"],
            "MUH": ["sentetik.alpha.read"],
            "MUHM": ["sentetik.alpha.read", "sentetik.beta.approve"],
            "KAL": ["sentetik.alpha.read", "sentetik.gamma.propose"],
            "ALM": ["sentetik.alpha.read"],
        }
        for role_code, permissions in expected.items():
            self.assertEqual(permissions, roles[role_code]["permissions"], role_code)
        self.assertEqual(frozenset({"SYS", "SYS-Y", "GM", "FIN", "FINM", "MUHM"}), tool.IK_INCLUDED_COLUMNS)

    def test_the_sys_column_splits_into_the_administrator_and_its_backup(self) -> None:
        administrator, roles = tool.build(FIXTURE)
        backup = _by_code(roles)[tool.BACKUP_CODE]
        self.assertEqual("SYSTEM_ADMINISTRATOR", administrator["code"])
        self.assertEqual(["identity.roles.manage", "sentetik.alpha.read", "sentetik.delta.read"], administrator["permissions"])
        self.assertEqual(["identity.access.approve", "sentetik.alpha.read", "sentetik.delta.read"], backup["permissions"])
        self.assertEqual("Sistem Yöneticisi Yedeği", backup["name"])
        self.assertNotIn(tool.SYSTEM_ADMINISTRATOR_CODE, _by_code(roles))

    def test_output_order_ids_and_names_are_deterministic_and_byte_identical(self) -> None:
        first, second = _run("--csv", str(FIXTURE)), _run("--csv", str(FIXTURE))
        self.assertEqual(first, second)
        roles = json.loads(first[1])
        self.assertEqual([code for code, _ in tool.BUSINESS_ROLES] + [tool.BACKUP_CODE], [role["code"] for role in roles])
        self.assertEqual(16, len({role["id"] for role in roles}))
        self.assertEqual("73aeb772-d16d-5e0f-bcdb-02ec82d0a9c4", _by_code(roles)["GM"]["id"])
        self.assertEqual("Depo / Sevk", _by_code(roles)["DEPO"]["name"])
        self.assertEqual(["id", "code", "name", "permissions"], list(roles[0].keys()))
        administrator = json.loads(_run("--csv", str(FIXTURE), "--system-administrator-role")[1])
        self.assertEqual(tool.role_id("SYSTEM_ADMINISTRATOR"), administrator["id"])

    def test_a_sys_y_column_when_present_is_the_backup_role(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            lines = FIXTURE.read_text(encoding="utf-8-sig").splitlines()
            header = lines[0].replace(",SYS,", ",SYS,SYS-Y,")
            body = []
            for line in lines[1:]:
                cells = line.split(",")
                index = lines[0].split(",").index("SYS")
                extra = "IK" if cells[0] == "identity.access.approve" else ("+" if cells[0] == "sentetik.alpha.read" else "")
                body.append(",".join(cells[: index + 1] + [extra] + cells[index + 1:]))
            path = Path(directory) / "with_backup.csv"
            path.write_text("\n".join([header] + body) + "\n", encoding="utf-8-sig")
            _, roles = tool.build(path)
            self.assertEqual(["identity.access.approve", "sentetik.alpha.read"], _by_code(roles)[tool.BACKUP_CODE]["permissions"])

    def test_unknown_cells_duplicates_missing_columns_and_forbidden_permissions_are_refused(self) -> None:
        source = FIXTURE.read_text(encoding="utf-8-sig")
        cases = {
            "unknown-cell": source.replace("sentetik.delta.read,sentetik,hayır,hayır,+", "sentetik.delta.read,sentetik,hayır,hayır,X"),
            "duplicate": source + source.splitlines()[1] + "\n",
            "missing-column": source.replace(",MUHM,", ",MUHX,"),
            "first-admin": source.replace("sentetik.delta.read", "identity.company-setup.first-admin.assign"),
            "companies-open": source.replace("organization.companies.open,sentetik,hayır,hayır,",
                                             "organization.companies.open,sentetik,hayır,hayır,+"),
        }
        with tempfile.TemporaryDirectory() as directory:
            for name, text in cases.items():
                path = Path(directory) / f"{name}.csv"
                path.write_text(text, encoding="utf-8-sig")
                code, out, err = _run("--csv", str(path))
                self.assertEqual(1, code, name)
                self.assertEqual("", out, name)
                self.assertIn("refused", err, name)
        self.assertEqual(2, _run("--unknown")[0])


class RealCsvTests(unittest.TestCase):
    def test_every_emitted_permission_is_in_the_backend_catalogue(self) -> None:
        administrator, roles = tool.build(tool.DEFAULT_CSV)
        emitted = set(administrator["permissions"]) | {p for role in roles for p in role["permissions"]}
        self.assertEqual(set(), emitted - _catalogue())
        self.assertNotIn(tool.ACCESS_APPROVE, administrator["permissions"])
        backup = _by_code(roles)[tool.BACKUP_CODE]
        self.assertNotIn(tool.ROLES_MANAGE, backup["permissions"])
        self.assertIn(tool.ACCESS_APPROVE, backup["permissions"])
        for role in roles:
            self.assertNotIn(tool.COMPANIES_OPEN, role["permissions"], role["code"])
            self.assertTrue(role["permissions"], role["code"])


if __name__ == "__main__":
    unittest.main()
