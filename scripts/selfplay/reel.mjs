import { spawnSync } from "node:child_process";
import { createHash } from "node:crypto";
import { copyFileSync, existsSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { parseArgs } from "node:util";
import { readJson, writeJson } from "./files.mjs";
import { collect, jobTime } from "../night/failures.mjs";
import { testbed } from "./paths.mjs";
import { ffmpegPath } from "./recording.mjs";
import { dayNumber } from "./report.mjs";

const seconds = value => typeof value === "number" ? value / 1000 : Date.parse(value) / 1000;
const tailSeconds = 3;
const duration = s => (s.end - s.start) / s.speed;
const total = segments => segments.reduce((sum, segment) => sum + duration(segment), 0);

function gameTime(time) {
  if (typeof time !== "number") return time;
  const hour = Math.floor(time / 100);
  return `${hour % 12 || 12}:${String(time % 100).padStart(2, "0")}${hour % 24 < 12 ? "am" : "pm"}`;
}

function jobCaption(event) {
  const summary = event.summary?.replace(/\s+/g, " ").trim();
  const chars = Array.from(summary ?? "");
  const detail = chars.length > 70 ? chars.slice(0, 69).join("").trimEnd() + "…" : summary;
  const caption = [event.label, detail].filter(Boolean).join(" — ") || event.job;
  return `${gameTime(event.game)}  ${caption}`;
}

function captionFont(caption, latinFont) {
  const otherScripts = caption.match(/[^\p{Script=Latin}\p{Script=Common}\p{Script=Inherited}]/gu);
  if (!otherScripts) return latinFont;
  const charset = [...new Set(otherScripts)].map(char => char.codePointAt(0).toString(16)).join(" ");
  const match = spawnSync("fc-match", ["--format=%{file}", `sans-serif:charset=${charset}`], {
    encoding: "utf8", timeout: 1000,
  });
  return match.status === 0 && existsSync(match.stdout) ? match.stdout : "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf";
}

export function planCuts(timeline, clips = false) {
  const events = timeline.map(event => ({ ...event, at: seconds(event.real) })).sort((a, b) => a.at - b.at);
  if (events.some(event => !Number.isFinite(event.at))) throw new Error("Timeline contains an invalid real timestamp.");
  if (clips) return events.filter(event => event.kind === "job-end" && ["failed", "partial"].includes(event.outcome))
    .map(event => ({ start: event.at - 30, end: event.at + 30, anchor: event.at, speed: 1,
      job: event.job, game: event.game, summary: event.summary }));

  let job;
  let thinkStart;
  const thoughts = [];
  const jobs = [];
  for (const event of events) {
    if (event.kind === "think-start") thinkStart ??= event.at;
    if (thinkStart !== undefined && ["think-end", "day-end"].includes(event.kind)) {
      thoughts.push([thinkStart, event.at]);
      thinkStart = undefined;
    }
    if (event.kind === "job-start") job = event;
    if (event.kind === "job-end" && job?.job === event.job) {
      jobs.push({ start: job.at, end: event.at, caption: jobCaption(event) });
      job = undefined;
    }
  }
  if (thinkStart !== undefined) thoughts.push([thinkStart, events.at(-1).at]);

  function withoutThoughts(start, end, speed, caption) {
    const parts = [];
    for (const [from, to] of thoughts) {
      if (to <= start || from >= end) continue;
      if (from > start) parts.push({ start, end: from, speed, caption });
      start = Math.max(start, to);
    }
    if (start < end) parts.push({ start, end, speed, caption });
    return parts;
  }

  const groups = jobs.map(({ start, end, caption }) => {
    const tail = Math.max(start, end - tailSeconds);
    return {
      lead: withoutThoughts(start, tail, 6),
      tail: withoutThoughts(tail, end, 1, caption),
    };
  });

  // Keep job finishes first. If they alone exceed the budget, sample evenly across the day.
  let selected = groups;
  if (total(groups.flatMap(group => group.tail)) > 120) {
    const count = Math.floor(120 / tailSeconds);
    selected = Array.from({ length: count }, (_, i) => groups[Math.round(i * (groups.length - 1) / (count - 1))]);
  }
  const tailTotal = total(selected.flatMap(group => group.tail));
  const leadTotal = total(selected.flatMap(group => group.lead));
  const leadShare = leadTotal ? Math.max(0, Math.min(1, (120 - tailTotal) / leadTotal)) : 0;
  const segments = selected.flatMap(({ lead, tail }) => [
    ...lead.map(segment => ({ ...segment, start: segment.end - (segment.end - segment.start) * leadShare })), ...tail,
  ]).filter(segment => duration(segment) >= 0.1);
  if (total(segments) >= 60 || !events.length) return segments;

  // Use non-thinking gameplay between jobs to fill a short reel when it is available.
  const extras = [];
  let remaining = 60 - total(segments);
  let cursor = events[0].at;
  for (const job of [...jobs, { start: events.at(-1).at, end: events.at(-1).at }]) {
    for (const gap of withoutThoughts(cursor, job.start, 1)) {
      const end = Math.min(gap.end, gap.start + remaining);
      if (end - gap.start >= 0.1) {
        extras.push({ ...gap, end });
        remaining -= end - gap.start;
      }
    }
    cursor = job.end;
    if (remaining < 0.1) break;
  }
  return [...segments, ...extras].sort((a, b) => a.start - b.start);
}

function recordings(run) {
  return readdirSync(run).filter(name => /^recording-\d+\.start\.json$/.test(name)).map(name => {
    const { start, duration } = readJson(join(run, name));
    const at = seconds(start);
    const file = join(run, name.replace(".start.json", ".mp4"));
    if (!Number.isFinite(at) || !(duration > 0)) throw new Error(`Invalid recording timing: ${name}`);
    return { file, start: at, end: at + duration };
  }).filter(video => existsSync(video.file)).sort((a, b) => a.start - b.start);
}

export function cover(segments, videos) {
  return segments.flatMap(segment => videos.flatMap(video => {
    if (segment.anchor !== undefined && !(video.start <= segment.anchor && segment.anchor < video.end)) return [];
    const start = Math.max(segment.start, video.start);
    const end = Math.min(segment.end, video.end);
    if (end - start < 0.1) return [];
    return [{ ...segment, start: start - video.start, end: end - video.start, file: video.file }];
  }));
}

function render(ffmpeg, segments, output, padMinimum = false) {
  if (!segments.length) throw new Error("No recording overlaps the selected timeline.");
  if (existsSync(output)) throw new Error(`Output already exists: ${output}`);
  const scratch = mkdtempSync(join(dirname(output), ".reel-"));
  // Use the rounded Handjet face from the testbed when available.
  const handjet = join(testbed(), "fonts/all/package/files/handjet-latin-400-normal.woff2");
  const font = existsSync(handjet) ? handjet : "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf";
  function encode(args) {
    const result = spawnSync(ffmpeg, ["-hide_banner", "-loglevel", "error", "-nostdin", ...args], { cwd: scratch, stdio: "inherit" });
    if (result.error || result.status !== 0) throw new Error(`ffmpeg failed${result.error ? `: ${result.error.message}` : ""}.`);
  }
  try {
    segments.forEach((segment, index) => {
      const filters = [`trim=duration=${(segment.end - segment.start).toFixed(3)}`,
        `setpts=(PTS-STARTPTS)/${segment.speed}`, "fps=10"];
      if (segment.caption) {
        const caption = segment.caption.replace(/\s+/g, " ").trim();
        const lines = caption.match(/.{1,72}(?:\s|$)|\S{1,72}/gu) ?? [caption];
        copyFileSync(captionFont(caption, font), join(scratch, "caption-font"));
        writeFileSync(join(scratch, "caption.txt"), lines.map(line => line.trim()).join("\n"));
        filters.push(`drawtext=fontfile=caption-font:textfile=caption.txt:expansion=none:fontsize=32:fontcolor=white:box=1:boxcolor=black@0.65:boxborderw=9:x=(w-tw)/2:y=h-th-24`);
      }
      const pad = padMinimum && index === segments.length - 1 ? 60 - total(segments) : 0;
      if (pad > 0) filters.push(`tpad=stop_mode=clone:stop_duration=${pad.toFixed(3)}`);
      encode(["-ss", segment.start.toFixed(3), "-i", segment.file, "-t", (duration(segment) + Math.max(0, pad)).toFixed(3),
        "-vf", filters.join(","), "-an", "-c:v", "libx264", "-threads", "2", "-pix_fmt", "yuv420p", `segment-${index}.mp4`]);
    });
    writeFileSync(join(scratch, "concat.txt"), segments.map((_, i) => `file 'segment-${i}.mp4'\n`).join(""));
    encode(["-f", "concat", "-safe", "1", "-i", "concat.txt", ...(padMinimum ? ["-t", "120"] : []),
      "-c", "copy", "-movflags", "+faststart", "-n", output]);
  } finally {
    rmSync(scratch, { recursive: true, force: true });
  }
}

const timelinePath = (run, date) => join(run, "days", `${date}.timeline.jsonl`);
const readTimeline = (run, date) => readFileSync(timelinePath(run, date), "utf8").split("\n").filter(Boolean).map(line => JSON.parse(line));

export function matchClipFailure(failures, date, segment) {
  const matching = failures.filter(failure => failure.examples.some(example => example.date === date &&
    (example.realEnd != null
      ? example.exactJob === segment.job && seconds(example.realEnd) === segment.anchor
      : example.job === segment.job?.match(/^[\w-]+/)?.[0] && example.summary === segment.summary &&
        (example.time == null || example.time === jobTime(segment.game)))));
  return matching.length === 1 ? matching[0].id : null;
}

export function renderFailureClips(run, failures, { out = run, dates, includeUnmatched = false, onePerFailure = false } = {}) {
  const videos = recordings(run);
  if (!videos.length) return [];
  const selectedDates = dates ?? [...new Set(failures.flatMap(failure => failure.dates))];
  const clips = readJson(join(out, "clips.json"), []);
  const rendered = new Set(clips.map(clip => clip.failure));
  let ffmpeg;
  for (const date of selectedDates) {
    dayNumber(date);
    if (!existsSync(timelinePath(run, date))) continue;
    const segments = planCuts(readTimeline(run, date), true);
    for (const segment of segments) {
      const failure = matchClipFailure(failures, date, segment);
      if (failure == null && !includeUnmatched) continue;
      if (onePerFailure && rendered.has(failure)) continue;
      const covered = cover([segment], videos);
      if (!covered.length) continue;
      const id = createHash("sha256").update(JSON.stringify([failure, date, segment.job, segment.anchor])).digest("hex").slice(0, 12);
      const job = String(segment.job ?? "job").replace(/[^\w-]/g, "-").slice(0, 48);
      const file = `clip-${date}-${job}-${id}.mp4`;
      const output = join(out, file);
      if (!existsSync(output)) render(ffmpeg ??= ffmpegPath(), covered, output);
      if (!clips.some(clip => clip.file === file)) {
        clips.push({ failure, date, job: segment.job, realEnd: new Date(segment.anchor * 1000).toISOString(), file });
        writeJson(join(out, "clips.json"), clips);
      }
      rendered.add(failure);
    }
  }
  return clips;
}

function reel(run, options) {
  const days = join(run, "days");
  const timelines = readdirSync(days).filter(name => name.endsWith(".timeline.jsonl"))
    .map(name => name.replace(".timeline.jsonl", "")).sort((a, b) => dayNumber(a) - dayNumber(b));
  const date = options.date ?? timelines.at(-1);
  if (!timelines.includes(date)) throw new Error(`No timeline found for ${date ?? "this run"}.`);
  if (options.clips && options.out) throw new Error("--out applies to the reel. Clips are written in the run folder.");
  if (options.clips) {
    const clips = renderFailureClips(run, collect(run), { dates: [date], includeUnmatched: true }).filter(clip => clip.date === date);
    for (const clip of clips) console.log(join(run, clip.file));
    if (!clips.length) console.log(`No recorded failed or partial jobs for ${date}.`);
  } else {
    const output = resolve(options.out ?? join(run, `reel-${date}.mp4`));
    render(ffmpegPath(), cover(planCuts(readTimeline(run, date)), recordings(run)), output, true);
    console.log(output);
  }
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  try {
    const { values, positionals } = parseArgs({ allowPositionals: true,
      options: { date: { type: "string" }, out: { type: "string" }, clips: { type: "boolean" }, help: { type: "boolean", short: "h" } } });
    const usage = "Usage: scripts/reel RUN_DIR [--date DATE] [--out FILE | --clips]";
    if (values.help) console.log(usage);
    else {
      if (positionals.length !== 1) throw new Error(usage);
      reel(resolve(positionals[0]), values);
    }
  } catch (error) {
    console.error(`reel: ${error.message}`);
    process.exitCode = 1;
  }
}
