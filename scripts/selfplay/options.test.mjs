import assert from "node:assert/strict";
import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, symlinkSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import test from "node:test";
import { createJson, makeCopy, readJson, writeJson } from "./files.mjs";
import { runOptions, verifyResume } from "./options.mjs";
import { chooseMorning, lockHandoff } from "./other-you.mjs";
import { leagueRuns, parseEntry, prepareLeague, runnerArgs } from "./league.mjs";
import { findFork, forkHandoff, forkRepeats, whatIf } from "./what-if.mjs";
import { deleteCopies, listCopies } from "./leftovers.mjs";
import { leagueTable, repeatVerdict, resultFor } from "./report.mjs";
import { treeHash } from "../night/replay.mjs";

const date = "Y1-spring-02";

function saveAt(folder, name, day = date) {
  mkdirSync(folder, { recursive: true });
  const [, year, season, dayOfMonth] = day.match(/^Y(\d+)-(\w+)-(\d+)$/);
  writeFileSync(join(folder, name), `<SaveGame><uniqueIDForThisGame>7</uniqueIDForThisGame>
    <player><farmName>${name.split("_")[0]}</farmName><UniqueMultiplayerID>42</UniqueMultiplayerID></player>
    <year>${year}</year><currentSeason>${season}</currentSeason><dayOfMonth>${Number(dayOfMonth)}</dayOfMonth></SaveGame>`);
}

function fixture(t) {
  const root = mkdtempSync(join(tmpdir(), "runner-options-"));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  const game = join(root, "game");
  mkdirSync(game);
  const source = join(root, "source");
  saveAt(source, "Farm_7");
  return { root, args: { save: "Farm_7", "save-path": source, "game-dir": game, "empty-memory": true,
    sourceConfig: join(root, "active"), out: join(root, "run") } };
}

test("private defaults isolate paths, and only a runner-owned display can be recorded", t => {
  const { args } = fixture(t);
  const o = runOptions({ ...args, record: true });
  assert.equal(o.noSteam, true);
  assert.equal(o.display, null);
  assert.equal(o.record, true);
  assert.equal(o.save, join(o.out, "private/config/StardewValley/Saves", o.copyName));
  assert.equal(o.memory, join(o.out, "private/mods/StardewPilot/data", o.copyName));
  assert.throws(() => runOptions({ ...args, record: true, display: ":1" }), /display started by the private runner/);
  assert.throws(() => runOptions({ ...args, record: true, display: ":97" }), /display started by the private runner/);
  assert.throws(() => runOptions({ ...args, record: true, profile: "shared" }), /display started by the private runner/);
  const shared = runOptions({ ...args, profile: "shared", display: ":1" });
  assert.equal(shared.noSteam, false);
  assert.equal(shared.display, ":1");
  assert.equal(shared.configHome, args.sourceConfig);
  assert.equal(shared.modsPath, null);
});

test("resume takes the latest morning and keeps recorded run options", t => {
  const { args } = fixture(t);
  const o = runOptions({ ...args, days: "9", minutes: "20", permissions: "configured", model: "provider/model", record: true });
  const result = { runOptions: o.runOptions, modSha256: "original", model: o.model, saveCopy: o.copyName,
    daysRequested: o.days, save: o.originalSave };
  const mornings = join(o.out, "snapshots");
  const latest = join(mornings, date);
  for (const [day, committed] of [["Y1-spring-01", "Y1-spring-01"], [date, date], ["Y1-spring-03", date]]) {
    const folder = join(mornings, day);
    saveAt(join(folder, o.copyName), o.copyName, day);
    const memory = join(folder, "memory", "player-42");
    mkdirSync(memory, { recursive: true });
    writeFileSync(join(memory, ".committed"), committed + "\n");
    writeJson(join(folder, "morning.json"), { date: day, playerId: "42" });
  }
  writeJson(join(o.out, "result.json"), result);
  const resume = runOptions({ resume: o.out, "dry-run": true });
  assert.equal(resume.initial.date, date);
  assert.deepEqual(resume.resume.incomplete, ["Y1-spring-03"]);
  assert.equal(resume.copyName, o.copyName);
  assert.equal(resume.originalSave, "Farm_7");
  assert.equal(resume.source, join(latest, o.copyName));
  assert.equal(resume.memorySource, join(latest, "memory"));
  assert.deepEqual(resume.runOptions, JSON.parse(JSON.stringify(o.runOptions)));
  assert.throws(() => runOptions({ resume: o.out, days: "3" }), /recorded options.*--days/);
  assert.throws(() => verifyResume(result, "new-hash", o.model), /SHA-256: original → new-hash/);
  assert.throws(() => verifyResume(result, "original", "provider/new"), /model: provider\/model → provider\/new/);
  assert.throws(() => verifyResume(result, "new-hash", "provider/new"), /SHA-256:.*model:/);
  assert.doesNotThrow(() => verifyResume(result, "original", o.model));
  writeJson(join(o.out, "result.json"), { ...result, daysRequested: 1, daysCompleted: 1 });
  assert.throws(() => runOptions({ resume: o.out }), /already completed/);
});

