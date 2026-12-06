#!/usr/bin/env node
import { appendFileSync, readFileSync } from "node:fs";
import { join } from "node:path";
import { call, connect } from "./bridge.mjs";

const [name, raw = "{}"] = process.argv.slice(2);
const { SELFPLAY_OUT: out } = process.env;
if (!out || !name) {
  console.error("Use the pilot command supplied by selfplay-run, with a tool name and optional JSON arguments.");
  process.exit(2);
}

try {
  const args = JSON.parse(raw);
  if (!args || typeof args !== "object" || Array.isArray(args)) throw new Error("Arguments must be a JSON object.");
  if (name === "set_self_play") throw new Error("The runner controls self-play.");
  const client = await connect();
  try {
    const state = JSON.parse(readFileSync(join(out, "state.json"), "utf8"));
    const ledger = join(out, "bridge-requests.jsonl");
    const count = readFileSync(ledger, "utf8").split("\n").filter(Boolean).length;
    if (state.requestLimit && count >= state.requestLimit) throw new Error("The run reached its bridge request limit.");
    appendFileSync(ledger, JSON.stringify({ date: state.date, tool: name }) + "\n");
    if (name === "tools") {
      for (const tool of await client.listTools()) {
        console.log(JSON.stringify({ name: tool.name, description: tool.description, inputSchema: tool.inputSchema }));
      }
    } else {
      console.log(await call(client, name, args, 20 * 60 * 1000));
    }
  } finally {
    client.close();
  }
} catch (error) {
  console.error(`ERROR: ${error.message}`);
  process.exitCode = 1;
}
