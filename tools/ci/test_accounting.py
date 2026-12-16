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

    def test_only_a_verified_release_can_skip_testing(self):
        needs = {"plan": {"result": "success", "outputs": {"verified-run": "123"}},
                 "prepare-tests": {"result": "skipped"}, "test-group": {"result": "skipped"}}
        self.assertIn("123", groups.verify_job(needs, "release", self.root))
        for event in ("pull_request", "push", "workflow_dispatch"):
            with self.assertRaises(ValueError):
                groups.verify_job(needs, event, self.root)
        needs["plan"]["result"] = "failure"
        with self.assertRaises(ValueError):
            groups.verify_job(needs, "release", self.root)

    def test_missing_or_unsuccessful_jobs_cannot_pass_the_gate(self):
        needs = {"plan": {"result": "success", "outputs": {}},
                 "prepare-tests": {"result": "success"}, "test-group": {"result": "success"}}
        for key in ("prepare-tests", "test-group"):
            for status in ("cancelled", "skipped", "failure"):
                with self.subTest(key=key, status=status), self.assertRaises(ValueError):
                    groups.verify_job({**needs, key: {"result": status}}, "release", self.root)
        with contextlib.redirect_stdout(io.StringIO()):
            self.assertIn("5 discovered cases", groups.verify_job(needs, "release", self.root))
        self.write("b", [])
        with self.assertRaises(ValueError), contextlib.redirect_stdout(io.StringIO()):
            groups.verify_job(needs, "pull_request", self.root)
