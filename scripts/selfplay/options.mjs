import { randomUUID } from "node:crypto";
import { existsSync, readdirSync, statSync } from "node:fs";
import { homedir } from "node:os";
import { basename, dirname, join, relative, resolve, sep } from "node:path";
import { assertRunPath, assertSeparateOutput, canonicalPath, inspectSave, memoryCommitted, readJson } from "./files.mjs";

import { installedGame, installedMod, realSaves, testbed } from "./paths.mjs";
import { dayNumber } from "./report.mjs";

export const help = `Usage: scripts/selfplay-run --save NAME [--days 3] [--player pi|codex:MODEL|outside]
       [--goal TEXT] [--out PATH] [--minutes 180] [--requests N] [--dry-run]
       [--model PROVIDER/MODEL] [--player-command COMMAND]
       [--game-dir PATH] [--saves-dir PATH] [--save-path PATH] [--memory PATH | --empty-memory]
       [--display DISPLAY] [--smapi-log PATH] [--permissions full|configured]
       [--profile private|shared] [--record] [--testkit]
       scripts/selfplay-run --resume RUN_DIR [--dry-run]
       scripts/selfplay-run --recover

--saves-dir selects the source save directory. Private runs use a new XDG config and display.
--profile shared uses the active XDG config and installed game as before.
--model selects pi's model. --player-command launches a custom outside player.
--requests limits pi model requests or outside bridge requests (0 for no limit).
--memory-path is an alias for --memory. Historical saves need matching backup memory or --empty-memory.
--no-steam requires a game copy without a native Steam library and drops Steam launch variables.
`;

const strings = [
  "save", "days", "player", "goal", "out", "minutes", "requests", "model", "player-command",
  "game-dir", "mods-path", "saves-dir", "save-path", "memory", "memory-path", "display", "smapi-log", "permissions", "profile", "resume",
];
export const options = Object.fromEntries(strings.map(name => [name, { type: "string" }]));
options.help = { type: "boolean", short: "h" };
options["dry-run"] = { type: "boolean" };
options["empty-memory"] = { type: "boolean" };
options["no-steam"] = { type: "boolean" };
options.record = { type: "boolean" };
options.testkit = { type: "boolean" };
options.recover = { type: "boolean" };

const dateStamp = () => new Date().toISOString().replace(/[:.]/g, "-");

function integer(value, name, maximum, minimum = 1) {
  const number = Number(value);
  if (!/^\d+$/.test(value) || !Number.isSafeInteger(number) || number < minimum || number > maximum) {
    throw new Error(`--${name} must be an integer from ${minimum} to ${maximum}.`);
  }
  return number;
}

function memoryFor(args, source, activeSource, memoryRoot, initial) {
  const explicit = args.memory ?? args["memory-path"];
  if ((args.memory !== undefined && args["memory-path"] !== undefined) ||
      (explicit !== undefined && args["empty-memory"])) {
    throw new Error("Choose one of --memory, --memory-path, or --empty-memory.");
  }
  if (args["empty-memory"]) return null;

  if (explicit === undefined && source === activeSource) return join(memoryRoot, initial.memoryName);
  const prefix = `${args.save}-`;
  const folder = basename(source);
  const sibling = folder.startsWith(prefix) ? `data-${folder.slice(prefix.length)}` : "memory";
  const candidate = explicit === undefined ? join(dirname(source), sibling) : resolve(explicit);
  for (const farm of [candidate, join(candidate, initial.memoryName)]) {
    if (statSync(join(farm, `player-${initial.playerId}`), { throwIfNoEntry: false })?.isDirectory()) return farm;
  }
  if (basename(candidate) === `player-${initial.playerId}` ||
      (explicit !== undefined && basename(candidate) === "memory" && basename(dirname(candidate)) === initial.date &&
        statSync(candidate, { throwIfNoEntry: false })?.isDirectory() &&
        !readdirSync(candidate).some(name => /^player-/.test(name)))) {
    return candidate;
  }
  if (explicit !== undefined) throw new Error(`Memory at ${candidate} has no player-${initial.playerId} directory for this save.`);
  throw new Error("Historical saves require matching backup memory. Pass --memory PATH or --empty-memory.");
}

