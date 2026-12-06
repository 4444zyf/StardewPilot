import { createHash, randomUUID } from "node:crypto";
import {
  copyFileSync, cpSync, existsSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, renameSync, rmSync, writeFileSync,
} from "node:fs";
import { dirname, join, resolve } from "node:path";
import { setTimeout as wait } from "node:timers/promises";
import { fileURLToPath } from "node:url";
import { parseArgs } from "node:util";
import { connect, readTool } from "./bridge.mjs";
import { assertRunPath, inspectSave, makeCopy, memoryCommitPath, memoryCommitted, readJson, releaseSettingsLock, replaceSettings, restoreSettings, runnerMemoryFilter, settingsLock, writeJson } from "./files.mjs";
import { dateKey, dayNumber, environmentWarnings, resultFor, watcherDays } from "./report.mjs";
import { help, options, runOptions, verifyResume } from "./options.mjs";
import { alive, focusGame, gamePids, groupOf, processInfo, startProcess, stopProcess } from "./processes.mjs";
import { bootId, recoverSettings } from "./recover.mjs";
import { buildPilot, checkNamespace, dllHash, fitGameWindow, originalHashes, privateGame, stagePrivate, startDisplay } from "./private.mjs";
import { ffmpegPath, finishRecording, recordDisplay } from "./recording.mjs";

const script = name => fileURLToPath(new URL(name, import.meta.url));
const shellQuote = value => "'" + value.replaceAll("'", "'\\''") + "'";

function configure(o, lock, changes) {
  const modPath = join(o.mod, "config.json");
  const config = readJson(modPath, {});
  const launcher = config.Launcher ?? {};
  const wrapperPath = join(o.profile, "agent.json");
  const extension = resolve(o.game, launcher.ExtensionPath || join(o.mod, "agent", "src", "index.ts"));
  const wrapper = o.player === "pi" && (launcher.UseWrapper ?? true) &&
    existsSync(join(dirname(extension), "wrapper", "main.ts"));
  const settings = wrapper ? readJson(wrapperPath, {}) : {};
  const model = o.player === "pi"
    ? (o.model || settings.model || launcher.Model)
    : (o.player === "outside" ? null : o.player.slice("codex:".length));
  if (o.player === "pi" && (typeof model !== "string" || !model.trim() || (wrapper && !/^[^/\s]+\/\S+$/.test(model)))) {
    throw new Error(`Set a pi model with --model PROVIDER/MODEL or configure it in ${wrapperPath} or ${modPath} (Launcher.Model).`);
  }

  const autopilot = {
    ...config.Autopilot, FullSelfPlay: o.permissions === "full",
    AlwaysAllow: { Ship: false, Sell: false, Spend: false, Gift: false, Trash: false, ...config.Autopilot?.AlwaysAllow },
  };
  const selfPlay = { ...config.SelfPlay, Unattended: true };
  if (o.player === "pi" && o.requestLimit) {
    const daily = selfPlay.DailyRequestBudget ?? 120;
    selfPlay.DailyRequestBudget = daily > 0 ? Math.min(daily, o.requestLimit) : o.requestLimit;
  }
  const finalConfig = {
    ...config,
    Launcher: { ...launcher, Enabled: o.player === "pi", ...(o.player === "pi" ? { Model: model } : {}) },
    Dev: { ...config.Dev, AutoLoadSave: o.copyName, FreezeTime: false },
    SelfPlay: selfPlay,
    Autopilot: autopilot,
    Routines: { ...config.Routines, StartThemselves: false },
    PauseWhileThinking: true, MorningBriefing: false, WhatIf: false,
  };
  if (wrapper) {
    mkdirSync(o.profile, { recursive: true });
    replaceSettings(changes, lock, wrapperPath, { ...settings, model });
  }
  replaceSettings(changes, lock, modPath, finalConfig);
  return { model, wrapper, earliestBedTime: selfPlay.EarliestBedTime ?? 1800, fullSelfPlay: autopilot.FullSelfPlay, alwaysAllow: autopilot.AlwaysAllow };
}

