"""Exercise the read-only promotion decision without network or deployment credentials."""

from contextlib import redirect_stdout
from io import StringIO
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import release_checks as ci


class ReleaseTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.out = Path(temp.name) / "output"
        self.enterContext(patch.dict(os.environ, {
            "GITHUB_EVENT_NAME": "release", "GITHUB_SHA": "a" * 40,
            "GITHUB_REPOSITORY_ID": "101", "GITHUB_OUTPUT": str(self.out),
            "RELEASE_TAG": "v1.2.3", "RELEASE_ID": "1234",
        }))
        self.enterContext(redirect_stdout(StringIO()))
        self.run_data = dict(id=11, status="completed", conclusion="success", run_attempt=1,
                             event="push", head_branch="main", head_sha="a" * 40,
                             path=".github/workflows/ci-cd.yml", repository={"id": 101},
                             head_repository={"id": 101})
        self.source = dict(id=11, head_branch="main", head_sha="a" * 40,
                           repository_id=101, head_repository_id=101)
        self.artifact = dict(id=22, name="linux-x64-build", workflow_run=self.source, expired=False,
                             size_in_bytes=100, digest="sha256:" + "f" * 64)
        self.job = dict(name="Test", status="completed", conclusion="success")
        self.api = self.enterContext(patch.object(ci, "api", side_effect=self.response))
        self.enterContext(patch.object(ci.time, "sleep", side_effect=AssertionError("unexpected poll")))

    def response(self, path, **params):
        if path == "workflows/ci-cd.yml/runs":
            self.assertEqual(params["head_sha"], os.environ["GITHUB_SHA"])
            return {"workflow_runs": [self.run_data]}
        if path == "runs/11/jobs":
            return {"jobs": [self.job]}
        if path == "runs/11/artifacts":
            self.assertEqual(params["name"], "linux-x64-build")
            return {"total_count": 1, "artifacts": [self.artifact]}
        self.fail(path)

    def plan(self, event):
        self.out.write_text("")
        with patch.dict(os.environ, GITHUB_EVENT_NAME=event), patch.object(ci, "version", return_value="1.2.3"):
            ci.plan()
        fields = dict(line.split("=", 1) for line in self.out.read_text().splitlines())
        return {p["rid"] for p in json.loads(fields.pop("platforms"))}, fields

    def test_fresh_validation_on_pr_push_and_manual_runs(self):
        for event in ("pull_request", "push", "workflow_dispatch"):
            platforms, fields = self.plan(event)
            self.assertEqual(fields, {})
            self.assertEqual(platforms, {"linux-x64", "linux-arm64", "win-x64", "win-x86", "osx-x64", "osx-arm64"})
        self.api.assert_not_called()

    def test_success_reuses_the_exact_run_and_only_the_linux_x64_artifact(self):
        platforms, fields = self.plan("release")
        self.assertEqual(fields, {"run": "11", "artifact": "22"})
        self.assertEqual(platforms, {"linux-arm64", "win-x64", "win-x86", "osx-x64", "osx-arm64"})

    def test_untrusted_runs_and_nonpassing_tests_require_a_fresh_build(self):
        for change in (dict(event="pull_request"), dict(head_branch="develop"), dict(head_sha="b" * 40),
                       dict(path="other.yml"), dict(repository={"id": 404}), dict(head_repository=None),
                       dict(head_repository={"id": 404}), dict(conclusion="failure"), dict(run_attempt=2)):
            with self.subTest(change=change), patch.dict(self.run_data, change):
                self.assertIsNone(ci.main_build())
        for result in ("cancelled", "skipped", "failure"):
            with self.subTest(result=result), patch.dict(self.job, conclusion=result):
                self.assertIsNone(ci.main_build())

    def test_wrong_or_expired_artifact_rebuilds_everything(self):
        for data, change in (
            (self.artifact, dict(name="linux-arm64-build")), (self.artifact, dict(expired=True)),
            (self.artifact, dict(size_in_bytes=0)), (self.artifact, dict(digest=None)),
            (self.source, dict(id=12)), (self.source, dict(head_branch="other")),
            (self.source, dict(head_sha="b" * 40)), (self.source, dict(repository_id=202)),
            (self.source, dict(head_repository_id=202)),
        ):
            with self.subTest(change=change), patch.dict(data, change):
                platforms, fields = self.plan("release")
                self.assertEqual(fields, {})
                self.assertEqual(len(platforms), 6)

    def test_wait_for_matching_main_only_and_bound_the_wait(self):
        self.run_data.update(status="in_progress", conclusion=None)
        with patch.object(ci.time, "sleep", side_effect=lambda _: self.run_data.update(
                status="completed", conclusion="success")) as wait:
            self.assertEqual(ci.main_build(), (11, 22))
            wait.assert_called_once()
        self.run_data.update(status="in_progress", conclusion=None)
        with patch.object(ci.time, "monotonic", side_effect=[0, 800]):
            self.assertIsNone(ci.main_build())

    def test_missing_run_and_failed_lookup_do_not_skip_checks(self):
        for response in ({"workflow_runs": []}, ci.subprocess.CalledProcessError(1, "gh")):
            self.api.side_effect = [response]
            self.assertIsNone(ci.main_build())

    def test_tag_and_linux_version_must_agree_with_the_source(self):
        with patch.object(Path, "read_text", return_value='public const string Version = "1.2.3";'):
            self.assertEqual(ci.version(), "1.2.3")
            with patch.dict(os.environ, RELEASE_TAG="v1.2.4"), self.assertRaises(ValueError):
                ci.version()
        with patch.object(ci, "version", return_value="1.2.3"), patch.object(Path, "read_text", return_value="0.0.0-dev"):
            with self.assertRaisesRegex(ValueError, "artifact version"):
                ci.validate_linux()

    def steam_run(self):
        self.run_data.update(event="release", head_branch="v1.2.3", status="waiting", conclusion=None)
        self.job.update(name="Release checks (1234)")
        self.enterContext(patch.object(ci, "version", return_value="1.2.3"))

    def test_steam_can_publish_while_deployment_waits_for_approval(self):
        self.steam_run()
        ci.wait_for_release()

    def test_steam_waits_for_its_release_checks(self):
        self.steam_run()
        self.job.update(status="queued", conclusion=None)
        with patch.object(ci.time, "sleep", side_effect=lambda _: self.job.update(
                status="completed", conclusion="success")) as wait:
            ci.wait_for_release()
            wait.assert_called_once()

    def test_steam_refuses_a_different_tag_commit_release_or_unsuccessful_gate(self):
        self.steam_run()
        for data, change in (
            (self.run_data, dict(head_sha="c" * 40)), (self.run_data, dict(head_branch="v1.2.0")),
            (self.run_data, dict(event="pull_request")), (self.job, dict(name="Release checks (1235)")),
            (self.job, dict(conclusion="failure")), (self.job, dict(conclusion="skipped")),
            (self.job, dict(conclusion="cancelled")),
        ):
            with self.subTest(change=change), patch.dict(data, change), self.assertRaises(ValueError):
                with patch.object(ci.time, "sleep", return_value=None), patch.object(
                        ci.time, "monotonic", side_effect=[0, 1, 1800]):
                    ci.wait_for_release()
