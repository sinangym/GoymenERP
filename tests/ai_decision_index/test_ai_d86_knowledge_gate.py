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


def load_tests(loader: unittest.TestLoader, tests: unittest.TestSuite, pattern: str | None) -> unittest.TestSuite:
    suite = unittest.TestSuite([tests])
    for name in GATED_SUITES:
        directory = TESTS_ROOT / name
        suite.addTests(loader.discover(start_dir=str(directory), pattern="test_*.py", top_level_dir=str(directory)))
    return suite


class GateWiringTests(unittest.TestCase):
    def test_gated_suites_exist_and_are_not_empty(self) -> None:
        loader = unittest.TestLoader()
        for name in GATED_SUITES:
            directory = TESTS_ROOT / name
            with self.subTest(suite=name):
                self.assertTrue(directory.is_dir())
                found = loader.discover(start_dir=str(directory), pattern="test_*.py", top_level_dir=str(directory))
                self.assertGreater(found.countTestCases(), 0)


if __name__ == "__main__":
    unittest.main()
