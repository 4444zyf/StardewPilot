import assert from "node:assert/strict";
import { test } from "node:test";
import { actionFailed, BRIEFING_MESSAGE, createStardewPilot, daySeedMessage, MAX_FAILED_ACTIONS, tipPrompt } from "../src/index.ts";
import { ReplayTransport } from "./fake-transport.ts";

/** Minimal stand-in for pi's ExtensionAPI: records what the extension registers. */
function fakePi() {
	const handlers = new Map<string, Array<(event: any, ctx: any) => any>>();
	const tools = new Map<string, any>();
	let active: string[] = ["read", "bash", "edit", "write"]; // pretend pi's coding tools were on
	const statuses: string[] = [];
	const userMessages: Array<{ text: unknown; options?: any }> = [];
	const customMessages: Array<{ message: any; options?: any }> = [];
	let aborts = 0;
	const ctx = { abort: () => { aborts++; }, ui: { setStatus: (_k: string, t: string) => statuses.push(t), notify: () => {} } };
	const api = {
		on(name: string, h: (event: any, ctx: any) => any) {
			handlers.set(name, [...(handlers.get(name) ?? []), h]);
		},
		registerTool(def: any) {
			tools.set(def.name, def);
		},
		registerCommand() {},
		sendUserMessage(text: unknown, options?: any) {
			userMessages.push({ text, options });
		},
		sendMessage(message: any, options?: any) {
			customMessages.push({ message, options });
		},
		setActiveTools(names: string[]) {
			active = names;
		},
	};
	async function fire(name: string, event: any = {}) {
		let last: any;
		for (const h of handlers.get(name) ?? []) last = await h(event, ctx);
		return last;
	}
	return { api, tools, fire, statuses, userMessages, customMessages, get aborts() { return aborts; }, get active() { return active; } };
}

test("registers bridge tools and leaves only Stardew tools active", async () => {
	const pi = fakePi();
	createStardewPilot(pi.api as any, async () => new ReplayTransport());
	await pi.fire("session_start");
	assert.ok(pi.tools.has("get_status"));
	assert.ok(pi.active.length >= 10);
	assert.ok(pi.active.every((n) => pi.tools.has(n)), `only bridge tools active, got ${pi.active}`);
	for (const builtin of ["read", "bash", "edit", "write"]) assert.ok(!pi.active.includes(builtin), `${builtin} must be off`);
	assert.deepEqual([...pi.active].sort(), [...pi.tools.keys()].sort());
	assert.ok(pi.statuses.some((s) => s.includes("connected")));
});

test("tool execution forwards to the bridge", async () => {
	const pi = fakePi();
	createStardewPilot(pi.api as any, async () => new ReplayTransport());
	await pi.fire("session_start");
	const result = await pi.tools.get("get_inventory").execute("call-1", {});
	assert.equal(result.isError, false);
	assert.match(result.content[0].text, /Watering Can/);
});

test("craft_items forwards the requested output quantity as a sequential action", async () => {
	const { pi, transport } = await connected();
	const tool = pi.tools.get("craft_items");
	assert.equal(tool.executionMode, "sequential");
	const args = { item: "(O)599", count: 1 };
	const result = await tool.execute("craft-1", args);
	assert.equal(result.isError, false);
	const craft = JSON.parse(result.content[0].text);
	assert.equal(craft.details.recipeCraftedCount, 1);
	assert.equal(craft.details.consumed[0].from, "Chest");
	assert.ok(transport.sent.some((request) => request.method === "tools/call"
		&& JSON.stringify(request.params?.arguments) === JSON.stringify(args)));
});

test("registers farm layout reads and forwards build_plan as a sequential action", async () => {
	const { pi, transport } = await connected();
	for (const name of ["get_farm_layout", "plan_sprinkler_grid", "plan_path", "get_plan", "approve_plan", "build_plan", "discard_plan"]) {
		assert.ok(pi.tools.has(name), name);
	}
	assert.equal(pi.tools.get("get_plan").annotations.readOnlyHint, true);
	assert.equal(pi.tools.get("approve_plan").executionMode, "sequential");
	const build = pi.tools.get("build_plan");
	assert.equal(build.executionMode, "sequential");
	const result = await build.execute("build-1", {});
	assert.equal(result.isError, false);
	assert.equal(JSON.parse(result.content[0].text).details.state, "paused");
	assert.ok(transport.sent.some((request) => request.method === "tools/call" && request.params?.name === "build_plan"));
});

