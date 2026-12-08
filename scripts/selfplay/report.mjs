const collapsedText = /passed out|knocked out|rescue(?:d)? (?:from|in) the mines/i;
const jobPattern = /^(\d+:\d+(?:am|pm)(?: \(after midnight\))?) (.+?): (done|failed|partial)\b(.*)$/;

export function dayNumber(date) {
  const match = /^Y(\d+)-(spring|summer|fall|winter)-(\d{2})$/.exec(date);
  if (!match || Number(match[3]) < 1 || Number(match[3]) > 28) throw new Error(`Invalid game date: ${date}`);
  return (Number(match[1]) - 1) * 112 + ["spring", "summer", "fall", "winter"].indexOf(match[2]) * 28 + Number(match[3]) - 1;
}

export function dateKey({ year, season, day }) {
  return `Y${year}-${season}-${String(day).padStart(2, "0")}`;
}

function gameTime(value) {
  if (typeof value === "number") return value > 0 ? value : null;
  const match = /^(\d+):(\d+)(am|pm)/i.exec(value ?? "");
  if (!match) return null;
  let hour = Number(match[1]) % 12 + (match[3].toLowerCase() === "pm" ? 12 : 0);
  if (hour < 6) hour += 24;
  return hour * 100 + Number(match[2]);
}

export function watcherDays(logs) {
  const days = new Map();
  for (const text of logs) {
    for (const match of text.matchAll(/Watcher: day (Y\d+-\w+-\d+) ended\. Bed (\d+) \(by hand (?:True|False), passed out (True|False)\)/gi)) {
      days.set(match[1], { bedTime: Number(match[2]), collapsed: match[3].toLowerCase() === "true" });
    }
  }
  return days;
}

export function environmentWarnings(logs) {
  return [
    [/OpenAL device could not be initialized/i, "OpenAL could not initialize an audio device."],
    [/Steam achievements won't work because Steam isn't loaded/i, "Steam achievements are unavailable because Steam is not loaded."],
  ].filter(([pattern]) => logs.some(log => pattern.test(log))).map(([, warning]) => warning);
}

function dayMetrics(day, record, facts, watcher, earliestBedTime) {
  const deaths = facts?.deaths ?? record?.deaths ?? null;
  if (!record) return { ...day, recorded: false, deaths, collapsed: facts?.passedOut ?? watcher?.collapsed ?? null };
  const events = record.events ?? {};
  const lines = (record.jobs ?? []).map(line => jobPattern.exec(line)).filter(Boolean);
  const bedTime = gameTime(record.bedTime ?? record.bedtime ?? watcher?.bedTime ??
    lines.findLast(line => line[2].startsWith("go_to_bed") && line[3] === "done")?.[1]);
  const mentionedCollapse = [...(record.actedForPlayer ?? []), ...lines.map(line => line[0])]
    .some(line => !line.startsWith("last night:") && collapsedText.test(line));
  const collapsed = facts?.passedOut ?? record.collapsed ?? (mentionedCollapse ? true : watcher?.collapsed ?? null);
  const earlyBeds = record.earlyBeds ?? events["early-bed"] ??
    (typeof record.earlyBed === "boolean" ? Number(record.earlyBed) : null) ??
    (bedTime !== null ? Number(collapsed !== true && bedTime < earliestBedTime) : null);
  return {
    ...day, recorded: true, weather: day.weather ?? record.weather ?? null, luck: day.luck ?? record.dailyLuck ?? null,
    jobs: Object.fromEntries(["done", "failed", "partial"].map(outcome =>
      [outcome, events[`job-${outcome}`] ?? lines.filter(line => line[3] === outcome).length])),
    gatheringJobs: record.gatheringJobs ?? null,
    backpackStops: record.fullBackpackStops ?? null,
    collapsed, deaths, bedTime, earlyBeds,
    halts: record.halts ?? events.halt ?? Number(record.selfPlayAtEnd === false || Boolean(record.stopReason)),
    stopReason: record.stopReason ?? null,
    requests: record.requests ?? null,
    tokens: record.tokens ?? null,
    realMinutes: record.realMinutes ?? null,
  };
}