function outsidePlayer(o, env) {
  const pilot = `SELFPLAY_OUT=${shellQuote(o.out)} ${shellQuote(process.execPath)} ${shellQuote(script("pilot.mjs"))}`;
  const notes = `Read and update notes.md in the run folder to carry plans across restarts. Append any mod failures to failures.md.`;
  const prompt = `Play Stardew Valley toward the standing goal in read_memory until the runner stops you. Use only this command to drive it:
${pilot} tools
${pilot} get_status
${pilot} TOOL '{"argument":"value"}'
Call tools one at a time. The game clock pauses between tools. Each morning use get_status and read_memory, then do useful farm jobs. Go to bed in the evening and wait for the next day. If interrupted, use get_status to resume. ${notes} Keep writes in the run folder and through bridge gameplay tools. Leave the game process, save files, run metadata, configuration and repository alone.`;
  if (o.player === "outside") {
    const playerEnv = {
      ...(o.suppliedProfile ? { SELFPLAY_COPY_NAME: o.copyName } : {}),
      ...env,
      SELFPLAY_PILOT: script("pilot.mjs"),
      SELFPLAY_USAGE: join(o.out, "player-usage.json"),
    };
    return startProcess("bash", ["-c", o.command], o.out, playerEnv, join(o.out, "player.log"));
  }
  return startProcess("codex", [
    "-a", "never", "exec", "--skip-git-repo-check", "--ephemeral", "--json", "--sandbox", "workspace-write",
    "-c", "sandbox_workspace_write.network_access=true", "-m", o.player.slice("codex:".length), prompt,
  ], o.out, env, join(o.out, "player.log"));
}

function collectDay(o, memory, date, records, facts) {
  const player = join(memory, `player-${o.initial.playerId}`);
  for (const [folder, file] of [
    ["selfplay", `${date}.json`],
    ["selfplay", `${date}.timeline.jsonl`],
    ["days", `${date}.facts.json`],
  ]) {
    const source = join(player, folder, file);
    const destination = join(o.out, "days", file);
    assertRunPath(o.out, destination);
    if (existsSync(source)) {
      assertRunPath(o.out, source);
      copyFileSync(source, destination);
    } else {
      rmSync(destination, { force: true });
    }
  }
  const day = join(o.out, "days", `${date}.json`);
  if (existsSync(day)) records.set(date, readJson(day));
  const daily = readJson(join(o.out, "days", `${date}.facts.json`), null);
  if (daily?.committed === true && daily.date === date) facts.set(date, daily);
}

function saveMorning(o, mornings, records, facts, status, snapshot = inspectSave(join(o.save, o.copyName))) {
  const previous = mornings.at(-1);
  if (previous?.date === snapshot.date) return true;
  if (!memoryCommitted(o.memory, o.initial.playerId, snapshot.date)) return false;
  if (previous && dayNumber(snapshot.date) !== dayNumber(previous.date) + 1) {
    throw new Error(`Missed a morning between ${previous.date} and ${snapshot.date}.`);
  }
  const destination = join(o.out, "snapshots", snapshot.date);
  assertRunPath(o.out, destination);
  if (o.runtime) {
    assertRunPath(o.out, o.save, true);
    assertRunPath(o.out, o.memory, true);
  }
  const temporary = mkdtempSync(destination + ".copying-");
  const morning = {
    ...snapshot,
    weather: status?.weatherToday ?? snapshot.weather,
    luck: status?.dailyLuck ?? snapshot.luck,
    conditionsFromBridge: Boolean(status),
  };
  try {
    cpSync(o.save, join(temporary, o.copyName), { recursive: true });
    if (inspectSave(join(temporary, o.copyName, o.copyName)).date !== snapshot.date) {
      throw new Error(`Save changed while copying the ${snapshot.date} morning snapshot.`);
    }
    cpSync(o.memory, join(temporary, "memory"), { recursive: true, filter: runnerMemoryFilter });
    if (!memoryCommitted(join(temporary, "memory"), o.initial.playerId, snapshot.date)) {
      throw new Error(`Memory changed while copying the ${snapshot.date} morning snapshot.`);
    }
    writeJson(join(temporary, "morning.json"), morning);
    renameSync(temporary, destination);
  } finally {
    rmSync(temporary, { recursive: true, force: true });
  }
  mornings.push(morning);
  if (previous) collectDay(o, join(destination, "memory"), previous.date, records, facts);
  console.log(`Morning ${snapshot.date}: ${snapshot.money}g`);
  return true;
}

