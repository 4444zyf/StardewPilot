import { spawn, spawnSync } from "node:child_process";
import { closeSync, constants, createWriteStream, existsSync, ftruncateSync, lstatSync, mkdirSync, mkdtempSync,
  openSync, readFileSync, readdirSync, realpathSync, rmSync, writeSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { parseArgs } from "node:util";
import { createJson, inspectSave, readJson } from "./files.mjs";
import { gamePids, processInfo } from "./processes.mjs";
import { bootId } from "./recover.mjs";
import { installedMod, realSaves } from "./paths.mjs";
import { dayNumber } from "./report.mjs";

const runner = fileURLToPath(new URL("../selfplay-run", import.meta.url));
export const saveName = /^[^/\\]+_\d+$/;
export const dateName = /^Y\d+-(?:spring|summer|fall|winter)-(?:0[1-9]|1\d|2[0-8])$/;

export function requireClosed(feature = "Other You") {
  if (gamePids().length) throw new Error(`Close SMAPI before running ${feature}.`);
}

export function chooseMorning(args, data, saves = realSaves()) {
  if (args.save !== undefined && !saveName.test(args.save)) throw new Error("--save must end in _WORLDID.");
  if (args.date !== undefined && !dateName.test(args.date)) throw new Error("--date must look like Y2-fall-03.");
  const mornings = join(data, "otheryou", "mornings");
  const folders = path => existsSync(path) ? readdirSync(path, { withFileTypes: true }).filter(entry => entry.isDirectory()).map(entry => entry.name) : [];
  const candidates = folders(mornings).filter(name => saveName.test(name) && (!args.save || args.save === name))
    .flatMap(save => folders(join(mornings, save)).filter(date => dateName.test(date) && (!args.date || args.date === date))
      .map(date => {
        const folder = join(mornings, save, date);
        return { save, date, folder, morning: readJson(join(folder, "morning.json"), null) };
      }))
    .filter(item => item.morning)
    .sort((a, b) => Date.parse(b.morning.copiedAt) - Date.parse(a.morning.copiedAt) ||
      dayNumber(b.date) - dayNumber(a.date));
  if (!candidates.length) throw new Error(`No kept morning matches in ${mornings}.`);
  // The newest kept morning can be today's provisional one (the day is not over yet): pick the newest whose day is done.
  const problems = [];
  for (const kept of candidates) {
    try {
      return checkMorning(kept, data, saves);
    } catch (error) {
      if (args.date) throw error;
      problems.push(`${kept.save} ${kept.date}: ${error.message}`);
    }
  }
  throw new Error(`No kept morning is ready to replay:\n- ${problems.join("\n- ")}`);
}

function checkMorning(kept, data, saves) {
  const { save, date, folder, morning } = kept;
  const source = join(folder, "save");
  const initial = inspectSave(join(source, save));
  if (morning.saveFolderName !== save || morning.date !== date || initial.date !== date ||
      String(morning.farmerId) !== initial.playerId) throw new Error(`Morning metadata disagrees with the save at ${folder}.`);
  const memory = join(folder, "memory");
  if (!lstatSync(memory, { throwIfNoEntry: false })?.isDirectory()) throw new Error(`Missing morning memory at ${memory}.`);
  const realMemory = join(data, initial.memoryName, `player-${initial.playerId}`);
  const factsPath = join(realMemory, "days", `${date}.facts.json`);
  const facts = readJson(factsPath, null);
  if (!facts || facts.date !== date || String(facts.farmerId) !== initial.playerId ||
      facts.playerDay !== true || facts.committed !== true) {
    throw new Error(`A completed player's day is required at ${factsPath}.`);
  }
  if (facts.multiplayer !== false) throw new Error("Other You requires a single-player day.");
  const live = inspectSave(join(saves, save, save));
  if (live.playerId !== initial.playerId || live.worldId !== initial.worldId || dayNumber(live.date) <= dayNumber(date)) {
    throw new Error("The real save must belong to this farmer and be past the replay date.");
  }
  const handoff = join(realMemory, "otheryou", `${date}.json`);
  if (existsSync(handoff)) throw new Error(`Other You already completed ${date}: ${handoff}`);
  return { ...kept, source, memory, factsPath, facts, handoff };
}

export function lockHandoff(handoff, date, feature = "Other You") {
  const path = join(realpathSync(dirname(handoff)), `.lock-${date}`);
  // Keep this inode so all contenders lock the same file, including during recovery.
  const fd = openSync(path, constants.O_RDWR | constants.O_CREAT | constants.O_NOFOLLOW, 0o600);
  try {
    const lock = spawnSync("flock", ["-n", "3"], { stdio: ["ignore", "ignore", "ignore", fd] });
    if (lock.error) throw lock.error;
    if (lock.status !== 0) throw new Error(`${feature} could not lock ${path}. Another replay may be active.`);
    const boot = bootId();
    const previous = readFileSync(fd, "utf8");
    if (previous) {
      let owner;
      try { owner = JSON.parse(previous); } catch (error) { if (!(error instanceof SyntaxError)) throw error; }
      console.log(`Recovering an interrupted ${feature} lock${owner?.pid ? ` (PID ${owner.pid})` : ""} at ${path}.`);
    }
    ftruncateSync(fd, 0);
    writeSync(fd, JSON.stringify({ pid: process.pid, started: processInfo(process.pid).started, boot }), 0, "utf8");
    return () => {
      try { ftruncateSync(fd, 0); } finally { closeSync(fd); }
    };
  } catch (error) {
    closeSync(fd);
    throw error;
  }
}

function replay(args, logPath) {
  return new Promise((done, reject) => {
    const child = spawn(runner, args, { stdio: logPath ? ["ignore", "pipe", "pipe"] : "inherit" });
    const log = logPath && createWriteStream(logPath, { flags: "wx", mode: 0o600 });
    log?.once("error", reject);
    if (log) {
      child.stdout.pipe(log, { end: false });
      child.stderr.pipe(log, { end: false });
    }
    const signals = ["SIGINT", "SIGTERM", "SIGHUP"];
    const forward = signal => child.kill(signal);
    for (const signal of signals) process.on(signal, forward);
    child.once("error", reject);
    child.once("close", status => {
      for (const signal of signals) process.off(signal, forward);
      const finish = () => status === 0 ? done() : reject(new Error(`Runner exited with ${status ?? "a signal"}${logPath ? `. See ${logPath}` : ""}.`));
      if (log) log.end(finish);
      else finish();
    });
  });
}

export async function otherYou(args, data = join(installedMod(), "data"), root = fileURLToPath(new URL("../../runs/other-you", import.meta.url))) {
  requireClosed();
  const kept = chooseMorning(args, data);
  const { date, source, memory, save, handoff, folder, factsPath } = kept;
  const dryRun = args["dry-run"];
  const dateRoot = join(root, date);
  const runnerArgs = ["--save", save, "--save-path", source, "--memory", memory, "--days", "1",
    "--profile", "private", "--permissions", "configured", "--no-steam"];
  if (args.model !== undefined) runnerArgs.push("--model", args.model);
  if (dryRun) {
    console.log(`Other You would replay ${save} on ${date} and write ${handoff}.`);
    await replay([...runnerArgs, "--out", join(dateRoot, "dry-run", "run"), "--dry-run"]);
    return;
  }
  mkdirSync(dirname(handoff), { recursive: true, mode: 0o700 });
  const release = lockHandoff(handoff, date);
  try {
    if (existsSync(handoff)) throw new Error(`The hand-off already exists: ${handoff}`);
    mkdirSync(dateRoot, { recursive: true, mode: 0o700 });
    const attempt = mkdtempSync(join(dateRoot, "attempt-"));
    const output = join(attempt, "run");
    console.log(`Replaying ${date}. Log: ${join(attempt, "runner.log")}`);
    await replay([...runnerArgs, "--out", output], join(attempt, "runner.log"));
    const result = readJson(join(output, "result.json"));
    if (result.stopReason !== "day-limit" || result.daysCompleted !== 1) throw new Error("The runner did not finish one day.");
    const player = readJson(factsPath);
    const copilot = readJson(join(output, "days", `${date}.facts.json`));
    const day = readJson(join(output, "days", `${date}.json`));
    if (JSON.stringify(player) !== JSON.stringify(kept.facts)) throw new Error("The player's facts changed during the replay.");
    if (copilot.committed !== true || copilot.date !== date || String(copilot.farmerId) !== String(player.farmerId) || !Array.isArray(day.jobEntries)) {
      throw new Error("The replay must produce matching facts and a typed day record.");
    }
    const copilotJobs = day.jobEntries;
    const copilotFailed = copilotJobs.filter(job => ["failed", "partial"].includes(job.outcome)).map(job => job.summary);
    requireClosed();
    checkMorning(kept, data, realSaves());
    createJson(handoff, { version: 1, date, player, copilot, copilotJobs, copilotFailed,
      model: result.model, tokens: day.tokens ?? null, realMinutes: day.realMinutes ?? null, run: output, answeredNightScreens: true });
    const pending = join(dirname(dirname(handoff)), "whatif", "pending.json");
    // This morning may still be needed to answer a fork.
    let keepMorning = true;
    try { keepMorning = readJson(pending, null)?.date === date; }
    catch (error) { console.warn(`${error.message}. Kept the morning at ${folder}.`); }
    if (!keepMorning) rmSync(folder, { recursive: true });
    console.log(`Wrote ${handoff}.`);
  } finally {
    release();
  }
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  try {
    const { values } = parseArgs({ options: {
      save: { type: "string" }, date: { type: "string" }, model: { type: "string" },
      "dry-run": { type: "boolean" }, help: { type: "boolean", short: "h" },
    } });
    if (values.help) console.log("Usage: scripts/other-you [--save NAME] [--date DATE] [--dry-run] [--model PROVIDER/MODEL]");
    else await otherYou(values);
  } catch (error) {
    console.error(`other-you: ${error.message}`);
    process.exitCode = 1;
  }
}