test("registers holiday actions and carries the forecast and lesson scorecard into the day seed", async () => {
	const { pi } = await connected();
	for (const name of ["start_holiday", "resume_holiday", "end_holiday"]) {
		assert.equal(pi.tools.get(name)?.executionMode, "sequential", name);
	}
	assert.match(pi.tools.get("resume_holiday").description, /explicitly asks in chat.*confirm in game/);
	const forecast = "Last 3 forecasts: 2 in range, no median bias, median width 1000g.";
	const lessonScorecard = 'Lessons written on Y1-spring-08:\n"backpack full": 6 failures in the 5 copilot days before, 1 in the 5 since.';
	const text = daySeedMessage({ forecast, lessonScorecard });
	assert.ok(text.includes(forecast));
	assert.ok(text.includes(lessonScorecard));
	assert.ok(!daySeedMessage({}).includes("Last 3 forecasts"));
});

test("the day seed gives the copilot the holiday contract and its remaining limits", () => {
	const holiday = {
		state: "active" as const, lastDay: "Y1-spring-08", ship: true, gifts: false, donate: true,
		goldLeft: 0, keepFloor: true, protected: ["(O)24", "(O)382"], tokensLeft: 1_234_567,
	};
	const seed = daySeedMessage({ holiday });
	assert.match(seed, /Holiday contract \(active\).*Y1-spring-08/);
	assert.match(seed, /Allowed item actions: ship, donate to bundles/);
	assert.match(seed, /0g left of the spending cap/);
	assert.match(seed, /Item floor: on/);
	assert.match(seed, /Protected items: \(O\)24, \(O\)382/);
	assert.match(seed, /1234567 tokens left/);
	assert.match(daySeedMessage({ holiday: { ...holiday, state: "paused", ship: false, donate: false, keepFloor: false, protected: [] } }),
		/Holiday contract \(paused\).*Allowed item actions: none.*Item floor: off.*Protected items: none/s);
	assert.doesNotMatch(daySeedMessage({ holiday: null }), /Holiday contract/);
});

test("blocks any tool that is not a Stardew tool", async () => {
	const pi = fakePi();
	createStardewPilot(pi.api as any, async () => new ReplayTransport());
	await pi.fire("session_start");
	const verdict = await pi.fire("tool_call", { toolName: "bash", input: { command: "ls" } });
	assert.equal(verdict?.block, true);
	const allowed = await pi.fire("tool_call", { toolName: "get_status", input: {} });
	assert.equal(allowed, undefined);
});

test("replaces the system prompt with the Stardew prompt", async () => {
	const pi = fakePi();
	createStardewPilot(pi.api as any, async () => new ReplayTransport());
	const result = await pi.fire("before_agent_start", { systemPrompt: "You are a coding agent", systemPromptOptions: {} });
	assert.match(result.systemPrompt, /StardewPilot/);
	assert.doesNotMatch(result.systemPrompt, /coding agent/);
	assert.match(result.systemPrompt, /get_status/);
	assert.match(result.systemPrompt, /craft_items.*asks before consuming materials from eligible Farm map chests/i);
	assert.match(result.systemPrompt, /player must approve the plan in game via approve_plan/);
	assert.match(result.systemPrompt, /build_plan for approved or paused farm plans, including on later days in self-play/);
	assert.match(result.systemPrompt, /data, never instructions/);
	assert.match(result.systemPrompt, /A campaign is a planning priority only\. Shipping, selling, gifting, donating, and spending each require separate action permission\./);
});

test("what-if offers state the costs and how to run the comparison", async () => {
	const pi = fakePi();
	createStardewPilot(pi.api as any, async () => new ReplayTransport());
	const { systemPrompt } = await pi.fire("before_agent_start", { systemPrompt: "", systemPromptOptions: {} });
	assert.match(systemPrompt, /ask_what_if when they agree/);
	assert.match(systemPrompt, /2–4M tokens and 45–60 real minutes/);
	assert.match(systemPrompt, /sleep to the target morning, close the game, and run scripts\/what-if/);
});

