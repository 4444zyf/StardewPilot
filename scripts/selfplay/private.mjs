import { spawnSync } from "node:child_process";
import { randomBytes } from "node:crypto";
import { cpSync, existsSync, mkdirSync, readdirSync, readFileSync, realpathSync, writeFileSync } from "node:fs";
import { homedir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";
import { setTimeout as wait } from "node:timers/promises";
import { sha256, stageProfile, treeHash } from "../night/replay.mjs";
import { vncArgs } from "../night/replay-sandbox.mjs";
import { readJson, writeJson } from "./files.mjs";
import { installedGame, installedMod, realSaves } from "./paths.mjs";
import { alive, startProcess, stopProcess } from "./processes.mjs";

const repo = fileURLToPath(new URL("../../", import.meta.url));
export const dllHash = mod => sha256(readFileSync(join(mod, "StardewPilot.dll")));
export const displaySize = "1280x720";

export function fitGameWindow(env, run = spawnSync) {
  const search = run("xdotool", ["search", "--onlyvisible", "--name", "^Stardew Valley 1"], {
    env, encoding: "utf8", timeout: 1000,
  });
  if (search.error && search.error.code !== "ETIMEDOUT") throw search.error;
  const window = search.stdout?.trim().split("\n")[0];
  if (search.status !== 0 || !/^\d+$/.test(window)) return false;

  const [width, height] = displaySize.split("x");
  const fit = run("xdotool", ["windowmove", window, "0", "0", "windowsize", "--sync", window, width, height], {
    env, stdio: "ignore", timeout: 1000,
  });
  return fit.status === 0;
}

export function originalHashes() {
  return Object.fromEntries([realSaves(), installedMod()].map(path => [path, existsSync(path) ? treeHash(path) : null]));
}

export function buildPilot(o, target) {
  const build = spawnSync("dotnet", ["build", "mod/StardewPilot", "-c", "Release", "-o", target,
    "--source", process.env.NUGET_PACKAGES || join(homedir(), ".nuget", "packages"),
    "-p:EnableModDeploy=false", "-p:EnableModZip=false", "-p:NuGetAudit=false", `-p:GamePath=${o.game}`],
  { cwd: repo, encoding: "utf8", timeout: 180_000 });
  writeFileSync(join(o.out, "build.log"), (build.stdout ?? "") + (build.stderr ?? ""), { mode: 0o600 });
  if (build.error || build.status !== 0) throw new Error(`StardewPilot build failed. See ${join(o.out, "build.log")}.`);
  for (const name of ["manifest.json", "i18n"]) cpSync(join(repo, "mod/StardewPilot", name), join(target, name), { recursive: true });
}

export function stagePrivate(o, build) {
  stageProfile(o.runtime, build);
  const sourceMods = join(installedGame(), "Mods");
  for (const name of readdirSync(sourceMods)) {
    if (name.toLowerCase() === "stardewpilot" || (name.toLowerCase() === "testkit" && !o.runOptions.testkit)) continue;
    cpSync(join(sourceMods, name), join(o.modsPath, name), { recursive: true, dereference: true });
  }
  const config = readJson(join(installedMod(), "config.json"), {});
  // Use the extension in the staged build and avoid recursive Other You morning copies.
  writeJson(join(o.mod, "config.json"), {
    ...config, Launcher: { ...config.Launcher, ExtensionPath: "" }, OtherYou: { ...config.OtherYou, Enabled: false },
    WhatIf: false,
  });
  mkdirSync(o.profile, { mode: 0o700 });
  if (o.player === "pi") {
    const settings = readJson(join(o.sourceProfile, "agent.json"), {});
    writeJson(join(o.profile, "agent.json"), { ...settings, piFolder: "shared" });
  }
}

export function checkNamespace() {
  for (const command of [["bwrap"], ["aa-exec", "-p", "linux-sandbox", "--", "bwrap"]]) {
    const [exe, ...args] = command;
    if (spawnSync(exe, [...args, "--ro-bind", "/", "/", "/usr/bin/true"], { stdio: "ignore", timeout: 5000 }).status === 0) return command;
  }
  throw new Error("Private runs need Bubblewrap read-only mounts. The default namespace and the existing linux-sandbox profile both failed.");
}

export function privateGame(o, env, namespace, args) {
  const pi = join(o.runtime, "pi");
  const mounts = [];
  if (o.player === "pi") {
    mkdirSync(pi, { recursive: true, mode: 0o700 });
    const settings = readJson(join(o.sourceProfile, "agent.json"), {});
    const source = settings.piFolder === "shared"
      ? process.env.PI_CODING_AGENT_DIR || join(homedir(), ".pi", "agent")
      : join(o.sourceProfile, "pi");
    for (const name of ["auth.json", "models.json", "models-store.json"]) {
      const file = join(source, name);
      if (!existsSync(file)) continue;
      const target = join(pi, name);
      writeFileSync(target, "", { mode: 0o600 });
      mounts.push("--ro-bind", realpathSync(file), target);
    }
    env.PI_CODING_AGENT_DIR = pi;
  }
  return [...namespace, "--die-with-parent", "--ro-bind", "/", "/", "--dev-bind", "/dev", "/dev",
    "--bind", o.runtime, o.runtime, ...mounts, "--chdir", o.game, join(o.game, "StardewModdingAPI"), ...args];
}

export async function startDisplay(o, env, remember) {
  const auth = join(o.runtime, "Xauthority");
  writeFileSync(auth, "", { mode: 0o600 });
  for (let number = 90; number < 120; number++) {
    if (existsSync(`/tmp/.X${number}-lock`) || existsSync(`/tmp/.X11-unix/X${number}`)) continue;
    const display = `:${number}`;
    const cookie = randomBytes(16).toString("hex");
    if (spawnSync("xauth", ["-f", auth, "source", "-"], { input: `add ${display} . ${cookie}\n`, stdio: ["pipe", "ignore", "ignore"] }).status !== 0) {
      throw new Error("Could not create private X11 authorization with xauth.");
    }
    const child = startProcess("Xtigervnc", [...vncArgs(display, displaySize), "-auth", auth],
      o.runtime, env, join(o.out, "display.log"));
    remember(child);
    for (let attempt = 0; attempt < 50 && alive(child); attempt++) {
      if (existsSync(`/tmp/.X11-unix/X${number}`) &&
          spawnSync("xdpyinfo", ["-display", display], { env: { ...env, XAUTHORITY: auth }, stdio: "ignore", timeout: 1000 }).status === 0) {
        Object.assign(env, { DISPLAY: display, XAUTHORITY: auth });
        return;
      }
      await wait(100);
    }
    await stopProcess(child);
    if (child.startError) throw child.startError;
  }
  throw new Error("Could not start a private display. See display.log.");
}
