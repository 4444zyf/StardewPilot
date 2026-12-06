// Codex's way into the StardewPilot mod: call one bridge tool and print its result.
//   node pilot.ts tools            list every tool with its description and arguments
//   node pilot.ts <tool> ['{json}'] call a tool
import { BridgeClient, openWebSocket, readConnectionInfo } from "/home/sebastian/projects/StardewPilot/agent/src/bridge-client.ts";
const [name, raw] = [process.argv[2], process.argv[3]];
if (!name) { console.log("usage: pilot.ts tools | pilot.ts <tool> '<json args>'"); process.exit(2); }
const c = new BridgeClient(await openWebSocket(readConnectionInfo()));
try {
	if (name === "tools") {
		const r = await c.request<{ tools: Array<{ name: string; description: string; inputSchema?: { properties?: Record<string, { type?: string; description?: string }>; required?: string[] } }> }>("tools/list");
		for (const t of r.tools) {
			const props = Object.entries(t.inputSchema?.properties ?? {}).map(([k, v]) => `${k}${t.inputSchema?.required?.includes(k) ? "" : "?"}: ${v.type ?? ""}${v.description ? ` (${v.description})` : ""}`);
			console.log(`- ${t.name}: ${t.description}${props.length ? `\n    args: ${props.join("; ")}` : ""}`);
		}
	} else {
		let args: Record<string, unknown> = {};
		try { args = raw ? JSON.parse(raw) : {}; } catch { console.log("ERROR: arguments must be JSON"); process.exit(2); }
		const r = await c.callTool(name, args, 20 * 60 * 1000);
		console.log((r.isError ? "ERROR: " : "") + r.content.map((x: { text?: string }) => x.text ?? "").join("\n"));
	}
} catch (e) {
	console.log(`ERROR: ${(e as Error).message}`);
} finally {
	c.close();
	process.exit(0);
}
