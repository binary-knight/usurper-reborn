"use strict";
// Exercise the actual job graph alongside the existing wiki and web deployment checks.
const { test } = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const YAML = require("yaml");

function workflow(name) {
  return YAML.parse(fs.readFileSync(path.resolve(__dirname, "../../../.github/workflows", name), "utf8"));
}
const ci = workflow("ci-cd.yml");
const jobs = ci.jobs;
const step = (job, name) => jobs[job].steps.find((s) => s.name === name);

test("cancel only older revisions of the same PR", () => {
  assert.equal(ci.concurrency.group, "ci-${{ github.event_name }}-${{ github.event.pull_request.number || github.run_id }}");
  assert.equal(ci.concurrency["cancel-in-progress"], "${{ github.event_name == 'pull_request' }}");
  assert.equal(jobs["deploy-server"].environment, "production");
  assert.deepEqual(jobs["deploy-server"].concurrency, { group: "deploy-production", "cancel-in-progress": false });
});

test("builds can overlap .NET, but publications require successful checks", () => {
  assert.ok(jobs.build.needs.includes("web-test"));
  assert.ok(!jobs.build.needs.includes("test"));
  assert.deepEqual(jobs["smoke-test"].needs, ["build"]);
  assert.equal(jobs["smoke-test"].strategy.matrix.include.length, 4);
  for (const name of ["attach-to-release", "deploy-server", "release-ready"]) {
    for (const needed of ["test", "web-test", "wiki", "smoke-test"]) {
      assert.ok(jobs[name].needs.includes(needed), name + " must require " + needed);
    }
    assert.match(jobs[name].if, /^!cancelled\(\) &&/);
    for (const needed of jobs[name].needs) {
      assert.ok(jobs[name].if.includes("needs." + needed + ".result == 'success'"), name + " must check " + needed);
    }
    assert.ok(!jobs[name]["continue-on-error"]);
  }
});

test("one Release build feeds each isolated test job", () => {
  assert.equal(step("prepare-tests", "Build").run, "dotnet build Tests/Tests.csproj -c Release");
  const producer = jobs["prepare-tests"].steps.find((s) => s.with?.name === "ci-test-assembly");
  const consumer = jobs["test-group"].steps.find((s) => s.with?.name === "ci-test-assembly");
  assert.equal(producer.with.path, "Tests/bin/Release/net8.0/");
  assert.equal(producer.with["if-no-files-found"], "error");
  assert.equal(consumer.with.path, producer.with.path);
  assert.deepEqual(jobs["test-group"].needs, ["prepare-tests"]);
  assert.deepEqual(jobs["test-group"].strategy.matrix.group, ["a", "b", "rest"]);
  assert.equal(jobs["test-group"].strategy["fail-fast"], false);
  assert.match(step("test-group", "Run tests").run, /test_groups\.py "\$\{\{ matrix\.group \}\}"/);
  assert.match(step("prepare-tests", "Discover all cases and run editorial checks").run, /test_groups\.py editorial/);
});

test("the stable Test check evaluates all prerequisite outcomes before it accepts a release", () => {
  assert.equal(jobs.test.name, "Test");
  assert.deepEqual(jobs.test.needs, ["plan", "prepare-tests", "test-group"]);
  assert.equal(jobs.test.if, "${{ always() }}");
  assert.deepEqual(jobs["prepare-tests"].needs, ["plan"]);
  assert.equal(jobs["prepare-tests"].if, "needs.plan.outputs.verified-run == ''");
  const verify = jobs.test.steps.at(-1);
  assert.equal(verify.env.TEST_JOBS, "${{ toJSON(needs) }}");
  assert.match(verify.run, /test_groups\.py verify/);
  assert.ok(!verify.if);
  for (const name of ["plan", "prepare-tests", "test-group", "test"]) {
    assert.ok(!jobs[name]["continue-on-error"]);
    assert.ok(jobs[name].steps.every((s) => !s["continue-on-error"]));
  }
});

