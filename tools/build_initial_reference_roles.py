"""Builds the role blocks of the initial reference setup file from the approved role draft CSV.

Sinan 2026-12-06 (Issue #1189 7464560189, "kurulum dosyası yolu"): the approved role catalogue is loaded by
`setup initial-reference --file <json> [--apply]` through the optional `roles` list of the
`goymenerp.initial-reference.v1` file. This tool turns `docs/delivery/ROL_YETKI_TASLAGI_v1.csv` into that list
deterministically, so re-runs on the same CSV are byte-identical.

Rules:
- A role column grants a permission when its cell is '+' or 'K'. An 'IK' cell grants it only in the columns of
  IK_INCLUDED_COLUMNS (ROL-D43/ROL-D44); in every other column 'IK' is excluded until the CSV marks it '+'/'K'.
  Any other non-empty cell value is refused (fail closed).
- SYS split (ROL-D34, ROL-D43): the System Administrator stays the separate `systemAdministratorRole` block and is the
  SYS column without `identity.access.approve`. When the CSV has no SYS-Y column, the System Administrator Backup is
  the SYS column without `identity.roles.manage` (it keeps `identity.access.approve`). When the CSV has a SYS-Y column,
  the backup is that column (Uygulama ayrıntısı (geri alınabilir): SYS-Y follows the SYS 'IK' rule, being a split of it).
- Role ids are UUIDv5 of a fixed namespace and the role code; names are the approved Turkish names.
- A role that would carry the first-administrator selection permission (KIM-D56), or a catalogue role that would carry
  company opening (ROL-D39), or an empty role, is refused: the setup command would refuse the file anyway.

Usage (prints JSON to stdout; nothing is written):
  python3 -I -S -B tools/build_initial_reference_roles.py [--csv PATH] [--system-administrator-role]

Without a flag it prints the `roles` array. With `--system-administrator-role` it prints the
`systemAdministratorRole` object instead. Exit codes: 0 printed, 1 refused, 2 usage.
"""

from __future__ import annotations

import csv
import json
import sys
import uuid
from pathlib import Path

REPOSITORY_ROOT = Path(__file__).resolve().parents[1]
DEFAULT_CSV = REPOSITORY_ROOT / "docs" / "delivery" / "ROL_YETKI_TASLAGI_v1.csv"

PERMISSION_COLUMN = "izin"
GRANTING_CELLS = frozenset({"+", "K"})
CONDITIONAL_CELL = "IK"
KNOWN_CELLS = frozenset({"", "+", "K", CONDITIONAL_CELL})

# ROL-D43 (SYS split; SYS-Y is a split of SYS) and ROL-D44 (GM, FIN, FINM, MUHM): in these columns an 'IK' cell grants
# the permission. In every other column 'IK' stays excluded until the CSV marks it '+'/'K' by decision.
IK_INCLUDED_COLUMNS = frozenset({"SYS", "SYS-Y", "GM", "FIN", "FINM", "MUHM"})

# Fixed namespace of the role ids. Never change it: the ids are stored in every database loaded with the file.
ROLE_ID_NAMESPACE = uuid.UUID("6f1b2c3d-4e5f-5a6b-8c7d-9e0f1a2b3c4d")

SYSTEM_COLUMN = "SYS"
BACKUP_COLUMN = "SYS-Y"
SYSTEM_ADMINISTRATOR_CODE = "SYSTEM_ADMINISTRATOR"
SYSTEM_ADMINISTRATOR_NAME = "Sistem Yöneticisi"
# Identity's ProductMasterAssignment.BackupRoleCode: the backup role is a product master-data holder (Sinan 2026-12-06).
BACKUP_CODE = "SYSTEM_ADMINISTRATOR_BACKUP"
BACKUP_NAME = "Sistem Yöneticisi Yedeği"

ACCESS_APPROVE = "identity.access.approve"
ROLES_MANAGE = "identity.roles.manage"
FIRST_ADMIN_ASSIGN = "identity.company-setup.first-admin.assign"
COMPANIES_OPEN = "organization.companies.open"

# Business roles in output order: CSV column code -> approved Turkish name. The role code is the column code.
BUSINESS_ROLES: tuple[tuple[str, str], ...] = (
    ("GM", "Genel Müdür"),
    ("SAT", "Satış Temsilcisi"),
    ("SATM", "Satış Müdürü"),
    ("ALM", "Satınalma"),
    ("ALMM", "Satınalma Müdürü"),
    ("OPM", "Operasyon Müdürü"),
    ("DEPO", "Depo / Sevk"),
    ("KNT", "Kantar"),
    ("UPL", "Üretim Planlama"),
    ("UOP", "Üretim Operatörü"),
    ("KAL", "Kalite"),
    ("FIN", "Finans"),
    ("FINM", "Finans Müdürü"),
    ("MUH", "Muhasebe"),
    ("MUHM", "Muhasebe Müdürü"),
)