function archiveLog(o, generation) {
  if (!generation || !existsSync(o.smapiLog)) return;
  const source = readFileSync(o.smapiLog, "utf8");
  const name = join(o.out, `SMAPI-${generation}.txt`);
  writeFileSync(name, source, { mode: 0o600 });
  copyFileSync(name, join(o.out, "SMAPI-latest.txt"));
  return source;
}

function playerUsage(o) {
  const requests = readFileSync(join(o.out, "bridge-requests.jsonl"), "utf8").split("\n").filter(Boolean).map(line => JSON.parse(line));
  const byDay = {};
  for (const { date } of requests) byDay[date] = (byDay[date] ?? 0) + 1;
  const tokens = [];
  if (o.player.startsWith("codex:") && existsSync(join(o.out, "player.log"))) {
    for (const line of readFileSync(join(o.out, "player.log"), "utf8").split("\n")) {
      if (!line.startsWith("{")) continue;
      let event;
      try { event = JSON.parse(line); } catch { continue; }
      if (event.type === "turn.completed" && event.usage) {
        tokens.push((event.usage.input_tokens ?? 0) + (event.usage.output_tokens ?? 0));
      }
    }
  }
  let reportedTokens;
  if (o.player === "outside") {
    try {
      const count = readJson(join(o.out, "player-usage.json"), {}).tokens;
      if (Number.isSafeInteger(count) && count >= 0) reportedTokens = count;
    } catch (error) {
      console.error(`selfplay-run: could not read outside player usage: ${error.message}`);
    }
  }
  return {
    requests: requests.length, byDay,
    tokens: reportedTokens ?? (tokens.length ? tokens.reduce((sum, n) => sum + n, 0) : null),
  };
}

