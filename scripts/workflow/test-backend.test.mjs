import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { readdirSync } from "node:fs";
import test from "node:test";

// Stub the two external commands so failure paths never need a real Docker daemon.
function runGate(failure = "") {
  return spawnSync("bash", ["-c", `
    docker() { echo "docker $*"; if [[ "$FAIL" == docker ]]; then return 23; fi; }
    dotnet() {
      echo "dotnet $*"
      if [[ -n "$FAIL" && "$*" == *"$FAIL"* ]]; then return 37; fi
    }
    source scripts/workflow/test-backend.sh
  `], { encoding: "utf8", env: { ...process.env, FAIL: failure } });
}

test("后端门禁逐个执行全部测试项目，禁止筛选和零发现通过", () => {
  const run = runGate();
  assert.equal(run.status, 0, run.stderr);
  const calls = run.stdout.split("\n").filter(line => line.startsWith("dotnet test "));
  const projects = readdirSync("backend/tests").filter(name => name.endsWith(".Tests"));
  assert.ok(projects.length >= 5);
  assert.deepEqual(calls.map(line => line.split(" ")[2]).sort(),
    projects.map(name => `backend/tests/${name}/${name}.csproj`).sort());
  for (const call of calls) {
    assert.doesNotMatch(call, /--filter|TestCaseFilter/i);
    assert.match(call, /RunConfiguration\.TreatNoTestsAsError=true/);
  }
});

test("Docker 不可用时保留失败状态且不启动测试", () => {
  const run = runGate("docker");
  assert.equal(run.status, 23, run.stderr);
  assert.doesNotMatch(run.stdout, /dotnet test/);
});

test("任何一个项目失败均不得被后续成功覆盖", () => {
  for (const project of readdirSync("backend/tests").filter(name => name.endsWith(".Tests"))) {
    const run = runGate(project);
    assert.equal(run.status, 37, project);
  }
});
