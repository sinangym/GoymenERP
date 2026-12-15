"""AI-D86 knowledge coverage gate: a new screen or endpoint without a release note / tool row turns CI red."""

from __future__ import annotations

import hashlib
import importlib.util
import io
import json
import sys
import tempfile
import unittest
from contextlib import redirect_stderr, redirect_stdout
from pathlib import Path

REPOSITORY_ROOT = Path(__file__).resolve().parents[2]
_SPEC = importlib.util.spec_from_file_location(
    "goymen_check_ai_knowledge_coverage", REPOSITORY_ROOT / "tools" / "check_ai_knowledge_coverage.py"
)
assert _SPEC is not None and _SPEC.loader is not None
CHECKER = importlib.util.module_from_spec(_SPEC)
sys.modules[_SPEC.name] = CHECKER
_SPEC.loader.exec_module(CHECKER)


class CommittedTreeTests(unittest.TestCase):
    def test_committed_tree_passes(self) -> None:
        self.assertEqual([], CHECKER.check(REPOSITORY_ROOT))

    def test_committed_baseline_is_sorted_unique_and_pinned(self) -> None:
        text = (REPOSITORY_ROOT / CHECKER.BASELINE_PATH).read_bytes()
        self.assertEqual(CHECKER.EXPECTED_BASELINE_SHA256, hashlib.sha256(text).hexdigest())
        items = [line for line in text.decode("utf-8").split("\n") if line and not line.startswith("#")]
        self.assertEqual(CHECKER.EXPECTED_BASELINE_COUNT, len(items))
        self.assertEqual(sorted(set(items)), items)


