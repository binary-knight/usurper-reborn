"""Run the Release assembly in isolated jobs and account for every discovered case."""

import argparse
from collections import Counter
import hashlib
import json
import os
import re
from pathlib import Path
import shutil
import subprocess
import tempfile
import xml.etree.ElementTree as ET


ASSEMBLY = "Tests/bin/Release/net8.0/Tests.dll"

# Balance by measured duration, not case count. Keep each class together, especially
# members of SharedGameSingletons. Anything new or renamed goes into the remainder.
def classes(*names):
    return tuple(f"UsurperReborn.Tests.{name}." for name in names)


GROUPS = {
    "editorial": ("UsurperReborn.Tests.Bump", "UsurperReborn.Tests.SP137Spelling."),
    "a": classes(
        "Ward128Tests", "GearSetFamilyTests", "RecruitPool128Tests", "EliteMonsters128Tests",
        "QuickStartRepair1311Tests", "LoginScreen_PwReset134Tests", "ClientWaiting139Tests",
        "LoginGeneric126Tests", "RestStory125Tests", "LoginToken128Tests", "QuickStartBases1311Tests",
        "OldGodPayoutTests", "PlacesText1310Tests", "WikiDataExporterIsolationTests",
        "TeamJoinSlotClaim1114Tests", "EliteAffixOathMark130Tests", "LC137FeatureBonus",
        "Localization.DataTextScannerTests", "RelayLogout1318Tests", "OnlineTimePrune1310Tests",
    ) + ("UsurperRemake.Tests.LocalizationIntegrityTests.",),
    "b": classes(
        "CbFix135Tests", "Telemetry127Tests", "NocturaCrown132Tests", "OwnerProcessConflictTests",
        "PlayerTeams128Tests", "TeamCornerFixes1112Tests", "CombatEventsDb126Tests",
        "TownBalance1312Tests", "EncounterTemplates128Tests", "ForwardedConnectionTrust_Tests",
        "DeathRows128Tests", "PlayerTeams128GoldenTests", "FallenLeader1318Tests",
        "AccountMailData_PwReset134Tests", "NameChars126Tests", "CA140Carries", "SaveSlow128Tests",
        "Localization.DataTextRatchetTests", "Localization.HardcodedTextRatchetTests",
        "Localization.ScreenDashTests",
    ),
}
ALL_GROUPS = (*GROUPS, "rest")


def expression(group):
    if group == "rest":
        return "&".join(f"FullyQualifiedName!~{key}" for keys in GROUPS.values() for key in keys)
    return "|".join(f"FullyQualifiedName~{key}" for key in GROUPS[group])


def fingerprint(name):
    # TRX represents supplementary characters as escaped UTF-16 surrogate pairs.
    # Keep arguments and multiplicity, including two cases with the same display name.
    escaped = re.sub(r"[\U00010000-\U0010ffff]", lambda m: json.dumps(m[0])[1:-1], name)
    return hashlib.sha256(escaped.encode("utf-8")).hexdigest()


def discover():
    output = subprocess.check_output(["dotnet", "vstest", ASSEMBLY, "--ListTests"], text=True)
    names = [fingerprint(line[4:]) for line in output.splitlines() if line.startswith("    ")]
    if not names:
        raise ValueError("VSTest discovered no cases")
    print(f"Discovered {len(names)} cases", flush=True)
    return names


def results(trx):
    cases = []
    for result in ET.parse(trx).iterfind(".//{*}UnitTestResult"):
        if result.get("outcome") != "Passed":
            raise ValueError(f"Unexpected test outcome {result.get('outcome')}")
        cases.append((result.attrib["testId"], fingerprint(result.attrib["testName"])))
    if not cases:
        raise ValueError("Empty test group")
    return cases


def test_directory():
    # SQLite fixtures still use real files and locks. Keep their short-lived writes
    # off the runner disk when a sufficiently large shared-memory mount is available.
    try:
        if shutil.disk_usage("/dev/shm").free >= 1024**3:
            return tempfile.TemporaryDirectory(prefix="usurper-", dir="/dev/shm")
    except OSError:
        pass  # Missing or read-only mount, including non-Linux runners.
    return tempfile.TemporaryDirectory(prefix="usurper-")


def run(group, directory):
    directory.mkdir(parents=True, exist_ok=True)
    if group == "editorial":
        (directory / "discovery.json").write_text(json.dumps(discover()))
    with test_directory() as tmp:
        print(f"Temporary storage in {Path(tmp).parent}", flush=True)
        subprocess.run([
            "dotnet", "vstest", ASSEMBLY, "--TestCaseFilter:" + expression(group),
            "--Logger:console;verbosity=normal", "--Logger:trx;LogFileName=cases.trx",
            "--ResultsDirectory:" + tmp,
        ], check=True, env={**os.environ, "TMPDIR": tmp})
        cases = results(Path(tmp) / "cases.trx")
    (directory / f"{group}.json").write_text(json.dumps(cases))


def verify(directory):
    expected = Counter(json.loads((directory / "discovery.json").read_text()))
    seen = set()
    actual = Counter()
    for group in ALL_GROUPS:
        cases = json.loads((directory / f"{group}.json").read_text())
        if not cases:
            raise ValueError(f"Empty test group {group}")
        for test_id, name in cases:
            if not test_id or test_id in seen:
                raise ValueError(f"Missing or duplicate test ID in {group}")
            seen.add(test_id)
            actual[name] += 1
        print(f"{group} passed {len(cases)} cases")
    if actual != expected:
        raise ValueError(f"Missing {sum((expected - actual).values())} cases, "
                         f"unexpected {sum((actual - expected).values())} cases")
    return f"All {len(seen)} discovered cases passed exactly once."


def verify_job(needs, event, directory):
    plan = needs["plan"]
    if plan["result"] != "success":
        raise ValueError("Build selection or artifact validation failed")
    run = plan["outputs"].get("verified-run", "")
    results = [needs[key]["result"] for key in ("prepare-tests", "test-group")]
    if run:
        if event != "release" or not run.isdecimal() or results != ["skipped", "skipped"]:
            raise ValueError("Unexpected test reuse")
        return f"Reused the successful Test check from main run {run} for this release commit."
    if results != ["success", "success"]:
        raise ValueError("All test jobs must succeed")
    return verify(directory)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("group", choices=(*ALL_GROUPS, "verify"))
    parser.add_argument("directory", type=Path)
    args = parser.parse_args()
    if args.group == "verify":
        if os.environ.get("GITHUB_ACTIONS") == "true":
            summary = verify_job(json.loads(os.environ["TEST_JOBS"]), os.environ["GITHUB_EVENT_NAME"], args.directory)
        else:
            summary = verify(args.directory)
        print(summary)
        if "GITHUB_STEP_SUMMARY" in os.environ:
            with open(os.environ["GITHUB_STEP_SUMMARY"], "a") as report:
                print(summary, file=report)
    else:
        run(args.group, args.directory)
