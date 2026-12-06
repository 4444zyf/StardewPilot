import { spawnSync } from "node:child_process";
import { copyFileSync, existsSync, mkdtempSync, readdirSync, readFileSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { pathToFileURL } from "node:url";
import { ffmpegPath } from "./recording.mjs";
import { dayNumber } from "./report.mjs";

export function farmFrames(folder, save) {
  // .NET's regex matches word categories on UTF-16 code units.
  const stem = save.replace(/[\uD800-\uDFFF]/g, "_").replace(/[^\p{L}\p{Mn}\p{Nd}\p{Pc}-]/gu, "_");
  const prefix = `StardewPilot-FarmFilm-${stem}--`;
  return readdirSync(folder, { withFileTypes: true }).flatMap(entry => {
    if (!entry.isFile() || !entry.name.startsWith(prefix) || !entry.name.endsWith(".png")) return [];
    const date = entry.name.slice(prefix.length, -4);
    try {
      const day = dayNumber(date);
      if (!Number.isSafeInteger(day) || day < 0) throw new Error("Invalid game date");
      return [{ date, day, path: resolve(folder, entry.name) }];
    } catch {
      console.warn(`Skipping farm film frame with an invalid game date: ${entry.name}`);
      return [];
    }
  }).sort((a, b) => a.day - b.day);
}

function systemFont() {
  const match = spawnSync("fc-match", ["-f", "%{file}", "sans-serif"], { encoding: "utf8" });
  return match.status === 0 ? match.stdout.trim() : null;
}

function hasDrawtext(ffmpeg) {
  const result = spawnSync(ffmpeg, ["-hide_banner", "-filters"], { encoding: "utf8" });
  return result.status === 0 && /^\s*[A-Z.]{2,3}\s+drawtext\s/m.test(result.stdout);
}

export function farmFilm({ folder, save, output, ffmpeg = ffmpegPath(), font = systemFont() }) {
  const frames = farmFrames(folder, save);
  if (!frames.length) throw new Error(`No farm film pictures for '${save}'.`);
  output = resolve(output);
  if (existsSync(output)) throw new Error(`Output already exists: ${output}`);
  const first = readFileSync(frames[0].path);
  if (first.length < 24 || first.subarray(1, 4).toString() !== "PNG") throw new Error(`Invalid PNG: ${frames[0].path}`);
  const even = value => Math.ceil(value / 2) * 2;
  const width = even(first.readUInt32BE(16));
  const height = even(first.readUInt32BE(20));
  const scratch = mkdtempSync(join(tmpdir(), "stardew-farm-film-"));
  function encode(args) {
    const result = spawnSync(ffmpeg, ["-hide_banner", "-loglevel", "error", "-nostdin", ...args], {
      cwd: scratch, encoding: "utf8",
    });
    if (result.error || result.status !== 0) throw new Error(result.error?.message ?? result.stderr.trim());
  }

  try {
    const overlay = font && existsSync(font) && hasDrawtext(ffmpeg);
    if (overlay) copyFileSync(font, join(scratch, "font"));
    frames.forEach((frame, index) => {
      const filters = [
        `scale=${width}:${height}:force_original_aspect_ratio=decrease`,
        `pad=${width}:${height}:(ow-iw)/2:(oh-ih)/2`,
      ];
      if (overlay) filters.push(`drawtext=fontfile=font:text=${frame.date}:fontsize=24:fontcolor=white:box=1:boxcolor=black@0.65:boxborderw=4:x=12:y=12`);
      encode(["-i", frame.path, "-vf", filters.join(","), "-frames:v", "1", "-threads", "1", `frame-${index}.png`]);
    });
    encode(["-framerate", "3", "-i", "frame-%d.png", "-vf", "fps=24", "-an", "-c:v", "libx264",
      "-threads", "2", "-pix_fmt", "yuv420p", "-movflags", "+faststart", "-n", output]);
    return frames.length;
  } finally {
    rmSync(scratch, { recursive: true, force: true });
  }
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  try {
    const [folder, save, output, ...extra] = process.argv.slice(2);
    if (!folder || !save || !output || extra.length) throw new Error("Usage: scripts/farm-film <screenshot-folder> <save-folder-name> <output.mp4>");
    const count = farmFilm({ folder, save, output });
    console.log(`Wrote ${output} from ${count} pictures.`);
  } catch (error) {
    console.error(error.message);
    process.exitCode = 1;
  }
}
