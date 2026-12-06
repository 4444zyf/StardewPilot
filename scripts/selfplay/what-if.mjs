import { existsSync, lstatSync, readdirSync, realpathSync, rmSync } from "node:fs";
import { join } from "node:path";
import { fileURLToPath } from "node:url";
import { parseArgs } from "node:util";
import { assertRunPath, createJson, inspectSave, readJson } from "./files.mjs";
import { league, leagueRuns, repeatFinished } from "./league.mjs";
import { dateName, lockHandoff, requireClosed, saveName } from "./other-you.mjs";
import { installedMod, realSaves } from "./paths.mjs";
import { originalHashes } from "./private.mjs";
import { dayNumber, repeatVerdict } from "./report.mjs";

export function forkRepeats(value = "1") {
  if (value === "2") throw new Error("With two repeats, equal branches can appear to win by chance one time in three. Use 1 or 3.");
  if (value !== "1" && value !== "3") throw new Error("--repeats must be 1 or 3.");
  return Number(value);
}

function pendingQuestion(path) {
  const pending = readJson(path, null);
  if (pending === null) return null;
  const nonempty = value => typeof value === "string" && value.trim().length > 0;
  if (pending.version !== 1 || !/^[a-f0-9]{32}$/.test(pending.id) || !dateName.test(pending.date) ||
      !nonempty(pending.question) || !Array.isArray(pending.branches) || pending.branches.length !== 2 ||
      !pending.branches.every(branch => nonempty(branch?.label) && nonempty(branch.goal)) ||
      pending.branches[0].label.toLowerCase() === pending.branches[1].label.toLowerCase()) {
    throw new Error(`Invalid question at ${path}.`);
  }
  return pending;
}

export function findFork(data, saves, name) {
  if (name !== undefined && !saveName.test(name)) throw new Error("--save must end in _WORLDID.");
  const matches = readdirSync(saves, { withFileTypes: true })
    .filter(entry => entry.isDirectory() && saveName.test(entry.name) && (!name || entry.name === name))
    .flatMap(({ name: save }) => {
      const path = join(saves, save, save);
      if (!existsSync(path)) return [];
      const live = inspectSave(path);
      const folder = join(data, live.memoryName, `player-${live.playerId}`, "whatif");
      assertRunPath(data, folder);
      const pending = join(folder, "pending.json");
      assertRunPath(data, pending);
      let question;
      try { question = pendingQuestion(pending); }
      catch (error) { throw new Error(`${error.message} Correct or move aside ${pending}.`); }
      return question ? [{ save, live, pending, question, handoff: join(folder, question.date + ".json") }] : [];
    });
  if (matches.length !== 1) throw new Error(matches.length ? "Several farms have a pending question. Choose one with --save." : "No pending what-if question found.");
  return matches[0];
}

export function forkHandoff(question, runs, repeats) {
  const branches = question.branches.map(({ label, goal }, index) => ({
    label, goal,
    runs: runs.filter(run => run.index === index).map(run => {
      if (run.action !== "skip")
        throw new Error(`Repeat did not finish at ${run.output}. Rerun scripts/what-if to retry it.`);
      let facts, day;
      try {
        assertRunPath(run.output, join(run.output, "days"), true);
        facts = readJson(join(run.output, "days", question.date + ".facts.json"));
        day = readJson(join(run.output, "days", question.date + ".json"));
        if (facts?.version !== 1 || !facts.committed || facts.multiplayer !== false || facts.date !== question.date ||
            String(facts.farmerId) !== question.farmerId || !Array.isArray(day?.jobEntries)) {
          throw new Error("Missing matching facts or typed jobs");
        }
      } catch (error) {
        throw new Error(`${error.message}. Remove ${run.output} to replay this repeat.`);
      }
      return {
        facts, jobs: day.jobEntries,
        failedJobs: day.jobEntries.filter(job => ["failed", "partial"].includes(job.outcome)),
        tokens: day.tokens ?? run.result.tokens ?? null, realMinutes: day.realMinutes ?? run.result.realMinutes ?? null,
      };
    }),
  }));
  if (branches.some(branch => branch.runs.length !== repeats)) throw new Error("Both branches must finish each repeat.");
  const wealth = branch => branch.runs.map(({ facts }) => {
    const values = [facts.moneyAtBed, facts.moneyStart, facts.shippedValue, facts.farmPurchases, facts.holdingsAtBed, facts.holdingsStart];
    return values.every(Number.isFinite)
      ? facts.moneyAtBed - facts.moneyStart + facts.shippedValue + facts.farmPurchases + facts.holdingsAtBed - facts.holdingsStart
      : null;
  }).filter(Number.isFinite);
  const verdict = repeats === 3 ? repeatVerdict(wealth(branches[0]), wealth(branches[1]), repeats) : undefined;
  return { version: 1, id: question.id, date: question.date, question: question.question, repeats, branches, verdict };
}