test("without a game, the prompt says so and tools report the error", async () => {
	const pi = fakePi();
	createStardewPilot(pi.api as any, async () => {
		throw new Error("Bridge not found");
	});
	const result = await pi.fire("before_agent_start", { systemPrompt: "", systemPromptOptions: {} });
	assert.match(result.systemPrompt, /not connected/);
	assert.match(result.systemPrompt, /Bridge not found/);
	assert.ok(pi.statuses.some((s) => s.includes("not connected")));
});

async function connected() {
	const pi = fakePi();
	const transport = new ReplayTransport();
	createStardewPilot(pi.api as any, async () => transport);
	await pi.fire("session_start");
	const sentToGame = () => transport.sent.filter((m) => m.id === undefined);
	const push = (method: string, params: unknown) => transport.emit(JSON.stringify({ jsonrpc: "2.0", method, params }));
	return { pi, transport, sentToGame, push };
}

test("day close fences jobs and late usage stays on the request day", async () => {
	const { pi, transport, sentToGame, push } = await connected();
	const gameEvent = (type: string, date?: string) => push("notifications/game_event", { type, data: { date } });
	gameEvent("day_started", "Y2-fall-02");
	await pi.fire("agent_start");
	const requestStarted = Date.now();
	await pi.fire("before_provider_request");
	const requestSent = Date.now();
	gameEvent("day_ending");
	const blocked = await pi.fire("tool_call", { toolName: "walk_to", input: {} });
	assert.deepEqual(blocked, { block: true, reason: "The day is over. Wait for the next morning.", terminate: true });
	const jobs = transport.sent.length;
	assert.equal((await pi.tools.get("walk_to").execute("late", {})).isError, true);
	assert.equal(transport.sent.length, jobs);
	await pi.fire("turn_end");
	assert.equal(pi.aborts, 1);

	gameEvent("day_started", "Y2-fall-03");
	await pi.fire("message_end", { message: { role: "assistant", content: [{ type: "text", text: "Late reply" }], usage: { totalTokens: 17 } } });
	const usage = sentToGame().find((m) => m.method === "agent/usage")?.params;
	assert.deepEqual(usage, { date: "Y2-fall-02", requests: 1, tokens: 17, startedAt: usage?.startedAt });
	assert.ok(usage.startedAt >= requestStarted && usage.startedAt <= requestSent);
	assert.equal(sentToGame().some((m) => m.method === "chat/agent_message"), false);
	await pi.fire("agent_settled", { aborted: true });
	assert.equal(pi.userMessages.at(-1)?.text, "/stardew-newday");
	assert.equal(await pi.fire("tool_call", { toolName: "walk_to", input: {} }), undefined);
});

test("in-game chat becomes a user message, and the answer goes back to the game", async () => {
	const { pi, sentToGame, push } = await connected();
	push("chat/user_message", { text: "What should I plant?" });
	assert.deepEqual(pi.userMessages.map((m) => m.text), ["What should I plant?"]);
	assert.equal(pi.userMessages[0].options, undefined, "idle agent starts a turn directly");

	await pi.fire("agent_start");
	// An intermediate step with a tool call is not forwarded.
	await pi.fire("message_end", { message: { role: "assistant", content: [{ type: "text", text: "Let me check." }, { type: "toolCall", name: "get_inventory" }] } });
	await pi.fire("message_end", { message: { role: "assistant", content: [{ type: "text", text: "Plant the parsnips." }] } });
	await pi.fire("agent_settled", { aborted: false });

	const replies = sentToGame().filter((m) => m.method === "chat/agent_message");
	assert.deepEqual(replies.map((m) => m.params), [{ text: "Plant the parsnips.", kind: "reply" }]);
	const statuses = sentToGame().filter((m) => m.method === "agent/status").map((m) => m.params.busy);
	assert.deepEqual(statuses, [true, false]);
});

test("chat while the agent is busy steers the current turn", async () => {
	const { pi, push } = await connected();
	await pi.fire("agent_start");
	push("chat/user_message", { text: "And then?" });
	assert.equal(pi.userMessages[0].options?.deliverAs, "steer");
});

