import { existsSync, readFileSync, readdirSync } from "node:fs";
import { basename, join } from "node:path";
import { isDeepStrictEqual } from "node:util";
import { readJson } from "../selfplay/files.mjs";
import { dayNumber } from "../selfplay/report.mjs";

const datePattern = /Y[1-9]\d*-(?:spring|summer|fall|winter)-(?:0[1-9]|1\d|2[0-8])/;
const jobLine = /^(\d+:\d+(?:am|pm)(?: \(after midnight\))?) (.+?): (?:failed|partial) - (.+)$/i;
const internal = /(?:internal error|crashed):\s*(.*)/i;
const watchdog = /no progress for|\bwatchdog\b/i;
const actionable = /could not (?:be reached|reach|path|walk|move|leave)|failed to (?:walk|path|move)|\b(?:stuck|unexpected|exception)\b/i;
const expected = /went to bed early|cutscene|festival|energy is low|no chest (?:in|or fridge)|chest is full|not enough (?:money|energy)|permission denied|declined|refus(?:ed|al)|cancelled|stopped by (?:the )?player/i;

export const excerpt = value => {
  const line = String(value ?? "").replace(/[\x00-\x1f\x7f]/g, " ").trim();
  if (/authorization|bearer\s|\b(?:token|api.?key|password|secret|cookie)["']?\s*[:=]|\b(?:sk-|gh[pousr]_|github_pat_)[\w-]{10,}|https?:\/\/\S+[@?]/i.test(line)) {
    return "[credential-like text omitted]";
  }
  return line.slice(0, 300);
};

const normalize = value => excerpt(value).toLowerCase().replace(/\b\d+\b/g, "#").replace(/\s+/g, " ");
const order = (a, b) => dayNumber(a) - dayNumber(b);
const jobName = value => String(value || "unknown job").match(/^[\w-]+/)?.[0] ?? "unknown job";

export function jobTime(time) {
  const hour = Math.floor(time / 100);
  return `${hour % 12 || 12}:${String(time % 100).padStart(2, "0")}${hour % 24 < 12 ? "am" : "pm"}${time >= 2400 ? " (after midnight)" : ""}`;
}

function snapshotAt(run, date) {
  if (!date) return null;
  const parent = join(run, "snapshots", date);
  if (!existsSync(parent)) return null;
  const saves = readdirSync(parent, { withFileTypes: true }).filter(e =>
    e.isDirectory() && /_\d+$/.test(e.name) && existsSync(join(parent, e.name, e.name)));
  return saves.length === 1 ? join(parent, saves[0].name) : null;
}

function causes({ summary, place, job, festival, blockedBy, earlyBed, fullBackpackStop }) {
  // Match Memory/Trouble.cs's grouping, including stationary tiles and moving blockers.
  if (earlyBed) return ["went to bed early after two refusals"];
  if (fullBackpackStop) return [`the backpack was full during ${job}`];
  const where = (place ? ` in ${place}` : "") + (festival ? " on a festival day" : "");
  if (blockedBy.length) {
    return blockedBy.map(raw => String(raw).trim().replace(/ \(health [\d.]+\)/g, ""))
      .filter(thing => !/^(?:a wall|part of the map)/.test(thing)).map(thing =>
        (/^an animal|^a villager/.test(thing) ? thing.replace(/ at \(-?\d+,-?\d+\)$/, "") : thing) + where);
  }
  if (watchdog.test(summary)) return ["the farmer got stuck (no progress)" + where];
  if (/backpack is full/i.test(summary)) return [`the backpack was full during ${job}`];
  if (/cutscene or festival/i.test(summary)) return ["a cutscene or festival interrupted a job"];
  if (!summary || summary.endsWith("finished with problems.")) return [];
  const brief = summary.length > 90 ? summary.slice(0, 87) + "..." : summary;
  return [`${job}: ${brief.replace(/\d+/g, "#")}`];
}

function classify(job, message, fallbacks) {
  const crash = internal.exec(message);
  if (crash) {
    const detail = excerpt(crash[1]).replace(/^[\w.]+Exception:\s*/, "") || "unknown exception";
    return [{ id: `internal:${job}:${normalize(detail)}`, cause: `${job}: internal error — ${detail}`, actionable: true }];
  }
  if (watchdog.test(message) || /^Autopilot: no progress while/i.test(message)) {
    return [{ id: `watchdog:${job}`, cause: `${job}: watchdog stopped a stalled job`, actionable: true }];
  }
  return fallbacks.map(cause => ({
    id: `trouble:${excerpt(cause).toLowerCase()}`, cause: excerpt(cause),
    actionable: !expected.test(cause) && !expected.test(message) && actionable.test(message),
  }));
}

function specificity(item) {
  if (item.id.startsWith("internal:")) return 4;
  if (item.id.startsWith("watchdog:")) return 3;
  return item.structured ? 2 : 1;
}

function specific(...items) {
  return items.filter(Boolean).sort((a, b) => specificity(b) - specificity(a) || Number(b.actionable) - Number(a.actionable))[0];
}

export function dayObservations(record, date) {
  const result = [];
  const structured = new Map();
  for (const entry of record.troubles ?? []) {
    const fields = Object.fromEntries(Object.entries(entry).map(([k, v]) => [k[0].toLowerCase() + k.slice(1), v]));
    const { job = "", time = "", summary = "", blockedBy = [] } = fields;
    const key = `${time} ${job}`;
    const matches = classify(jobName(job), summary, [...new Set(causes({ ...fields, summary, job, blockedBy }))]);
    const item = specific(...matches.map(match => ({ ...match, structured: blockedBy.length > 0 })));
    const queue = structured.get(key) ?? [];
    queue.push({ item, summary, time, job });
    structured.set(key, queue);
  }
  function recordJob(item, job, time, summary, line, terminal = false, entry) {
    if (item) result.push({ ...item, date, job: jobName(job), time, summary, terminal, line: excerpt(line), source: "day record",
      ...(entry ? { exactJob: entry.job, args: entry.args, realEnd: entry.realEnd } : {}) });
  }
  const terminalJobs = Array.isArray(record.jobEntries)
    ? record.jobEntries.filter(entry => ["failed", "partial"].includes(entry.outcome)).map(entry => ({
      job: entry.job, time: jobTime(entry.gameTime), summary: entry.summary, entry,
      line: `${jobTime(entry.gameTime)} ${entry.job}: ${entry.outcome} - ${entry.summary}`,
    }))
    : (record.jobs ?? []).flatMap(line => {
      const match = jobLine.exec(line);
      return match ? [{ time: match[1], job: match[2], summary: match[3], line }] : [];
    });
  for (const { line, time, job, summary, entry } of terminalJobs) {
    // Typed entries carry the start time. The trouble entry is stamped at the job's end.
    const matchesTrouble = item => item.job === job && (item.summary === summary || item.summary.startsWith(summary + " "));
    const queue = entry ? [...structured.values()].find(items => items.some(matchesTrouble)) : structured.get(`${time} ${job}`);
    const at = entry ? queue?.findIndex(matchesTrouble) : 0;
    const saved = queue?.splice(at, 1)[0];
    const terminal = specific(...classify(jobName(job), summary, causes({ summary, job, blockedBy: [] })));
    recordJob(specific(saved?.item, terminal), job, saved?.time ?? time, summary, line, true, entry);
  }
  for (const queue of structured.values()) {
    for (const { item, job, time, summary } of queue) recordJob(item, job, time, summary, `${time} ${job}: ${summary}`);
  }
  return result;
}

function logObservations(path, firstDate) {
  let date = firstDate;
  let job = "unknown job";
  let preceding;
  const observations = [];
  const lines = readFileSync(path, "utf8").split(/\r?\n/);
  function flush() {
    if (preceding) observations.push(preceding);
    preceding = undefined;
  }
  for (const [index, line] of lines.entries()) {
    const log = /^\[[^\]]+ (TRACE|DEBUG|INFO|WARN|ERROR|ALERT) StardewPilot\]\s*(.*)$/i.exec(line);
    if (!log) continue;
    const [, level, message] = log;
    const anchor = /^Watcher: day (\S+) (started|ended)\./.exec(message);
    if (anchor && datePattern.test(anchor[1])) {
      flush();
      date = anchor[1];
      job = "unknown job";
      continue;
    }
    const started = /^Autopilot: starting (.+)\.$/.exec(message);
    if (started) {
      flush();
      job = jobName(started[1]);
      continue;
    }
    const crash = /^Autopilot job (.*?) crashed:/i.exec(message);
    const outcome = /^Autopilot: (.*?) -> (done|failed|partial):\s*(.*)$/i.exec(message);
    const observed = (item, observedJob = job, summary = message) => item &&
      ({ ...item, date, job: observedJob, summary, line: excerpt(line), source: `${basename(path)}:${index + 1}` });
    if (crash || /^Autopilot: no progress while /i.test(message)) {
      const name = crash ? jobName(crash[1]) : job;
      if (preceding && preceding.job !== name) flush();
      preceding = specific(preceding, observed(specific(...classify(name, message, [])), name));
    } else if (outcome) {
      const [, name, status, summary] = outcome;
      if (preceding && preceding.job !== jobName(name) && preceding.job !== "unknown job") flush();
      if (status.toLowerCase() !== "done") {
        const terminal = specific(...classify(jobName(name), summary, causes({ summary, job: name, blockedBy: [] })));
        const found = specific(preceding, observed(terminal, jobName(name), summary));
        if (found) observations.push({ ...found, job: jobName(name), summary, terminal: true });
        preceding = undefined;
      } else flush();
      job = "unknown job";
    } else if (/^(?:ERROR|ALERT)$/i.test(level) && message) {
      const detail = excerpt(message);
      observations.push(observed({ id: `smapi:${normalize(detail)}`, cause: `SMAPI error — ${detail}`, actionable: true }, null));
    }
  }
  flush();
  return observations;
}