export function resumeOptions(args) {
  const extras = Object.keys(args).filter(key => !["resume", "dry-run", "model"].includes(key));
  if (extras.length) throw new Error(`--resume uses the recorded options; remove --${extras.join(", --")}.`);
  const out = resolve(args.resume);
  assertRunPath(out, out, true);
  const result = readJson(join(out, "result.json"));
  if (result.runOptions?.profile !== "private" || !result.modSha256 || !/^Selfplay[a-f0-9]{12}_\d+$/.test(result.saveCopy)) {
    throw new Error("Resume requires a private run with recorded options and a mod hash.");
  }
  const snapshotRoot = join(out, "snapshots");
  const candidates = readdirSync(snapshotRoot, { withFileTypes: true })
    .filter(entry => entry.isDirectory() && /^Y[1-9]\d*-(?:spring|summer|fall|winter)-(?:0[1-9]|1\d|2[0-8])$/.test(entry.name))
    .map(entry => entry.name).sort((a, b) => dayNumber(a) - dayNumber(b));
  const snapshots = [];
  for (const date of candidates) {
    if (snapshots.length && dayNumber(date) !== dayNumber(snapshots.at(-1)) + 1) break;
    const folder = join(snapshotRoot, date);
    const morning = readJson(join(folder, "morning.json"), null);
    const save = join(folder, result.saveCopy, result.saveCopy);
    if (morning?.date !== date || !/^-?\d+$/.test(morning.playerId ?? "") || !existsSync(save) ||
        !memoryCommitted(join(folder, "memory"), morning.playerId, date)) break;
    const saved = inspectSave(save);
    if (saved.date !== date || saved.playerId !== morning.playerId || result.saveCopy !== saved.memoryName) break;
    snapshots.push(date);
  }
  if (!snapshots.length) throw new Error("The run has no complete morning snapshots with committed memory.");
  const completed = dayNumber(snapshots.at(-1)) - dayNumber(snapshots[0]) >= result.daysRequested;
  if (completed && result.daysCompleted === result.daysRequested) {
    throw new Error("The run already completed its requested days.");
  }
  const morning = join(snapshotRoot, snapshots.at(-1));
  return { result, snapshots, completed, incomplete: candidates.slice(snapshots.length), out,
    save: join(morning, result.saveCopy), memory: join(morning, "memory") };
}

export function verifyResume(result, modSha256, model) {
  const differences = [];
  if (result.modSha256 !== modSha256) differences.push(`mod DLL SHA-256: ${result.modSha256} → ${modSha256}`);
  if (result.model !== model) differences.push(`model: ${result.model} → ${model}`);
  if (differences.length) throw new Error(`Cannot resume. Changed ${differences.join("; ")}.`);
}

