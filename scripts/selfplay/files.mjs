import { spawnSync } from "node:child_process";
import { randomUUID } from "node:crypto";
import {
  mkdirSync, chmodSync, copyFileSync, cpSync, existsSync, linkSync, lstatSync, readFileSync, readdirSync,
  realpathSync, renameSync, rmSync, writeFileSync,
} from "node:fs";
import { homedir } from "node:os";
import { basename, dirname, join, relative, sep } from "node:path";
import { fileURLToPath } from "node:url";
import { dayNumber } from "./report.mjs";

export const settingsLock = () => join(homedir(), ".config", "StardewPilot", "selfplay.lock");

const xml = fileURLToPath(new URL("save.py", import.meta.url));

export function readJson(path, fallback) {
  try {
    return JSON.parse(readFileSync(path, "utf8"));
  } catch (error) {
    if (error.code === "ENOENT" && arguments.length === 2) return fallback;
    if (error instanceof SyntaxError) throw new Error(`Invalid JSON in ${path}`);
    throw error;
  }
}

export function atomicWrite(path, content, mode = 0o600, createOnly = false) {
  const temp = `${path}.${randomUUID()}.tmp`;
  writeFileSync(temp, content, { mode, flag: "wx" });
  try {
    chmodSync(temp, mode);
    if (createOnly) linkSync(temp, path);
    else renameSync(temp, path);
  } finally {
    rmSync(temp, { force: true });
  }
}

export function writeJson(path, value, mode) {
  atomicWrite(path, JSON.stringify(value, null, 2) + "\n", mode);
}

export function createJson(path, value) {
  atomicWrite(path, JSON.stringify(value, null, 2) + "\n", 0o600, true);
}

/** Register the original before replacing the live file. Backups stay private in the lock directory. */
export function replaceSettings(changes, lock, path, settings) {
  let mode;
  const backup = join(lock, `settings-${changes.length}`);
  if (existsSync(path)) {
    const stat = lstatSync(path);
    if (!stat.isFile()) throw new Error(`Settings must be a regular file: ${path}`);
    mode = stat.mode & 0o777;
    copyFileSync(path, backup);
  }
  changes.push({ path, backup: mode === undefined ? null : backup, mode });
  writeJson(join(lock, "restore.json"), changes);
  writeJson(path, settings, mode);
}

export function restoreSettings(changes) {
  for (const { path, backup, mode } of [...changes].reverse()) {
    if (backup) atomicWrite(path, readFileSync(backup), mode);
    else rmSync(path, { force: true });
  }
}

export function releaseSettingsLock(lock) {
  // A crash during cleanup must not leave a journal with missing backups.
  const restored = `${lock}.restored-${randomUUID()}`;
  renameSync(lock, restored);
  rmSync(restored, { recursive: true });
}

function saveXml(...args) {
  const result = spawnSync("python3", [xml, ...args], { encoding: "utf8", timeout: 20_000 });
  if (result.error) throw result.error;
  if (result.status !== 0) throw new Error(result.stderr.trim() || "Save XML helper failed.");
  return result.stdout;
}

export const inspectSave = path => JSON.parse(saveXml("inspect", path));

export function assertRegularTree(path) {
  const entry = lstatSync(path);
  if (entry.isDirectory()) {
    for (const name of readdirSync(path)) assertRegularTree(join(path, name));
  } else if (!entry.isFile()) {
    throw new Error(`Expected regular files and directories in the save and memory: ${path}`);
  }
}

export function canonicalPath(path) {
  if (existsSync(path)) return realpathSync(path);
  return join(canonicalPath(dirname(path)), relative(dirname(path), path));
}

export function assertRunPath(root, path, tree = false) {
  const suffix = relative(root, path);
  if (suffix === ".." || suffix.startsWith(`..${sep}`) || canonicalPath(root) !== root) {
    throw new Error(`Run paths must stay inside a real run directory: ${path}`);
  }
  function inspect(entry) {
    const stat = lstatSync(entry, { throwIfNoEntry: false });
    if (stat?.isSymbolicLink()) throw new Error(`Run paths must not use symlinks: ${entry}`);
    return stat;
  }
  let entry = root;
  if (!inspect(entry)?.isDirectory()) throw new Error(`Expected a run directory: ${root}`);
  for (const part of suffix.split(sep).filter(Boolean)) {
    entry = join(entry, part);
    inspect(entry);
  }
  function descend(folder) {
    for (const name of readdirSync(folder)) {
      const child = join(folder, name);
      if (inspect(child)?.isDirectory()) descend(child);
    }
  }
  if (tree && inspect(path)?.isDirectory()) descend(path);
}

export const memoryCommitPath = (memory, playerId) => join(memory, `player-${playerId}`, ".committed");

export function memoryCommitted(memory, playerId, date) {
  const marker = memoryCommitPath(memory, playerId);
  return lstatSync(marker, { throwIfNoEntry: false })?.isFile() && readFileSync(marker, "utf8").trim() === date;
}

export function assertSeparateOutput(output, protectedPaths) {
  const target = canonicalPath(output);
  for (const path of protectedPaths.map(canonicalPath)) {
    const suffix = relative(path, target);
    if (!suffix || (suffix !== ".." && !suffix.startsWith(`..${sep}`))) {
      throw new Error(`Output overlaps a save, memory, or configuration directory: ${path}`);
    }
  }
}

const datedContents = /^(?:plan\.md|briefing-shown\.txt|apprentice-notice\.txt)(?:\.tmp)?$/;
const dateInName = /(?<![\p{L}\p{N}])Y\d+-(?:spring|summer|fall|winter)-(?:0[1-9]|1\d|2[0-8])(?!\d)/gu;

function pruneMemory(folder, startDay) {
  for (const entry of readdirSync(folder, { withFileTypes: true })) {
    const path = join(folder, entry.name);
    const dateText = entry.isFile() && datedContents.test(entry.name)
      ? readFileSync(path, "utf8").split("\n", 1)[0]
      : entry.name;
    if ([...dateText.matchAll(dateInName)].some(([date]) => dayNumber(date) >= startDay)) {
      rmSync(path, { recursive: entry.isDirectory() });
    } else if (entry.isDirectory()) {
      pruneMemory(path, startDay);
    }
  }
}

export const runnerMemoryFilter = path => basename(path) !== "whatif";

export function makeCopy({ source, sourceName, save, memorySource, memory, initial, startDay }) {
  assertRegularTree(source);
  if (memorySource && existsSync(memorySource)) assertRegularTree(memorySource);
  saveXml("clone", source, sourceName, save);
  if (memorySource && existsSync(memorySource)) {
    const isPlayer = initial && (basename(memorySource) === `player-${initial.playerId}` ||
      (basename(memorySource) === "memory" && !existsSync(join(memorySource, `player-${initial.playerId}`))));
    const target = isPlayer ? join(memory, `player-${initial.playerId}`) : memory;
    cpSync(memorySource, target, { recursive: true, errorOnExist: true, force: false, filter: runnerMemoryFilter });
    if (startDay !== undefined) pruneMemory(memory, startDay);
  } else {
    mkdirSync(memory, { recursive: true });
  }
}
