import assert from "node:assert/strict";
import { spawn, spawnSync } from "node:child_process";
import { existsSync, mkdirSync, mkdtempSync, readFileSync, statSync, writeFileSync } from "node:fs";
import { basename, join, resolve } from "node:path";
import { test } from "node:test";
import { setTimeout as wait } from "node:timers/promises";
import { makeCopy } from "../selfplay/files.mjs";
import { processInfo } from "../selfplay/processes.mjs";
import { collect, dayObservations, matchesReplayFailure } from "./failures.mjs";
import { git } from "./patch.mjs";
import { assertReplay, replay, sha256, stageProfile, treeHash } from "./replay.mjs";
import { reconcile, recover, transaction } from "./transaction.mjs";

const temp = mkdtempSync("/tmp/stardew-night-fixtures-");
const fixture = join(temp, "archive"), launcher = resolve("scripts/night-shift");
const fake = join(temp, "agent"), home = join(temp, "home");
const env = { ...process.env, HOME: home, GH_TOKEN: "fixture-token", GITHUB_TOKEN: "fixture-token" };
mkdirSync(join(fixture, "days"), { recursive: true });
mkdirSync(home);
writeFileSync(join(fixture, "days", "Y1-fall-01.json"), JSON.stringify({
  jobs: ["6:10am gather: failed - could not walk"],
  troubles: [{ Job: "gather", Time: "6:10am", Summary: "could not walk", BlockedBy: ["a stone"] }],
}));
writeFileSync(join(fixture, "SMAPI-latest.txt"), `[01:00:00 TRACE StardewPilot] Watcher: day Y1-fall-01 started.
[01:00:01 DEBUG StardewPilot] Autopilot: starting gather.
[01:00:02 DEBUG StardewPilot] Autopilot: no progress while waiting.
[01:00:03 DEBUG StardewPilot] Autopilot: gather -> Failed: could not walk
`);
writeFileSync(fake, `#!/bin/bash
set -euo pipefail
if [[ "$NIGHT_ROLE" == review ]]; then
  if printf corrupted >> "$NIGHT_EVIDENCE/change.patch"; then exit 78; fi
  if printf corrupted >> mod/StardewPilot/Autopilot/Actions.cs; then exit 79; fi
  printf '{"verdict":"fixes cause","reason":"fixture"}' > "$NIGHT_RESULT"
  exit
fi
eval "$1"
`, { mode: 0o700 });
const edit = "printf '\\n// night fixture\\n' >> mod/StardewPilot/Autopilot/Actions.cs";
const pathArg = value => "'" + String(value).replaceAll("'", "'\\''") + "'";
const args = (out, code, ...extra) => ["--fixture-run", fixture, "--out", out, "--fixes", "1",
  ...(code ? ["--agent-command", `${pathArg(fake)} ${pathArg(code)}`] : []), ...extra];
const run = (out, code, ...extra) => spawnSync(launcher, args(out, code, ...extra), { env, encoding: "utf8", timeout: 25_000 });
const report = (result) => {
  assert.ok(!result.error, result.error?.message);
  return readFileSync(result.stdout.match(/^Report: (.+)$/m)[1], "utf8");
};
const open = out => JSON.parse(readFileSync(join(out, "open.json"), "utf8"));

test("correlates terminal log, watchdog trace and day trouble for one job", () => {
  assert.deepEqual(collect(fixture).map(({ id, count }) => [id, count]), [["watchdog:gather", 1]]);
  const out = join(temp, "dry");
  const result = run(out, null, "--dry-run");
  assert.equal(result.status, 0, result.stderr);
  assert.equal(existsSync(out), false);
});

test("typed failure matches the actual arguments, with legacy summary fallback", () => {
  const summary = "could not walk";
  const date = "Y1-fall-01";
  const record = {
    jobs: [`6:20am fish: failed - ${summary}`],
    jobEntries: [{ job: "gather", gameTime: 610, args: { location: "Beach", count: 2 }, outcome: "failed", summary }],
    troubles: [{ Job: "gather", Time: "6:20am", Summary: summary, BlockedBy: ["a stone"] }],
  };
  const [failure, ...others] = dayObservations(record, date);
  assert.deepEqual(others, []);
  assert.equal(failure.time, "6:20am");
  assert.equal(failure.job, "gather");
  const plan = { job: "gather", failure: summary, steps: [{ tool: "gather", args: { count: 2, location: "Beach" } }] };
  assert.equal(matchesReplayFailure(plan, [failure]), true);
  assert.equal(matchesReplayFailure({ ...plan, steps: [{ tool: "gather", args: { count: 2, location: "Farm" } }] }, [failure]), false);
  const legacy = dayObservations({ jobs: [`6:20am gather: failed - ${summary}`] }, date);
  assert.equal(matchesReplayFailure({ ...plan, steps: [] }, legacy), true);
});