function farmPurchases(start, end, records) {
  const purchases = [];
  const unpriced = [];
  if (!start || !end) return { purchases, unpriced, gold: null };
  if (start.backpackSlots < end.backpackSlots) {
    for (const [slots, cost] of [[24, 2000], [36, 10000]]) {
      if (start.backpackSlots < slots && slots <= end.backpackSlots) purchases.push({ item: `${slots}-slot backpack`, gold: cost });
    }
  }
  const capital = new Set(["building", "tool", "tool-upgrade"]);
  for (const record of records.values()) {
    for (const item of record.choices ?? []) {
      const cost = item.gold ?? item.price ?? item.cost;
      const label = item.item ?? item.name ?? item.category;
      if (item.kind === "purchase" && capital.has(item.category) && label && Number.isFinite(cost)) {
        purchases.push({ item: label, gold: cost, date: record.date, category: item.category });
      }
    }
  }
  if (JSON.stringify(start.buildings) !== JSON.stringify(end.buildings) &&
    !purchases.some(item => item.category === "building")) unpriced.push("building changes");
  if (Object.entries(end.tools).some(([kind, tier]) => tier > (start.tools[kind] ?? 0)) &&
    !purchases.some(item => item.category === "tool" || item.category === "tool-upgrade")) unpriced.push("tool changes");
  return { purchases, unpriced, gold: purchases.reduce((total, item) => total + item.gold, 0) };
}

function campaignProgress(days, facts) {
  const progress = new Map();
  for (const { date } of days) {
    for (const campaign of facts.get(date)?.campaigns ?? []) {
      const key = JSON.stringify([campaign.kind, campaign.subject, campaign.amount, campaign.deadline]);
      if (progress.get(key)?.finishedOn) continue;
      progress.set(key, { ...campaign, finishedOn: campaign.completed ? date : null, observedOn: date });
    }
  }
  return [...progress.values()];
}

export function resultFor({ meta, mornings, records, facts = new Map(), watchers = new Map(), usage = {}, ended }) {
  const start = mornings[0];
  const last = mornings.at(-1);
  const completed = start && last ? dayNumber(last.date) - dayNumber(start.date) : 0;
  const days = mornings.slice(0, -1).map(day => dayMetrics(day, records.get(day.date), facts.get(day.date), watchers.get(day.date), meta.earliestBedTime));
  if (meta.player !== "pi") {
    for (const day of days) {
      day.requests = usage.byDay?.[day.date] ?? null;
      day.tokens = null;
    }
  }
  const played = days.filter(day => day.recorded);
  const sum = get => played.reduce((total, day) => total + (get(day) ?? 0), 0);
  const gatheringJobs = played.some(day => day.gatheringJobs != null) ? sum(day => day.gatheringJobs) : null;
  const fullBackpackStops = played.some(day => day.backpackStops != null) ? sum(day => day.backpackStops) : null;
  const backpackRateUnknownDays = completed - played.filter(day => day.gatheringJobs != null && day.backpackStops != null).length;
  const farm = completed > 0 && days.length === completed && days.every(day => Number.isFinite(facts.get(day.date)?.farmPurchases))
    ? {
      purchases: days.filter(day => facts.get(day.date).farmPurchases > 0)
        .map(day => ({ date: day.date, item: "Farm upgrades", gold: facts.get(day.date).farmPurchases })),
      unpriced: [],
      gold: days.reduce((sum, day) => sum + facts.get(day.date).farmPurchases, 0),
    }
    : farmPurchases(start, last, records);
  const moneyEnd = ended.money ?? last?.money ?? null;
  const requests = meta.player === "pi" ? Math.max(sum(day => day.requests), usage.requests ?? 0) : usage.requests ?? null;
  return {
    ...meta, stopReason: ended.reason, error: ended.error ?? null,
    daysCompleted: completed, recordsCollected: played.length,
    moneyStart: start?.money ?? null, moneyEnd, moneyLastSave: last?.money ?? null,
    farmPurchases: farm.purchases, farmPurchaseGold: farm.gold, unpricedFarmChanges: farm.unpriced,
    moneyPlusFarmPurchases: moneyEnd === null || farm.gold === null || farm.unpriced.length ? null : moneyEnd + farm.gold,
    jobs: Object.fromEntries(["done", "failed", "partial"].map(outcome => [outcome, sum(day => day.jobs[outcome])])),
    gatheringJobs, fullBackpackStops, backpackRateUnknownDays,
    fullBackpackStopsPer100GatheringJobs: !backpackRateUnknownDays && gatheringJobs ? 100 * fullBackpackStops / gatheringJobs : null,
    collapses: days.filter(day => day.collapsed === true).length, collapseUnknownDays: completed - days.filter(day => day.collapsed !== null).length,
    deaths: days.reduce((total, day) => total + (day.deaths ?? 0), 0),
    deathUnknownDays: completed - days.filter(day => day.deaths !== null).length,
    earlyBeds: sum(day => day.earlyBeds), earlyBedUnknownDays: completed - played.filter(day => day.earlyBeds !== null).length,
    halts: sum(day => day.halts), requests, requestUnit: meta.player === "pi" ? "model" : "bridge",
    tokens: meta.player === "pi" ? Math.max(sum(day => day.tokens), usage.tokens ?? 0) : usage.tokens ?? null,
    realMinutes: ended.realMinutes, recordedRealMinutes: sum(day => day.realMinutes),
    campaignProgress: campaignProgress(days, facts), days,
  };
}

