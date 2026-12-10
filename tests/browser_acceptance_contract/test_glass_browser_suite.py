import json
import pathlib
import sys
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "tools"))

import validate_browser_acceptance as validator  # noqa: E402


class GlassBrowserSuiteContractTests(unittest.TestCase):
    """Premium Glass A-PG3 (SINAN-CEVAP #1189, 10 Dec 2026): the `glass` browser suite."""

    def test_glass_has_one_exact_runner_on_the_list_only_host_and_is_read_only(self):
        package = json.loads((ROOT / "tests/e2e/package.json").read_text(encoding="utf-8"))
        self.assertEqual("playwright test --config playwright.glass-pg3.config.ts", package["scripts"]["browser:glass:ci"])
        self.assertIn("glass", validator.SUITES)
        self.assertIn("glass", validator.READ_ONLY_SUITES)
        self.assertEqual("c01-list-only", validator.profile_of("glass"))

    def test_axe_is_a_pinned_test_only_dependency_of_the_browser_package_alone(self):
        package = json.loads((ROOT / "tests/e2e/package.json").read_text(encoding="utf-8"))
        self.assertEqual("4.14.1", package["devDependencies"]["@axe-core/playwright"])
        erp = json.loads((ROOT / "src/frontend/goymen-erp-web/package.json").read_text(encoding="utf-8"))
        for section in ("dependencies", "devDependencies"):
            self.assertFalse(any("axe" in name for name in erp.get(section, {})), section)

    def test_glass_config_honours_the_suite_contract_and_the_spec_scans_three_states(self):
        config = (ROOT / "tests/e2e/playwright.glass-pg3.config.ts").read_text(encoding="utf-8")
        for variable in ("BROWSER_E2E_ARTIFACTS_DIR", "BROWSER_E2E_JUNIT_FILE", "BROWSER_E2E_AUTHORIZED_BASE_URL"):
            self.assertIn(f"required('{variable}')", config)
        self.assertIn("retries: 0", config)
        self.assertIn("trace: 'off'", config)
        spec = (ROOT / "tests/e2e/glass-pg3/specs/glass-pg3.spec.ts").read_text(encoding="utf-8")
        self.assertIn("import AxeBuilder from '@axe-core/playwright'", spec)
        self.assertIn("['default', 'glass', 'reduced-transparency']", spec)
        self.assertIn("prefers-reduced-transparency", spec)
        self.assertNotIn("disableRules", spec)
        self.assertRegex(spec, r"expect\(\w+\.violations")
        self.assertIn(".analyze()", spec)


if __name__ == "__main__":
    unittest.main()