function correlate(records, logs) {
  const unmatched = new Set(logs);
  const remaining = [];
  const paired = [];
  const combine = (record, log) => specific(record, log) === record ? record : {
    ...log, ...record, id: log.id, cause: log.cause, actionable: log.actionable,
  };
  for (const record of records) {
    const match = [...unmatched].find(log => log.date === record.date && log.job === record.job &&
      (normalize(log.summary) === normalize(record.summary) || log.id === record.id));
    if (match) {
      unmatched.delete(match);
      paired.push(combine(record, match));
    } else remaining.push(record);
  }

  // SMAPI timestamps are wall clock. After matching terminal summaries, use job order
  // against the day record's gameplay times only where the remaining counts agree.
  for (const record of remaining) {
    if (record.correlated) continue;
    const sameJob = item => item.job === record.job && item.date === record.date;
    const group = remaining.filter(sameJob);
    const traces = [...unmatched].filter(sameJob);
    if (group.length !== traces.length) continue;
    for (const [index, item] of group.entries()) {
      item.correlated = true;
      unmatched.delete(traces[index]);
      paired.push(combine(item, traces[index]));
    }
  }
  return [...paired, ...remaining.filter(item => !item.correlated), ...unmatched];
}

export function collect(run) {
  const daysDir = join(run, "days");
  const snapshotsDir = join(run, "snapshots");
  const days = existsSync(daysDir) ? readdirSync(daysDir).filter(name => name === datePattern.exec(name)?.[0] + ".json") : [];
  const snapshots = existsSync(snapshotsDir)
    ? readdirSync(snapshotsDir).filter(name => name === datePattern.exec(name)?.[0]).sort(order)
    : [];
  const names = existsSync(run) ? readdirSync(run) : [];
  const generations = names.filter(name => /^SMAPI-\d+\.txt$/.test(name))
    .sort((a, b) => Number(a.slice(6, -4)) - Number(b.slice(6, -4)));
  const logs = generations.length ? generations : names.filter(name => name === "SMAPI-latest.txt");
  // Logs can contain incomplete days and restarts. Prefer exact date anchors in each log.
  const records = days.sort((a, b) => order(a.slice(0, -5), b.slice(0, -5))).flatMap(name =>
    dayObservations(readJson(join(daysDir, name)), name.slice(0, -5)));
  const fromLogs = logs.flatMap((name, index) =>
    logObservations(join(run, name), index === 0 ? snapshots[0] ?? days[0]?.slice(0, -5) : null));

  const groups = new Map();
  for (const observation of correlate(records, fromLogs)) {
    const { id, date, actionable } = observation;
    const group = groups.get(id) ?? { id, cause: observation.cause, actionable: false, count: 0, dates: new Set(), examples: [] };
    group.actionable ||= actionable;
    group.count++;
    if (date) group.dates.add(date);
    group.examples.push({ ...observation, snapshot: snapshotAt(run, date) });
    groups.set(id, group);
  }

  return [...groups.values()].map(({ dates, examples, ...group }) => ({
    ...group,
    dates: [...dates].sort(order),
    examples: examples.sort((a, b) => Number(Boolean(b.snapshot)) - Number(Boolean(a.snapshot))),
  })).sort((a, b) => b.count - a.count || b.dates.length - a.dates.length || a.id.localeCompare(b.id));
}

export function choose(failures, open, limit) {
  return failures.filter(f => !open[f.id] && (f.actionable || (f.count >= 2 && !expected.test(f.cause)))).slice(0, limit);
}

export function matchesReplayFailure(plan, examples) {
  return examples.some(example => {
    if (!example.summary.includes(plan.failure)) return false;
    if (example.args == null) return plan.job.split(" ")[0] === example.job;
    return plan.job === example.exactJob && plan.steps.some(step =>
      step.tool === example.exactJob && isDeepStrictEqual(step.args, example.args));
  });
}
