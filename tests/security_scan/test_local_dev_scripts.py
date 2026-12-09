"""Pins the one-command local development start (P1-4 of the 8 December 2026 code architecture review).

tools/dev.sh and tools/dev.ps1 generate the local cursor signing keys and the synthetic Product issuer into the
developer's untracked .env; infra/docker-compose.dev.yml passes them to the Development API. The committed files
must hold no real value: .env.example only CHANGE_ME placeholders, the overlay only required ``${…:?}`` references,
and the RCSI change must stay limited to the local compose SQL Server's development database.
"""
from __future__ import annotations

import re
import unittest
from pathlib import Path

REPOSITORY_ROOT = Path(__file__).resolve().parents[2]
OVERLAY = REPOSITORY_ROOT / "infra" / "docker-compose.dev.yml"
BASE_COMPOSE = REPOSITORY_ROOT / "infra" / "docker-compose.yml"
DEV_SH = REPOSITORY_ROOT / "tools" / "dev.sh"
DEV_PS1 = REPOSITORY_ROOT / "tools" / "dev.ps1"
ENV_EXAMPLE = REPOSITORY_ROOT / ".env.example"
IDENTITY_SEED = REPOSITORY_ROOT / "src" / "backend" / "GoymenERP.Api" / "Seed" / "identity-seed.json"
SYNTHETIC_ISSUER_INDEX = 5

LOCAL_KEYS = [
    "Inventory__StockPositionCursorSigningKeyBase64",
    "Counterparty__CursorSigningKey",
    "ProductRuntime__CursorSigningKeyBase64",
    "ProductRuntime__IssuerLocalUserId",
    "ProductRuntime__IssuerExternalIdentityId",
]
UUID = re.compile(r"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")
BASE64_KEY = re.compile(r"[A-Za-z0-9+/]{40,}={0,2}")


def read(path: Path) -> str:
    return path.read_text(encoding="utf-8")


class LocalDevScriptTests(unittest.TestCase):
    def test_overlay_requires_every_local_key_and_holds_no_value(self) -> None:
        overlay = read(OVERLAY)
        required = sorted(set(re.findall(r"\$\{([A-Za-z_][A-Za-z0-9_]*):\?", overlay)))
        self.assertEqual(required, sorted(LOCAL_KEYS))
        self.assertIsNone(UUID.search(overlay), "the overlay must not commit an issuer id")
        self.assertIsNone(BASE64_KEY.search(overlay), "the overlay must not commit a signing key")
        for line in overlay.splitlines():
            stripped = line.strip()
            if stripped.startswith(tuple(LOCAL_KEYS)):
                self.assertRegex(stripped, r":\s*\$\{[A-Za-z0-9_]+:\?")

    def test_synthetic_issuer_has_no_role_assignment_or_sign_in_identity(self) -> None:
        overlay = read(OVERLAY)
        self.assertNotIn("IdentitySeed__Roles", overlay)
        self.assertNotIn("IdentitySeed__Assignments", overlay)
        self.assertNotIn("BootstrapIdentity__Users", overlay)
        self.assertNotIn("ProductMaster", overlay)

    def test_synthetic_issuer_index_appends_after_the_base_seed_users(self) -> None:
        import json
        users = json.loads(IDENTITY_SEED.read_text(encoding="utf-8"))["IdentitySeed"]["Users"]
        self.assertEqual(len(users), SYNTHETIC_ISSUER_INDEX,
                         "infra/docker-compose.dev.yml must append the issuer after the base seed users")
        indices = set(re.findall(r"IdentitySeed__Users__(\d+)__", read(OVERLAY)))
        self.assertEqual(indices, {str(SYNTHETIC_ISSUER_INDEX)})

    def test_no_password_on_a_command_line_and_down_uses_the_base_file(self) -> None:
        for path in (DEV_SH, DEV_PS1):
            with self.subTest(script=path.name):
                text = read(path)
                self.assertNotIn(" -P ", text)
                self.assertIn("SQLCMDPASSWORD=", text)
                down_lines = [line for line in text.splitlines()
                              if line.rstrip().endswith(" down") and "docker compose" in line]
                self.assertEqual(len(down_lines), 1)
                self.assertIn("infra/docker-compose.yml", down_lines[0])
                self.assertNotIn("docker-compose.dev.yml", down_lines[0])
        self.assertIn("#Requires -Version 7.3", read(DEV_PS1))

    def test_base_compose_is_unchanged_by_the_dev_keys(self) -> None:
        base = read(BASE_COMPOSE)
        for key in LOCAL_KEYS:
            self.assertNotIn(key, base)

    def test_both_scripts_generate_every_local_key_and_commit_none(self) -> None:
        shell = read(DEV_SH)
        powershell = read(DEV_PS1)
        for key in LOCAL_KEYS + ["MSSQL_SA_PASSWORD"]:
            with self.subTest(key=key):
                self.assertRegex(shell, rf"(?m)^ensure_env_value {key} random_[a-z0-9]+$")
                self.assertRegex(powershell, rf"(?m)^Confirm-EnvValue '{key}' \{{ New-Random[A-Za-z0-9]+ \}}$")
        for script in (shell, powershell):
            self.assertIsNone(UUID.search(script))
            self.assertIsNone(BASE64_KEY.search(script))

    def test_env_example_holds_only_placeholders_for_the_local_keys(self) -> None:
        values = dict(
            line.split("=", 1) for line in read(ENV_EXAMPLE).splitlines()
            if line and not line.startswith("#") and "=" in line
        )
        for key in LOCAL_KEYS:
            with self.subTest(key=key):
                self.assertIn(key, values)
                self.assertTrue(values[key].startswith("CHANGE_ME"), values[key])

    def test_rcsi_is_switched_on_only_inside_the_local_compose_sql_server(self) -> None:
        for path in (DEV_SH, DEV_PS1):
            with self.subTest(script=path.name):
                text = read(path)
                self.assertEqual(text.count("SET READ_COMMITTED_SNAPSHOT ON"), 1)
                self.assertIn("exec -T sqlserver", text)
                self.assertRegex(text, r"(?m)^\$?(DATABASE|Database) ?= ?['\"]GoymenErp['\"]$")
                self.assertNotIn("DB_CONNECTION_STRING", text)


if __name__ == "__main__":
    unittest.main()
