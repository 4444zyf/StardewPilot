import assert from "node:assert/strict";
import test from "node:test";
import { cover, matchClipFailure, planCuts } from "./reel.mjs";

const event = (at, kind, fields) => ({ real: at * 1000, kind, ...fields });
const job = { job: "fishing" };
const elapsed = segments => segments.reduce((sum, s) => sum + (s.end - s.start) / s.speed, 0);

test("drops thinking, speeds jobs 6x and captions the final three seconds", () => {
  const timeline = [
    event(0, "think-start"), event(20, "think-end"),
    event(20, "job-start", job), event(35, "think-start"), event(45, "think-end"),
    event(60, "job-end", { ...job, game: 940, summary: "Caught a Catfish" }),
    event(60, "think-start"), event(90, "day-end"),
  ];
  assert.deepEqual(planCuts(timeline), [
    { start: 20, end: 35, speed: 6, caption: undefined },
    { start: 45, end: 57, speed: 6, caption: undefined },
    { start: 57, end: 60, speed: 1, caption: "9:40am  Caught a Catfish" },
  ]);
});

test("a reel captions the localized label and short report while accepting older timelines", () => {
  const shipping = { job: "ship_items" };
  const captions = planCuts([
    event(0, "job-start", shipping),
    event(3, "job-end", { ...shipping, game: 800, label: "Expédition", summary: "   Expédition de 14 objets\n pour 1 240 po." }),
    event(3, "job-start", job),
    event(6, "job-end", { ...job, game: 810, label: "Pêche", summary: "é".repeat(71) }),
    event(6, "job-start", shipping),
    event(9, "job-end", { ...shipping, game: 820, summary: "ship_items finished." }),
  ]).map(s => s.caption);
  assert.deepEqual(captions, [
    "8:00am  Expédition — Expédition de 14 objets pour 1 240 po.",
    `8:10am  Pêche — ${"é".repeat(69)}…`,
    "8:20am  ship_items finished.",
  ]);
});

test("caps a long reel at 120 seconds, retaining representative captioned endings", () => {
  const timeline = Array.from({ length: 50 }, (_, index) => [
    event(index * 100, "job-start", job), event(index * 100 + 90, "job-end", { ...job, game: 1800, summary: String(index) }),
  ]).flat();
  const cuts = planCuts(timeline);
  assert.equal(elapsed(cuts), 120);
  assert.match(cuts[0].caption, /0$/);
  assert.match(cuts.at(-1).caption, /49$/);
});

test("a job inside one busy turn keeps its footage and resumes thinking at completion", () => {
  const timeline = [
    event(0, "think-start"),
    event(30, "think-end"), event(30, "job-start", job),
    event(66, "job-end", { ...job, game: 1100, summary: "Caught a fish" }), event(66, "think-start"),
    event(90, "think-end"), event(90, "day-end"),
  ];
  assert.deepEqual(planCuts(timeline), [
    { start: 30, end: 63, speed: 6, caption: undefined },
    { start: 63, end: 66, speed: 1, caption: "11:00am  Caught a fish" },
  ]);
});

test("failure clips take thirty seconds on each side and clamp to the event's recording", () => {
  const clips = planCuts([
    event(40, "job-end", { outcome: "done" }),
    event(90, "job-end", { outcome: "partial" }),
    event(110, "job-end", { outcome: "failed" }),
  ], true);
  assert.deepEqual(clips.map(({ start, end, anchor, speed }) => ({ start, end, anchor, speed })), [
    { start: 60, end: 120, anchor: 90, speed: 1 },
    { start: 80, end: 140, anchor: 110, speed: 1 },
  ]);
  assert.deepEqual(cover(clips, [{ start: 20, end: 85, file: "recording-1.mp4" },
    { start: 87, end: 130, file: "recording-2.mp4" }]), [
    { start: 0, end: 33, anchor: 90, speed: 1, file: "recording-2.mp4", job: undefined, game: undefined, summary: undefined },
    { start: 0, end: 43, anchor: 110, speed: 1, file: "recording-2.mp4", job: undefined, game: undefined, summary: undefined },
  ]);
});

test("clip matching uses exact recorded job times even when two failures have identical text", () => {
  const date = "Y1-spring-01";
  const [clip] = planCuts([event(90, "job-end", { ...job, game: 610, summary: "Stuck", outcome: "failed" })], true);
  const failures = [
    { id: "first", examples: [{ date, exactJob: job.job, realEnd: new Date(89_000).toISOString() }] },
    { id: "second", examples: [{ date, exactJob: job.job, realEnd: new Date(90_000).toISOString() }] },
  ];
  assert.equal(matchClipFailure(failures, date, clip), "second");
  assert.equal(matchClipFailure([{ id: "legacy", examples: [{ date, ...job, time: "6:10am", summary: "Stuck" }] }], date, clip), "legacy");
});