async function run(o) {
  const startedAt = performance.now();
  let interrupted;
  const signals = ["SIGINT", "SIGTERM", "SIGHUP"];
  const onSignal = sig => { interrupted ??= sig; };
  for (const sig of signals) process.on(sig, onSignal);

  const lock = o.modsPath ? join(o.profile, "selfplay.lock") : settingsLock();
  const changes = [];
  let locked = false;
  let outputCreated = false;
  let settings;
  let game, player, client, display, recording, originals, namespace, ffmpeg;
  let gameStarts = o.resume ? Math.max(o.resume.result.gameStarts ?? 0, ...readdirSync(o.out)
    .map(name => Number(/^(?:SMAPI|recording|game-start)-(\d+)[.]/.exec(name)?.[1] ?? 0))) : 0;
  let playerStarts = o.resume?.result.playerStarts ?? 0;
  let recordMoney;
  let actualGoal = o.goal || null;
  let dayRequests = 0;
  let pastRequests = o.resume?.result.requests ?? 0;
  let lastUsageDate;
  let startedGeneration = false;
  let quickFailures = 0;
  let outsideFailures = 0;
  let logBeforeStart;
  let logArchived;
  const logs = o.resume ? readdirSync(o.out).filter(name => /^SMAPI-\d+\.txt$/.test(name))
    .map(name => readFileSync(join(o.out, name), "utf8")) : [];
  const mornings = [];
  const records = new Map();
  const facts = new Map();
  let ended = { reason: "error", error: "Runner stopped before initialization." };
  const elapsed = () => (performance.now() - startedAt) / 60_000;
  const stopReason = () => interrupted ? "interrupted" : elapsed() >= o.minutes ? "time-limit" : null;

  const outside = o.player !== "pi";
  const env = { ...process.env, ...(o.display ? { DISPLAY: o.display } : {}), XDG_CONFIG_HOME: o.configHome, SELFPLAY_OUT: o.out };
  if (o.noSteam) for (const key of Object.keys(env)) {
    if (/^steam/i.test(key) || ["LD_PRELOAD", "LD_LIBRARY_PATH"].includes(key)) delete env[key];
  }
  if (o.runtime) {
    Object.assign(env, {
      XDG_DATA_HOME: join(o.runtime, "share"), XDG_CACHE_HOME: join(o.runtime, "cache"),
      XDG_STATE_HOME: join(o.runtime, "state"), TMPDIR: join(o.runtime, "tmp"),
    });
    if (!o.display) {
      delete env.WAYLAND_DISPLAY;
      env.SDL_VIDEODRIVER = "x11";
    }
  }
  process.env.XDG_CONFIG_HOME = o.configHome;
  for (const key of ["STARDEWPILOT_URL", "STARDEWPILOT_TOKEN"]) {
    delete env[key];
    delete process.env[key]; // Use the local game's connection file for the supervisor, too.
  }

  function rememberChildren() {
    const identity = child => child?.started ? { pid: child.pid, started: child.started } : null;
    writeJson(join(lock, "children.json"), {
      game: identity(game), player: identity(player), display: identity(display), recorder: identity(recording?.child),
    });
  }

  let launchedHere = false;

  async function stopGeneration() {
    client?.close();
    client = undefined;
    await stopProcess(player);
    player = undefined;
    await stopProcess(game, true);
    game = undefined;
    if (recording) {
      const current = recording;
      recording = undefined;
      await finishRecording(current);
    }
    if (locked) rememberChildren();
    if (!logArchived && launchedHere && gameStarts && existsSync(o.smapiLog)) {
      const now = readFileSync(o.smapiLog, "utf8");
      if (now !== logBeforeStart) logs.push(archiveLog(o, gameStarts));
      logArchived = true;
    }
  }

  try {
    if (gamePids().length) throw new Error("Stardew Valley is already running. Close it before starting a self-play run.");
    if (!existsSync(join(o.game, "StardewModdingAPI"))) throw new Error(`SMAPI is required in ${o.game}.`);
    if (o.runtime) {
      originals = originalHashes();
      namespace = checkNamespace();
      if (o.record) ffmpeg = ffmpegPath();
    }

    if (!o.resume) {
      mkdirSync(o.out, { mode: 0o700 });
      mkdirSync(join(o.out, "days"));
      mkdirSync(join(o.out, "snapshots"));
      writeFileSync(join(o.out, "bridge-requests.jsonl"), "", { mode: 0o600 });
    }
    if (o.runtime) {
      const build = mkdtempSync(join(o.out, ".build-"));
      try {
        if (o.resume) verifyResume(o.resume.result, dllHash(o.mod), o.model);
        buildPilot(o, build);
        if (o.resume) verifyResume(o.resume.result, dllHash(build), o.model);
        else stagePrivate(o, build);
      } finally {
        rmSync(build, { recursive: true, force: true });
      }
    }
    if (!existsSync(join(o.mod, "manifest.json"))) throw new Error(`StardewPilot is required in ${o.mod}.`);
    if (o.resume) assertRunPath(o.out, o.out, true);
    await recoverSettings(lock);
    try { mkdirSync(dirname(lock), { mode: 0o700, recursive: true }); mkdirSync(lock, { mode: 0o700 }); } catch (error) {
      if (error.code === "EEXIST") throw new Error(`A run has the game profile locked: ${lock}`);
      throw error;
    }
    locked = true;
    writeJson(join(lock, "owner.json"), { pid: process.pid, started: processInfo(process.pid).started, boot: bootId(), out: o.out });
    if (process.env.STARDEWPILOT_RUNNER_JOURNAL) writeJson(process.env.STARDEWPILOT_RUNNER_JOURNAL, lock);
    if (o.runtime) mkdirSync(env.TMPDIR, { recursive: true, mode: 0o700 });

    settings = configure(o, lock, changes);
    if (o.resume) {
      verifyResume(o.resume.result, dllHash(o.mod), settings.model);
      for (const date of o.resume.incomplete) {
        const path = join(o.out, "snapshots", date);
        renameSync(path, `${path}.incomplete-${randomUUID()}`);
      }
      for (const [index, date] of o.resume.snapshots.entries()) {
        const snapshot = join(o.out, "snapshots", date);
        mornings.push(readJson(join(snapshot, "morning.json")));
        if (index) collectDay(o, join(snapshot, "memory"), o.resume.snapshots[index - 1], records, facts);
      }
      // Discard work after the last fully archived morning.
      restoreMorning();
    } else {
      mkdirSync(dirname(o.save), { recursive: true });
      mkdirSync(o.memoryRoot, { recursive: true });
      const useArchivedMemory = o.keptMorning || (o.suppliedProfile && outside);
      makeCopy({ ...o, startDay: useArchivedMemory ? undefined : dayNumber(o.initial.date) });
      // The input save and its selected memory are the baseline before the game starts.
      const marker = memoryCommitPath(o.memory, o.initial.playerId);
      mkdirSync(dirname(marker), { recursive: true });
      writeFileSync(marker, o.initial.date + "\n", { mode: 0o600 });
      saveMorning(o, mornings, records, facts, null);
    }
    writeJson(join(o.out, "state.json"), { date: o.initial.date, requestLimit: o.requestLimit });
    outputCreated = true;
    if (o.resume?.completed) {
      ended = { reason: "day-limit", money: mornings.at(-1).money };
      return;
    }
    ended = { reason: "error" };
    writeResult();
    if (o.runtime && !o.display) await startDisplay(o, env, child => { display = child; rememberChildren(); });

    let bootAt = 0;
    let lastBridgeOK = 0;
    let playerStartedAt = 0;
    let bridgeFailures = 0;
    let launcherPID;
    let savedEvent = false;
    let transitionAt;
    let bootDate;
    let windowFitted;
    while (!stopReason()) {
      if (!alive(game)) {
        if (game) {
          console.log("Game exited. Restarting from the last save.");
          if (performance.now() - bootAt < 90_000 && ++quickFailures >= 4) throw new Error("Game exited four times during startup or shortly after loading.");
          await stopGeneration();
          if (!saveMorning(o, mornings, records, facts, null)) {
            console.log(`Save and memory dates disagree. Restoring ${mornings.at(-1).date}.`);
            restoreMorning();
            transitionAt = undefined;
            savedEvent = false;
          }
          pastRequests += dayRequests;
          dayRequests = 0;
          lastUsageDate = undefined;
          await wait(1000);
          if (stopReason()) break;
        }
        if (gamePids().length) throw new Error("A different Stardew Valley process started while the run was active.");
        bootDate = inspectSave(join(o.save, o.copyName)).date;
        logBeforeStart = existsSync(o.smapiLog) ? readFileSync(o.smapiLog, "utf8") : undefined;
        logArchived = false;
        gameStarts++;
        launchedHere = true;
        writeJson(join(o.out, `game-start-${gameStarts}.json`), { at: new Date().toISOString() });
        if (o.record) {
          recording = recordDisplay(o, ffmpeg, gameStarts, env, display);
          rememberChildren();
        }
        const gameArgs = ["--no-terminal", ...(o.modsPath ? ["--mods-path", o.modsPath] : [])];
        const [exe, ...args] = o.runtime
          ? privateGame(o, env, namespace, gameArgs) : ["./StardewModdingAPI", ...gameArgs];
        game = startProcess(exe, args, o.game, {
          ...env, ...(o.noSteam ? {} : { SteamAppId: "413150" }),
          ...(o.modsPath ? { NIGHT_SAVE_ID: o.copyName } : {}),
        }, join(o.out, "game.log"));
        rememberChildren();
        bootAt = lastBridgeOK = performance.now();
        startedGeneration = false;
        windowFitted = false;
        launcherPID = undefined;
        savedEvent = false;
        transitionAt = undefined;
        console.log(`Starting SMAPI (attempt ${gameStarts}) on ${env.DISPLAY}`);
      }

      if (recording && !alive(recording.child)) throw new Error(`Recorder exited. See ${recording.base}.log.`);
      if (alive(display) && !windowFitted) windowFitted = fitGameWindow(env);
      let status;
      try {
        if (!client || client.isClosed) {
          const connectionPath = join(o.profile, "bridge.json");
          const bridgePid = readJson(connectionPath, {}).pid;
          if (Number.isInteger(bridgePid) && gamePids().includes(bridgePid) && groupOf(bridgePid) === game.pid) {
            client = await connect();
            if (outside) client.notify("agent/status", { busy: true, activity: "Outside player is thinking" });
            client.onGameEvent(event => {
              if (event.type === "saved") savedEvent = true;
            });
          } else {
            throw new Error("Waiting for this game's bridge.");
          }
        }
        status = await readTool(client, "get_status");
        if (status.saveLoaded) lastBridgeOK = performance.now();
        bridgeFailures = 0;
      } catch {
        if (++bridgeFailures >= 3) {
          client?.close();
          client = undefined;
        }
      }
      if (gamePids().some(pid => groupOf(pid) !== game.pid)) {
        throw new Error("A different Stardew Valley process started while the run was active.");
      }
      if (performance.now() - lastBridgeOK > 120_000) {
        if (++quickFailures >= 4) throw new Error("The copied save did not respond through the bridge after four starts.");
        console.log("Bridge or save stopped responding. Restarting SMAPI.");
        await stopGeneration();
        pastRequests += dayRequests;
        dayRequests = 0;
        lastUsageDate = undefined;
        continue;
      }
      if (!status?.saveLoaded) {
        await wait(500);
        continue;
      }
      if (status.farm !== o.farm || status.multiplayer !== "single-player") {
        throw new Error("The bridge did not load the isolated, single-player copy.");
      }
      if (startedGeneration && performance.now() - bootAt > 120_000) quickFailures = 0;
      if (stopReason()) break;
      recordMoney = status.money;

      const date = dateKey(status.date);
      if (bootDate !== undefined) {
        // Loading a save can apply display preferences again. Fit the loaded game before self-play starts.
        if (alive(display) && !fitGameWindow(env)) {
          if (performance.now() - bootAt > 120_000) throw new Error("Could not fit the Stardew Valley window to the private display.");
          await wait(500);
          continue;
        }
        windowFitted = true;
        if (date !== bootDate) {
          throw new Error(`Morning date mismatch on load: expected ${bootDate} from the copied save, but Stardew loaded ${date}.`);
        }
        bootDate = undefined;
      }
      const previous = mornings.at(-1).date;
      if (date === previous && transitionAt !== undefined) {
        throw new Error(`Morning date regression: Stardew returned to ${date} after reporting the next day.`);
      }
      if (previous !== date) {
        if (dayNumber(date) !== dayNumber(previous) + 1) {
          throw new Error(`Morning date mismatch: expected the next day after ${previous}, but Stardew reported ${date}.`);
        }
        // Saved follows the mod's day-record commit. A reconnect can miss the event, so also check the disk.
        transitionAt ??= performance.now();
        if (startedGeneration && !savedEvent && performance.now() - transitionAt < 3_000) {
          await wait(300);
          continue;
        }
        const snapshot = inspectSave(join(o.save, o.copyName));
        if (snapshot.date !== date) {
          if (snapshot.date !== previous || performance.now() - transitionAt >= 120_000) {
            throw new Error(`Morning date mismatch while saving: Stardew reported ${date}, but the copied save is dated ${snapshot.date}.`);
          }
          await wait(500);
          continue;
        }
        if (!saveMorning(o, mornings, records, facts, status, snapshot)) {
          if (performance.now() - transitionAt >= 120_000)
            throw new Error(`Saved ${date}, but the mod did not commit memory for that morning.`);
          await wait(500);
          continue;
        }
        transitionAt = undefined;
        savedEvent = false;
        writeJson(join(o.out, "state.json"), { date, requestLimit: o.requestLimit });
        recordMoney = snapshot.money;
      }
      const morning = mornings.at(-1);
      if (!morning.conditionsFromBridge) {
        morning.weather = status.weatherToday ?? morning.weather;
        morning.luck = status.dailyLuck ?? morning.luck;
        morning.conditionsFromBridge = true;
      }
      if (dayNumber(date) - dayNumber(mornings[0].date) >= o.days) {
        if (lastUsageDate) pastRequests += Math.max(dayRequests, records.get(lastUsageDate)?.requests ?? 0);
        dayRequests = 0;
        ended = { reason: "day-limit", money: mornings.at(-1).money };
        break;
      }
      if (lastUsageDate && date !== lastUsageDate) {
        pastRequests += Math.max(dayRequests, records.get(lastUsageDate)?.requests ?? 0);
        dayRequests = 0;
      }
      if (lastUsageDate && lastUsageDate !== date) writeResult();
      lastUsageDate = date;

      if (!outside) {
        if (!launcherPID && existsSync(o.smapiLog)) {
          const launched = readFileSync(o.smapiLog, "utf8").match(/Launcher: started (?:the agent wrapper|pi) \(pid (\d+)\)/);
          const pid = Number(launched?.[1]);
          if (Number.isInteger(pid) && groupOf(pid) === game.pid) launcherPID = pid;
        }
        const wrapper = settings.wrapper ? readJson(join(o.profile, "agent-status.json"), {}) : null;
        const launcherAlive = Number.isInteger(launcherPID) && groupOf(launcherPID) === game.pid;
        const wrapperOwned = launcherAlive && wrapper?.pid === launcherPID;
        const ready = launcherAlive && (!settings.wrapper || (wrapperOwned && wrapper.state === "running"));
        if (wrapperOwned && wrapper.state === "needs_setup") {
          const detail = typeof wrapper.message === "string" ? ` ${wrapper.message}` : "";
          throw new Error(`The selected pi model requires setup in the copilot settings page.${detail}`);
        }
        if (wrapperOwned && wrapper.model !== settings.model) throw new Error("The wrapper changed models during the run.");
        if ((!launcherAlive && startedGeneration) || (!startedGeneration && !ready && performance.now() - bootAt > 120_000) ||
            (wrapperOwned && wrapper.state === "error")) {
          if (++quickFailures >= 4) throw new Error("The pi launcher failed four times.");
          console.log("Pi launcher stopped. Restarting SMAPI and pi.");
          await stopGeneration();
          pastRequests += dayRequests;
          dayRequests = 0;
          lastUsageDate = undefined;
          continue;
        }
        if (!startedGeneration && !ready) {
          await wait(500);
          continue;
        }
      }

      try {
        const memory = await readTool(client, "read_memory");
        if (memory.date !== date) continue; // The world advanced between the two bridge calls.
        dayRequests = memory.selfPlay.requestsToday;
        if (!startedGeneration) {
          focusGame(game.pid, env);
          const state = await readTool(client, "set_self_play", { enabled: true, ...(o.goal ? { goal: o.goal } : {}) });
          if (!state.selfPlay.enabled) throw new Error("The bridge could not enable self-play.");
          actualGoal = state.goal ?? actualGoal;
          startedGeneration = true;
        }
      } catch (error) {
        if (!client || client.isClosed || !alive(game) || /Bridge did not answer/.test(error.message)) {
          await wait(500);
          continue;
        }
        throw error;
      }

      const requests = outside ? readFileSync(join(o.out, "bridge-requests.jsonl"), "utf8").split("\n").filter(Boolean).length : pastRequests + dayRequests;
      if (o.requestLimit && requests >= o.requestLimit) {
        ended = { reason: "request-limit", money: recordMoney };
        break;
      }
      if (outside && o.suppliedProfile && player && !alive(player)) {
        if (player.exitCode !== 0) throw new Error("The isolated replay player failed.");
        ended = { reason: "player-completed", money: recordMoney };
        break;
      }
      if (outside && !alive(player)) {
        if (player) {
          outsideFailures = performance.now() - playerStartedAt < 10_000 ? outsideFailures + 1 : 0;
          if (outsideFailures >= 4) throw new Error("The outside player exited four times within ten seconds.");
        }
        await stopProcess(player);
        player = outsidePlayer(o, env);
        rememberChildren();
        playerStarts++;
        playerStartedAt = performance.now();
      }
      await wait(750);
    }
    if (ended.reason === "error") ended = { reason: stopReason() ?? "interrupted", money: recordMoney };
  } catch (error) {
    ended = { reason: "error", error: error.message, money: recordMoney };
  } finally {
    try {
      try { await stopGeneration(); } catch (error) {
        ended = { reason: "error", error: error.message, money: ended.money };
      }
      try { await stopProcess(display); } catch (error) {
        ended = { reason: "error", error: ended.error ?? error.message, money: ended.money };
      }
      if (outputCreated && mornings.length) {
        try {
          saveMorning(o, mornings, records, facts, null);
        } catch (error) {
          ended = { reason: "error", error: ended.error ?? error.message, money: ended.money };
        }
      }
      if (locked) {
        try {
          restoreSettings(changes);
          releaseSettingsLock(lock);
        } catch (error) {
          ended = { reason: "error", error: `Settings restore failed. Originals remain in ${lock}: ${error.message}`, money: ended.money };
        }
      }
    } finally {
      for (const sig of signals) process.off(sig, onSignal);
      if (originals) {
        try {
          const after = originalHashes();
          const changed = Object.keys(originals).filter(path => originals[path] !== after[path]);
          if (changed.length) throw new Error(`Private run changed protected originals: ${changed.join(", ")}.`);
        } catch (error) {
          ended = { reason: "error", error: [ended.error, error.message].filter(Boolean).join(" "), money: ended.money };
        }
      }
      if (outputCreated) writeResult();
    }
  }

  function restoreMorning() {
    const archived = join(o.out, "snapshots", mornings.at(-1).date);
    for (const path of [o.save, o.memory]) {
      if (o.runtime) assertRunPath(o.out, path);
      rmSync(path, { recursive: true, force: true });
    }
    cpSync(join(archived, o.copyName), o.save, { recursive: true });
    cpSync(join(archived, "memory"), o.memory, { recursive: true, filter: runnerMemoryFilter });
  }

  function writeResult() {
    const dll = join(o.mod, "StardewPilot.dll");
    const meta = {
      player: o.player, model: settings?.model ?? o.model ?? null, goal: actualGoal,
      save: o.originalSave, saveCopy: o.copyName, saveCopyPath: o.save, memoryCopyPath: o.memory,
      daysRequested: o.days, minutesLimit: o.minutes, requestLimit: o.requestLimit, runOptions: o.runOptions,
      unattended: true, permissions: o.permissions,
      modVersion: readJson(join(o.mod, "manifest.json"), {}).Version ?? null,
      modSha256: existsSync(dll) ? createHash("sha256").update(readFileSync(dll)).digest("hex") : null,
      ...settings, gameStarts, playerStarts, environmentWarnings: environmentWarnings(logs),
    };
    const reachedTarget = dayNumber(mornings.at(-1).date) - dayNumber(mornings[0].date) >= o.days;
    const result = resultFor({
      meta, mornings, records, facts, watchers: watcherDays(logs),
      usage: o.player === "pi" ? { requests: pastRequests + dayRequests } : playerUsage(o),
      ended: {
        ...(ended.reason === "error" && !ended.error ? { reason: "running" } : ended),
        ...(reachedTarget ? { money: mornings.at(-1).money } : {}),
        realMinutes: Math.round(((o.resume?.result.realMinutes ?? 0) + elapsed()) * 100) / 100,
      },
    });
    writeJson(join(o.out, "result.json"), result);
  }

  if (ended.reason === "error") throw new Error(ended.error);
  console.log(`Stopped at ${ended.reason}. Result: ${join(o.out, "result.json")}`);
  if (interrupted) process.exitCode = { SIGINT: 130, SIGTERM: 143, SIGHUP: 129 }[interrupted];
}

