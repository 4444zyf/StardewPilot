import { spawn, spawnSync } from "node:child_process";
import { closeSync, existsSync, openSync, rmSync } from "node:fs";
import { dirname, join } from "node:path";
import { setTimeout as wait } from "node:timers/promises";
import { fileURLToPath } from "node:url";
import { readJson, writeJson } from "../selfplay/files.mjs";
import { processInfo } from "../selfplay/processes.mjs";
import { bootId } from "../selfplay/recover.mjs";
import { git } from "./patch.mjs";

const guard = fileURLToPath(new URL("./guard.py", import.meta.url));
const alive = owner => {
  const info = processInfo(owner.pid);
  return info && info.state !== "Z" && info.started === owner.started;
};

export function reconcile(openPath) {
  const open = readJson(openPath, {});
  if (!open || Array.isArray(open) || typeof open !== "object") throw new Error("open.json must contain a failure map.");
  for (const [id, proposal] of Object.entries(open)) {
    if (!matches(proposal)) delete open[id];
  }
  return open;
}

function matches(proposal) {
  if (!proposal?.worktree || !proposal.branch || !proposal.commit || !existsSync(proposal.worktree)) return false;
  try {
    return git(proposal.worktree, "rev-parse", "--show-toplevel", "HEAD").trim() ===
      `${proposal.worktree}\n${proposal.commit}` &&
      git(proposal.worktree, "symbolic-ref", "--short", "HEAD").trim() === proposal.branch;
  } catch {
    return false;
  }
}

function removeTree(path) {
  const removal = spawnSync("/bin/rm", ["-rf", "--", path], { timeout: 15_000, killSignal: "SIGKILL" });
  if (removal.status !== 0) throw new Error(`Cleanup could not remove ${path} within its limit.`);
}

export async function recover(path, lockedOpenPath) {
  const state = readJson(path, null);
  if (!state) return false;
  if (lockedOpenPath && state.openPath !== lockedOpenPath) {
    throw new Error(`Use --recover --out ${dirname(state.openPath)} to hold the interrupted night’s output lock.`);
  }
  if (state.boot === bootId() && state.child && alive(state.child)) {
    process.kill(state.child.pid, "SIGTERM");
    const until = performance.now() + 5000;
    while (alive(state.child) && performance.now() < until) await wait(50);
    if (alive(state.child)) throw new Error("The interrupted process guard is still cleaning up. Run recovery again.");
  }
  if (state.child?.unsafe) throw new Error("A guarded process reported incomplete cleanup. Inspect its process identity before retrying.");
  const { pending, openPath } = state;
  if (pending) {
    const { repo, id, proposal } = pending;
    if (matches(proposal)) {
      const open = reconcile(openPath);
      open[id] = proposal;
      writeJson(openPath, open);
    } else if (existsSync(repo)) {
      removeTree(proposal.worktree);
      git(repo, "update-ref", "-d", `refs/heads/${proposal.branch}`);
    }
  }
  if (state.runtime) removeTree(state.runtime);
  if (state.repo && existsSync(join(state.repo, "HEAD"))) git(state.repo, "worktree", "prune", "--expire", "now");
  rmSync(path);
  return true;
}

export function transaction(path, openPath, runtime, kit) {
  const state = { boot: bootId(), owner: { pid: process.pid, started: processInfo(process.pid).started },
    openPath, runtime, kit, profile: null, pending: null, child: null };
  const save = () => writeJson(path, state);
  save();
  return {
    update(fields) { Object.assign(state, fields); save(); },
    async run(exe, argv, { cwd, env, log, roots = [], mode = "restricted", input = "", onOutput, stop, apparmorProfile }) {
      const fd = log ? openSync(log, "a", 0o600) : null;
      let child;
      try {
        const command = ["python3", guard, mode, ...roots, "--", exe, ...argv];
        const [program, ...args] = apparmorProfile ? ["aa-exec", "-p", apparmorProfile, "--", ...command] : command;
        child = spawn(program, args, {
          cwd, env, stdio: ["pipe", onOutput ? "pipe" : fd ?? "ignore", fd ?? "ignore", "pipe"],
        });
      } finally {
        if (fd !== null) closeSync(fd);
      }
      const finished = new Promise(resolve => {
        child.once("close", (code, signal) => resolve(code ?? signal));
        child.once("error", () => resolve("could not start"));
      });
      child.stdin.on("error", () => {});
      child.stdio[3].on("error", () => {});
      if (onOutput) onOutput(child.stdout);
      const started = child.pid && processInfo(child.pid)?.started;
      if (!started) {
        child.stdio[3].end();
        await finished;
        return "could not identify process guard";
      }
      state.child = { pid: child.pid, started };
      try {
        save();
        child.stdin.end(input);
        child.stdio[3].write("1");
        let stopped;
        const timer = setInterval(() => {
          stopped ??= stop();
          if (stopped) child.stdio[3].end();
        }, 100);
        try {
          const status = await finished;
          if (status === 126 || typeof status === "string") {
            state.child.unsafe = true;
            save();
            throw new Error(`Process guard exited with ${status} before confirming descendant cleanup.`);
          }
          return stopped ?? status;
        } finally {
          clearInterval(timer);
        }
      } finally {
        child.stdio[3].end();
        if (!state.child.unsafe && !alive(state.child)) {
          state.child = null;
          save();
        }
      }
    },
  };
}

export const fixtureJournal = out => join(out, ".night-transaction.json");
export const liveJournal = settings => join(dirname(settings), "night-transaction.json");
