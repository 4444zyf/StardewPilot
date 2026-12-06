// Keeps one bridge connection open and reports the agent as busy, so the mod holds the game clock
// whenever no job is running (an outside player thinking between calls costs no game time).
// Also turns self-play on once (needed for the mod's unattended helpers and the day records).
import { BridgeClient, openWebSocket, readConnectionInfo } from "/home/sebastian/projects/StardewPilot/agent/src/bridge-client.ts";
const log = (m: string) => console.log(`${new Date().toISOString()} ${m}`);
async function run() {
	for (;;) {
		try {
			const c = new BridgeClient(await openWebSocket(readConnectionInfo()));
			log("connected");
			await c.request("initialize", {});
			const beat = async () => { await c.request("agent/status", { busy: true, activity: "Codex is thinking" }); };
			await beat();
			const timer = setInterval(() => beat().catch(() => {}), 20_000);
			await new Promise<void>((resolve) => {
				const iv = setInterval(async () => {
					try { await c.request("ping", {}); } catch { clearInterval(iv); clearInterval(timer); resolve(); }
				}, 5_000);
			});
			log("lost connection");
		} catch (e) {
			log(`waiting for the game: ${(e as Error).message}`);
		}
		await new Promise((r) => setTimeout(r, 5_000));
	}
}
run();
