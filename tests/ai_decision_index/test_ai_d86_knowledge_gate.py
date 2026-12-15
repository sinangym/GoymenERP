"""AI-D86 gate, run inside the CI step "AI knowledge base integrity preflight".

That step already runs ``unittest discover -s tests/ai_decision_index``. Through the ``load_tests`` protocol this module
adds two sibling suites to it, so AI-D86 reaches CI without touching the pinned workflow job bodies:

* ``tests/ai_release_knowledge``: the committed release-note package must be current (a new ``RK-*.md`` note without a
  regenerated package turns CI red);
* ``tests/ai_knowledge_coverage``: a new screen or endpoint needs a ``docs/release-knowledge/KAPSAM.csv`` row naming
  its release note and its AI tool (or ``-``).
"""

from __future__ import annotations

import unittest
from pathlib import Path

TESTS_ROOT = Path(__file__).resolve().parents[1]
GATED_SUITES = ("ai_release_knowledge", "ai_knowledge_coverage")


def _gated_suite(name: str) -> unittest.TestSuite:
    # A FRESH loader on purpose: on Python <= 3.12 TestLoader.discover does not restore ``_top_level_dir``, so a nested
    # discover on the outer loader breaks the outer discovery of this directory ("Path must be within the project").
    directory = TESTS_ROOT / name
    return unittest.TestLoader().discover(start_dir=str(directory), pattern="test_*.py", top_level_dir=str(directory))


def load_tests(loader: unittest.TestLoader, tests: unittest.TestSuite, pattern: str | None) -> unittest.TestSuite:
    suite = unittest.TestSuite([tests])
    for name in GATED_SUITES:
        suite.addTests(_gated_suite(name))
    return suite


def _flatten(suite: unittest.TestSuite) -> list[unittest.TestCase]:
    cases: list[unittest.TestCase] = []
    for item in suite:
        cases.extend(_flatten(item) if isinstance(item, unittest.TestSuite) else [item])
    return cases


class GateWiringTests(unittest.TestCase):
    def test_gated_suites_exist_and_are_not_empty(self) -> None:
        for name in GATED_SUITES:
            with self.subTest(suite=name):
                self.assertTrue((TESTS_ROOT / name).is_dir())
                self.assertGreater(_gated_suite(name).countTestCases(), 0)

    def test_ci_discovery_of_this_directory_loads_every_suite_without_import_failure(self) -> None:
        # Same call as the CI step, with ONE loader: a nested discover that leaks ``_top_level_dir`` (Python <= 3.12)
        # shows up here as a failed-import placeholder instead of the decision index tests.
        loader = unittest.TestLoader()
        suite = loader.discover(start_dir=str(Path(__file__).resolve().parent), pattern="test_*.py")
        cases = _flatten(suite)
        self.assertEqual([], loader.errors)
        failed = [case.id() for case in cases if "_FailedTest" in type(case).__name__ or case.id().startswith("unittest.loader")]
        self.assertEqual([], failed)
        modules = {case.id().split(".")[0] for case in cases}
        for expected in ("test_generate_ai_decision_index", "test_check_ai_knowledge_coverage",
                         "test_generate_ai_release_knowledge", "test_ai_d86_knowledge_gate"):
            self.assertIn(expected, modules)


if __name__ == "__main__":
    unittest.main()