const cell = value => value == null ? "—" : String(value).replaceAll("|", "\\|").replace(/[\r\n]+/g, " ");
const rate = (count, days) => count == null || !days ? "—" : (count / days).toFixed(2);
const observed = (count, unknown) => unknown ? `${count} (+ ${unknown} unknown)` : count;

export function repeatVerdict(left, right, repeats, compare = (a, b) => a - b) {
  if (left.length < repeats || right.length < repeats) return "no difference shown";
  if (left.every(a => right.every(b => compare(a, b) > 0))) return "left";
  if (right.every(b => left.every(a => compare(b, a) > 0))) return "right";
  return "no difference shown";
}

const range = values => values.length ? `${Math.min(...values)}–${Math.max(...values)}` : null;
const campaignKey = target => JSON.stringify([target.kind, target.subject, target.amount, target.deadline]);

function campaignLabel(campaign) {
  return campaign.finishedOn ? `${campaign.title} finished ${campaign.finishedOn}`
    : `${campaign.title} ${campaign.current}/${campaign.required} on ${campaign.observedOn}`;
}

export function leagueTable(entries, repeats = 3) {
  const rows = [
    "# Self-play league", "",
    "Rates use recorded days where required. Luck and weather are in play order.", "",
    "| Entry | Repeat | Days | Campaign progress | End gold | Farm purchases (g) | End gold + purchases | Failed/day | Partial/day | Backpack stops / 100 gathering jobs | Collapses | Deaths | Early beds | Requests/day | Tokens/day | Real minutes/day | Weather / luck |",
    "| --- | --- | ---: | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |",
  ];
  const completed = entries.filter(entry => entry.result?.daysRequested > 0 &&
    entry.result.daysCompleted === entry.result.daysRequested);
  const grouped = new Map();
  for (const entry of entries) if (!grouped.has(entry.index)) grouped.set(entry.index, { label: entry.label, results: [] });
  for (const { index, label, run, path, result: r } of completed) {
    grouped.get(index).results.push(r);
    const split = r?.days ?? [];
    const requests = split.reduce((total, day) => total + (day.requests ?? 0), 0);
    const tokens = r?.requestUnit === "model" ? split.reduce((total, day) => total + (day.tokens ?? 0), 0) : r?.tokens;
    const columns = [
      label, `[${run}](${path})`, r.daysCompleted, (r.campaignProgress ?? []).map(campaignLabel).join("<br>") || null,
      r.moneyEnd, r.unpricedFarmChanges?.length ? `${r.farmPurchaseGold} (partial)` : r.farmPurchaseGold,
      r.moneyPlusFarmPurchases, rate(r.jobs?.failed, r.recordsCollected), rate(r.jobs?.partial, r.recordsCollected),
      r.backpackRateUnknownDays ? "incomplete" : r.fullBackpackStopsPer100GatheringJobs?.toFixed(2),
      observed(r.collapses, r.collapseUnknownDays), observed(r.deaths, r.deathUnknownDays), observed(r.earlyBeds, r.earlyBedUnknownDays),
      `${rate(requests, r.requestUnit === "bridge" ? r.daysCompleted : r.recordsCollected)} (${r.requestUnit})`,
      rate(tokens, r.requestUnit === "bridge" ? r.daysCompleted : r.recordsCollected),
      rate(r.realMinutes, r.daysCompleted),
      split.map(day => `${day.date}: ${day.weather ?? "—"} / ${day.luck ?? "—"}`).join("<br>"),
    ];
    rows.push(`| ${columns.map(cell).join(" | ")} |`);
  }
  const groups = [...grouped.values()];
  rows.push("", "## Repeat ranges", "",
    "| Entry | Completed repeats | End gold + purchases | Campaign range |",
    "| --- | ---: | ---: | --- |");
  const gold = entry => entry.results.map(result => result.moneyPlusFarmPurchases).filter(Number.isFinite);
  const campaigns = entry => {
    const targets = new Map();
    for (const result of entry.results) for (const campaign of result.campaignProgress ?? []) {
      const key = campaignKey(campaign);
      if (!targets.has(key)) targets.set(key, []);
      targets.get(key).push(campaign);
    }
    return targets;
  };
  for (const group of groups) {
    const progress = [...campaigns(group).values()].map(results => {
      const dates = results.map(value => value.finishedOn).filter(Boolean).sort((a, b) => dayNumber(a) - dayNumber(b));
      const finished = dates.length ? `, finished ${dates[0]}${dates[0] !== dates.at(-1) ? `–${dates.at(-1)}` : ""}` : "";
      return `${results[0].title} ${range(results.map(value => value.current))} of ${results[0].required}${finished} (${dates.length}/${results.length} finished)`;
    });
    rows.push(`| ${[group.label, `${group.results.length}/${repeats}`, range(gold(group)), progress.join("<br>") || null].map(cell).join(" | ")} |`);
  }
  if (repeats < 3) return rows.join("\n") + "\n";
  rows.push("", "## Pairwise verdicts", "",
    "A winner's worst repeat must beat the other entry's best repeat. Each entry needs every repeat.", "",
    "| Entries | Metric | Verdict |", "| --- | --- | --- |");
  for (const [index, left] of groups.entries()) {
    for (const right of groups.slice(index + 1)) {
      const pair = `${left.label} vs. ${right.label}`;
      const row = (metric, verdict) => `| ${[pair, metric, verdict === "left" ? left.label : verdict === "right" ? right.label : verdict].map(cell).join(" | ")} |`;
      rows.push(row("End gold + purchases", repeatVerdict(gold(left), gold(right), repeats)));
      const leftCampaigns = campaigns(left);
      const rightCampaigns = campaigns(right);
      for (const [key, history] of leftCampaigns) {
        const other = rightCampaigns.get(key);
        if (!other) continue;
        const compare = (a, b) => a.finishedOn && b.finishedOn ? dayNumber(b.finishedOn) - dayNumber(a.finishedOn)
          : a.finishedOn ? 1 : b.finishedOn ? -1 : a.current - b.current;
        rows.push(row(history[0].title, repeatVerdict(history, other, repeats, compare)));
      }
    }
  }
  return rows.join("\n") + "\n";
}
