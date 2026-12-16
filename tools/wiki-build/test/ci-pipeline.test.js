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
  for (const name of ["attach-to-release", "deploy-server", "steam-upload"]) {
    for (const needed of ["test", "web-test", "wiki", "smoke-test"]) {
      assert.ok(jobs[name].needs.includes(needed), name + " must require " + needed);
    }
    assert.doesNotMatch(jobs[name].if, /always\(|cancelled\(|failure\(/);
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

test("the stable Test check fails closed on missing, failed, cancelled or skipped groups", () => {
  assert.equal(jobs.test.name, "Test");
  assert.deepEqual(jobs.test.needs, ["prepare-tests", "test-group"]);
  assert.equal(jobs.test.if, "${{ always() }}");
  const guard = step("test", "Require all test jobs");
  assert.equal(guard.if, "needs.prepare-tests.result != 'success' || needs.test-group.result != 'success'");
  assert.equal(guard.run, "exit 1");
  assert.match(step("test", "Verify every discovered case ran once").run, /test_groups\.py verify/);
  for (const name of ["prepare-tests", "test-group", "test"]) {
    assert.ok(!jobs[name]["continue-on-error"]);
    assert.ok(jobs[name].steps.every((s) => !s["continue-on-error"]));
  }
});