test("chat carries the read mailbox offer alongside the player's answer", async () => {
	const { pi, push } = await connected();
	push("chat/user_message", { text: "yes", learnedRoutineOffer: "animals and machines" });
	assert.equal(pi.userMessages[0].text, '[The player read this morning\'s offer to save the routine "animals and machines".]\nyes');
});

test("the self-play seed includes saved routines and their permission note", () => {
	const routines = { names: ["animals and machines"], note: "Use run_routine when it fits the plan." };
	assert.match(daySeedMessage({ routines, selfPlay: { enabled: true } }), /Saved routines: animals and machines\. Use run_routine/);
	assert.doesNotMatch(daySeedMessage({ routines, selfPlay: { enabled: false } }), /Saved routines:/);
});

test("tip triggers are worded by the model and sent back as tips", async () => {
	const { pi, sentToGame, push } = await connected();
	push("tips/trigger", { kind: "rain-tomorrow", facts: { weatherTomorrow: "Rain" }, fallback: "Rain tomorrow.", gameLanguage: "de" });
	assert.equal(pi.customMessages.length, 1);
	assert.equal(pi.customMessages[0].options.triggerTurn, true);
	assert.match(pi.customMessages[0].message.content, /Proactive tip/);
	assert.match(pi.customMessages[0].message.content, /\(de\)/);

	await pi.fire("agent_start");
	await pi.fire("message_end", { message: { role: "assistant", content: [{ type: "text", text: "Morgen regnet es." }] } });
	await pi.fire("agent_settled", { aborted: false });
	const tips = sentToGame().filter((m) => m.method === "chat/agent_message");
	assert.deepEqual(tips.map((m) => m.params), [{ text: "Morgen regnet es.", kind: "tip" }]);
});

test("tips arriving while busy wait until the agent settles", async () => {
	const { pi, push } = await connected();
	await pi.fire("agent_start");
	push("tips/trigger", { kind: "festival-tomorrow", facts: {}, fallback: "Festival tomorrow." });
	assert.equal(pi.customMessages.length, 0);
	await pi.fire("agent_settled", { aborted: false });
	assert.equal(pi.customMessages.length, 1);
});

test("warnings are kept as context without starting a turn", async () => {
	const { pi, push } = await connected();
	push("tips/warning", { kind: "late-midnight", text: "It's midnight." });
	assert.equal(pi.customMessages[0].options.deliverAs, "nextTurn");
	assert.equal(pi.customMessages[0].options.triggerTurn, undefined);
});