export function runOptions(input) {
  const resume = input.resume === undefined ? null : resumeOptions(input);
  const args = resume ? { ...resume.result.runOptions, save: resume.result.saveCopy,
    "save-path": resume.save, memory: resume.memory, out: resume.out,
    model: input.model ?? resume.result.runOptions.model } : input;
  const player = args.player ?? "pi";
  if (player !== "pi" && player !== "outside" && !/^codex:[^\s]+$/.test(player)) throw new Error("Choose pi, codex:MODEL, or outside.");
  if ((player === "outside") !== Boolean(args["player-command"])) throw new Error("--player-command is required for player outside and applies only to that player.");
  if (player !== "pi" && args.model) throw new Error("--model applies to pi. For Codex use --player codex:MODEL.");
  if (!/^[^/\\]+_\d+$/.test(args.save ?? "")) throw new Error("--save must be a save file name ending in _WORLDID.");
  const permissions = args.permissions ?? "full";
  if (!["full", "configured"].includes(permissions)) throw new Error("--permissions must be full or configured.");

  // --mods-path is the existing night-shift entry point for an already staged profile.
  const mode = args.profile ?? (args["mods-path"] === undefined ? "private" : "shared");
  if (!["private", "shared"].includes(mode)) throw new Error("--profile must be private or shared.");
  const privateProfile = mode === "private";
  if (privateProfile && (args["mods-path"] !== undefined || args["smapi-log"] !== undefined)) {
    throw new Error("Private runs choose their own mods and SMAPI log paths.");
  }
  if (args.testkit && !privateProfile) throw new Error("--testkit applies only to a private profile.");
  if (args.record && (!privateProfile || args.display !== undefined)) {
    throw new Error("--record requires a display started by the private runner. Remove --display and use --profile private.");
  }
  const activeConfig = resolve(args.sourceConfig ?? process.env.XDG_CONFIG_HOME ?? join(homedir(), ".config"));
  const sourceProfile = join(activeConfig, "StardewPilot");
  const activeSaves = join(activeConfig, "StardewValley", "Saves");
  const source = canonicalPath(resolve(args["save-path"] ?? join(args["saves-dir"] ?? process.env.SAVES_DIR ?? activeSaves, args.save)));
  const defaultGame = join(testbed(), "six-fixes", "game");
  const game = resolve(args["game-dir"] ?? process.env.GAME_DIR ?? (privateProfile && existsSync(defaultGame) ? defaultGame : installedGame()));
  const noSteam = privateProfile || Boolean(args["no-steam"]);
  if (noSteam && readdirSync(game).some(name => /^(?:libsteam|steam_api)/i.test(name))) {
    throw new Error("Private/--no-steam runs require a game copy without the native Steam library. Set --game-dir.");
  }
  const out = canonicalPath(resolve(args.out ?? join("runs", `${dateStamp()}-${player.split(":")[0]}`)));
  const runtime = privateProfile ? join(out, "private") : null;
  const configHome = runtime ? join(runtime, "config") : activeConfig;
  const modsPath = runtime ? join(runtime, "mods") : args["mods-path"] === undefined ? null : resolve(args["mods-path"]);
  if (modsPath && !runtime) {
    assertSeparateOutput(modsPath, [game, activeSaves, join(homedir(), ".config", "StardewPilot")]);
    if (!process.env.XDG_CONFIG_HOME || canonicalPath(configHome) === canonicalPath(join(homedir(), ".config"))) {
      throw new Error("--mods-path requires an isolated XDG_CONFIG_HOME.");
    }
  }
  const mod = join(modsPath ?? join(game, "Mods"), "StardewPilot");
  const profile = join(configHome, "StardewPilot");
  const configSource = privateProfile ? installedMod() : mod;
  if (!existsSync(join(source, args.save))) throw new Error(`Save file not found: ${join(source, args.save)}`);
  const initial = inspectSave(join(source, args.save));
  if (!/^-?\d+$/.test(initial.playerId ?? "")) throw new Error("Save has no valid player ID.");
  if (resume && initial.date !== resume.snapshots.at(-1)) throw new Error("The last snapshot's save date does not match its folder.");
  const farm = resume?.result.saveCopy.split("_")[0] ?? `Selfplay${randomUUID().replaceAll("-", "").slice(0, 12)}`;
  const copyName = `${farm}_${initial.worldId}`;
  const memoryRoot = join(mod, "data");
  const memorySource = memoryFor(args, source, canonicalPath(join(activeSaves, args.save)), join(configSource, "data"), initial);
  const keptMorning = basename(source) === "save" && basename(dirname(source)) === initial.date &&
    memorySource === join(dirname(source), "memory");
  const protectedPaths = [realSaves(), installedMod(), activeSaves, sourceProfile, game,
    ...(resume ? [] : [source, memorySource]), ...(runtime ? [] : [modsPath])].filter(Boolean);
  assertSeparateOutput(out, protectedPaths);
  for (const path of protectedPaths.map(canonicalPath)) {
    const suffix = relative(out, path);
    if (!suffix || (suffix !== ".." && !suffix.startsWith(`..${sep}`))) throw new Error(`Output contains a protected path: ${path}`);
  }
  if (runtime) {
    for (const path of [runtime, profile, mod, memoryRoot, join(configHome, "StardewValley", "Saves")]) {
      if (canonicalPath(path) !== path) throw new Error(`Private profile paths must not use symlinks: ${path}`);
    }
  }
  const launcher = player === "pi" ? readJson(join(configSource, "config.json"), {}).Launcher : null;
  const wrapperModel = player === "pi" && launcher?.UseWrapper !== false ? readJson(join(sourceProfile, "agent.json"), {}).model : null;
  const model = player === "pi" ? (args.model || wrapperModel || launcher?.Model) : player === "outside" ? null : player.slice("codex:".length);
  const display = args.display ?? (runtime ? null : process.env.DISPLAY ?? ":1");
  const smapiLog = join(configHome, "StardewValley", "ErrorLogs", "SMAPI-latest.txt");
  const days = integer(args.days ?? "3", "days", 10000);
  const minutes = integer(args.minutes ?? "180", "minutes", 525600);
  const requestLimit = integer(args.requests ?? "0", "requests", 2147483647, 0);
  const runOptions = {
    profile: mode, player, model: args.model, permissions, goal: args.goal ?? "", days: String(days),
    minutes: String(minutes), requests: String(requestLimit), "game-dir": game,
    display: args.display, record: Boolean(args.record), testkit: Boolean(args.testkit), "player-command": args["player-command"], sourceConfig: activeConfig,
  };
  return {
    player, permissions, configHome, game, mod, modsPath, profile, initial, farm, copyName, memoryRoot, noSteam,
    runtime, sourceProfile, originalSave: resume?.result.save ?? args.save, resume, runOptions: resume?.result.runOptions ?? runOptions,
    suppliedProfile: !runtime && Boolean(modsPath), record: Boolean(args.record),
    source, sourceName: args.save, save: join(configHome, "StardewValley", "Saves", copyName),
    memorySource, keptMorning, memory: join(memoryRoot, copyName), out, goal: args.goal ?? "",
    days, minutes, requestLimit, display, model,
    smapiLog: runtime ? smapiLog : resolve(args["smapi-log"] ?? process.env.SMAPI_LOG ?? smapiLog),
    command: args["player-command"],
  };
}