test("the release checks pin the run, artifact, digest and version before supplying Linux", () => {
  const plan = jobs.plan;
  assert.equal(plan.outputs["verified-run"], "${{ steps.select.outputs.run }}");
  assert.ok(jobs.build.needs.includes("plan"));
  assert.equal(jobs.build.strategy.matrix.include, "${{ fromJSON(needs.plan.outputs.platforms) }}");
  const select = plan.steps.find((s) => s.id === "select");
  assert.match(select.run, /release_checks\.py plan$/);
  assert.equal(select.env.GH_TOKEN, "${{ github.event_name == 'release' && github.token || '' }}");
  const fetch = step("plan", "Fetch the exact tested Linux artifact");
  const verify = step("plan", "Verify the Linux version against the release tag");
  const upload = step("plan", "Supply the tested Linux build to this run");
  assert.match(fetch.uses, /^actions\/download-artifact@[0-9a-f]{40}$/);
  assert.equal(fetch.with["artifact-ids"], "${{ steps.select.outputs.artifact }}");
  assert.equal(fetch.with["run-id"], "${{ steps.select.outputs.run }}");
  assert.equal(fetch.with["digest-mismatch"], "error");
  assert.equal(fetch.with.path, upload.with.path);
  assert.equal(upload.with.name, "linux-x64-build");
  assert.equal(upload.with["if-no-files-found"], "error");
  assert.match(verify.run, /release_checks\.py validate-linux$/);
  assert.equal(verify.env.RELEASE_TAG, "${{ github.event.release.tag_name }}");
  for (const s of [fetch, verify, upload]) assert.equal(s.if, "steps.select.outputs.run");
  assert.ok(plan.steps.indexOf(fetch) < plan.steps.indexOf(verify));
  assert.ok(plan.steps.indexOf(verify) < plan.steps.indexOf(upload));
  assert.match(step("build", "Write version.txt").run, /github\.event\.release\.tag_name/);
  assert.match(step("build", "Create app bundle (macOS)").run, /github\.event\.release\.tag_name/);
});

test("Steam publishes the checked package for the matching release independently of server approval", () => {
  const steam = workflow("steam.yml");
  assert.deepEqual(steam.on, { release: { types: ["published"] } });
  assert.deepEqual(steam.permissions, { contents: "read" });
  assert.deepEqual(steam.env, ci.env);
  assert.ok(!steam.jobs["deploy-server"]);
  assert.ok(!jobs["steam-upload"]);
  const ready = jobs["release-ready"];
  assert.equal(ready.name, "Release checks (${{ github.event.release.id }})");
  assert.deepEqual(ready.needs, jobs["attach-to-release"].needs);
  assert.ok(!ready.needs.includes("deploy-server"));
  assert.equal(ready.if, jobs["attach-to-release"].if);
  assert.deepEqual(steam.jobs["steam-package"].needs, ["build-steam"]);
  assert.equal(steam.jobs["build-steam"].strategy.matrix.include.length, 4);
  const gate = steam.jobs["check-release"];
  assert.deepEqual(gate.needs, ["steam-package"]);
  assert.deepEqual(gate.permissions, { contents: "read", actions: "read" });
  const check = gate.steps.at(-1);
  assert.equal(check.env.RELEASE_ID, "${{ github.event.release.id }}");
  assert.equal(check.env.RELEASE_TAG, "${{ github.event.release.tag_name }}");
  assert.equal(check.run, "python3 tools/ci/release_checks.py wait-for-release");
  const upload = steam.jobs["steam-upload"];
  assert.deepEqual(upload.needs, ["steam-package", "check-release"]);
  assert.ok(!upload.if && !gate.if && !check.if);
  assert.ok(!gate["continue-on-error"] && !check["continue-on-error"]);
  assert.equal(upload.steps[0].with.name, "steam-release");
  assert.equal(upload.steps[0].with["digest-mismatch"], "error");
});