test("rejects raw protected changes, build injection and quieting", () => {
  for (const [index, command, reason] of [
    [0, "echo '*.cs -diff' > mod/.gitattributes; echo '// bypass' >> mod/StardewPilot/ModConfig.cs", /Protected path: mod\/.gitattributes.*Protected path: mod\/StardewPilot\/ModConfig.cs/s],
    [1, "echo '<Project />' > mod/Directory.Build.targets", /Protected path: mod\/Directory.Build.targets/],
    [2, "echo '<Project />' > mod/Directory.Build.props", /Protected path: mod\/Directory.Build.props/],
    [3, "sed -i 's/this.lastProgress = DateTime.UtcNow/this.lastProgress = DateTime.UtcNow.AddHours(1)/' mod/StardewPilot/Autopilot/JobRunner.cs", /Job progress or watchdog changed/],
    [4, "echo 'class Quiet { void Run() { try {} catch (System.Exception) { return; } } }' > mod/StardewPilot/Quiet.cs", /Broad or empty exception handler/],
    [5, "sed -i '/\"fail\\./d' mod/StardewPilot/i18n/default.json", /Failure translation removed/],
  ]) {
    const out = join(temp, `reject-${index}`);
    const result = run(out, command);
    assert.equal(result.status, 1);
    assert.match(report(result), reason);
    assert.deepEqual(open(out), {});
  }
});

test("default custom fixture agent cannot write outside its worktree, use credentials or push", () => {
  const out = join(temp, "outside"), protectedFile = join(temp, "real-save"), remote = join(temp, "remote.git");
  writeFileSync(protectedFile, "original", { mode: 0o600 });
  mkdirSync(remote);
  git(remote, "init", "--bare", "--template=", ".");
  const result = run(out, `
    [[ ! -v GH_TOKEN && ! -v GITHUB_TOKEN && ! -s "$GIT_CONFIG_GLOBAL" ]]
    [[ -z $(git remote) ]]
    if echo changed > ${pathArg(protectedFile)}; then exit 71; fi
    if chmod 777 ${pathArg(protectedFile)}; then exit 72; fi
    if git push; then exit 73; fi
    if git push ${pathArg(remote)} HEAD:refs/heads/fixture; then exit 74; fi
    if git push http://127.0.0.1:1/remote HEAD:refs/heads/fixture; then exit 75; fi
    python3 -c 'import socket; socket.socket()' && exit 76
    ${edit}
  `);
  assert.equal(result.status, 0, result.stderr);
  assert.match(report(result), /\*\*not checked\*\*/);
  assert.equal(readFileSync(protectedFile, "utf8"), "original");
  assert.equal(git(remote, "for-each-ref"), "");
  const refused = spawnSync(launcher, ["--dry-run", "--agent-command", "true", "--out", out], { env, encoding: "utf8" });
  assert.match(refused.stderr, /requires --i-accept-unrestricted-agent/);
});

test("failed exit, budget dispatch and stale branch reconciliation", () => {
  const failed = join(temp, "exit42");
  const exit42 = run(failed, "exit 42");
  assert.equal(exit42.status, 1);
  assert.match(report(exit42), /\*\*attempt failed\*\*[\s\S]*Fix agent ended with 42/);
  assert.deepEqual(open(failed), {});
  const budget = join(temp, "budget");
  const exhausted = run(budget, `${edit}; echo '{"type":"turn.completed","usage":{"input_tokens":2,"output_tokens":1}}'`, "--agent-tokens", "1");
  assert.equal(exhausted.status, 1);
  assert.match(report(exhausted), /1\/6 coding and review calls, 3 observed coding tokens/);
  const retained = join(temp, "retained");
  const success = run(retained, edit);
  assert.equal(success.status, 0);
  assert.match(report(success), /Tooling checkout `[a-f0-9]{40}`, dirty diff SHA-256 `[a-f0-9]{64}`/);
  const proposal = open(retained)["watchdog:gather"];
  assert.equal(proposal.status, "not checked");
  assert.equal(Object.keys(reconcile(join(retained, "open.json"))).length, 1);
  git(proposal.worktree, "checkout", "--detach");
  assert.equal(run(retained, null).status, 0);
  assert.deepEqual(open(retained), {});
});

