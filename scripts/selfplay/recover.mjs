import { lstatSync, readFileSync, realpathSync } from "node:fs";
import { join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { readJson, releaseSettingsLock, restoreSettings, settingsLock } from "./files.mjs";
import { processInfo, stopProcess } from "./processes.mjs";

const runner = fileURLToPath(new URL("./run.mjs", import.meta.url));
export const bootId = () => readFileSync("/proc/sys/kernel/random/boot_id", "utf8").trim();

function ownerIsRunning(owner, currentBoot) {
  if (!Number.isSafeInteger(owner.pid) || owner.pid <= 1 || (owner.boot && owner.boot !== currentBoot)) return false;
  const info = processInfo(owner.pid);
  if (!info || info.state === "Z" || (owner.started && owner.started !== info.started)) return false;
  try {
    // Older locks have only a PID. Check the actual script before treating a reused PID as live.
    const [, script] = readFileSync(`/proc/${owner.pid}/cmdline`, "utf8").split("\0");
    return Boolean(script) && realpathSync(resolve(`/proc/${owner.pid}/cwd`, script)) === runner;
  } catch (error) {
    if (error.code === "ENOENT" || error.code === "ENOTDIR") return false;
    throw error;
  }
}

// The launcher holds the profile guard while recovery reads and releases the journal.
export async function recoverSettings(lock, expectedPid) {
  const entry = lstatSync(lock, { throwIfNoEntry: false });
  if (!entry) return false;
  if (!entry.isDirectory()) throw new Error(`Expected a lock directory: ${lock}`);
  const owner = readJson(join(lock, "owner.json"), {});
  if (expectedPid !== undefined && owner.pid !== expectedPid) return false;
  const currentBoot = bootId();
  if (ownerIsRunning(owner, currentBoot)) throw new Error(`A run has the game profile locked: ${lock}`);

  try {
    if (!owner.boot || owner.boot === currentBoot) {
      const { player, game, recorder, display } = readJson(join(lock, "children.json"), {});
      for (const [child, isGame] of [[player, false], [game, true], [recorder, false], [display, false]]) {
        if (Number.isSafeInteger(child?.pid) && child.pid > 1 && child.started) await stopProcess(child, isGame);
      }
    }
    restoreSettings(readJson(join(lock, "restore.json"), []));
    releaseSettingsLock(lock);
  } catch (error) {
    throw new Error(`Settings recovery failed in ${lock}: ${error.message}`);
  }
  console.error("selfplay-run: restored settings after an interrupted run.");
  return true;
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  try {
    const journal = process.argv[3];
    await recoverSettings((journal && readJson(journal, null)) || settingsLock(), Number(process.argv[2]));
  } catch (error) {
    console.error(`selfplay-run: ${error.message}`);
    process.exitCode = 1;
  }
}
