import { spawn, spawnSync } from "node:child_process";
import { closeSync, openSync, readFileSync } from "node:fs";
import { setTimeout as wait } from "node:timers/promises";

export function gamePids(run = () => spawnSync("pgrep", ["-x", "StardewModdingA"], { encoding: "utf8" })) {
  let result = run();
  // A Ctrl-C reaches the runner's whole process group, pgrep included: a check killed by a signal is asked again.
  for (let attempt = 0; result.signal && attempt < 3; attempt++) result = run();
  if (result.error) throw result.error;
  if (![0, 1].includes(result.status)) throw new Error("Could not check for a running Stardew Modding API game.");
  return result.stdout.trim().split(/\s+/).filter(Boolean).map(Number).filter(pid => groupOf(pid) !== undefined);
}

export function processInfo(pid) {
  try {
    const stat = readFileSync(`/proc/${pid}/stat`, "utf8");
    const fields = stat.slice(stat.lastIndexOf(")") + 2).split(" ");
    return { state: fields[0], group: Number(fields[2]), started: fields[19] };
  } catch (error) {
    if (error.code !== "ENOENT") throw error;
    return undefined;
  }
}

export const groupOf = pid => {
  const info = processInfo(pid);
  return info?.state === "Z" ? undefined : info?.group;
};

export function startProcess(executable, args, cwd, env, log) {
  const fd = openSync(log, "a", 0o600);
  try {
    const child = spawn(executable, args, { cwd, env, detached: true, stdio: ["ignore", fd, fd] });
    child.on("error", error => { child.startError = error; });
    child.started = child.pid ? processInfo(child.pid)?.started : undefined;
    return child;
  } finally {
    closeSync(fd);
  }
}

export function focusGame(pid, env) {
  const search = spawnSync("xdotool", ["search", "--all", "--onlyvisible", "--pid", String(pid), "--name", "^Stardew Valley"], {
    env, encoding: "utf8", timeout: 1000,
  });
  const window = search.stdout?.trim().split("\n")[0];
  if (search.status === 0 && /^\d+$/.test(window)) {
    spawnSync("xdotool", ["windowactivate", window], { env, stdio: "ignore", timeout: 1000 });
  }
}

export const alive = child => child?.pid && child.exitCode === null && child.signalCode === null && !child.startError;
function signal(pid, name = "SIGTERM") {
  try { process.kill(pid, name); } catch (error) { if (error.code !== "ESRCH") throw error; }
}

export async function stopProcess(child, game = false) {
  if (!child?.pid) return;
  const leader = processInfo(child.pid);
  if (leader && child.started && leader.started !== child.started) return;
  if (game) {
    for (const pid of gamePids()) if (groupOf(pid) === child.pid) signal(pid);
  }
  // The group also contains the launcher and any children of the outside player.
  signal(-child.pid);
  for (let i = 0; i < 30; i++) {
    try { process.kill(-child.pid, 0); } catch (error) {
      if (error.code === "ESRCH") return;
      throw error;
    }
    await wait(100);
  }
  signal(-child.pid, "SIGKILL");
  if (child.once && alive(child)) await new Promise(done => child.once("exit", done));
}