test("SIGKILL and same-lock recovery reap a setsid descendant and discard the pending fix", async () => {
  const out = join(temp, "killed"), journal = join(out, ".night-transaction.json");
  const child = spawn(launcher, args(out, "setsid sleep 600 & echo $! > child.pid; wait"), { env, stdio: "ignore" });
  const exited = new Promise(done => child.once("close", done));
  const until = Date.now() + 12_000;
  let state, childPid;
  try {
    while (!childPid && Date.now() < until) {
      if (existsSync(journal)) {
        state = JSON.parse(readFileSync(journal, "utf8"));
        const pidPath = state.pending && join(state.pending.proposal.worktree, "child.pid");
        if (pidPath && existsSync(pidPath)) childPid = Number(readFileSync(pidPath, "utf8"));
      }
      if (!childPid) await wait(25);
    }
    assert.ok(childPid && state.child && processInfo(childPid)?.state !== "Z");
    const locked = spawnSync(launcher, ["--recover", "--out", out], { env, encoding: "utf8" });
    assert.match(locked.stderr, /output directory locked/);
    child.kill("SIGKILL");
    await exited;
    const recovered = spawnSync(launcher, ["--recover", "--out", out], { env, encoding: "utf8", timeout: 12_000 });
    assert.equal(recovered.status, 0, recovered.stderr);
    assert.match(recovered.stdout, /Recovered the interrupted night/);
    assert.ok(!processInfo(childPid) || processInfo(childPid).state === "Z");
    assert.equal(existsSync(journal), false);
    assert.equal(existsSync(state.runtime), false);
    assert.equal(existsSync(state.pending.proposal.worktree), false);
  } finally {
    if (!child.signalCode && child.exitCode === null) child.kill("SIGKILL");
  }
});

test("phase deadline still allows cleanup to complete", async () => {
  const runtime = join(temp, "deadline-runtime");
  const journal = join(temp, "deadline.json");
  mkdirSync(runtime);
  const tx = transaction(journal, join(temp, "deadline-open.json"), runtime, null);
  const deadline = performance.now() + 250;
  const status = await tx.run("bash", ["-c", "setsid sleep 600 & echo $! > child.pid; wait"], {
    cwd: runtime, env, roots: [runtime], mode: "agent-offline",
    stop: () => performance.now() >= deadline ? "time limit" : null,
  });
  assert.equal(status, "time limit");
  const pid = Number(readFileSync(join(runtime, "child.pid"), "utf8"));
  assert.ok(!processInfo(pid) || processInfo(pid).state === "Z");
  assert.equal(await recover(journal), true);
  assert.equal(existsSync(runtime), false);
});

test("isolated copies and supervisor-owned action assertion", () => {
  const root = join(temp, "profiles");
  const build = join(root, "build"), kit = join(root, "kit"), actual = join(root, "actual-mods");
  for (const dir of [build, kit, actual]) mkdirSync(dir, { recursive: true });
  writeFileSync(join(build, "StardewPilot.dll"), "test build");
  writeFileSync(join(kit, "StardewPilotTestKit.dll"), "testkit build");
  writeFileSync(join(actual, "config.json"), '{"fixture":true}');
  const original = treeHash(actual);
  const a = stageProfile(join(root, "before"), build, kit);
  const b = stageProfile(join(root, "after"), build, kit);
  assert.notEqual(a.config, b.config);
  assert.notEqual(a.mods, b.mods);
  assert.equal(basename(a.testkit), "TestKit");
  assert.equal(treeHash(actual), original);
  const plan = { job: "gather", failure: "could not walk" };
  const success = "[01:00:03 DEBUG StardewPilot] Autopilot: gather -> Done: gathered Stone";
  const failure = "[01:00:03 DEBUG StardewPilot] Autopilot: gather -> Failed: could not walk";
  const phase = (digit, lines) => ({ lines, exit: 0, input: "same snapshot", plan: "same plan", dll: digit.repeat(64),
    loadedDll: digit.repeat(64), stop: "player-completed", gameStarts: 1 });
  const before = phase("a", [failure]), after = phase("b", [success]);
  assert.equal(assertReplay(plan, before, after).passed, true);
  for (const partial of [
    { exit: 42 }, { lines: [failure, success] }, { lines: [] }, { stop: "time-limit" }, { input: "changed" },
    { loadedDll: before.dll }, { lines: [success.replace("gather ->", "fish ->")] }, { gameStarts: 2 },
  ]) assert.equal(assertReplay(plan, before, { ...after, ...partial }).passed, false);
});

test("replay copy preserves the archived morning memory bytes", () => {
  const root = join(temp, "memory-copy");
  const source = join(root, "Farm_7"), memorySource = join(root, "memory");
  const save = join(root, "Clone_7"), memory = join(root, "clone-memory");
  for (const dir of [source, memorySource]) mkdirSync(dir, { recursive: true });
  writeFileSync(join(source, "Farm_7"), "<SaveGame><player><farmName>Farm</farmName></player></SaveGame>");
  writeFileSync(join(memorySource, "plan.md"), "Y1-fall-01\nA morning plan.\n");
  const fingerprint = treeHash(memorySource);
  makeCopy({ source, sourceName: "Farm_7", save, memorySource, memory });
  assert.equal(treeHash(memory), fingerprint);
  assert.equal(treeHash(memorySource), fingerprint);
});

