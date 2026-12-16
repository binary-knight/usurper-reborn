"""Find a matching CI run without trusting branch tips, PR runs or artifact names alone."""

import argparse
import json
import os
from pathlib import Path
import re
import subprocess
import time
from urllib.parse import urlencode


WORKFLOW = ".github/workflows/ci-cd.yml"
LINUX = "linux-x64-build"
PLATFORMS = [
    dict(rid="win-x64", name="Windows x64", artifact="windows-x64-build", platform="windows"),
    dict(rid="win-x86", name="Windows x86", artifact="windows-x86-build", platform="windows"),
    dict(rid="linux-x64", name="Linux x64", artifact=LINUX, platform="linux"),
    dict(rid="linux-arm64", name="Linux ARM64", artifact="linux-arm64-build", platform="linux"),
    dict(rid="osx-x64", name="macOS Intel", artifact="mac-build", platform="macos"),
    dict(rid="osx-arm64", name="macOS ARM64", artifact="mac-arm64-build", platform="macos"),
]


def api(path, **params):
    query = urlencode(params)
    url = f"repos/{os.environ['GITHUB_REPOSITORY']}/actions/{path}"
    return json.loads(subprocess.check_output(["gh", "api", "--method", "GET", f"{url}?{query}"]))


def matching_run(event, ref):
    repo = int(os.environ["GITHUB_REPOSITORY_ID"])
    sha = os.environ["GITHUB_SHA"]
    response = api("workflows/ci-cd.yml/runs", event=event, head_sha=sha, per_page=100)
    matches = [r for r in response["workflow_runs"] if (
        r["event"] == event and r["path"] == WORKFLOW and r["head_branch"] == ref
        and r["head_sha"] == sha and r["repository"]["id"] == repo
        and (r.get("head_repository") or {}).get("id") == repo
    )]
    return max(matches, key=lambda r: r["id"], default=None)


def jobs(run):
    return api(f"runs/{run['id']}/jobs", filter="latest", per_page=100)["jobs"]


def verified_artifact(run):
    # Reject ambiguous results and retries that could mix artifacts from different attempts.
    if run["conclusion"] != "success" or run["run_attempt"] != 1:
        return None
    if not any(j["name"] == "Test" and j["conclusion"] == "success" for j in jobs(run)):
        return None
    response = api(f"runs/{run['id']}/artifacts", name=LINUX)
    if response["total_count"] != 1:
        return None
    artifact, = response["artifacts"]
    source = artifact.get("workflow_run") or {}
    repo = int(os.environ["GITHUB_REPOSITORY_ID"])
    if (artifact["name"] == LINUX and not artifact["expired"] and artifact["size_in_bytes"] > 0
            and re.fullmatch(r"sha256:[0-9a-f]{64}", artifact.get("digest") or "")
            and source.get("id") == run["id"] and source.get("head_sha") == os.environ["GITHUB_SHA"]
            and source.get("head_branch") == "main" and source.get("repository_id") == repo
            and source.get("head_repository_id") == repo):
        return artifact["id"]
    return None


def main_build():
    # Releases often start during the main push. Never wait on a PR or a different SHA.
    try:
        run = matching_run("push", "main")
        if not run:
            return None
        print(f"Checking main push {run['id']} for this exact commit", flush=True)
        deadline = time.monotonic() + 12 * 60
        while run["status"] != "completed" and time.monotonic() < deadline:
            time.sleep(15)
            current = matching_run("push", "main")
            if not current or current["id"] != run["id"]:
                return None
            run = current
        if run["status"] == "completed":
            artifact = verified_artifact(run)
            if artifact:
                return run["id"], artifact
    except (subprocess.CalledProcessError, json.JSONDecodeError, KeyError) as error:
        print(f"::warning::Main run lookup unavailable ({type(error).__name__}). Rebuilding.")
    return None


def version():
    match = re.search(r'public const string Version = "([^"]+)"', Path("Scripts/Core/GameConfig.cs").read_text())
    if not match or os.environ["RELEASE_TAG"].removeprefix("v") != match[1]:
        raise ValueError("Release tag must match GameConfig.Version")
    return match[1]


def plan():
    reuse = None
    if os.environ["GITHUB_EVENT_NAME"] == "release":
        version()
        reuse = main_build()
    platforms = [p for p in PLATFORMS if not (reuse and p["artifact"] == LINUX)]
    with open(os.environ["GITHUB_OUTPUT"], "a") as output:
        print("platforms=" + json.dumps(platforms), file=output)
        if reuse:
            print(f"run={reuse[0]}", file=output)
            print(f"artifact={reuse[1]}", file=output)
    if not reuse:
        print("Running the full test suite and all platform builds")


def validate_linux():
    if Path("build/version.txt").read_text().strip() != version():
        raise ValueError("Linux artifact version does not match release tag")
    if not Path("build/UsurperReborn").is_file() or not Path("build/UsurperReborn").stat().st_size:
        raise ValueError("Missing Linux executable")


def wait_for_release():
    # Steam packages concurrently. Only the matching release can authorize its upload.
    # No dependence on production approval, the server job or a successful deployment.
    if os.environ["GITHUB_EVENT_NAME"] != "release":
        raise ValueError("Steam publication requires a release")
    version()
    name = f"Release checks ({int(os.environ['RELEASE_ID'])})"
    deadline = time.monotonic() + 25 * 60
    while time.monotonic() < deadline:
        run = matching_run("release", os.environ["RELEASE_TAG"])
        if run:
            checks = [j for j in jobs(run) if j["name"] == name]
            if len(checks) == 1 and checks[0]["conclusion"] == "success":
                print(f"Verified {name} in CI run {run['id']}")
                return
            if run["status"] == "completed" or any(j["status"] == "completed" for j in checks):
                raise ValueError(f"CI run {run['id']} did not pass {name}")
        time.sleep(15)
    raise ValueError("No successful checks for this release. Retry after CI passes.")


if __name__ == "__main__":
    commands = {"plan": plan, "validate-linux": validate_linux, "wait-for-release": wait_for_release}
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("command", choices=commands)
    commands[parser.parse_args().command]()
