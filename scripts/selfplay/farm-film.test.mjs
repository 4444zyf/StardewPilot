import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { existsSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import test from "node:test";
import { farmFilm, farmFrames } from "./farm-film.mjs";
import { ffmpegPath } from "./recording.mjs";

function fixture(t) {
  const dir = mkdtempSync(join(tmpdir(), "farm film fixture "));
  t.after(() => rmSync(dir, { recursive: true, force: true }));
  return dir;
}

test("farm film selects one save and sorts frames by game calendar", (t) => {
  const dir = fixture(t);
  for (const date of ["Y2-spring-01", "Y1-winter-28", "Y1-fall-11", "Y1-spring-18"]) {
    writeFileSync(join(dir, `StardewPilot-FarmFilm-My_Farm_123--${date}.png`), "");
  }
  writeFileSync(join(dir, "StardewPilot-FarmFilm-Other_456--Y1-spring-01.png"), "");
  assert.deepEqual(farmFrames(dir, "My_Farm_123").map(frame => frame.date),
    ["Y1-spring-18", "Y1-fall-11", "Y1-winter-28", "Y2-spring-01"]);
  assert.deepEqual(farmFrames(dir, "Missing"), []);
});

test("farm film uses the mod's save stem and warns about malformed frame dates", (t) => {
  const dir = fixture(t);
  const prefix = "StardewPilot-FarmFilm-Farm_Å_日___123--";
  for (const date of ["Y1-spring-02", "Y0-spring-01", "Y1-winter-29", "not-a-date"]) {
    writeFileSync(join(dir, `${prefix}${date}.png`), "");
  }
  const warning = t.mock.method(console, "warn", () => {});
  assert.deepEqual(farmFrames(dir, "Farm Å!日🌱_123").map(frame => frame.date), ["Y1-spring-02"]);
  assert.equal(warning.mock.callCount(), 3);
  assert.ok(warning.mock.calls.some(call => call.arguments[0].includes("not-a-date.png")));
});

function encodingFixture(t) {
  let ffmpeg;
  try { ffmpeg = ffmpegPath(); }
  catch (error) { t.skip(error.message); return null; }

  const dir = fixture(t);
  function encode(args) {
    const result = spawnSync(ffmpeg, ["-nostdin", "-hide_banner", ...args], { encoding: "utf8" });
    assert.equal(result.status, 0, result.error?.message ?? result.stderr);
    return result;
  }

  const first = join(dir, "StardewPilot-FarmFilm-Farm_42--Y1-spring-01.png");
  encode(["-f", "lavfi", "-i", "color=c=green:s=320x240", "-frames:v", "1", "-threads", "1", "-update", "1", first]);
  return { dir, first, ffmpeg, encode };
}

test("farm film encodes seven dated PNGs as a playable MP4", (t) => {
  const setup = encodingFixture(t);
  if (!setup) return;
  const { dir, first, ffmpeg, encode } = setup;
  for (let day = 2; day <= 7; day++) {
    writeFileSync(join(dir, `StardewPilot-FarmFilm-Farm_42--Y1-spring-0${day}.png`), readFileSync(first));
  }
  const output = join(dir, "seven days.mp4");
  assert.equal(farmFilm({ folder: dir, save: "Farm_42", output, ffmpeg }), 7);
  const media = encode(["-i", output, "-f", "null", "-"]).stderr;
  assert.match(media, /Video: h264.*320x240/);
  assert.match(media, /frame=\s*56\b/);
  assert.throws(() => farmFilm({ folder: dir, save: "Farm_42", output, ffmpeg }), /already exists/);

  const font = spawnSync("fc-match", ["-f", "%{file}", "sans-serif"], { encoding: "utf8" });
  if (font.status === 0 && existsSync(font.stdout.trim()) && encode(["-filters"]).stdout.includes(" drawtext ")) {
    const frame = spawnSync(ffmpeg, ["-v", "error", "-i", output, "-frames:v", "1", "-threads", "1", "-f", "rawvideo", "-pix_fmt", "rgb24", "-"]);
    assert.equal(frame.status, 0, frame.error?.message ?? frame.stderr.toString());
    assert.ok(frame.stdout.some((value, index) => index % 3 === 0 && value >= 200), "white date text appears on the green frame");
  }
});

test("farm film encodes without a font", (t) => {
  const setup = encodingFixture(t);
  if (!setup) return;
  const { dir, ffmpeg, encode } = setup;
  const output = join(dir, "no font.mp4");
  assert.equal(farmFilm({ folder: dir, save: "Farm_42", output, ffmpeg, font: join(dir, "missing.ttf") }), 1);
  assert.match(encode(["-i", output, "-f", "null", "-"]).stderr, /Video: h264.*320x240/);
});

test("farm film omits drawtext with an encoder that lacks the filter", { skip: process.platform === "win32" }, (t) => {
  const setup = encodingFixture(t);
  if (!setup) return;
  const { dir, ffmpeg, encode } = setup;
  const wrapper = join(dir, "ffmpeg without drawtext");
  writeFileSync(wrapper, `#!/usr/bin/env node
const { spawnSync } = require("node:child_process");
const args = process.argv.slice(2);
if (args.includes("-filters")) {
  process.stdout.write(" .. scale V->V\\n");
} else {
  if (args.some(arg => arg.includes("drawtext="))) process.exit(1);
  const result = spawnSync(${JSON.stringify(ffmpeg)}, args, { stdio: "inherit" });
  process.exit(result.status ?? 1);
}
`, { mode: 0o755 });
  const font = join(dir, "font.ttf");
  writeFileSync(font, "This font file should never be used.");
  const output = join(dir, "no filter.mp4");
  assert.equal(farmFilm({ folder: dir, save: "Farm_42", output, ffmpeg: wrapper, font }), 1);
  assert.match(encode(["-i", output, "-f", "null", "-"]).stderr, /Video: h264.*320x240/);
});