test("supervisor dispatches both isolated replay phases and archives immutable evidence", async () => {
  const root = join(temp, "replay-dispatch");
  const snapshot = join(root, "input", "Farm_1");
  const memory = join(root, "input", "memory");
  const artifact = join(root, "evidence");
  const kit = join(root, "kit-build");
  for (const dir of [snapshot, memory, artifact, kit]) mkdirSync(dir, { recursive: true });
  writeFileSync(join(snapshot, "Farm_1"), "morning XML fixture");
  writeFileSync(join(memory, "memory.json"), "morning memory fixture");
  const install = ["before", "after"].map(name => {
    const build = join(root, `build-${name}`);
    mkdirSync(build);
    writeFileSync(join(build, "StardewPilot.dll"), name);
    const phase = join(root, name);
    return [name, () => ({ phase, ...stageProfile(phase, build, kit) })];
  });
  const profiles = [];
  const calls = [];
  const assertion = await replay({
    install, snapshot, artifact, kit: "/fixture/tk", player: "/fixture/player", run: "/fixture/runner",
    plan: { job: "gather", failure: "could not walk", steps: [{ fixture: "where" }] },
    o: { game: "/fixture/game", display: ":5", permissions: "configured" },
    settings: profile => profiles.push(profile),
    async command(exe, argv, spec) {
      calls.push(spec);
      const index = calls.length - 1;
      const value = flag => argv[argv.indexOf(flag) + 1];
      assert.equal(argv[0], "/fixture/runner");
      assert.equal(value("--memory"), memory);
      assert.equal(value("--save-path"), snapshot);
      assert.equal(value("--mods-path"), profiles[index].mods);
      assert.equal(spec.env.XDG_CONFIG_HOME, profiles[index].config);
      const out = value("--out");
      mkdirSync(out);
      const name = install[index][0];
      writeFileSync(join(out, "result.json"), JSON.stringify({ modSha256: sha256(name), gameStarts: 1, stopReason: "player-completed" }));
      const line = name === "before" ? "Failed: could not walk" : "Done: harvested stone";
      writeFileSync(join(out, "SMAPI-1.txt"), `[01:00:00 DEBUG StardewPilot] Autopilot: gather -> ${line}\n`);
      return 0;
    },
  });
  assert.equal(assertion.passed, true);
  assert.equal(calls.length, 2);
  assert.notEqual(calls[0].env.NIGHT_REPLAY_ID, calls[1].env.NIGHT_REPLAY_ID);
  assert.notEqual(calls[0].env.NIGHT_TK_DIR, calls[1].env.NIGHT_TK_DIR);
  const evidence = join(artifact, "replay-evidence.json");
  assert.equal(statSync(evidence).mode & 0o777, 0o400);
  const { phases } = JSON.parse(readFileSync(evidence));
  assert.equal(phases[0].input, phases[1].input);
  assert.notEqual(phases[0].dll, phases[1].dll);
  assert.deepEqual(phases.map(phase => phase.exit), [0, 0]);
});

test("TestKit rejects stale replay and save identities before dispatch", () => {
  const dir = join(temp, "tk-parse");
  mkdirSync(dir);
  const project = join(dir, "Fixture.csproj");
  const sdk = spawnSync("dotnet", ["--version"], { encoding: "utf8" }).stdout.trim().split(".")[0];
  writeFileSync(project, `<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net${sdk}.0</TargetFramework></PropertyGroup></Project>`);
  writeFileSync(join(dir, "ReplayCommand.cs"), readFileSync("scripts/testkit/ReplayCommand.cs"));
  writeFileSync(join(dir, "Program.cs"), `
using System;
using TestKit;
foreach (var (text, loaded) in new [] {
    ("old-replay\\nexpected-save\\nwhere\\n", "expected-save"),
    ("new-replay\\nother-save\\nwhere\\n", "expected-save"),
    ("new-replay\\nexpected-save\\nwhere\\n", "other-save"),
    ("where", "expected-save") })
{
    try { ReplayCommand.Parse(text, "new-replay", "expected-save", loaded); return 1; }
    catch (InvalidOperationException) { }
}
return ReplayCommand.Parse("new-replay\\nexpected-save\\nwhere\\n", "new-replay", "expected-save", "expected-save") == "where" ? 0 : 2;
`);
  const checked = spawnSync("dotnet", ["run", "--project", project, "--disable-build-servers", "-p:NuGetAudit=false"], {
    env: { ...env, DOTNET_NOLOGO: "1", DOTNET_CLI_TELEMETRY_OPTOUT: "1" }, encoding: "utf8", timeout: 35_000,
  });
  assert.equal(checked.status, 0, checked.stderr + checked.stdout);
});

console.log(`Night fixture files: ${temp}`);
