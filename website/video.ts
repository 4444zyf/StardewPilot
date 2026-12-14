/**
 * Renders the site's video tour: assets/video/<lang>.mp4 and its poster <lang>.png, one per language.
 * The tour is pixel art drawn by src/trailer.js on a 320x180 canvas, in the site's fonts and each language's strings
 * (the "video" part of locales/<lang>.json). A headless Chrome draws the frames; ffmpeg scales them up four times,
 * pixel for pixel, and encodes H.264.
 *
 *   node website/video.ts                 every language
 *   node website/video.ts zh fr           some languages
 *   node website/video.ts --poster        only the posters
 *   node website/video.ts en --sheet /tmp/sheet.png --frames 0,40,80   a contact sheet of frames (no ffmpeg needed)
 *   node website/video.ts en --sheet /tmp/sheet.png --every 30         ... of one frame in 30
 *
 * Chrome: $CHROME, else Playwright's chrome-headless-shell in ~/.cache/ms-playwright. ffmpeg (with libx264): $FFMPEG, else on PATH.
 */
import { spawn } from "node:child_process";
import { existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import { homedir, tmpdir } from "node:os";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { LANGS, type Lang } from "./src/page.ts";
import { SPRITES } from "./src/sprites.ts";

const here = dirname(fileURLToPath(import.meta.url));
const out = join(here, "assets", "video");
const FPS = 30;
const SCALE = 4;

function chrome(): string {
	if (process.env.CHROME) return process.env.CHROME;
	const root = join(homedir(), ".cache", "ms-playwright");
	const dir = existsSync(root) && readdirSync(root).filter((d) => d.startsWith("chromium_headless_shell")).sort().pop();
	const bin = dir && join(root, dir, "chrome-headless-shell-linux64", "chrome-headless-shell");
	if (!bin || !existsSync(bin)) throw new Error("No Chrome: set CHROME to a Chrome or chrome-headless-shell binary");
	return bin;
}

/** The page that draws the tour: fonts inlined, so nothing is loaded from anywhere. */
function page(lang: Lang): string {
	const font = (name: string, file: string) => `@font-face{font-family:"${name}";src:url(data:font/woff2;base64,${readFileSync(join(here, "assets", "fonts", file)).toString("base64")})}`;
	const t = JSON.parse(readFileSync(join(here, "locales", `${lang}.json`), "utf8"));
	return `<!doctype html><html><head><meta charset="utf-8"><style>
${font("Fusion Pixel", "body-latin.woff2")}${font("Fusion Pixel ZH", "body-zh.woff2")}${font("Jersey 15", "head-15.woff2")}${font("Jersey 20", "head-20.woff2")}
body{margin:0;background:#000}</style></head><body><canvas id="c" width="320" height="180"></canvas>
<script>onerror=(m,s,l,c,e)=>{window.FAILED=(e&&e.stack)||m+" (line "+l+")"};const LANG=${JSON.stringify(lang)};const T=${JSON.stringify(t)};const SPRITES=${JSON.stringify(SPRITES)};</script>
<script>${readFileSync(join(here, "src", "trailer.js"), "utf8")}</script></body></html>`;
}

/** Opens the page in a headless Chrome and returns a way to run JavaScript in it (the DevTools protocol, over a WebSocket). */
async function open(html: string): Promise<{ run: (js: string) => Promise<unknown>; close: () => void }> {
	const dir = mkdtempSync(join(tmpdir(), "stardewpilot-video-"));
	writeFileSync(join(dir, "page.html"), html);
	const proc = spawn(chrome(), ["--no-sandbox", "--remote-debugging-port=0", `--user-data-dir=${join(dir, "profile")}`, `file://${join(dir, "page.html")}`], { stdio: ["ignore", "ignore", "pipe"] });
	const port = await new Promise<string>((resolve, reject) => {
		let err = "";
		proc.stderr.on("data", (d) => {
			err += d;
			const m = /DevTools listening on ws:\/\/127\.0\.0\.1:(\d+)\//.exec(err);
			if (m) resolve(m[1]);
		});
		proc.on("exit", () => reject(new Error(`Chrome stopped: ${err}`)));
	});
	let target: { type: string; webSocketDebuggerUrl: string } | undefined;
	for (let i = 0; i < 50 && !target; i++) {
		target = ((await (await fetch(`http://127.0.0.1:${port}/json/list`)).json()) as (typeof target & {})[]).find((p) => p.type === "page");
		if (!target) await new Promise((r) => setTimeout(r, 100));
	}
	if (!target) throw new Error("Chrome opened no page");
	const ws = new WebSocket(target.webSocketDebuggerUrl);
	await new Promise((resolve, reject) => {
		ws.onopen = resolve;
		ws.onerror = reject;
	});
	const waiting = new Map<number, [(v: unknown) => void, (e: Error) => void]>();
	ws.onmessage = (ev) => {
		const msg = JSON.parse(String(ev.data));
		const w = waiting.get(msg.id);
		if (!w) return;
		waiting.delete(msg.id);
		const bad = msg.error?.message ?? msg.result?.exceptionDetails?.exception?.description ?? msg.result?.exceptionDetails?.text;
		if (bad) w[1](new Error(bad));
		else w[0](msg.result.result.value);
	};
	let id = 0;
	const run = (js: string) =>
		new Promise<unknown>((resolve, reject) => {
			waiting.set(++id, [resolve, reject]);
			ws.send(JSON.stringify({ id, method: "Runtime.evaluate", params: { expression: js, awaitPromise: true, returnByValue: true } }));
		});
	const close = () => {
		ws.close();
		proc.kill();
		proc.on("exit", () => rmSync(dir, { recursive: true, force: true }));
	};
	while ((await run("document.readyState")) !== "complete") await new Promise((r) => setTimeout(r, 50));
	const failed = await run("window.FAILED");
	if (failed) {
		close();
		throw new Error(`src/trailer.js: ${failed}`);
	}
	return { run, close };
}

const png = (b64: unknown) => Buffer.from(String(b64), "base64");

async function render(lang: Lang): Promise<void> {
	const tab = await open(page(lang));
	try {
		const frames = Number(await tab.run("ready.then(() => FRAMES)"));
		mkdirSync(out, { recursive: true });
		writeFileSync(join(out, `${lang}.png`), png(await tab.run(`still(POSTER, ${SCALE})`)));
		if (args.includes("--poster")) return void console.log(`${lang}.png`);
		// Frames are scaled without smoothing; the colours are converted and tagged as BT.709, which is what browsers assume for HD video.
		const ff = spawn(process.env.FFMPEG ?? "ffmpeg", ["-y", "-loglevel", "error", "-f", "image2pipe", "-framerate", String(FPS), "-c:v", "png", "-i", "-",
			"-vf", `scale=${320 * SCALE}:${180 * SCALE}:flags=neighbor:out_color_matrix=bt709,format=yuv420p`, "-c:v", "libx264", "-preset", "veryslow", "-crf", "20", "-tune", "animation",
			"-x264-params", "colorprim=bt709:transfer=bt709:colormatrix=bt709", "-movflags", "+faststart", "-an", join(out, `${lang}.mp4`)], { stdio: ["pipe", "inherit", "inherit"] });
		const done = new Promise<void>((resolve, reject) => {
			ff.on("error", (e) => reject(new Error(`ffmpeg did not start (${e.message}): set FFMPEG to an ffmpeg with libx264`)));
			ff.on("exit", (code) => (code === 0 ? resolve() : reject(new Error(`ffmpeg failed (${code})`))));
		});
		for (let i = 0; i < frames; i++) if (!ff.stdin.write(png(await tab.run(`still(${i}, 1)`)))) await new Promise((r) => ff.stdin.once("drain", r));
		ff.stdin.end();
		await done;
		console.log(`${lang}.mp4: ${frames} frames, ${(frames / FPS).toFixed(1)} s, ${Math.round(readFileSync(join(out, `${lang}.mp4`)).length / 1024)} KB`);
	} finally {
		tab.close();
	}
}

/** A contact sheet, to look at the drawing without encoding anything. */
async function sheet(lang: Lang, file: string, which: string): Promise<void> {
	const tab = await open(page(lang));
	try {
		writeFileSync(file, png(await tab.run(`ready.then(() => sheet(${which}))`)));
		console.log(file);
	} finally {
		tab.close();
	}
}

const args = process.argv.slice(2);
const opt = (name: string) => (args.includes(name) ? args[args.indexOf(name) + 1] : undefined);
const langs = args.filter((a) => (LANGS as readonly string[]).includes(a)) as Lang[];
if (opt("--sheet")) {
	const which = opt("--frames") ? `[${opt("--frames")}]` : `Array.from({ length: Math.ceil(FRAMES / ${Number(opt("--every") ?? 30)}) }, (_, i) => i * ${Number(opt("--every") ?? 30)})`;
	await sheet(langs[0] ?? "en", opt("--sheet")!, `${which}, ${Number(opt("--cols") ?? 4)}, ${Number(opt("--zoom") ?? 1)}`);
} else for (const lang of langs.length ? langs : LANGS) await render(lang);