class SyntheticTreeTests(unittest.TestCase):
    def setUp(self) -> None:
        self._directory = tempfile.TemporaryDirectory()
        self.root = Path(self._directory.name)
        self.addCleanup(self._directory.cleanup)
        self._write_openapi({"/api/v1/a": ["get"]})
        self._write(CHECKER.FRONTEND_ROOT + "/sales/OldPage.tsx", "export {}\n")
        self._write(CHECKER.FRONTEND_ROOT + "/sales/OldPage.test.tsx", "export {}\n")
        self._write(CHECKER.NOTES_DIRECTORY + "/RK-SALES-NEW.md", "---\n---\n")
        self._write(CHECKER.TOOL_CATALOG_PATH, json.dumps({"tools": [{"toolId": "sales.new.v1"}]}))
        self._write(CHECKER.COVERAGE_PATH, "tur,anahtar,not_kimligi,arac\n")
        self._freeze_baseline()

    def _write(self, relative: str, text: str) -> None:
        path = self.root / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8")

    def _write_openapi(self, paths: dict[str, list[str]]) -> None:
        document = {"paths": {path: {method: {} for method in methods} for path, methods in paths.items()}}
        self._write(CHECKER.OPENAPI_PATH, json.dumps(document))

    def _freeze_baseline(self) -> None:
        text = CHECKER.baseline_text(CHECKER.inventory(self.root))
        self._write(CHECKER.BASELINE_PATH, text)
        self._patch("EXPECTED_BASELINE_SHA256", hashlib.sha256(text.encode("utf-8")).hexdigest())
        self._patch("EXPECTED_BASELINE_COUNT", text.count("\n") - 2)

    def _patch(self, name: str, value: object) -> None:
        original = getattr(CHECKER, name)
        setattr(CHECKER, name, value)
        self.addCleanup(setattr, CHECKER, name, original)

    def test_baseline_only_tree_passes_and_test_files_are_not_screens(self) -> None:
        self.assertEqual([], CHECKER.check(self.root))
        self.assertEqual(["ekran sales/OldPage.tsx", "uc-nokta GET /api/v1/a"], CHECKER.inventory(self.root))

    def test_new_endpoint_without_row_fails(self) -> None:
        self._write_openapi({"/api/v1/a": ["get"], "/api/v1/b": ["post"]})
        errors = CHECKER.check(self.root)
        self.assertEqual(1, len(errors))
        self.assertIn("AI-D86", errors[0])
        self.assertIn("uc-nokta POST /api/v1/b", errors[0])

    def test_new_screen_without_row_fails(self) -> None:
        self._write(CHECKER.FRONTEND_ROOT + "/sales/NewPage.tsx", "export {}\n")
        errors = CHECKER.check(self.root)
        self.assertEqual(1, len(errors))
        self.assertIn("ekran sales/NewPage.tsx", errors[0])

    def test_new_items_with_rows_pass(self) -> None:
        self._write_openapi({"/api/v1/a": ["get"], "/api/v1/b": ["post"]})
        self._write(CHECKER.FRONTEND_ROOT + "/sales/NewPage.tsx", "export {}\n")
        self._write(
            CHECKER.COVERAGE_PATH,
            "tur,anahtar,not_kimligi,arac\n"
            "uc-nokta,POST /api/v1/b,RK-SALES-NEW,sales.new.v1\n"
            "ekran,sales/NewPage.tsx,RK-SALES-NEW,-\n",
        )
        self.assertEqual([], CHECKER.check(self.root))

    def test_unknown_note_and_tool_fail(self) -> None:
        self._write_openapi({"/api/v1/a": ["get"], "/api/v1/b": ["post"]})
        self._write(CHECKER.COVERAGE_PATH, "tur,anahtar,not_kimligi,arac\nuc-nokta,POST /api/v1/b,RK-YOK,yok.v1\n")
        errors = CHECKER.check(self.root)
        self.assertEqual(2, len(errors))
        self.assertTrue(any("RK-YOK" in error for error in errors))
        self.assertTrue(any("yok.v1" in error for error in errors))

    def test_stale_duplicate_and_malformed_rows_fail(self) -> None:
        self._write(
            CHECKER.COVERAGE_PATH,
            "tur,anahtar,not_kimligi,arac\n"
            "uc-nokta,DELETE /api/v1/gone,RK-SALES-NEW,-\n"
            "uc-nokta,DELETE /api/v1/gone,RK-SALES-NEW,-\n"
            "sayfa,x,RK-SALES-NEW,-\n"
            "ekran,,RK-SALES-NEW,-\n",
        )
        errors = CHECKER.check(self.root)
        self.assertTrue(any("artık yok" in error for error in errors))
        self.assertTrue(any("ikinci kez" in error for error in errors))
        self.assertTrue(any("tür 'sayfa'" in error for error in errors))
        self.assertTrue(any("dört dolu" in error for error in errors))

    def test_routed_non_page_module_lower_case_page_and_jsx_are_screens(self) -> None:
        self._write(
            CHECKER.FRONTEND_ROOT + "/sales/salesRoutes.tsx",
            "import type { RouteObject } from 'react-router'\n"
            "import { NewPanel } from './NewPanel'\n"
            "import { helper } from '../shell/helper'\n",
        )
        self._write(CHECKER.FRONTEND_ROOT + "/sales/NewPanel.tsx", "export {}\n")
        self._write(CHECKER.FRONTEND_ROOT + "/sales/Lowerpage.tsx", "export {}\n")
        self._write(CHECKER.FRONTEND_ROOT + "/sales/OtherPage.jsx", "export {}\n")
        self._write(CHECKER.FRONTEND_ROOT + "/sales/NewPanel.test.tsx", "export {}\n")
        errors = "\n".join(CHECKER.check(self.root))
        for item in ("ekran sales/NewPanel.tsx", "ekran sales/Lowerpage.tsx", "ekran sales/OtherPage.jsx"):
            self.assertIn(item, errors)
        self.assertNotIn("salesRoutes.tsx", errors)
        self.assertNotIn("NewPanel.test.tsx", errors)

    def test_parent_folder_route_import_and_pages_suffix_are_screens(self) -> None:
        self._write(
            CHECKER.FRONTEND_ROOT + "/shell/logisticsRoutes.tsx",
            "import { DeliveryPanel } from '../logistics/DeliveryPanel'\n"
            "import { Outside } from '../../outside/Outside'\n",
        )
        self._write(CHECKER.FRONTEND_ROOT + "/logistics/DeliveryPanel.tsx", "export {}\n")
        self._write(CHECKER.FRONTEND_ROOT + "/logistics/DeliveryPages.tsx", "export {}\n")
        self._write("src/frontend/goymen-erp-web/outside/Outside.tsx", "export {}\n")
        errors = "\n".join(CHECKER.check(self.root))
        self.assertIn("ekran logistics/DeliveryPanel.tsx", errors)
        self.assertIn("ekran logistics/DeliveryPages.tsx", errors)
        self.assertNotIn("Outside", errors)

    def test_shell_router_and_ts_route_tables_are_scanned(self) -> None:
        self._write(
            CHECKER.FRONTEND_ROOT + "/shell/router.tsx",
            "import { createBrowserRouter, type RouteObject } from 'react-router'\n"
            "import { ShellHome } from './ShellHome'\n"
            "import { financeRoutes } from '../finance/financeRoutes'\n",
        )
        self._write(CHECKER.FRONTEND_ROOT + "/shell/ShellHome.tsx", "export {}\n")
        self._write(
            CHECKER.FRONTEND_ROOT + "/finance/financeRoutes.ts",
            "import { InvoicePanel } from './InvoicePanel'\n",
        )
        self._write(CHECKER.FRONTEND_ROOT + "/finance/InvoicePanel.tsx", "export {}\n")
        errors = "\n".join(CHECKER.check(self.root))
        self.assertIn("ekran shell/ShellHome.tsx", errors)
        self.assertIn("ekran finance/InvoicePanel.tsx", errors)
        self.assertNotIn("router.tsx", errors)
        self.assertNotIn("financeRoutes", errors)

    def test_lazy_reexport_extension_and_index_imports_are_screens(self) -> None:
        self._write(
            CHECKER.FRONTEND_ROOT + "/sales/salesRoutes.tsx",
            "const Lazy = lazy(() => import('./LazyPanel'))\n"
            "export { ReExported } from './ReExported'\n"
            "export * from './StarPanel'\n"
            "export type { OnlyType } from './OnlyType'\n"
            "import { WithExt } from './WithExt.tsx'\n"
            "import { Folder } from './folder'\n",
        )
        for name in ("LazyPanel", "ReExported", "StarPanel", "OnlyType", "WithExt", "folder/index"):
            self._write(CHECKER.FRONTEND_ROOT + f"/sales/{name}.tsx", "export {}\n")
        errors = "\n".join(CHECKER.check(self.root))
        for name in ("LazyPanel", "ReExported", "StarPanel", "WithExt", "folder/index"):
            self.assertIn(f"ekran sales/{name}.tsx", errors)
        self.assertNotIn("OnlyType", errors)

    def test_empty_or_malformed_paths_fail_closed(self) -> None:
        for document in ({"paths": {}}, {"paths": []}, {"paths": {"/api/v1/a": ["get"]}}):
            self._write(CHECKER.OPENAPI_PATH, json.dumps(document))
            with self.subTest(document=document), self.assertRaises(CHECKER.CoverageError):
                CHECKER.check(self.root)

    def test_every_http_method_counts_and_unknown_path_item_key_fails_closed(self) -> None:
        self._write_openapi({"/api/v1/a": ["get", "head", "options", "trace"]})
        errors = "\n".join(CHECKER.check(self.root))
        for item in ("HEAD /api/v1/a", "OPTIONS /api/v1/a", "TRACE /api/v1/a"):
            self.assertIn(item, errors)
        self._write_openapi({"/api/v1/a": ["get", "POST"]})
        with self.assertRaises(CHECKER.CoverageError):
            CHECKER.check(self.root)
        self._write_openapi({"/api/v1/a": ["get", "parameters", "x-goymen"]})
        self.assertEqual([], CHECKER.check(self.root))

    def test_grown_baseline_breaks_the_pin(self) -> None:
        path = self.root / CHECKER.BASELINE_PATH
        path.write_text(path.read_text(encoding="utf-8") + "uc-nokta POST /api/v1/sneaked\n", encoding="utf-8")
        errors = CHECKER.check(self.root)
        self.assertTrue(any("sabitlenmiş özet" in error for error in errors))

    def test_main_exit_codes(self) -> None:
        with redirect_stdout(io.StringIO()):
            self.assertEqual(0, CHECKER.main([], root=self.root))
        self._write(CHECKER.FRONTEND_ROOT + "/sales/NewPage.tsx", "export {}\n")
        with redirect_stderr(io.StringIO()) as stderr:
            self.assertEqual(1, CHECKER.main([], root=self.root))
        self.assertIn("AI-D86", stderr.getvalue())


if __name__ == "__main__":
    unittest.main()