function discardFork(root, output, pending, dryRun) {
  const remove = path => {
    console.log(`${dryRun ? "Would remove" : "Removing"} ${path}`);
    if (!dryRun) rmSync(path, { recursive: path !== pending });
  };
  if (existsSync(root)) assertRunPath(root, output);
  if (existsSync(output)) {
    for (const entry of readdirSync(output, { withFileTypes: true })) {
      if (!/^entry-[12]-run-[1-3](?:\.(?:setup-)?failed-[a-f0-9-]+)?$/.test(entry.name)) continue;
      const path = join(output, entry.name);
      assertRunPath(root, path);
      const resultPath = join(path, "result.json");
      assertRunPath(root, resultPath);
      let result;
      try { result = readJson(resultPath, null); } catch { /* Unreadable results cannot be resumed. */ }
      if (!repeatFinished(result, 1)) remove(path);
    }
  }
  remove(pending);
}

export async function whatIf(args, {
  runLeague = league,
  ensureClosed = requireClosed,
  root = fileURLToPath(new URL("../../runs/what-if", import.meta.url)),
} = {}) {
  const repeats = forkRepeats(args.repeats);
  const dryRun = args["dry-run"];
  ensureClosed("What If");
  const dataPath = join(installedMod(), "data");
  if (!existsSync(dataPath)) throw new Error("No pending what-if question found.");
  const data = realpathSync(dataPath);
  const { question, live, save, pending, handoff } = findFork(data, realSaves(), args.save);
  const release = dryRun ? () => {} : lockHandoff(handoff, "pending", "What If");
  const output = join(root, save, question.date, question.id);
  const discard = `scripts/what-if --discard --save ${JSON.stringify(save)}`;
  try {
    if (pendingQuestion(pending)?.id !== question.id) throw new Error("The question changed. Run scripts/what-if again.");
    if (args.discard) {
      discardFork(root, output, pending, dryRun);
      return;
    }
    assertRunPath(data, handoff);
    let existing;
    try { existing = readJson(handoff, null); }
    catch (error) { throw new Error(`${error.message}. Move ${handoff} aside or run ${discard}.`); }
    if (existing?.id === question.id) {
      if (!dryRun) rmSync(pending);
      console.log(`Already answered: ${handoff}.`);
      return;
    }

    if (existsSync(handoff)) throw new Error(`There is already a different answer at ${handoff}. Move that file aside to answer the new question, or run ${discard}.`);

    const morning = join(data, "otheryou", "mornings", save, question.date);
    const source = join(morning, "save");
    const memory = join(morning, "memory");
    assertRunPath(data, morning, true);
    let meta;
    try { meta = readJson(join(morning, "morning.json"), null); }
    catch (error) { throw new Error(`${error.message}. Correct the snapshot at ${morning} or run ${discard}.`); }
    if (!meta || !lstatSync(memory, { throwIfNoEntry: false })?.isDirectory() || !existsSync(join(source, save))) {
      if (dayNumber(live.date) < dayNumber(question.date)) throw new Error(`Sleep through to ${question.date}, then close the game and try again.`);
      if (!dryRun) rmSync(pending);
      throw new Error(`The kept morning for ${question.date} is missing. ${dryRun ? "A real run would clear" : "Cleared"} the pending question.`);
    }
    const initial = inspectSave(join(source, save));
    if (meta.saveFolderName !== save || meta.date !== question.date || initial.date !== question.date ||
        String(meta.farmerId) !== live.playerId || initial.playerId !== live.playerId || initial.worldId !== live.worldId) {
      throw new Error(`Morning metadata disagrees with the save at ${morning}. Correct that snapshot or run ${discard}.`);
    }

    const manifest = join(output, "league.json");
    if (existsSync(root)) assertRunPath(root, manifest);
    if (existsSync(output) && !existsSync(manifest))
      throw new Error(`The fork has no league manifest. Remove ${output} to start again, or run ${discard}.`);
    const resumes = existsSync(manifest);
    if (resumes && ["repeats", "requests", "minutes", "model"].some(key => args[key] !== undefined)) {
      throw new Error("This fork already started. Run again without --repeats, --requests, --minutes or --model to use its recorded settings.");
    }
    const values = resumes ? { resume: output } : {
      save, "save-path": source, memory, days: "1", profile: "private", permissions: "full", "no-steam": true,
      repeats: String(repeats), out: output, requests: args.requests, minutes: args.minutes,
      entry: question.branches.map(({ label, goal }) => JSON.stringify({ label, goal, player: "pi", model: args.model })),
    };
    const preparation = { allowConfiguredModel: true };
    if (dryRun) {
      console.log(`Would compare ${question.branches.map(b => b.label).join(" and ")} on ${question.date}, omitting whatif/ from the branch memory, and write ${handoff}.`);
      await runLeague({ ...values, "dry-run": true }, preparation);
      return;
    }

    const originals = originalHashes();
    try {
      await runLeague(values, preparation);
    } catch (error) {
      throw new Error(`${error.message} Fork runs are in ${output}. To abandon the question and unfinished repeats, run ${discard}.`);
    } finally {
      const after = originalHashes();
      const changed = Object.keys(originals).filter(path => after[path] !== originals[path]);
      if (changed.length) throw new Error(`The fork changed protected originals: ${changed.join(", ")}.`);
    }
    if (process.exitCode) {
      console.error(`Run scripts/what-if again to retry. If a repeat cannot resume, move its folder under ${output} aside, or run ${discard}.`);
      return;
    }
    let report;
    try {
      const recorded = readJson(manifest);
      report = forkHandoff({ ...question, farmerId: live.playerId }, leagueRuns(output, recorded), recorded.repeats);
    } catch (error) {
      throw new Error(`${error.message} If the league setup is invalid, remove ${output} to start again, or run ${discard}.`);
    }
    ensureClosed("What If");
    if (pendingQuestion(pending)?.id !== question.id) throw new Error("The pending question changed during the fork. Run scripts/what-if again.");
    try { createJson(handoff, report); }
    catch (error) {
      if (error.code !== "EEXIST") throw error;
      throw new Error(`An answer appeared at ${handoff}. Rerun scripts/what-if to check it, or run ${discard}.`);
    }
    rmSync(pending);
    console.log(`Wrote ${handoff}.`);
  } finally {
    release();
  }
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  try {
    const { values } = parseArgs({ options: {
      ...Object.fromEntries(["save", "model", "repeats", "requests", "minutes"].map(key => [key, { type: "string" }])),
      "dry-run": { type: "boolean" }, discard: { type: "boolean" }, help: { type: "boolean", short: "h" },
    } });
    if (values.help) console.log("Usage: scripts/what-if [--save NAME] [--model PROVIDER/MODEL] [--repeats 1|3] [--requests N] [--minutes N] [--dry-run]\n       scripts/what-if --discard [--save NAME] [--dry-run]");
    else await whatIf(values);
  } catch (error) {
    console.error(`what-if: ${error.message}`);
    process.exitCode = 1;
  }
}