class RoleSourceError(ValueError):
    """The CSV cannot be turned into an approved role list; nothing was printed."""


def role_id(code: str) -> str:
    return str(uuid.uuid5(ROLE_ID_NAMESPACE, code))


def read_columns(csv_path: Path) -> dict[str, list[str]]:
    """Returns, per role column present in the CSV, the ordinal-sorted permissions the column grants."""
    with csv_path.open("r", encoding="utf-8-sig", newline="") as handle:
        reader = csv.DictReader(handle)
        header = reader.fieldnames or []
        required = [PERMISSION_COLUMN, SYSTEM_COLUMN] + [code for code, _ in BUSINESS_ROLES]
        missing = [name for name in required if name not in header]
        if missing:
            raise RoleSourceError(f"CSV is missing columns: {', '.join(missing)}")
        columns = [code for code, _ in BUSINESS_ROLES] + [SYSTEM_COLUMN]
        if BACKUP_COLUMN in header:
            columns.append(BACKUP_COLUMN)
        granted: dict[str, list[str]] = {column: [] for column in columns}
        seen: set[str] = set()
        for line, row in enumerate(reader, start=2):
            permission = (row.get(PERMISSION_COLUMN) or "").strip()
            if not permission:
                raise RoleSourceError(f"line {line}: empty permission name")
            if permission in seen:
                raise RoleSourceError(f"line {line}: duplicate permission {permission}")
            seen.add(permission)
            for column in columns:
                cell = (row.get(column) or "").strip()
                if cell not in KNOWN_CELLS:
                    raise RoleSourceError(f"line {line}: unknown cell {cell!r} in column {column}")
                if cell in GRANTING_CELLS or (cell == CONDITIONAL_CELL and column in IK_INCLUDED_COLUMNS):
                    granted[column].append(permission)
    return {column: sorted(permissions) for column, permissions in granted.items()}


def _role(code: str, name: str, permissions: list[str], *, catalogue: bool) -> dict[str, object]:
    if not permissions:
        raise RoleSourceError(f"{code}: no permission")
    if FIRST_ADMIN_ASSIGN in permissions:
        raise RoleSourceError(f"{code}: {FIRST_ADMIN_ASSIGN} never enters a role package (KIM-D56)")
    if catalogue and COMPANIES_OPEN in permissions:
        raise RoleSourceError(f"{code}: {COMPANIES_OPEN} is proposed to no role (ROL-D39)")
    return {"id": role_id(code), "code": code, "name": name, "permissions": sorted(permissions)}


def build(csv_path: Path) -> tuple[dict[str, object], list[dict[str, object]]]:
    """Returns (systemAdministratorRole, roles)."""
    columns = read_columns(csv_path)
    system = columns[SYSTEM_COLUMN]
    administrator = _role(SYSTEM_ADMINISTRATOR_CODE, SYSTEM_ADMINISTRATOR_NAME,
                          [permission for permission in system if permission != ACCESS_APPROVE], catalogue=False)
    if BACKUP_COLUMN in columns:
        backup_permissions = columns[BACKUP_COLUMN]
    else:
        backup_permissions = [permission for permission in system if permission != ROLES_MANAGE]
    roles = [_role(code, name, columns[code], catalogue=True) for code, name in BUSINESS_ROLES]
    roles.append(_role(BACKUP_CODE, BACKUP_NAME, backup_permissions, catalogue=True))
    return administrator, roles


def render(value: object) -> str:
    return json.dumps(value, ensure_ascii=False, indent=2) + "\n"


def main(argv: list[str], stdout=sys.stdout, stderr=sys.stderr) -> int:
    csv_path = DEFAULT_CSV
    administrator_only = False
    arguments = list(argv)
    while arguments:
        argument = arguments.pop(0)
        if argument == "--csv" and arguments:
            csv_path = Path(arguments.pop(0))
        elif argument == "--system-administrator-role":
            administrator_only = True
        else:
            stderr.write("usage: build_initial_reference_roles.py [--csv PATH] [--system-administrator-role]\n")
            return 2
    try:
        administrator, roles = build(csv_path)
    except (RoleSourceError, OSError, csv.Error) as failure:
        stderr.write(f"refused: {failure}\n")
        return 1
    stdout.write(render(administrator if administrator_only else roles))
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1:]))