try {
  const { values } = parseArgs({ options });
  if (values.help) {
    console.log(help);
  } else if (values.recover) {
    if (Object.keys(values).length !== 1) throw new Error("--recover must be used on its own.");
    if (!await recoverSettings(settingsLock())) console.log("No interrupted self-play run to recover.");
  } else {
    const o = runOptions(values);
    if (values["dry-run"]) {
      if (!existsSync(join(o.game, "StardewModdingAPI"))) throw new Error(`SMAPI is required in ${o.game}.`);
      if (o.runtime) checkNamespace();
      if (o.record) ffmpegPath();
      if (o.resume) verifyResume(o.resume.result, dllHash(o.mod), o.model);
      if (o.runtime && o.player === "pi" && !/^[^/\s]+\/\S+$/.test(o.model ?? "")) {
        throw new Error(`Set a pi model with --model PROVIDER/MODEL or configure it in ${join(o.sourceProfile, "agent.json")} or the mod config (Launcher.Model).`);
      }
      console.log(JSON.stringify({
        game: o.game, noSteam: o.noSteam, profile: o.runOptions.profile, modsPath: o.modsPath,
        display: o.display ?? "private Xvnc", record: o.record, resumeFrom: o.resume ? o.initial.date : undefined, copySave: [o.source, o.save], playerId: o.initial.playerId,
        copyMemory: o.memorySource ? [o.memorySource, o.memory] : null,
        configToRestore: join(o.mod, "config.json"),
        wrapperSettingsToRestore: o.player === "pi" ? join(o.profile, "agent.json") : null,
        player: o.player, model: o.model ?? null,
        command: o.command, goal: o.goal, unattended: true, permissions: o.permissions,
        limits: { days: o.days, minutes: o.minutes, requests: o.requestLimit }, log: o.smapiLog, output: o.out,
      }, null, 2));
      console.log("Would start SMAPI, wait for the copied save and bridge, supervise the player, take morning snapshots, stop the run, and restore settings.");
    } else {
      mkdirSync(dirname(o.out), { recursive: true });
      await run(o);
    }
  }
} catch (error) {
  console.error(`selfplay-run: ${error.message}`);
  process.exitCode = 1;
}