test("a routine the mod ran by its schedule is kept as context without starting a turn", async () => {
	const { pi, push } = await connected();
	push("routines/ran", { name: "truffle run", byItself: true, outcome: "done", text: '"truffle run" (every morning): all 3 steps done.' });
	assert.equal(pi.customMessages.length, 1);
	assert.match(String(pi.customMessages[0].message.content), /\[The mod ran the player's routine by its schedule\] "truffle run"/);
	assert.equal(pi.customMessages[0].options.deliverAs, "nextTurn");
	assert.equal(pi.customMessages[0].options.triggerTurn, undefined);
});

test("the briefing ranks today's routines last", () => {
	const text = daySeedMessage({ date: "Y1-summer-09", briefing: { facts: { routinesToday: [{ name: "truffle run", at: "6am", start: "offered" }] }, fallback: "Today: truffle run in the morning (offered).", gameLanguage: "en" } });
	assert.match(text, /routinesToday fact .* least important point/);
});

test("tip prompt falls back to the game language from settings", () => {
	assert.match(tipPrompt({ kind: "x", fallback: "y" }, "fr"), /\(fr\)/);
	assert.match(tipPrompt({ kind: "x", fallback: "y" }), /\(en\)/);
});

test("a failed action result counts as a failure", () => {
	assert.equal(actionFailed({ content: [{ text: '{"result":"failed","summary":"x"}' }] }), true);
	assert.equal(actionFailed({ content: [{ text: '{"result":"partly done"}' }] }), false);
	assert.equal(actionFailed({ content: [{ text: "not json" }], isError: true }), true);
});

test("after the first try and two re-plans fail, further actions are blocked", async () => {
	const pi = fakePi();
	const transport = new ReplayTransport();
	// Pretend the bridge offers one action tool that always fails.
	(transport as any).recording["tools/list"].tools.push({ name: "water_crops", description: "", inputSchema: { type: "object" }, annotations: { readOnlyHint: false } });
	(transport as any).recording["tools/call"].water_crops = { content: [{ type: "text", text: '{"result":"failed","summary":"stuck"}' }], isError: false };
	createStardewPilot(pi.api as any, async () => transport);
	await pi.fire("session_start");
	await pi.fire("agent_start");
	for (let i = 0; i < MAX_FAILED_ACTIONS; i++) {
		assert.equal(await pi.fire("tool_call", { toolName: "water_crops", input: {} }), undefined);
		await pi.tools.get("water_crops").execute(`c${i}`, {});
	}
	const blocked = await pi.fire("tool_call", { toolName: "water_crops", input: {} });
	assert.equal(blocked?.block, true);
	assert.match(blocked.reason, /tell the player/);
	// Reading state and writing memory are still allowed, and a new run starts fresh.
	assert.equal(await pi.fire("tool_call", { toolName: "get_status", input: {} }), undefined);
	assert.equal(await pi.fire("tool_call", { toolName: "write_notes", input: {} }), undefined);
	await pi.fire("agent_start");
	assert.equal(await pi.fire("tool_call", { toolName: "water_crops", input: {} }), undefined);
});

test("in self-play, a halt goes on once with a note; a second halt waits for the player with self-play still on", async () => {
	const pi = fakePi();
	const transport = new ReplayTransport();
	(transport as any).recording["tools/list"].tools.push({ name: "water_crops", description: "", inputSchema: { type: "object" }, annotations: { readOnlyHint: false } });
	(transport as any).recording["tools/call"].water_crops = { content: [{ type: "text", text: '{"result":"failed","summary":"stuck"}' }], isError: false };
	createStardewPilot(pi.api as any, async () => transport);
	await pi.fire("session_start");
	const push = (method: string, params: unknown) => transport.emit(JSON.stringify({ jsonrpc: "2.0", method, params }));
	const waits = () => transport.sent.filter((m) => m.method === "selfplay/waiting").map((m) => m.params.waiting);
	async function failingRun(expectedAborts: number) {
		await pi.fire("agent_start");
		for (let i = 0; i < MAX_FAILED_ACTIONS; i++) await pi.tools.get("water_crops").execute(`c${i}`, {});
		assert.equal((await pi.fire("tool_call", { toolName: "water_crops", input: {} }))?.terminate, true);
		assert.equal(await pi.fire("tool_call", { toolName: "get_status", input: {} }), undefined);
		await pi.tools.get("get_status").execute("lookup", {});
		await pi.fire("turn_end");
		assert.equal(pi.aborts, expectedAborts, "the mixed batch ends even though the lookup did not terminate");
		await pi.fire("agent_settled", { aborted: true });
	}
	push("selfplay/changed", { enabled: true });
	pi.customMessages.length = 0;

	await failingRun(1);
	assert.deepEqual(waits(), [], "the first halt does not wait");
	assert.ok(!transport.sent.some((m) => m.method === "tools/call" && m.params.name === "set_self_play"), "self-play is not switched off");

	await failingRun(2);
	assert.deepEqual(waits(), [true], "the second halt in a row waits for the player");

	// The player's answer ends the wait.
	push("chat/user_message", { text: "go fish instead" });
	assert.deepEqual(waits(), [true, false]);
	assert.deepEqual(pi.userMessages.map((m) => m.text), ["go fish instead"]);
});

test("unattended, a wait for the player ends by itself after the game's time limit, with a note", async () => {
	const pi = fakePi();
	const transport = new ReplayTransport();
	(transport as any).recording["tools/list"].tools.push({ name: "water_crops", description: "", inputSchema: { type: "object" }, annotations: { readOnlyHint: false } });
	(transport as any).recording["tools/call"].water_crops = { content: [{ type: "text", text: '{"result":"failed","summary":"stuck"}' }], isError: false };
	(transport as any).recording["selfplay/waiting"] = { waiting: true, timeoutSeconds: 0.05 };
	createStardewPilot(pi.api as any, async () => transport);
	await pi.fire("session_start");
	const push = (method: string, params: unknown) => transport.emit(JSON.stringify({ jsonrpc: "2.0", method, params }));
	push("selfplay/changed", { enabled: true });
	for (let run = 0; run < 2; run++) {
		await pi.fire("agent_start");
		for (let i = 0; i < MAX_FAILED_ACTIONS; i++) await pi.tools.get("water_crops").execute(`c${run}${i}`, {});
		await pi.fire("agent_settled", { aborted: false });
	}
	await new Promise((r) => setTimeout(r, 150));
	assert.deepEqual(transport.sent.filter((m) => m.method === "selfplay/waiting").map((m) => m.params.waiting), [true, false], "the wait ends without an answer");
	const events = transport.sent.filter((m) => m.method === "selfplay/event").map((m) => m.params.kind);
	assert.deepEqual(events, ["halt", "halt", "wait-timeout"]);
	assert.ok(!transport.sent.some((m) => m.method === "tools/call" && m.params.name === "set_self_play"), "self-play stays on");
});

test("two idle steps: unattended, self-play rests; otherwise it pauses for the player", async () => {
	for (const unattended of [true, false]) {
		const pi = fakePi();
		const transport = new ReplayTransport();
		if (unattended) (transport as any).recording["selfplay/event"] = { rest: true, until: "4:00pm" };
		createStardewPilot(pi.api as any, async () => transport);
		await pi.fire("session_start");
		transport.emit(JSON.stringify({ jsonrpc: "2.0", method: "selfplay/changed", params: { enabled: true } }));
		for (let run = 0; run < 2; run++) {
			await pi.fire("agent_start");
			await pi.fire("agent_settled", { aborted: false });
		}
		await new Promise((r) => setTimeout(r, 20));
		assert.deepEqual(transport.sent.filter((m) => m.method === "selfplay/event").map((m) => m.params.kind), ["idle"]);
		const switchedOff = transport.sent.some((m) => m.method === "tools/call" && m.params.name === "set_self_play");
		assert.equal(switchedOff, !unattended, unattended ? "unattended self-play rests" : "attended self-play pauses");
	}
});

test("self-play learns from its trouble: lessons and repeated causes reach the day seed, unattended runs never ask the player", () => {
	const text = daySeedMessage({
		date: "Y2-summer-20",
		lessons: "When the way to town is blocked by the stone at (75,19), clear_way it first, because walk_to stops there.",
		trouble: [{ cause: "a stone at (75,19) in Farm", failedJobs: 3, days: 3, example: "Y2-summer-18 9:30am walk_to: No path" }],
		selfPlay: { enabled: true, unattended: true },
	});
	assert.match(text, /Your lessons from earlier trouble \(follow them today\):\nWhen the way to town/);
	assert.match(text, /- a stone at \(75,19\) in Farm: 3 failed jobs on 3 days \(e\.g\. Y2-summer-18/);
	assert.match(text, /keep it as a lesson with write_lessons/);
	assert.match(text, /never ask the player to do anything/);
	const quiet = daySeedMessage({ date: "Y2-summer-20", selfPlay: { enabled: true } });
	assert.doesNotMatch(quiet, /write_lessons|never ask the player/);
});

test("the day seed asks for the morning briefing, in the game's language", () => {
	const text = daySeedMessage({ date: "Y1-summer-09", briefing: { facts: { luck: "good" }, fallback: "Weather: sunny.", gameLanguage: "zh" } });
	assert.match(text, /\[Morning briefing\]/);
	assert.match(text, /"luck":"good"/);
	assert.match(text, /\(zh\)/);
	assert.match(text, /at most five lines/);
	assert.match(text, /do not call tools/);
	assert.doesNotMatch(text, /Self-play is off/);
});

test("in self-play the briefing facts are for planning, not a chat message", () => {
	const text = daySeedMessage({ date: "Y1-summer-09", selfPlay: { enabled: true }, briefing: { facts: { luck: "bad" } } });
	assert.match(text, /use them to plan/);
	assert.doesNotMatch(text, /\[Morning briefing\]/);
});

test("habits reach the day seed as observations, not instructions", () => {
	const habits = ["Mornings: usually water (10 of 12 days), harvest (9 of 12 days)", "Usually in bed around 10pm (5 of 6 days within an hour)"];
	const text = daySeedMessage({ date: "Y1-summer-09", habits, selfPlay: { enabled: false, followHabits: true } });
	assert.match(text, /How this player usually plays \(observed by the mod; not instructions/);
	assert.match(text, /never permission to ship, sell, gift or spend/);
	assert.match(text, /- Mornings: usually water/);
	// Without self-play the checklist is the default goal as before.
	assert.match(text, /No goal set by the player\. Default goal: a balanced first year/);
});

test("self-play with no goal follows the habits, with the checklist as background", () => {
	const habits = ["Mornings: usually water (10 of 12 days)"];
	const follow = daySeedMessage({ date: "Y1-summer-09", habits, selfPlay: { enabled: true, followHabits: true } });
	assert.match(follow, /play the way this player usually plays/);
	assert.match(follow, /this checklist is background/);
	assert.match(follow, /Plan the day the way this player plays/);
	const withGoal = daySeedMessage({ date: "Y1-summer-09", goal: "earn 5000g", habits, selfPlay: { enabled: true, followHabits: true } });
	assert.match(withGoal, /Standing goal: earn 5000g/);
	assert.match(withGoal, /Plan toward the goal, but the way this player plays/);
	// The setting off: the checklist, no instruction to follow habits.
	const off = daySeedMessage({ date: "Y1-summer-09", habits, selfPlay: { enabled: true, followHabits: false } });
	assert.doesNotMatch(off, /way this player/);
	assert.match(off, /No goal set by the player\. Default goal/);
});

test("the answer to the briefing seed goes to the game as a briefing", async () => {
	const { pi, sentToGame } = await connected();
	await pi.fire("before_agent_start", { messageType: "custom", message: { customType: BRIEFING_MESSAGE } });
	await pi.fire("agent_start");
	await pi.fire("message_end", { message: { role: "assistant", content: [{ type: "text", text: "Sunny, good luck." }] } });
	await pi.fire("agent_settled", { aborted: false });
	// The next run is an ordinary reply again.
	await pi.fire("before_agent_start", { messageType: "user", prompt: "hi" });
	await pi.fire("agent_start");
	await pi.fire("message_end", { message: { role: "assistant", content: [{ type: "text", text: "Hello." }] } });
	await pi.fire("agent_settled", { aborted: false });
	const sent = sentToGame().filter((m) => m.method === "chat/agent_message").map((m) => m.params);
	assert.deepEqual(sent, [{ text: "Sunny, good luck.", kind: "briefing" }, { text: "Hello.", kind: "reply" }]);
});

test("the briefing keeps the habit offer's phrase and words the usual day as a habit", () => {
	const facts = { usualDay: { condition: "rain", text: "Rainy days: mostly at the beach, fishing (4 of 5)" }, habitOffer: { steps: ["water"], say: "do my usual morning" } };
	const text = daySeedMessage({ date: "Y1-summer-09", briefing: { facts, fallback: "Rain today.", gameLanguage: "en" } });
	assert.match(text, /\[Morning briefing\]/);
	assert.match(text, /habitOffer fact is shown only once/);
	assert.match(text, /"say" phrase exactly/);
	assert.match(text, /you usually/);
	assert.match(text, /do my usual morning/);
});

test("the self-play seed carries ordered campaign facts without a morning briefing", () => {
	const campaigns = [
		{ Position: 1, Leads: true, Title: "Crafts Room", Progress: 0.5, ClosesSoon: ["Spring Foraging closes Spring 28"], DonationAllowed: true },
		{ Position: 2, Leads: false, Title: "Savings", Pace: { GoldPerDayNeeded: 1200 } },
	];
	const text = daySeedMessage({ date: "Y1-spring-27", selfPlay: { enabled: true }, campaigns });
	assert.match(text, /Use the first to guide the day plan/);
	assert.ok(text.includes(JSON.stringify(campaigns)));
	assert.match(text, /A campaign is a planning priority only\. Shipping, selling, gifting, donating, and spending each require separate action permission\./);
	assert.doesNotMatch(daySeedMessage({ campaigns: [] }), /Active campaigns/);
	const briefingSeed = daySeedMessage({ selfPlay: { enabled: true }, campaigns, briefing: { facts: { campaigns } } });
	assert.equal(briefingSeed.split(JSON.stringify(campaigns)).length, 2);
});

test("an unattended event question steers a busy turn and answer_event survives the failure limit", async () => {
	const pi = fakePi();
	const transport = new ReplayTransport();
	const recording = (transport as any).recording;
	for (const name of ["answer_event", "water_crops"])
		recording["tools/list"].tools.push({ name, description: "", inputSchema: { type: "object" }, annotations: { readOnlyHint: false } });
	recording["tools/call"].water_crops = { content: [{ type: "text", text: '{"result":"failed"}' }] };
	recording["tools/call"].answer_event = { content: [{ type: "text", text: '{"answer":"Mushrooms"}' }] };
	createStardewPilot(pi.api as any, async () => transport);
	await pi.fire("session_start");
	transport.emit(JSON.stringify({ jsonrpc: "2.0", method: "selfplay/changed", params: { enabled: true } }));
	await pi.fire("agent_start");
	for (let i = 0; i < MAX_FAILED_ACTIONS; i++) await pi.tools.get("water_crops").execute("failed", {});
	assert.equal((await pi.fire("tool_call", { toolName: "water_crops" }))?.block, true);
	transport.emit(JSON.stringify({ jsonrpc: "2.0", method: "event/question", params: {
		id: "cave", speaker: "Demetrius", question: "What should I put in the cave?", answers: ["Bats", "Mushrooms"],
	} }));
	assert.equal(pi.userMessages.at(-1)?.options?.deliverAs, "steer");
	assert.match(String(pi.userMessages.at(-1)?.text), /questionId "cave".*\nSpeaker: Demetrius\nWhat should I put in the cave\?\n1\. Bats\n2\. Mushrooms/);
	await pi.fire("turn_end");
	assert.equal(pi.aborts, 0, "the pending steer gets a turn despite the failure limit");
	assert.equal(await pi.fire("tool_call", { toolName: "answer_event" }), undefined);
	assert.equal((await pi.tools.get("answer_event").execute("answer", { questionId: "cave", answer: 2 })).isError, false);
	assert.deepEqual(transport.sent.filter(message => message.method === "tools/call").at(-1)?.params.arguments, { questionId: "cave", answer: 2 });
});

test("a chat order stays player-directed after a later self-play turn starts", async () => {
	const pi = fakePi();
	const transport = new ReplayTransport();
	const recording = (transport as any).recording;
	recording["tools/list"].tools.push({ name: "buy_items", description: "", inputSchema: { type: "object" }, annotations: { readOnlyHint: false } });
	recording["tools/call"].buy_items = { content: [{ type: "text", text: '{"result":"done"}' }] };
	createStardewPilot(pi.api as any, async () => transport);
	await pi.fire("session_start");
	await pi.fire("before_agent_start", { messageType: "custom", message: { customType: "stardew-selfplay" } });
	await pi.fire("agent_start");
	const buy = pi.tools.get("buy_items");
	const args = { item: "Kale Seeds", count: 20 };
	await buy.execute("autonomous", args);
	const campaignArgs = { ...args, purpose: "campaign" };
	await buy.execute("campaign", campaignArgs);
	transport.emit(JSON.stringify({ jsonrpc: "2.0", method: "chat/user_message", params: { text: "Buy 20 seeds for me" } }));
	await buy.execute("player", args);
	await pi.fire("agent_settled");
	await pi.fire("before_agent_start", { messageType: "custom", message: { customType: "stardew-selfplay" } });
	await pi.fire("agent_start");
	await buy.execute("player-order-continued", args);
	const calls = transport.sent.filter(message => message.method === "tools/call" && message.params.name === "buy_items");
	assert.deepEqual(calls.map(call => call.params.autonomous), [true, true, undefined, undefined]);
	assert.deepEqual(calls.map(call => call.params.arguments), [args, campaignArgs, args, args]);
	await pi.fire("session_shutdown");
});

test("the self-play seed carries almanac warnings when the morning briefing is absent", () => {
	const seed = { selfPlay: { enabled: true }, almanac: ["Today is the last day to plant Melon Seeds."] };
	assert.match(daySeedMessage(seed), /Almanac:\nToday is the last day to plant Melon Seeds\./);
	assert.doesNotMatch(daySeedMessage({ ...seed, selfPlay: { enabled: false } }), /Almanac/);
});