test("Other You selects a kept player's day and wraps its raw player memory", t => {
  const { root, args } = fixture(t);
  const data = join(root, "data");
  const saves = join(root, "saves");
  const folder = join(data, "otheryou/mornings/Farm_7", date);
  saveAt(join(folder, "save"), "Farm_7");
  mkdirSync(join(folder, "memory"));
  writeFileSync(join(folder, "memory", "notes.md"), "morning notes");
  writeJson(join(folder, "morning.json"), { date, saveFolderName: "Farm_7", farmerId: "42", copiedAt: "2026-12-04T00:00:00Z" });
  const days = join(data, "Farm_7/player-42/days");
  mkdirSync(days, { recursive: true });
  const facts = join(days, `${date}.facts.json`);
  writeJson(facts, { date, farmerId: "42", playerDay: true, multiplayer: false });
  saveAt(join(saves, "Farm_7"), "Farm_7");
  assert.throws(() => chooseMorning({}, data, saves), /completed player's day/);
  writeJson(facts, { date, farmerId: "42", committed: true, playerDay: true, multiplayer: false });
  assert.throws(() => chooseMorning({}, data, saves), /real save must belong to this farmer and be past/);
  saveAt(join(saves, "Farm_7"), "Farm_7", "Y1-spring-03");
  const kept = chooseMorning({}, data, saves);
  const o = runOptions({ ...args, "save-path": kept.source, memory: kept.memory, "empty-memory": false });
  mkdirSync(join(o.save, ".."), { recursive: true });
  assert.equal(o.keptMorning, true);
  mkdirSync(join(kept.memory, "whatif"));
  writeJson(join(kept.memory, "whatif", "pending.json"), { date });
  makeCopy(o);
  assert.equal(readFileSync(join(o.memory, "player-42", "notes.md"), "utf8"), "morning notes");
  assert.equal(existsSync(join(o.memory, "player-42", "whatif")), false);
  assert.equal(existsSync(join(kept.memory, "whatif", "pending.json")), true);
  assert.equal(kept.handoff, join(data, "Farm_7/player-42/otheryou", `${date}.json`));
});

test("Other You skips a newer kept morning whose day is not done yet", t => {
  const { root } = fixture(t);
  const data = join(root, "data");
  const saves = join(root, "saves");
  const next = "Y1-spring-03";
  for (const [day, copiedAt] of [[date, "2026-12-04T00:00:00Z"], [next, "2026-12-05T00:00:00Z"]]) {
    const folder = join(data, "otheryou/mornings/Farm_7", day);
    saveAt(join(folder, "save"), "Farm_7", day);
    mkdirSync(join(folder, "memory"));
    writeJson(join(folder, "morning.json"), { date: day, saveFolderName: "Farm_7", farmerId: "42", copiedAt });
  }
  const days = join(data, "Farm_7/player-42/days");
  mkdirSync(days, { recursive: true });
  writeJson(join(days, `${date}.facts.json`), { date, farmerId: "42", committed: true, playerDay: true, multiplayer: false });
  saveAt(join(saves, "Farm_7"), "Farm_7", next);
  assert.equal(chooseMorning({}, data, saves).date, date);
  assert.throws(() => chooseMorning({ date: next }, data, saves), /completed player's day/);
});

test("resume rejects symlinked output paths and files before reading any run metadata", t => {
  const { root, args } = fixture(t);
  const original = join(root, "original");
  mkdirSync(original);
  writeFileSync(join(original, "untouched"), "original");
  mkdirSync(args.out);
  for (const relative of ["days", "snapshots", "private/config", "private/mods/StardewPilot/data", "recordings", "recording-1.mp4"]) {
    const path = join(args.out, relative);
    mkdirSync(join(path, ".."), { recursive: true });
    symlinkSync(original, path);
    assert.throws(() => runOptions({ resume: args.out }), /symlinks/);
    rmSync(path);
  }
  mkdirSync(join(args.out, "days"));
  symlinkSync(join(original, "untouched"), join(args.out, "days", `${date}.json`));
  assert.throws(() => runOptions({ resume: args.out }), /symlinks/);
  assert.equal(readFileSync(join(original, "untouched"), "utf8"), "original");
});

test("leftover deletion revalidates the listed entries and ignores later matches", t => {
  const { root } = fixture(t);
  const saves = join(root, "saves");
  const memory = join(root, "memory");
  mkdirSync(memory);
  for (const name of ["Selfplaylisted_7", "Selfplaychanged_7", "Rechecklinked_7"]) {
    saveAt(join(saves, name), name);
  }
  const manifest = listCopies([saves, memory]);
  saveAt(join(saves, "Selfplaynew_7"), "Selfplaynew_7");
  writeFileSync(join(saves, "Selfplaychanged_7", "Selfplaychanged_7"), "changed");
  rmSync(join(saves, "Rechecklinked_7"), { recursive: true });
  symlinkSync(join(saves, "Selfplaynew_7"), join(saves, "Rechecklinked_7"));
  deleteCopies(manifest, [saves, memory]);
  assert.equal(existsSync(join(saves, "Selfplaylisted_7")), false);
  assert.deepEqual(["Selfplaynew_7", "Selfplaychanged_7", "Rechecklinked_7"].map(name => existsSync(join(saves, name))), [true, true, true]);
});

test("Other You locks one canonical hand-off and publishes only once", t => {
  const { root } = fixture(t);
  const memory = join(root, "memory");
  mkdirSync(memory);
  const alias = join(root, "alias");
  symlinkSync(memory, alias);
  const path = join(memory, `${date}.json`);
  writeJson(join(memory, `.lock-${date}`), { pid: 2147483647, started: "0" });
  const release = lockHandoff(path, date);
  try {
    assert.throws(() => lockHandoff(join(alias, `${date}.json`), date), /Another replay may be active/);
    createJson(path, { version: 1 });
    assert.throws(() => createJson(path, { version: 2 }), { code: "EEXIST" });
    assert.equal(JSON.parse(readFileSync(path, "utf8")).version, 1);
  } finally {
    release();
  }
  lockHandoff(path, date)();
});

test("league resumes partial repeats, skips completed repeats, and starts missing repeats", t => {
  const { root } = fixture(t);
  const manifest = { version: 1, options: { days: "7" }, repeats: 3, entries: [{ label: "A" }, { label: "B" }] };
  for (const [folder, completed] of [["entry-1-run-1", 7], ["entry-1-run-2", 4], ["entry-2-run-1", 0]]) {
    mkdirSync(join(root, folder));
    writeJson(join(root, folder, "result.json"), { daysRequested: 7, daysCompleted: completed, moneyPlusFarmPurchases: 1200 });
  }
  assert.deepEqual(leagueRuns(root, manifest).map(item => item.action), ["skip", "resume", "start", "resume", "start", "start"]);
  const table = leagueTable(leagueRuns(root, manifest), manifest.repeats);
  assert.match(table, /\| A \| 1\/3 \| 1200–1200/);
  assert.doesNotMatch(table, /entry-1-run-2/);
});

test("league requires every repeat and strict separation of worst and best", () => {
  assert.equal(repeatVerdict([10, 11, 12], [1, 5, 9], 3), "left");
  assert.equal(repeatVerdict([1, 5, 9], [10, 11, 12], 3), "right");
  assert.equal(repeatVerdict([9, 11, 12], [1, 5, 9], 3), "no difference shown");
  assert.equal(repeatVerdict([10, 12], [1, 5, 9], 3), "no difference shown");
  assert.equal(repeatVerdict([1, 12, 90], [3, 5, 7], 3), "no difference shown");
});

test("run results aggregate saved farm purchases and campaign finish day", () => {
  const start = "Y1-spring-01";
  const end = "Y1-spring-03";
  const complete = { kind: "money", subject: "", title: "Gold target", amount: 5000, current: 5000, required: 5000, completed: true };
  const facts = new Map([[start, { farmPurchases: 2000, campaigns: [complete] }],
    [date, { farmPurchases: 10000, campaigns: [] }]]);
  const result = resultFor({
    meta: { player: "pi" }, mornings: [{ date: start }, { date }, { date: end, money: 5000 }],
    records: new Map(), facts, ended: { reason: "day-limit" },
  });
  assert.equal(result.moneyPlusFarmPurchases, 17000);
  assert.deepEqual(result.campaignProgress, [{ ...complete, finishedOn: start, observedOn: start }]);
});

test("A game check killed by the run's own Ctrl-C is asked again", async () => {
  const { gamePids } = await import("./processes.mjs");
  const answers = [{ status: null, signal: "SIGINT", stdout: "" }, { status: 1, signal: null, stdout: "" }];
  assert.deepEqual(gamePids(() => answers.shift()), []);
  assert.throws(() => gamePids(() => ({ status: null, signal: "SIGINT", stdout: "" })), /Could not check/);
});

test("entry JSON overrides a global goal and keeps the supplied label", () => {
  const mining = parseEntry('{"label":"Mining","player":"pi","model":"p/m","goal":"Bring home ore"}');
  const fishing = parseEntry("pi:p/m");
  const common = { goal: "Fish all day", days: "1", permissions: "full" };
  assert.equal(mining.label, "Mining");
  assert.deepEqual(runnerArgs(common, mining, "run").slice(0, 6), ["--days", "1", "--goal", "Bring home ore", "--permissions", "full"]);
  assert.equal(runnerArgs(common, fishing, "run")[3], "Fish all day");
  assert.throws(() => parseEntry('{"player":"pi","model":"p/m","goal":3}'), /strings/);
});

const forkId = "e2cd91370f013d4ca885a7a04531efe1";
const branches = [{ label: "Mine", goal: "Keep ore" }, { label: "Fish", goal: "Ship fish" }];

test("forks find the pending question for the live farmer and strip it from copied memory", t => {
  const { root, args } = fixture(t);
  const saves = join(root, "saves");
  saveAt(join(saves, "Farm_7"), "Farm_7");
  const data = join(root, "data");
  const memory = join(data, "Farm_7", "player-42");
  const fork = join(memory, "whatif");
  mkdirSync(fork, { recursive: true });
  const pending = { version: 1, id: forkId, date, question: "Mine or fish?", branches };
  writeJson(join(fork, "pending.json"), pending);
  writeFileSync(join(memory, "notes.md"), "Keep ore");
  assert.deepEqual(findFork(data, saves).question, pending);
  const morning = join(root, date);
  const source = join(morning, "save");
  const archived = join(morning, "memory");
  saveAt(source, "Farm_7");
  mkdirSync(join(archived, "whatif"), { recursive: true });
  writeJson(join(archived, "whatif", "pending.json"), pending);
  writeFileSync(join(archived, "notes.md"), "Keep ore");
  const output = join(root, "league");
  const manifest = prepareLeague({
    save: "Farm_7", "game-dir": args["game-dir"], "save-path": source, memory: archived, days: "1", repeats: "1",
    entry: branches.map(branch => JSON.stringify({ ...branch, player: "pi", model: "p/m" })),
  }, output);
  assert.deepEqual(readJson(join(output, "league.json")), manifest);
  assert.equal(runOptions({ ...manifest.options, out: join(root, "run") }).keptMorning, true);
  assert.ok(existsSync(join(fork, "pending.json")));
  assert.ok(existsSync(join(archived, "whatif", "pending.json")));
  assert.ok(!existsSync(join(manifest.options.memory, "whatif")));
  assert.equal(readFileSync(join(manifest.options.memory, "notes.md"), "utf8"), "Keep ore");
  assert.equal(forkRepeats(), 1);
  assert.equal(forkRepeats("3"), 3);
  assert.throws(() => forkRepeats("2"), /one time in three/);
});

test("a one-repeat fork skips its finished branch on resume and has no verdict", t => {
  const { root } = fixture(t);
  const manifest = { version: 1, options: { days: "1" }, entries: branches, repeats: 1 };
  const done = { daysRequested: 1, daysCompleted: 1, stopReason: "day-limit" };
  function finish(folder) {
    const path = join(root, folder);
    mkdirSync(join(path, "days"), { recursive: true });
    writeJson(join(path, "result.json"), done);
    writeJson(join(path, "days", date + ".facts.json"), { version: 1, date, farmerId: "42", committed: true, multiplayer: false });
    writeJson(join(path, "days", date + ".json"), { jobEntries: [{ job: "fish", outcome: "partial" }], tokens: 123, realMinutes: 27 });
  }
  finish("entry-1-run-1");
  assert.deepEqual(leagueRuns(root, manifest).map(run => run.action), ["skip", "start"]);
  const question = { id: forkId, date, farmerId: "42", question: "Mine or fish?", branches };
  assert.throws(() => forkHandoff(question, leagueRuns(root, manifest), 1), /entry-2-run-1.*Rerun/);
  finish("entry-2-run-1");
  const result = forkHandoff(question, leagueRuns(root, manifest), 1);
  assert.equal(result.verdict, undefined);
  assert.equal(result.branches[0].runs[0].failedJobs[0].job, "fish");
  assert.equal(result.branches[0].runs[0].tokens, 123);
  assert.equal(result.branches[0].runs[0].realMinutes, 27);
  assert.doesNotMatch(leagueTable(leagueRuns(root, manifest), 1), /Pairwise verdicts/);
});

test("three-repeat fork verdict uses holdings and requires strictly separated ranges", t => {
  const { root } = fixture(t);
  const manifest = { version: 1, options: { days: "1" }, entries: branches, repeats: 3 };
  const facts = (index, run, holdingsAtBed) => {
    const folder = join(root, `entry-${index}-run-${run}`);
    mkdirSync(join(folder, "days"), { recursive: true });
    writeJson(join(folder, "result.json"), { daysRequested: 1, daysCompleted: 1, stopReason: "day-limit" });
    writeJson(join(folder, "days", date + ".json"), { jobEntries: [] });
    writeJson(join(folder, "days", date + ".facts.json"), {
      version: 1, date, farmerId: "42", committed: true, multiplayer: false,
      moneyStart: 1000, moneyAtBed: 1000, shippedValue: index === 1 ? 10 : 100,
      farmPurchases: 0, holdingsStart: 500, holdingsAtBed,
    });
  };
  for (let run = 1; run <= 3; run++) {
    facts(1, run, 600 + run);
    facts(2, run, 500);
  }
  const handoff = () => forkHandoff({ id: forkId, date, farmerId: "42", question: "Mine or fish?", branches }, leagueRuns(root, manifest), 3);
  assert.equal(handoff().verdict, "left");
  facts(2, 1, 511);
  assert.equal(handoff().verdict, "no difference shown");
  facts(2, 1, undefined);
  assert.equal(handoff().verdict, "no difference shown");
});

function forkFixture(t) {
  const { root: base, args } = fixture(t);
  const saves = join(base, "saves");
  const save = "Farm_7";
  const liveSave = join(saves, save, save);
  saveAt(join(saves, save), save);
  const data = join(args["game-dir"], "Mods", "StardewPilot", "data");
  const folder = join(data, save, "player-42", "whatif");
  mkdirSync(folder, { recursive: true });
  const pending = join(folder, "pending.json");
  const handoff = join(folder, date + ".json");
  const question = { version: 1, id: forkId, date, question: "Mine or fish?", branches };
  writeJson(pending, question);
  const morning = join(data, "otheryou", "mornings", save, date);
  saveAt(join(morning, "save"), save);
  mkdirSync(join(morning, "memory"));
  writeJson(join(morning, "morning.json"), { date, saveFolderName: save, farmerId: "42" });

  const env = { STARDEWPILOT_GAME_DIR: args["game-dir"], STARDEWPILOT_SAVES_DIR: saves };
  for (const [key, value] of Object.entries(env)) {
    const old = process.env[key];
    process.env[key] = value;
    t.after(() => {
      if (old === undefined) delete process.env[key];
      else process.env[key] = old;
    });
  }
  const root = join(base, "runs");
  const output = join(root, save, date, forkId);
  const manifest = { version: 1, options: { days: "1" }, entries: branches, repeats: 1 };
  const run = (values = {}, runLeague = () => assert.fail("unexpected league run")) =>
    whatIf(values, { root, runLeague, ensureClosed: () => {} });
  return { root, saves, liveSave, pending, handoff, question, morning, output, manifest, run };
}

function recordForkRepeat(folder, { stopReason = "day-limit", daysCompleted = 1 } = {}) {
  mkdirSync(join(folder, "days"), { recursive: true });
  writeJson(join(folder, "result.json"), { daysRequested: 1, daysCompleted, stopReason });
  writeJson(join(folder, "days", date + ".facts.json"), { version: 1, date, farmerId: "42", committed: true, multiplayer: false });
  writeJson(join(folder, "days", date + ".json"), { jobEntries: [] });
}

test("what-if clears a pending question if its morning is missing", async t => {
  const { morning, pending, handoff, run } = forkFixture(t);
  rmSync(morning, { recursive: true });
  await assert.rejects(run({ "dry-run": true }), /would clear the pending question/);
  assert.ok(existsSync(pending));
  await assert.rejects(run(), /Cleared the pending question/);
  assert.equal(existsSync(pending), false);
  assert.equal(existsSync(handoff), false);
});

test("what-if clears an already answered question without replaying it", async t => {
  const { pending, handoff, question, run } = forkFixture(t);
  writeJson(handoff, question);
  await run();
  assert.equal(existsSync(pending), false);
  assert.deepEqual(readJson(handoff), question);
});

test("what-if preserves a new pending id if it changes during replay", async t => {
  const { pending, handoff, question, output, manifest, run } = forkFixture(t);
  const replacement = { ...question, id: "a".repeat(32) };
  await assert.rejects(run({}, async values => {
    assert.equal(values.out, output);
    recordForkRepeat(join(output, "entry-1-run-1"));
    recordForkRepeat(join(output, "entry-2-run-1"));
    writeJson(join(output, "league.json"), manifest);
    writeJson(pending, replacement);
  }), error => {
    // The live memory hash is checked before we can write the hand-off.
    assert.match(error.message, /changed protected originals/);
    return true;
  });
  assert.equal(existsSync(handoff), false);
  assert.deepEqual(readJson(pending), replacement);
});

test("what-if also checks the pending id after replay and before writing", async t => {
  const { root, pending, handoff, question, output, manifest } = forkFixture(t);
  const replacement = { ...question, id: "b".repeat(32) };
  mkdirSync(output, { recursive: true });
  writeJson(join(output, "league.json"), manifest);
  recordForkRepeat(join(output, "entry-1-run-1"));
  recordForkRepeat(join(output, "entry-2-run-1"));
  let checks = 0;
  await assert.rejects(whatIf({}, {
    root,
    runLeague: async () => {},
    ensureClosed: () => {
      if (++checks === 2) writeJson(pending, replacement);
    },
  }), /pending question changed during the fork/);
  assert.equal(existsSync(handoff), false);
  assert.deepEqual(readJson(pending), replacement);
});

test("what-if resumes the existing league and restarts a completed repeat ending in error", async t => {
  const { saves, pending, handoff, output, manifest, run } = forkFixture(t);
  const before = treeHash(saves);
  mkdirSync(output, { recursive: true });
  writeJson(join(output, "league.json"), manifest);
  recordForkRepeat(join(output, "entry-1-run-1"));
  recordForkRepeat(join(output, "entry-2-run-1"), { stopReason: "error" });
  await assert.rejects(run({ repeats: "3" }), /without --repeats/);
  await run({}, async values => {
    assert.deepEqual(values, { resume: output });
    assert.deepEqual(leagueRuns(output, manifest).map(repeat => repeat.action), ["skip", "start"]);
    recordForkRepeat(join(output, "entry-2-run-1"));
  });
  assert.equal(existsSync(pending), false);
  assert.equal(readJson(handoff).id, forkId);
  assert.equal(treeHash(saves), before);
});

test("what-if hash guard rejects a change to the real saves fixture", async t => {
  const { saves, liveSave, pending, handoff, run } = forkFixture(t);
  await assert.rejects(run({}, async () => {
    writeFileSync(liveSave, readFileSync(liveSave, "utf8") + "\n");
  }), error => error.message === `The fork changed protected originals: ${saves}.`);
  assert.ok(existsSync(pending));
  assert.equal(existsSync(handoff), false);
});

test("what-if discard reports its paths, removes unfinished repeats and preserves existing answers", async t => {
  const { pending, handoff, output, run } = forkFixture(t);
  const answer = { id: "b".repeat(32) };
  writeJson(handoff, answer);
  await assert.rejects(run(), error => error.message.includes(handoff) && error.message.includes("--discard"));
  const finished = join(output, "entry-1-run-1");
  const unfinished = join(output, "entry-2-run-1");
  const failed = join(output, "entry-2-run-1.failed-abc");
  recordForkRepeat(finished);
  recordForkRepeat(unfinished, { stopReason: "interrupted", daysCompleted: 0 });
  recordForkRepeat(failed, { stopReason: "error" });
  const messages = [];
  const log = console.log;
  console.log = message => messages.push(message);
  try {
    await run({ discard: true, "dry-run": true });
    for (const path of [pending, unfinished, failed]) {
      assert.ok(messages.includes(`Would remove ${path}`));
      assert.ok(existsSync(path));
    }
    await run({ discard: true });
    for (const path of [pending, unfinished, failed]) {
      assert.ok(messages.includes(`Removing ${path}`));
      assert.equal(existsSync(path), false);
    }
  } finally { console.log = log; }
  assert.ok(existsSync(finished));
  assert.deepEqual(readJson(handoff), answer);
});

test("self-play reports game deaths separately from passing out and tracks legacy days", () => {
  const dates = ["Y1-fall-01", "Y1-fall-02", "Y1-fall-03", "Y1-fall-04"];
  const mornings = dates.map(date => ({ date, tools: {}, buildings: [] }));
  const facts = new Map([[dates[0], { deaths: 2, passedOut: false }]]);
  const records = new Map([[dates[1], { deaths: 0, collapsed: true }], [dates[2], { collapsed: false }]]);
  const result = resultFor({ meta: { player: "pi", daysRequested: 3 }, mornings, facts, records, ended: { reason: "day-limit" } });
  assert.equal(result.deaths, 2);
  assert.equal(result.deathUnknownDays, 1);
  assert.equal(result.collapses, 1);
  assert.deepEqual(result.days.map(day => day.deaths), [2, 0, null]);

  const table = leagueTable([{ index: 0, label: "mine run", run: "one", path: "run", result }], 1);
  assert.match(table, /\| Collapses \| Deaths \|/);
  assert.match(table, /\| 1 \| 2 \(\+ 1 unknown\) \|/);
});
