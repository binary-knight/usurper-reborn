"""The required Test job must account for every case, including repeated names."""

from collections import Counter
import contextlib
import io
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import test_groups as groups


class AccountingTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.write("discovery", ["release", "first", "same", "same", "new"])
        self.write("editorial", [["e", "release"]])
        self.write("a", [["1", "first"], ["2", "same"]])
        self.write("b", [["3", "same"]])
        self.write("rest", [["4", "new"]])

    def write(self, name, value):
        (self.root / f"{name}.json").write_text(json.dumps(value))

    def verify(self):
        with patch.dict(os.environ, {}, clear=True), contextlib.redirect_stdout(io.StringIO()):
            groups.verify(self.root)

    def test_equal_display_names_with_distinct_ids_are_preserved(self):
        self.verify()

    def test_missing_group(self):
        (self.root / "rest.json").unlink()
        with self.assertRaises(FileNotFoundError):
            self.verify()

    def test_empty_group(self):
        self.write("b", [])
        with self.assertRaisesRegex(ValueError, "Empty"):
            self.verify()

    def test_duplicate_across_groups(self):
        self.write("b", [["2", "same"]])
        with self.assertRaisesRegex(ValueError, "duplicate"):
            self.verify()

    def test_same_count_but_one_case_replaced(self):
        self.write("rest", [["4", "same"]])
        with self.assertRaisesRegex(ValueError, "Missing 1 cases, unexpected 1"):
            self.verify()

    def test_missing_case(self):
        self.write("a", [["2", "same"]])
        with self.assertRaisesRegex(ValueError, "Missing 1"):
            self.verify()

    def test_failed_skipped_and_empty_results(self):
        path = self.root / "cases.trx"
        for outcome in ("Failed", "NotExecuted", "Aborted"):
            with self.subTest(outcome=outcome):
                path.write_text(f'<TestRun><UnitTestResult testId="1" testName="t" outcome="{outcome}"/></TestRun>')
                with self.assertRaisesRegex(ValueError, "outcome"):
                    groups.results(path)
        path.write_text("<TestRun/>")
        with self.assertRaisesRegex(ValueError, "Empty"):
            groups.results(path)

    def test_trx_escapes_supplementary_characters_in_parameter_values(self):
        self.assertEqual(groups.fingerprint("test(\U00010400)"), groups.fingerprint(r"test(\ud801\udc00)"))

    def test_remainder_is_the_complement_of_all_positive_selections(self):
        included = [term for group in groups.GROUPS for term in groups.expression(group).split("|")]
        self.assertEqual(len(included), len(set(included)))
        excluded = groups.expression("rest").split("&")
        self.assertEqual(Counter(excluded), Counter(term.replace("~", "!~") for term in included))
