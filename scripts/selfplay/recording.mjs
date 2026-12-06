import { spawnSync } from "node:child_process";
import { existsSync, readFileSync } from "node:fs";
import { join } from "node:path";
import { writeJson } from "./files.mjs";
import { testbed } from "./paths.mjs";
import { displaySize } from "./private.mjs";
import { alive, startProcess, stopProcess } from "./processes.mjs";

export function ffmpegPath() {
  const python = join(testbed(), "tools-venv", "bin", "python");
  const result = spawnSync(python, ["-c", "import imageio_ffmpeg; print(imageio_ffmpeg.get_ffmpeg_exe())"], { encoding: "utf8" });
  const path = result.stdout?.trim();
  if (result.status !== 0 || !path || !existsSync(path)) throw new Error(`Install imageio-ffmpeg in ${join(testbed(), "tools-venv")}.`);
  return path;
}

export function recordDisplay(o, ffmpeg, generation, env, display) {
  if (!alive(display) || !/^:(?:9[0-9]|1[01][0-9])$/.test(env.DISPLAY)) {
    throw new Error("Recording requires a display started by this runner.");
  }
  const base = join(o.out, `recording-${generation}`);
  const child = startProcess(ffmpeg, ["-nostdin", "-n", "-f", "x11grab", "-framerate", "10", "-video_size", displaySize,
    "-i", env.DISPLAY, "-an", "-c:v", "libx264", "-threads", "2", "-preset", "ultrafast", "-pix_fmt", "yuv420p",
    "-movflags", "+frag_keyframe+empty_moov", base + ".mp4"], o.out, env, base + ".log");
  return { child, base };
}

export async function finishRecording({ child, base }) {
  const failed = !alive(child);
  await stopProcess(child);
  const log = readFileSync(base + ".log", "utf8");
  // x11grab reports the first frame's wall-clock PTS as the input start.
  const start = Number(/Duration: N\/A, start: (\d+\.\d+)/.exec(log)?.[1]);
  const last = [...log.matchAll(/time=(\d+):(\d+):(\d+\.\d+)/g)].at(-1);
  const duration = last && Number(last[1]) * 3600 + Number(last[2]) * 60 + Number(last[3]) + 0.1;
  if (Number.isFinite(start) && duration > 0) writeJson(base + ".start.json", { start: new Date(start * 1000).toISOString(), duration });
  if (failed || !Number.isFinite(start) || !(duration > 0)) throw new Error(`Recording failed. See ${base}.log.`);
}
