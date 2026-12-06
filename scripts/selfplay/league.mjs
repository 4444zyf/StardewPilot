import { spawn } from "node:child_process";
import { randomUUID } from "node:crypto";
import { cpSync, existsSync, mkdirSync, mkdtempSync, renameSync, rmSync } from "node:fs";
import { basename, dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { parseArgs } from "node:util";
import { assertRegularTree, assertRunPath, assertSeparateOutput, atomicWrite, readJson, runnerMemoryFilter, writeJson } from "./files.mjs";
import { runOptions } from "./options.mjs";
import { leagueTable } from "./report.mjs";

const help = `Usage: scripts/selfplay-league --save NAME --entry pi:PROVIDER/MODEL --entry codex:MODEL
       [--days 28] [--repeats 3] [--goal TEXT] [--out runs/league-YYYY-MM-DD] [--dry-run]
       scripts/selfplay-league --resume LEAGUE_DIR [--dry-run]

Pass an entry as a JSON object with label, goal, player, model, gameDir, or command.
Use --profile shared to compare preinstalled mod builds. Only private repeats
can resume a partially played run. A league keeps one starting save and memory
for all repeats. Save and limit options otherwise match selfplay-run.
`;
const shared = [
  "save", "days", "goal", "minutes", "requests", "game-dir", "saves-dir", "save-path", "memory", "memory-path",
  "display", "smapi-log", "permissions", "profile",
];
const flags = ["empty-memory", "no-steam", "record", "testkit"];
const options = {
  ...Object.fromEntries([...shared, "out", "repeats", "resume"].map(name => [name, { type: "string" }])),
  entry: { type: "string", multiple: true },
  ...Object.fromEntries([...flags, "dry-run"].map(name => [name, { type: "boolean" }])),
  help: { type: "boolean", short: "h" },
};
const runner = fileURLToPath(new URL("../selfplay-run", import.meta.url));

export function parseEntry(raw, allowConfiguredModel = false) {
  let entry;
  if (raw.startsWith("{")) {
    entry = JSON.parse(raw);
    if (!entry || Object.entries(entry).some(([key, value]) =>
      !["label", "goal", "player", "model", "gameDir", "command"].includes(key) || typeof value !== "string")) {
      throw new Error("Entry fields are label, goal, player, model, gameDir and command (all strings).");
    }
  } else if (raw.startsWith("pi:")) {
    entry = { player: "pi", model: raw.slice(3) };
  } else {
    entry = { player: raw };
  }
  if (!entry.player || (entry.player === "pi" && !entry.model && !allowConfiguredModel)) throw new Error("Each pi entry needs an explicit model.");
  return { ...entry, label: entry.label || (entry.player === "pi" ? `pi:${entry.model}` : entry.player) };
}

export function repeatFinished(result, days) {
  return result?.daysRequested === days && result.daysCompleted === days && result.stopReason !== "error";
}

export function leagueRuns(root, manifest) {
  if (manifest?.version !== 1 || !Array.isArray(manifest.entries) || manifest.entries.length < 2 ||
      !manifest.options || !validRepeats(manifest.repeats)) {
    throw new Error("Invalid league manifest.");
  }
  return manifest.entries.flatMap((entry, index) => Array.from({ length: manifest.repeats }, (_, offset) => {
    const run = offset + 1;
    const folder = `entry-${index + 1}-run-${run}`;
    const output = join(root, folder);
    const path = `${folder}/result.json`;
    if (existsSync(root)) assertRunPath(root, join(root, path));
    let result;
    try {
      result = readJson(join(root, path), null);
    } catch (error) {
      throw new Error(`${error.message}. Remove ${output} to restart this repeat.`);
    }
    const requested = Number(manifest.options.days);
    const complete = result?.daysRequested === requested && result.daysCompleted === requested;
    return { entry, index, label: entry.label, run, output, path, result,
      action: repeatFinished(result, requested) ? "skip" : !result || complete ? "start" : "resume" };
  }));
}

export function runnerArgs(common, entry, output) {
  const values = { ...common, goal: entry.goal ?? common.goal, "game-dir": entry.gameDir ?? common["game-dir"] };
  const args = shared.flatMap(key => values[key] === undefined ? [] : [`--${key}`, values[key]]);
  for (const flag of flags) if (values[flag]) args.push(`--${flag}`);
  args.push("--player", entry.player, "--out", output);
  if (entry.model) args.push("--model", entry.model);
  if (entry.command) args.push("--player-command", entry.command);
  return args;
}

const validRepeats = repeats => repeats === 1 || Number.isSafeInteger(repeats) && repeats >= 3 && repeats <= 100;

export function prepareLeague(values, root, { allowConfiguredModel } = {}) {
  if (!values.entry || values.entry.length < 2) throw new Error("Use --entry at least twice.");
  const repeats = Number(values.repeats ?? "3");
  if (!/^\d+$/.test(values.repeats ?? "3") || !validRepeats(repeats)) {
    throw new Error("--repeats must be 1 for a single sample, or an integer from 3 to 100.");
  }
  const entries = values.entry.map(raw => parseEntry(raw, allowConfiguredModel));
  const common = Object.fromEntries([...shared, ...flags].filter(key => values[key] !== undefined).map(key => [key, values[key]]));
  common.days ??= "28";
  const validated = entries.map(entry => runOptions({
    ...common, goal: entry.goal ?? common.goal, "game-dir": entry.gameDir ?? common["game-dir"], out: root,
    player: entry.player, model: entry.model, "player-command": entry.command,
  }));
  for (const [index, o] of validated.entries()) {
    entries[index].gameDir = o.game;
    if (allowConfiguredModel && entries[index].player === "pi") {
      if (!o.model) throw new Error("Set a Pi model with --model PROVIDER/MODEL or in the copilot settings.");
      entries[index].model = o.model;
    }
  }
  if (!values["dry-run"]) {
    const original = validated[0];
    assertSeparateOutput(root, [original.source, original.memorySource].filter(Boolean));
    assertRegularTree(original.source);
    if (original.memorySource && existsSync(original.memorySource)) assertRegularTree(original.memorySource);
    mkdirSync(dirname(root), { recursive: true });
    if (existsSync(root)) throw new Error(`Output already exists: ${root}`);
    const staging = mkdtempSync(root + ".setup-");
    try {
      const inputs = join("input", original.initial.date);
      const saveCopy = join(inputs, original.keptMorning ? "save" : "source");
      common["save-path"] = join(root, saveCopy);
      delete common["saves-dir"];
      delete common["memory-path"];
      delete common.memory;
      cpSync(original.source, join(staging, saveCopy), { recursive: true });
      if (original.memorySource && existsSync(original.memorySource)) {
        const name = basename(original.memorySource);
        const memoryCopy = join(inputs, name === "source" || name === "save" ? "memory" : name);
        common.memory = join(root, memoryCopy);
        cpSync(original.memorySource, join(staging, memoryCopy), { recursive: true, filter: runnerMemoryFilter });
      } else {
        common["empty-memory"] = true;
      }
      writeJson(join(staging, "league.json"), { version: 1, options: common, entries, repeats });
      renameSync(staging, root);
    } finally {
      rmSync(staging, { recursive: true, force: true });
    }
  }
  return { version: 1, options: common, entries, repeats };
}

export async function league(values, preparation = {}) {
  const root = resolve(values.resume ?? values.out ?? join("runs", `league-${new Date().toISOString().slice(0, 10)}`));
  const dryRun = values["dry-run"];
  let manifest;
  if (values.resume !== undefined) {
    if (Object.keys(values).some(key => !["resume", "dry-run"].includes(key))) {
      throw new Error("--resume uses the recorded league settings.");
    }
    assertRunPath(root, join(root, "league.json"));
    manifest = readJson(join(root, "league.json"));
    assertRunPath(root, join(root, "input"), true);
  } else {
    manifest = prepareLeague(values, root, preparation);
  }
  const saveTable = () => {
    const table = join(root, "table.md");
    assertRunPath(root, table);
    atomicWrite(table, leagueTable(leagueRuns(root, manifest), manifest.repeats));
  };
  let child;
  let interrupted;
  function halt(signal) {
    interrupted ??= signal;
    child?.kill(signal);
  }
  const signals = ["SIGINT", "SIGTERM", "SIGHUP"];
  for (const signal of signals) process.on(signal, halt);
  try {
    if (!dryRun) saveTable();
    for (const repeat of leagueRuns(root, manifest)) {
      if (interrupted) break;
      if (repeat.action === "skip") continue;
      const { entry, run, output, action } = repeat;
      const args = action === "resume" ? ["--resume", output] : runnerArgs(manifest.options, entry, output);
      if (dryRun) args.push("--dry-run");
      else if (action === "start" && existsSync(output)) {
        // Preserve failed output before starting the repeat again from the league's input.
        renameSync(output, `${output}.failed-${randomUUID()}`);
      }
      console.log(`${action === "resume" ? "Resuming" : "Starting"} ${entry.label}, repeat ${run}`);
      const exitCode = await new Promise((done, reject) => {
        child = spawn(runner, args, { stdio: "inherit" });
        child.once("error", reject);
        child.once("exit", done);
      });
      child = undefined;
      if (dryRun) {
        if (exitCode !== 0) throw new Error("A runner dry run failed.");
      } else {
        saveTable();
        if (exitCode !== 0 || !leagueRuns(root, manifest).some(item => item.output === output && item.action === "skip")) {
          console.error(`Repeat did not finish cleanly at ${output}. If resuming fails, move that folder aside before retrying.`);
          process.exitCode = 1;
          break;
        }
      }
    }
    console.log(`${dryRun ? "Would write" : "League table"}: ${join(root, "table.md")}`);
    if (interrupted) process.exitCode = { SIGINT: 130, SIGTERM: 143, SIGHUP: 129 }[interrupted];
  } finally {
    for (const signal of signals) process.off(signal, halt);
  }
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  try {
    const { values } = parseArgs({ options });
    if (values.help) console.log(help);
    else await league(values);
  } catch (error) {
    console.error(`selfplay-league: ${error.message}`);
    process.exitCode = 1;
  }
}
