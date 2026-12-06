import { createHash, randomUUID } from "node:crypto";
import { chmodSync, cpSync, existsSync, lstatSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import { basename, dirname, join } from "node:path";
import { readJson, writeJson } from "../selfplay/files.mjs";
import { excerpt } from "./failures.mjs";
import { replaySandbox } from "./replay-sandbox.mjs";

export const sha256 = value => createHash("sha256").update(value).digest("hex");

export function treeHash(root, names = readdirSync(root)) {
  const hash = createHash("sha256");
  function add(path) {
    const absolute = join(root, path);
    const stat = lstatSync(absolute);
    if (stat.isDirectory()) {
      hash.update(JSON.stringify([path, "directory"]));
      for (const name of readdirSync(absolute).sort()) add(join(path, name));
    } else {
      if (!stat.isFile()) throw new Error(`Expected a regular input file: ${path}`);
      hash.update(JSON.stringify([path, stat.mode & 0o777, sha256(readFileSync(absolute))]));
    }
  }
  for (const name of [...names].sort()) add(name);
  return hash.digest("hex");
}

export function takePlan(path) {
  const stat = lstatSync(path, { throwIfNoEntry: false });
  if (!stat) return null;
  if (!stat.isFile() || stat.size > 16_384) throw new Error("replay.json must be a regular file of at most 16 KiB.");
  const plan = readJson(path);
  rmSync(path);
  const job = /^[\w -]{1,80}$/;
  const tool = /^[a-z][a-z0-9_]{0,63}$/;
  const fixture = /^(?:where|stand|time|storage|gifts|item|money|animals|hold|milk|nohay|machines|coopchest|meet|mail|bring)(?: [^\r\n]{1,250})?$/;
  if (!plan || !job.test(plan.job ?? "") || typeof plan.failure !== "string" ||
      plan.failure.trim().length < 8 || excerpt(plan.failure) !== plan.failure ||
      !Array.isArray(plan.steps) || plan.steps.length < 1 || plan.steps.length > 30 ||
      !plan.steps.every(step => step && (typeof step.fixture === "string"
        ? fixture.test(step.fixture) && Object.keys(step).length === 1
        : tool.test(step.tool ?? "") && step.tool !== "set_self_play" &&
          step.args && typeof step.args === "object" && !Array.isArray(step.args) && Object.keys(step).length === 2))) {
    throw new Error("Invalid replay.json. Use job, failure and ordered steps with either fixture or tool/args.");
  }
  return plan;
}

export function assertReplay(plan, before, after) {
  const job = plan.job.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
  const outcome = new RegExp(`^\\[[^\\]]+ StardewPilot\\]\\s*Autopilot: ${job} -> (Failed|Partial|Done): (.+)$`);
  const outcomes = phase => phase.lines.flatMap(line => {
    const match = outcome.exec(line);
    return match ? [{ line, kind: match[1], summary: match[2] }] : [];
  });
  const failed = rows => rows.filter(row => row.kind !== "Done" && row.summary.includes(plan.failure));
  const beforeOutcomes = outcomes(before);
  const afterOutcomes = outcomes(after);
  const success = afterOutcomes.find(row => row.kind === "Done" && !row.summary.includes(plan.failure));
  const phaseOK = phase => phase.exit === 0 && phase.stop === "player-completed" &&
    phase.loadedDll === phase.dll && /^[a-f0-9]{64}$/.test(phase.dll) && phase.gameStarts === 1;
  const beforeFailures = failed(beforeOutcomes);
  const afterFailures = failed(afterOutcomes);
  return {
    passed: phaseOK(before) && phaseOK(after) && before.input === after.input && before.plan === after.plan &&
      before.dll !== after.dll && beforeOutcomes.length === 1 && afterOutcomes.length === 1 &&
      Boolean(beforeFailures.length && !afterFailures.length && success),
    before: excerpt(beforeFailures[0]?.line), after: excerpt(success?.line),
    failurePresentAfter: Boolean(afterFailures.length),
  };
}

export function stageProfile(phase, pilotBuild, testkitBuild) {
  const config = join(phase, "config");
  const mods = join(phase, "mods");
  mkdirSync(config, { recursive: true, mode: 0o700 });
  mkdirSync(mods, { mode: 0o700 });
  cpSync(pilotBuild, join(mods, "StardewPilot"), { recursive: true });
  if (testkitBuild) cpSync(testkitBuild, join(mods, "TestKit"), { recursive: true });
  return { config, mods, testkit: testkitBuild ? join(mods, "TestKit") : null };
}

export async function replay({ install, run, o, snapshot, plan, artifact, kit, player, command, settings, isolation }) {
  const input = treeHash(dirname(snapshot));
  const planPath = join(artifact, "replay-plan.json");
  writeJson(planPath, plan, 0o400);
  const phases = [];
  for (const [name, build] of install) {
    const { phase, config, mods, testkit } = build();
    const tk = join(phase, "commands");
    mkdirSync(tk, { mode: 0o700 });
    settings({ phase, config, mods, testkit, tk });
    const output = join(artifact, `replay-${name}`);
    const out = join(output, "run");
    mkdirSync(output, { mode: 0o700 });
    const memory = join(dirname(snapshot), "memory");
    const dll = sha256(readFileSync(join(mods, "StardewPilot", "StardewPilot.dll")));
    const args = ["--player", "outside", "--player-command",
      'exec "$NIGHT_NODE" "$NIGHT_PLAYER"', "--save", basename(snapshot), "--save-path", snapshot,
      ...(existsSync(memory) ? ["--memory", memory] : ["--empty-memory"]),
      "--mods-path", mods, "--game-dir", o.game, "--no-steam", "--display", isolation ? ":88" : o.display,
      "--days", "1", "--minutes", "5", "--out", out, "--permissions", o.permissions];
    const invocation = isolation
      ? replaySandbox({ runner: run, args, phase, output, game: o.game, snapshot, plan: planPath, kit })
      : [process.execPath, [run, ...args]];
    const exit = await command(...invocation, {
      cwd: phase, roots: [phase, output], log: join(output, "runner.log"),
      ...(isolation ? { mode: "namespace", apparmorProfile: isolation.apparmorProfile } : {}),
      env: { ...minimalEnv(), XDG_CONFIG_HOME: config, TMPDIR: phase,
        NIGHT_REPLAY_ID: randomUUID(), NIGHT_TK_DIR: tk, NIGHT_NODE: process.execPath,
        NIGHT_PLAYER: player, NIGHT_PLAN: planPath, NIGHT_TK: kit },
      maxMs: 330_000,
    });
    const result = readJson(join(out, "result.json"), {});
    const files = existsSync(out) ? readdirSync(out).filter(file => /^SMAPI-\d+\.txt$/.test(file)) : [];
    const lines = files.flatMap(file => readFileSync(join(out, file), "utf8").split(/\r?\n/));
    phases.push({ name, exit, input, plan: sha256(readFileSync(planPath)), dll, loadedDll: result.modSha256,
      stop: result.stopReason, gameStarts: result.gameStarts, lines });
  }
  if (treeHash(dirname(snapshot)) !== input) throw new Error("The replay input changed.");
  const assertion = assertReplay(plan, ...phases);
  const evidence = join(artifact, "replay-evidence.json");
  writeFileSync(evidence, JSON.stringify({ phases: phases.map(({ lines, ...phase }) => phase), assertion }, null, 2), { mode: 0o400 });
  chmodSync(evidence, 0o400);
  return assertion;
}

export function minimalEnv() {
  return Object.fromEntries(["PATH", "HOME", "LANG", "LC_ALL", "DISPLAY", "XAUTHORITY"].flatMap(key =>
    process.env[key] === undefined ? [] : [[key, process.env[key]]]));
}
