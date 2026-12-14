/* The site's video tour, drawn frame by frame on a 320x180 canvas: original pixel art in the site's style.
   Runs in the page website/video.ts builds, which sets LANG, T (that language's strings) and SPRITES (src/sprites.ts).
   Every frame is a function of its number alone, so any frame can be drawn by itself: still(i, zoom). */
"use strict";
const W = 320, H = 180, FPS = 30;
const cv = document.getElementById("c");
const c = cv.getContext("2d");
const V = T.video;

// ---------- helpers
const clamp = (v, a = 0, b = 1) => Math.max(a, Math.min(b, v));
const lerp = (a, b, p) => a + (b - a) * p;
/** 0 to 1 as f goes from a to b. */
const prog = (f, a, b) => clamp((f - a) / (b - a));
const outBack = (p) => 1 + 2.7 * (p - 1) ** 3 + 1.7 * (p - 1) ** 2;
const inOut = (p) => (p < 0.5 ? 2 * p * p : 1 - (-2 * p + 2) ** 2 / 2);
function outBounce(p) {
	const n = 7.5625, d = 2.75;
	if (p < 1 / d) return n * p * p;
	if (p < 2 / d) return n * (p -= 1.5 / d) * p + 0.75;
	if (p < 2.5 / d) return n * (p -= 2.25 / d) * p + 0.9375;
	return n * (p -= 2.625 / d) * p + 0.984375;
}
function rng(seed) {
	let s = seed;
	return () => (s = (s * 16807) % 2147483647) / 2147483647;
}
const R = (g, x, y, w, h, col) => {
	g.fillStyle = col;
	g.fillRect(Math.round(x), Math.round(y), w, h);
};
function layer(w, h, draw) {
	const k = document.createElement("canvas");
	k.width = w;
	k.height = h;
	const g = k.getContext("2d");
	g.imageSmoothingEnabled = false;
	draw(g);
	return k;
}
const fmt = (n) => String(Math.round(n)).replace(/\B(?=(\d{3})+$)/g, LANG === "fr" || LANG === "ru" ? " " : ",");
const gold = (n) => V.gold.replace("{n}", fmt(n));

// ---------- sprites: the site's own, and more drawn for the tour
const BASE = { K: "#3b2313", W: "#fff6dc", S: "#e3d2a8" };
const PERSON = { H: "#8a4a1c", F: "#f6c79a", R: "#d9452b", B: "#34568b", D: "#5b2b0a" };
const LEAF = { G: "#2f7d32", L: "#7ed957", P: "#f6e3a1" };
const ROCK = { L: "#b9b3c4", G: "#8e889c", D: "#5f5a6e", O: "#8e889c" };
const rock = ["....KKKKKKK", "..KKLLLLLLLKK", ".KLLLLGGLLLLLK", ".KLLGGGGGLOOLK", "KLLGGGGGGOOGLLK", "KLGOOGGGGGGGGLK", "KGGOOGGGGGGOOGK", "KGGGGGGDGGGOOGK", "KGGDGGOOGGGGDGK", "KDGGGGGGGGGGGDK", ".KDDGGGGGGGDDK", "..KKDDDDDDDKK", "....KKKKKKK"];
const pickUp = ["..GGGGG", ".G..KTG", "....TK.G", "...TK", "..TK", ".TK", "TK"];
const ART = {
	...SPRITES,
	farmerF: { p: PERSON, r: ["", ".....KKKKKK", "....KHHHHHHK", "...KHHHHHHHHK", "...KHFFFFFFHK", "...KFFKFFKFFK", "...KFFFFFFFFK", "....KFFFFFFK", "...KKRRRRRRKK", "..KFKRRRRRRKFK", "..KFKRRRRRRKFK", "...KKBBBBBBKK", "....KBBBBBBK", "....KBBKKBBK", "....KDDKKDDK", "....KKK..KKK"] },
	farmerS: { p: PERSON, r: ["", ".....KKKKKK", "....KHHHHHHK", "...KHHHHHHHHK", "...KHHHFFFFFK", "...KHHFFFKFFK", "...KHFFFFFFFK", "....KKFFFFFK", ".....KRRRRK", "....KRRFFRK", "....KRRFFRK", ".....KBBBBK", ".....KBBBBK", ".....KBBBBK", ".....KDDDDK", ".....KKKKKK"] },
	farmerW: { p: PERSON, r: ["", ".....KKKKKK", "....KHHHHHHK", "...KHHHHHHHHK", "...KHHHFFFFFK", "...KHHFFFKFFK", "...KHFFFFFFFK", "....KKFFFFFK", ".....KRRRRK", "....KRRFFRK", "....KRRFFRK", ".....KBBBBK", "....KBBKBBK", "...KBBK.KBBK", "...KDDK.KDDK", "...KKKK.KKKK"] },
	farmerB: { p: PERSON, r: ["", ".....KKKKKK", "....KHHHHHHK", "...KHHHHHHHHK", "...KHHHHHHHHK", "...KHHHHHHHHK", "...KHHHHHHHHK", "....KHHHHHHK", "...KKRRRRRRKK", "..KFKRRRRRRKFK", "..KFKRRRRRRKFK", "...KKBBBBBBKK", "....KBBBBBBK", "....KBBKKBBK", "....KDDKKDDK", "....KKK..KKK"] },
	botface: { w: 11, p: SPRITES.bot.p, r: ["...YYYYY", "..YRRRRRY", "DDDDDDDDDDD", ".KKKKKKKKK", ".KLLLLLLLK", ".KLCCLCCLK", ".KLCCLCCLK", ".KLLLLLLLK", ".KKKKKKKKK"] },
	crop0: { p: {}, r: ["", "", "", "", "", "", "", "", "", "", "....S.....S", ".......S", "...S.......S"] },
	crop1: { p: LEAF, r: ["", "", "", "", "", "", "", "", ".....L....L", "......LLLL", ".......GG", ".......GG", ".......GG"] },
	crop2: { p: LEAF, r: ["", "", "", "", ".....L....L", "....LLG..GLL", ".....LLGGLL", "......LGGL", "...LL..GG..LL", "....LLGGGGLL", "......GGGG", ".......GG", ".......GG"] },
	crop3: { p: LEAF, r: ["", "....G......G", "...GLG....GLG", "...GLLG..GLLG", "....GLLGGLLG", "..G..GLLLLG..G", ".GLG..GLLG..GLG", ".GLLG.GLLG.GLLG", "..GLLGGLLGGLLG", "...GGLLLLLLGG", ".....KPPPPK", "......KPPK", ".......KK"] },
	mailbox: { p: { L: "#cfd9e2", G: "#8fa1b3", T: "#8a5a2b" }, r: ["", "", "..KKKKKKKKK", ".KLLLLLLLLLK", ".KLGGGGGGGLK", ".KLLLLLLLLLK", ".KKKKKKKKKKK", ".....KTK", ".....KTK", ".....KTK", ".....KTK", ".....KTK", "....KKKKK"] },
	rock: { p: ROCK, r: rock },
	copper: { p: { ...ROCK, O: "#f08a3c" }, r: rock },
	goldore: { p: { ...ROCK, O: "#ffd23e" }, r: rock },
	gemrock: { p: { ...ROCK, O: "#c77bf2" }, r: rock },
	coin: { w: 8, p: { Y: "#ffd23e", D: "#c98a1b" }, r: ["..KKKK", ".KYYYYK", "KYWYYYDK", "KYWYYYDK", "KYYYYYDK", "KYYYYDDK", ".KDDDDK", "..KKKK"] },
	orebit: { w: 8, p: { O: "#f08a3c", D: "#b85a1c", L: "#ffc08a" }, r: ["", "..KKKK", ".KOLOOK", "KOLOOODK", "KOOOODDK", ".KODDDK", "..KKKK"] },
	gem: { w: 8, p: { P: "#c77bf2", D: "#7a3fa8" }, r: ["..KKKK", ".KPPPPK", "KPWPPPDK", "KPPPPDDK", ".KPPDDK", "..KPDK", "...KK"] },
	fish: { w: 10, p: { B: "#3f80c8", L: "#9fd3f2" }, r: ["..BBBB...B", ".BKBBBB.BB", "BBBBBBBBBB", ".BLLLLB.BB", "..BBBB...B"] },
	cursor: { w: 8, p: {}, r: ["K", "KK", "KWK", "KWWK", "KWWWK", "KWWWWK", "KWWWWWK", "KWWKKKK", "KWK", "KK"] },
	minimoon: { w: 8, p: { Y: "#ffe27a" }, r: ["...YYY", "..YY", ".YY", ".YY", ".YYY...Y", "..YYYYY", "...YYY"] },
	minican: { w: 7, p: { B: "#6aa7d8", L: "#bfe1f7" }, r: ["KKKK", "KBBBK.K", "KBLBKK", "KBBBK", "KKKK"] },
	pickUp: { w: 8, p: { G: "#cfd9e2", T: "#b8702e" }, r: pickUp },
	pickDn: { w: 8, p: { G: "#cfd9e2", T: "#b8702e" }, r: [...pickUp].reverse() },
	fence: { p: { T: "#c08a4c", D: "#a0612b" }, r: ["", "", "", "", "......KKKK", "......KTTK", "KKKKKKKTTKKKKKKK", "TTTTTTTTTTTTTTTT", "KKKKKKKTTKKKKKKK", "......KTTK", "KKKKKKKTTKKKKKKK", "DDDDDDDTTDDDDDDD", "KKKKKKKTTKKKKKKK", "......KTTK", "......KTTK", "......KKKK"] },
	bat: { w: 14, p: { P: "#6b4a8a", D: "#4a3266", E: "#ffd23e" }, r: ["K..........K", "KK.KK..KK.KK", "KPKPPKKPPKPK", "KPPPEPPEPPPK", ".KPPPPPPPPK", "..KDPPPPDK", "...KK..KK"] },
	bat2: { w: 14, p: { P: "#6b4a8a", D: "#4a3266", E: "#ffd23e" }, r: ["", "...KK..KK", ".KKPPKKPPKK", "KPPPEPPEPPPK", "KPKPPPPPPKPK", "KK.KDPPDK.KK", "K...KKKK...K"] },
};
const drawn = new Map();
function spr(g, name, x, y, flip = false, z = 1) {
	const key = name + (flip ? "<" : "");
	let k = drawn.get(key);
	if (!k) {
		const s = ART[name], w = s.w ?? 16, pal = { ...BASE, ...s.p };
		k = layer(w, s.r.length, (q) => s.r.forEach((row, j) => {
			for (let i = 0; i < row.length; i++) if (row[i] !== ".") R(q, flip ? w - 1 - i : i, j, 1, 1, pal[row[i]]);
		}));
		drawn.set(key, k);
	}
	g.drawImage(k, Math.round(x), Math.round(y), k.width * z, k.height * z);
}

// ---------- text: the site's pixel fonts at their own grid sizes, with the smoothing taken off
const BODY = LANG === "zh" ? '"Fusion Pixel ZH", "Fusion Pixel"' : '"Fusion Pixel", "Fusion Pixel ZH"';
const JERSEY = LANG === "en" || LANG === "fr"; // Jersey has no Cyrillic or Chinese: those titles use the body font, as on the site
const FONTS = {
	body: { css: `12px ${BODY}`, size: 12 },
	head: JERSEY ? { css: `15px "Jersey 15", ${BODY}`, size: 15, up: 1 } : { css: `12px ${BODY}`, size: 12, up: -1 },
	logo: { css: '40px "Jersey 20"', size: 40 },
};
const scratch = layer(1, 1, () => {}).getContext("2d");
function width(str, font = "body") {
	scratch.font = FONTS[font].css;
	return Math.ceil(scratch.measureText(str).width);
}
const inked = new Map();
function ink(str, font, color) {
	const key = `${font}|${color}|${str}`;
	let k = inked.get(key);
	if (!k) {
		const f = FONTS[font], w = width(str, font) + 2, h = Math.ceil(f.size * 1.5);
		k = layer(w, h, (q) => {
			q.font = f.css;
			q.textBaseline = "alphabetic";
			q.fillStyle = "#fff";
			q.fillText(str, 0, f.size);
			const d = q.getImageData(0, 0, w, h);
			for (let i = 3; i < d.data.length; i += 4) d.data[i] = d.data[i] >= 128 ? 255 : 0;
			q.putImageData(d, 0, 0);
			q.globalCompositeOperation = "source-in";
			q.fillStyle = color;
			q.fillRect(0, 0, w, h);
		});
		inked.set(key, k);
	}
	return k;
}
/** Text that does not fit where it is drawn, by language: video.ts prints these. */
const WARN = new Set();
/** y is the top of the line. Options: font, color, shadow, outline (with ow, its width), align, max (a width to warn beyond). */
function text(g, str, x, y, o = {}) {
	const font = o.font ?? "body", w = width(str, font);
	if (o.max && w > o.max) WARN.add(`${LANG}: "${str}" is ${w}px wide, ${o.max}px fit`);
	const x0 = Math.round(o.align === "center" ? x - w / 2 : o.align === "right" ? x - w : x);
	const y0 = Math.round(y) - (FONTS[font].up ?? 0);
	const s = o.ow ?? 1;
	if (o.outline) for (const [dx, dy] of [[-1, 0], [1, 0], [0, -1], [0, 1], [-1, -1], [1, 1], [-1, 1], [1, -1], [0, 2], [1, 2], [-1, 2]]) g.drawImage(ink(str, font, o.outline), x0 + dx * s, y0 + dy * s);
	if (o.shadow) g.drawImage(ink(str, font, o.shadow), x0 + 1, y0 + 1);
	g.drawImage(ink(str, font, o.color ?? "#221122"), x0, y0);
	return w;
}
function wrap(str, max, font = "body") {
	const zh = LANG === "zh", lines = [];
	let cur = "";
	for (const w of zh ? [...str] : str.split(" ")) {
		const next = cur && !zh ? `${cur} ${w}` : cur + w;
		if (cur && width(next, font) > max && !"，。？！：、）".includes(w)) {
			lines.push(cur);
			cur = w;
		} else cur = next;
	}
	if (cur) lines.push(cur);
	return lines;
}
/** The first part of some lines, as if typed: p is 0 to 1. */
function typed(lines, p) {
	let n = Math.round(lines.reduce((a, l) => a + [...l].length, 0) * clamp(p));
	const out = [];
	for (const l of lines) {
		if (n <= 0) break;
		out.push([...l].slice(0, n).join(""));
		n -= [...l].length;
	}
	return out;
}

// ---------- the site's furniture: parchment frames, wooden tags, the wall, the sign
function box(g, x, y, w, h) {
	R(g, x + 2, y + 2, w, h, "rgba(0,0,0,.3)");
	R(g, x + 1, y, w - 2, h, "#5b2b0a");
	R(g, x, y + 1, w, h - 2, "#5b2b0a");
	R(g, x + 1, y + 1, w - 2, h - 2, "#fa9305");
	R(g, x + 2, y + 2, w - 4, h - 4, "#b14e05");
	R(g, x + 3, y + 3, w - 6, h - 6, "#ffe1a6");
	R(g, x + 4, y + 4, w - 8, h - 8, "#ffd284");
	R(g, x + 4, y + h - 6, w - 8, 2, "#f6c47b");
}
function tag(g, x, y, w, h = 17) {
	R(g, x + 2, y + 2, w, h, "rgba(0,0,0,.3)");
	R(g, x, y, w, h, "#3b1d08");
	R(g, x + 1, y + 1, w - 2, h - 2, "#6b3612");
	R(g, x + 1, y + 1, w - 2, 1, "#9c5f2c");
}
const LIGHT = { color: "#fff1c8", shadow: "#3b1d08" };
/** Where a tag in the right corner starts: scene titles keep to its left. */
const hudLeft = (str, iw = 0) => W - 4 - (width(str) + 12 + (iw ? iw + 4 : 0));
/** A small tag in a corner: an icon drawn by draw(x, y), and some text. */
function hud(g, right, y, str, draw, iw = 0) {
	const w = width(str) + 12 + (iw ? iw + 4 : 0), x = right ? W - 4 - w : 4;
	tag(g, x, y, w);
	if (draw) draw(x + 6, y + 4);
	text(g, str, x + 6 + (iw ? iw + 4 : 0), y + 2, LIGHT);
}
/** The scene's title, dropping in from the top: a note's tag and its title. It keeps left of `right`, and right of `left`. */
function plaque(g, note, f, right = W, left = 0) {
	const wk = width(note.tag, "head"), w = wk + width(note.title, "head") + 31;
	if (w > right - left - 8) WARN.add(`${LANG}: the title "${note.tag} ${note.title}" is ${w}px wide, ${right - left - 8}px fit`);
	const x = Math.max(left + 4, Math.min((W - w) >> 1, right - 4 - w)), y = Math.round(lerp(-24, 4, outBack(prog(f, 6, 18))));
	tag(g, x, y, w, 20);
	text(g, note.tag, x + 10, y + 3, { font: "head", color: "#ffd23e", shadow: "#3b1d08" });
	R(g, x + 14 + wk, y + 10, 3, 3, "#c98a4a");
	text(g, note.title, x + 21 + wk, y + 3, { font: "head", ...LIGHT });
}
const WALL = layer(W, H, (g) => {
	R(g, 0, 0, W, H, "#8a5326");
	for (let y = 0; y < H; y += 20) {
		R(g, 0, y, W, 1, "#9c5f2c");
		R(g, 0, y + 6, W, 1, "#94592a");
		R(g, 0, y + 19, W, 1, "#6b3612");
		for (let x = ((y / 20) % 2) * 30 + 14; x < W; x += 60) R(g, x, y, 1, 19, "#5b2b0a");
	}
});
function sign(g, cx, y, tagline) {
	const w = Math.max(width("StardewPilot", "logo") + 44, 232), h = 76, x = Math.round(cx - w / 2);
	R(g, x + 3, y + 3, w, h, "rgba(0,0,0,.3)");
	R(g, x + 1, y, w - 2, h, "#3b1d08");
	R(g, x, y + 1, w, h - 2, "#3b1d08");
	R(g, x + 1, y + 1, w - 2, h - 2, "#b97a3c");
	R(g, x + 1, y + 1, w - 2, 26, "#c98a4a");
	R(g, x + 1, y + 50, w - 2, h - 51, "#a8682f");
	R(g, x + 1, y + 1, w - 2, 1, "#e0a860");
	R(g, x + 1, y + h - 3, w - 2, 2, "#7a4519");
	for (const bx of [x + 6, x + w - 11]) {
		R(g, bx, y + 6, 5, 5, "#3b1d08");
		R(g, bx + 1, y + 7, 3, 3, "#d8d8e0");
		R(g, bx + 3, y + 7, 1, 3, "#8a8a99");
		R(g, bx + 1, y + 9, 3, 1, "#8a8a99");
	}
	text(g, "StardewPilot", cx, y + 4, { font: "logo", align: "center", color: "#fff1c8", outline: "#5b2b0a", ow: 2 });
	if (tagline) text(g, tagline, cx, y + 54, { align: "center", color: "#fff1c8", shadow: "#5b2b0a", max: w - 16 });
}
/** A note pinned to the wall. */
function pinned(g, x, y, w, h, col = "#fff7dc") {
	R(g, x + 2, y + 2, w, h, "rgba(0,0,0,.35)");
	R(g, x, y, w, h, col);
	const px = x + (w >> 1) - 2;
	R(g, px, y - 3, 5, 5, "#8a2a1a");
	R(g, px, y - 3, 4, 4, "#d9452b");
	R(g, px + 1, y - 2, 1, 1, "#ff8a6a");
}

// ---------- the chat: what you type, and what the copilot answers
const CHAT_Y = 126;
/** Says: [who, text, the frame it starts at, the frame it is all there]. The last three lines show. */
function chat(g, f, says) {
	box(g, 4, CHAT_Y, 312, 50);
	const lines = [];
	let typing = false, total = 0;
	for (const [who, str, a, b] of says) {
		const pad = who === "you" ? width("> ") : 15;
		const all = wrap(str, 290 - pad);
		if ((total += all.length) > 3) WARN.add(`${LANG}: the chat does not fit three lines at "${str}"`);
		if (f < a) continue;
		typed(all, prog(f, a, b)).forEach((s, i) => lines.push({ who, s, pad, first: i === 0 }));
		if (who === "you" && f < b + 6) {
			typing = true;
			if (!lines.length || lines[lines.length - 1].who !== "you") lines.push({ who, s: "", pad, first: true });
		}
	}
	lines.slice(-3).forEach((l, i, shown) => {
		const y = CHAT_Y + 6 + i * 13, you = l.who === "you";
		if (l.first && you) text(g, ">", 14, y, { color: "#2f7d32" });
		if (l.first && !you) spr(g, "botface", 13, y + 2);
		const w = text(g, l.s, 14 + l.pad, y, you ? { color: "#2f7d32" } : { shadow: "#e0a860" });
		if (you && typing && i === shown.length - 1 && (f >> 3) % 2 === 0) R(g, 15 + l.pad + w, y + 3, 5, 9, "#2f7d32");
	});
}

// ---------- the farm
const DAY = { g: ["#5aa83c", "#69b844", "#4f9a35"], gl: "#8fd45a", gd: "#3d7f2a", d: "#a8723c", dl: "#c08a4c", dd: "#7d5129", w: "#4aa3d8", wl: "#8fd3f2" };
const FX = 96, FY = 64, FCOLS = 10, FROWS = 3, TILES = FCOLS * FROWS;
const HOME = [72, 125];
function grass(g, x, y, r) {
	R(g, x, y, 16, 16, DAY.g[0]);
	if (r() < 0.5) {
		const cx = x + ((r() * 10) | 0), cy = y + ((r() * 10) | 0);
		R(g, cx, cy, 6, 4, DAY.g[1]);
		R(g, cx + 1, cy - 1, 4, 6, DAY.g[1]);
	}
	if (r() < 0.3) R(g, x + ((r() * 12) | 0), y + ((r() * 12) | 0), 4, 3, DAY.g[2]);
	for (let i = 0; i < 6; i++) R(g, x + ((r() * 15) | 0), y + ((r() * 14) | 0), 1, 2, r() < 0.6 ? DAY.gl : DAY.gd);
	if (r() < 0.07) {
		const fx = x + 4 + ((r() * 8) | 0), fy = y + 4 + ((r() * 8) | 0), col = ["#f6e27a", "#f2f2f2", "#e88ab8"][(r() * 3) | 0];
		R(g, fx, fy, 3, 1, col);
		R(g, fx + 1, fy - 1, 1, 3, col);
	}
}
function soil(g, x, y, wet, seed) {
	const r = rng(seed);
	R(g, x, y, 16, 16, wet ? "#70451f" : DAY.d);
	R(g, x + 1, y + 1, 14, 1, wet ? "#8a5a2b" : DAY.dl);
	R(g, x + 1, y + 14, 14, 1, wet ? "#5a3616" : DAY.dd);
	for (let i = 0; i < 3; i++) R(g, x + 2 + ((r() * 12) | 0), y + 3 + ((r() * 10) | 0), 1, 1, wet ? "#5a3616" : DAY.dd);
}
function tree(g, x, y, r) {
	const col = ["#2f7a35", "#3f9a3f", "#6cc455"];
	R(g, x + 20, y + 40, 8, 22, "#7a4f25");
	R(g, x + 22, y + 40, 2, 22, "#9c6a36");
	R(g, x + 16, y + 60, 16, 3, "#6b4423");
	const blob = (cx, cy, rad, fill) => {
		for (let j = -rad; j <= rad; j++) {
			const w = Math.round(Math.sqrt(rad * rad - j * j));
			R(g, x + cx - w, y + cy + j, w * 2, 1, fill);
		}
	};
	blob(24, 26, 21, "#1d3b20");
	blob(24, 25, 20, col[0]);
	blob(20, 21, 15, col[1]);
	blob(30, 28, 12, col[1]);
	blob(17, 15, 7, col[2]);
	blob(29, 19, 5, col[2]);
	for (let i = 0; i < 26; i++) {
		const a = r() * 6.28, d = r() * 17;
		R(g, (x + 24 + Math.cos(a) * d) | 0, (y + 25 + Math.sin(a) * d) | 0, 2, 1, r() < 0.5 ? col[0] : col[2]);
	}
}
const HOUSE = [14, -4];
const WINDOWS = [[10, 40], [56, 40]];
function house(g, x, y) {
	const w = 80;
	for (let i = 0; i < 6; i++) R(g, x - 4 + i * 2, y + 26 - i * 4, w + 8 - i * 4, 4, i % 2 ? "#b8452e" : "#9c3524");
	R(g, x + 4, y + 2, w - 8, 4, "#7a2a1c");
	R(g, x, y + 30, w, 34, "#d9b27a");
	for (let i = 0; i < 8; i++) R(g, x, y + 30 + i * 4, w, 1, "#b98d55");
	R(g, x, y + 30, w, 2, "#7a4f25");
	R(g, x, y + 62, w, 2, "#6b4423");
	R(g, x + 34, y + 40, 14, 24, "#7a3f1f");
	R(g, x + 36, y + 42, 10, 22, "#9c5428");
	R(g, x + 43, y + 52, 2, 2, "#ffd23e");
	for (const [wx, wy] of WINDOWS) {
		R(g, x + wx, y + wy, 14, 12, "#5b2b0a");
		R(g, x + wx + 2, y + wy + 2, 10, 8, "#9fdffd");
		R(g, x + wx + 6, y + wy + 2, 2, 8, "#5b2b0a");
		R(g, x + wx + 2, y + wy + 2, 3, 3, "#e8f8ff");
	}
	R(g, x + 60, y + 4, 10, 14, "#7d5129");
	R(g, x + 58, y + 2, 14, 3, "#5b2b0a");
}
const BIN = [124, 30];
const MAILBOX = [104, 44];
const POND = { x: 272, y: 64, cols: 3, rows: 3 };
const FARM = layer(W, H, (g) => {
	const r = rng(11);
	for (let y = 0; y < H; y += 16) for (let x = 0; x < W; x += 16) grass(g, x, y, r);
	const path = (x, y) => {
		R(g, x, y, 16, 16, DAY.dl);
		for (let i = 0; i < 4; i++) R(g, x + ((r() * 14) | 0), y + ((r() * 14) | 0), 2, 1, DAY.d);
	};
	for (let y = 60; y < 112; y += 16) path(48, y);
	for (let x = 48; x < W; x += 16) path(x, 112);
	R(g, 48, 60, 16, 4, DAY.dl);
	for (let j = 0; j < POND.rows; j++) for (let i = 0; i < POND.cols; i++) R(g, POND.x + i * 16, POND.y + j * 16, 16, 16, DAY.w);
	R(g, POND.x - 1, POND.y + 2, 1, POND.rows * 16 - 4, "#3d7f2a");
	R(g, POND.x, POND.y - 1, W - POND.x, 1, "#3d7f2a");
	R(g, POND.x, POND.y + POND.rows * 16, W - POND.x, 1, "#8fd45a");
	R(g, POND.x, POND.y, 2, 2, DAY.g[0]);
	R(g, POND.x, POND.y + POND.rows * 16 - 2, 2, 2, DAY.g[0]);
	for (let x = 176; x < W; x += 16) spr(g, "fence", x, 44);
	tree(g, 236, -36, r);
	tree(g, 286, -26, r);
	house(g, ...HOUSE);
	const [bx, by] = BIN;
	R(g, bx, by + 6, 30, 18, "#a0612b");
	R(g, bx - 2, by + 2, 34, 6, "#7d4a1f");
	R(g, bx, by + 10, 30, 1, "#7d4a1f");
	R(g, bx, by + 17, 30, 1, "#7d4a1f");
	R(g, bx - 2, by + 2, 34, 1, "#3b2313");
	R(g, bx, by + 24, 30, 1, "#3b2313");
	const [cx, cy] = [160, 40];
	R(g, cx, cy + 3, 14, 11, "#9c5a26");
	R(g, cx, cy + 3, 14, 4, "#b8702e");
	R(g, cx, cy + 7, 14, 1, "#3b2313");
	R(g, cx + 6, cy + 6, 2, 3, "#ffd23e");
	R(g, cx - 1, cy + 2, 16, 1, "#3b2313");
	R(g, cx - 1, cy + 14, 16, 1, "#3b2313");
	spr(g, "mailbox", ...MAILBOX);
	tree(g, -14, 58, r);
	tree(g, -20, 122, r);
	tree(g, 288, 124, r);
});
/** Tiles are watered and planted in a snake: left to right, then back. */
const tileAt = (i) => {
	const row = Math.floor(i / FCOLS), k = i % FCOLS;
	return [row % 2 ? FCOLS - 1 - k : k, row];
};
const orderOf = (col, row) => row * FCOLS + (row % 2 ? FCOLS - 1 - col : col);
/** Where the farmer stands on the k-th tile of the snake (k may be a fraction), and which way they face. */
function onField(k) {
	const i = clamp(Math.floor(k), 0, TILES - 1), [col, row] = tileAt(i), dir = row % 2 ? -1 : 1;
	const part = clamp(k - i, 0, 1), last = i % FCOLS === FCOLS - 1;
	return { x: FX + col * 16 + 8 + (last ? 0 : dir * part * 16), y: FY + row * 16 + 14 + (last ? part * 16 : 0), dir: dir > 0 ? "right" : "left", col, row };
}
const TINT = { dawn: "rgba(255,150,70,.2)", dusk: "rgba(255,110,50,.3)", night: "rgba(16,24,84,.55)" };
/** st: crop(col,row) is a growth stage or -1, wet(col,row), time, lights, flag, front(g) for what stands on the farm. */
function farm(g, f, st) {
	g.drawImage(FARM, 0, 0);
	for (let j = 0; j < POND.rows; j++) for (let i = 0; i < POND.cols; i++) {
		const x = POND.x + i * 16, y = POND.y + j * 16, o = (f >> 3) % 8;
		R(g, x + ((o + y) % 12), y + 4, 4, 1, DAY.wl);
		R(g, x + ((o * 2 + 5 + x) % 12), y + 11, 3, 1, DAY.wl);
	}
	for (let row = 0; row < FROWS; row++) for (let col = 0; col < FCOLS; col++) soil(g, FX + col * 16, FY + row * 16, st.wet?.(col, row), 40 + row * 16 + col);
	for (let row = 0; row < FROWS; row++) for (let col = 0; col < FCOLS; col++) {
		const s = st.crop ? st.crop(col, row) : -1;
		if (s >= 0) spr(g, `crop${s}`, FX + col * 16, FY + row * 16);
	}
	if (st.flag) {
		R(g, MAILBOX[0] + 11, MAILBOX[1] - 3, 1, 6, "#3b2313");
		R(g, MAILBOX[0] + 12, MAILBOX[1] - 3, 4, 3, "#d9452b");
	}
	[[200, 26, 0], [246, 30, 2.1], [282, 24, 4.2]].forEach(([x, y, ph], k) => {
		const t = f / 34 + ph, dx = Math.round(Math.sin(t) * 12), peck = Math.sin(f / 5 + k * 2) > 0.8 ? 1 : 0;
		spr(g, "chicken", x + dx, y + peck, Math.cos(t) < 0);
	});
	st.front?.(g);
	if (st.time) R(g, 0, 0, W, H, TINT[st.time]);
	if (st.lights) for (const [wx, wy] of WINDOWS) {
		R(g, HOUSE[0] + wx + 2, HOUSE[1] + wy + 2, 4, 8, "#ffe27a");
		R(g, HOUSE[0] + wx + 8, HOUSE[1] + wy + 2, 4, 8, "#ffe27a");
	}
}
/** The farmer, feet at x,y. o: step (a walking frame), can, pick ("up" or "down"), badge (the copilot is playing). */
function farmer(g, f, x, y, dir, o = {}) {
	const side = dir === "left" || dir === "right", left = dir === "left", s = left ? -1 : 1;
	x = Math.round(x);
	y = Math.round(y);
	R(g, x - 5, y - 1, 10, 2, "rgba(0,0,0,.25)");
	const walking = o.step !== undefined && (o.step >> 2) % 2 === 1;
	if (o.pick === "up") spr(g, "pickUp", left ? x - 11 : x + 3, y - 20, left);
	spr(g, dir === "back" ? "farmerB" : side ? (walking ? "farmerW" : "farmerS") : "farmerF", x - 8, y - 16 - (walking ? 1 : 0), left);
	if (o.pick === "down") spr(g, "pickDn", left ? x - 13 : x + 5, y - 9, left);
	if (o.can) {
		spr(g, "minican", left ? x - 11 : x + 4, y - 8, left);
		if ((f >> 1) % 2) {
			R(g, x + s * 11, y - 3, 1, 2, "#8fd3f2");
			R(g, x + s * 13, y - 5, 1, 2, "#8fd3f2");
		} else R(g, x + s * 12, y - 2, 1, 2, "#8fd3f2");
	}
	if (o.badge) spr(g, "botface", x - 5, y - 27 + ((f >> 3) % 2));
}
/** The farmer walking along points [x, y] from frame a to b: where they are and how they face. */
function walk(pts, f, a, b) {
	const lens = pts.slice(1).map((p, i) => Math.hypot(p[0] - pts[i][0], p[1] - pts[i][1]));
	let d = prog(f, a, b) * lens.reduce((s, l) => s + l, 0);
	for (let i = 0; i < lens.length; i++) {
		if (d <= lens[i] || i === lens.length - 1) {
			const p = lens[i] ? clamp(d / lens[i]) : 1, [x0, y0] = pts[i], [x1, y1] = pts[i + 1];
			const dir = Math.abs(x1 - x0) >= Math.abs(y1 - y0) ? (x1 >= x0 ? "right" : "left") : y1 > y0 ? "front" : "back";
			return { x: lerp(x0, x1, p), y: lerp(y0, y1, p), dir };
		}
		d -= lens[i];
	}
}
const FIRST = [FX + 8, FY + 14], LAST = [FX + 8 + (FCOLS - 1) * 16, FY + (FROWS - 1) * 16 + 14];
const TO_FIELD = [HOME, [HOME[0], FY + 14], FIRST];
const FROM_FIELD = [LAST, [LAST[0], HOME[1]], HOME];

// ---------- the scenes: (g, f, n) draws frame f of n
function title(g, f) {
	g.drawImage(WALL, 0, 0);
	[["bubble", 12, 120], ["can", 64, 126], ["heart", 212, 126], ["mail", 264, 120]].forEach(([name, x, y], k) => {
		const p = prog(f, 44 + k * 7, 54 + k * 7);
		if (p <= 0) return;
		const yy = y + Math.round((1 - outBack(p)) * 10);
		pinned(g, x, yy, 44, 42, k % 2 ? "#fdf0c6" : "#fff7dc");
		spr(g, name, x + 6, yy + 6, false, 2);
	});
	sign(g, 160, Math.round(lerp(-90, 24, outBounce(prog(f, 2, 30)))), typed([T.sign.tagline], prog(f, 30, 50))[0]);
	const hop = f >= 60 && f < 74 ? Math.round(Math.sin(((f - 60) / 14) * Math.PI) * 9) : 0;
	spr(g, "bot", Math.round(lerp(-40, 144, prog(f, 22, 56))), 126 - hop + (f < 56 ? (f >> 2) % 2 : 0), false, 2);
}

function ask(g, f) {
	farm(g, f, { front: (q) => farmer(q, f, ...HOME, "front") });
	if (f > 14 && f < 70) {
		const y = 94 - ((f >> 3) % 2);
		R(g, 77, y, 12, 13, "#3b2313");
		R(g, 78, y + 1, 10, 11, "#fff6dc");
		text(g, "?", 80, y, { color: "#c0221a" });
	}
	if (f >= 100) {
		// the answer, as a thought: a parsnip
		const y = 88 - Math.round(outBack(prog(f, 100, 110)) * 4) - ((f >> 4) % 2);
		R(g, 76, y, 20, 19, "#3b2313");
		R(g, 77, y + 1, 18, 17, "#fff6dc");
		R(g, 79, y + 19, 3, 2, "#3b2313");
		spr(g, "parsnip", 78, y + 3);
	}
	plaque(g, T.jobs.notes[0], f);
	chat(g, f, [["you", V.askYou, 14, 54], ["pilot", V.askPilot, 68, 100]]);
}

/** The game-style question: its text, the three answers, and a cursor that picks the first. */
function question(g, f, a, close) {
	if (f < a || f >= close) return;
	R(g, 0, 0, W, H, "rgba(0,0,0,.4)");
	const opts = T.jobs.notes[5].say.split(" · "), lines = wrap(V.question, 204);
	const grow = [0.5, 0.8, 1][Math.min(2, f - a)], hgt = 20 + lines.length * 13 + opts.length * 14, wid = 228;
	const w = Math.round(wid * grow), h = Math.round(hgt * grow), x = (W - w) >> 1, y = 24 + ((hgt - h) >> 1);
	box(g, x, y, w, h);
	if (grow < 1) return;
	lines.forEach((l, i) => text(g, l, x + 12, y + 7 + i * 13, { shadow: "#e0a860" }));
	const oy = y + 11 + lines.length * 13, hover = f >= a + 34, click = f >= a + 44 && f < a + 48;
	opts.forEach((o, i) => {
		const ry = oy + i * 14;
		if (i === 0 && hover) {
			R(g, x + 8, ry - 1, w - 16, 14, click ? "#fff3d2" : "#ffe7bd");
			R(g, x + 8, ry - 1, w - 16, 1, "#e9b65b");
			R(g, x + 8, ry + 12, w - 16, 1, "#e9b65b");
		}
		if (i === 0 && hover) for (let k = 0; k < 4; k++) R(g, x + 12 + k, ry + 3 + k, 1, 7 - k * 2, "#c0221a");
		text(g, o, x + 22, ry, { color: i === 0 && hover ? "#5a1408" : "#221122", max: w - 34 });
	});
	const p = inOut(prog(f, a + 12, a + 34));
	spr(g, "cursor", Math.round(lerp(268, x + 30 + width(opts[0]), p)), Math.round(lerp(122, oy + 4, p)) + (click ? 1 : 0));
}

function buy(g, f) {
	const k = prog(f, 126, 196) * TILES, done = Math.floor(k);
	const who = f < 118 ? { x: HOME[0], y: HOME[1], dir: "front" } : f < 126 ? walk(TO_FIELD, f, 118, 126) : f < 196 ? onField(k) : walk(FROM_FIELD, f, 196, 206);
	farm(g, f, {
		crop: (col, row) => (orderOf(col, row) < done ? 0 : -1),
		front: (q) => farmer(q, f, who.x, who.y, f >= 206 ? "front" : who.dir, { step: f >= 118 && f < 206 ? f : undefined, badge: f >= 112 }),
	});
	const spent = 600 * prog(f, 108, 118);
	hud(g, true, 4, gold(1250 - spent), (x, y) => spr(g, "coin", x, y), 8);
	if (f >= 108 && f < 128) text(g, `-${gold(600)}`, 312, 23 + ((f - 108) >> 1), { align: "right", color: "#ffb0a0", outline: "#3b1d08" });
	plaque(g, T.jobs.notes[5], f, hudLeft(gold(1250), 8));
	chat(g, f, [["you", V.plantYou, 10, 44], ["pilot", V.plantPilot, 112, 132]]);
	question(g, f, 52, 108);
}

function water(g, f) {
	const k = prog(f, 52, 152) * TILES, done = Math.floor(k);
	const who = f < 42 ? { x: HOME[0], y: HOME[1], dir: "front" } : f < 52 ? walk(TO_FIELD, f, 42, 52) : f < 152 ? onField(k) : walk(FROM_FIELD, f, 152, 164);
	const working = f >= 52 && f < 152;
	farm(g, f, {
		crop: () => 1,
		wet: (col, row) => f >= 52 && orderOf(col, row) <= done,
		front: (q) => farmer(q, f, who.x, who.y, f >= 164 ? "front" : who.dir, { step: f >= 42 && f < 164 ? f : undefined, can: working, badge: f >= 38 }),
	});
	if (f >= 166 && f < 186) {
		const y = 98 - Math.round(outBack(prog(f, 166, 174)) * 6);
		spr(g, "check", HOME[0] + 6, y, false, 1);
	}
	plaque(g, T.jobs.notes[1], f);
	chat(g, f, [["you", V.waterYou, 8, 32], ["pilot", V.waterPilot, 36, 46], ["pilot", V.waterDone.replace("{n}", TILES), 156, 168]]);
}

const AWAY_START = 52, AWAY_DAY = 20, AWAY_DAYS = 7;
function away(g, f) {
	const on = f >= AWAY_START, d = clamp(Math.floor((f - AWAY_START) / AWAY_DAY), 0, AWAY_DAYS - 1), date = on ? 2 + d : 1;
	const over = f >= AWAY_START + AWAY_DAY * AWAY_DAYS, t = on && !over ? (f - AWAY_START) % AWAY_DAY : over ? 6 : 8;
	const time = !on || over ? undefined : t < 2 ? "dawn" : t < 13 ? undefined : t < 16 ? "dusk" : "night";
	const stage = date < 3 ? 1 : date < 5 ? 2 : date === 5 ? 3 : -1;
	const sweep = prog(t, 2, 12) * TILES, working = on && !over && t >= 2 && t < 12 && date <= 5;
	const fishing = on && date >= 6 && (over || (t >= 2 && t < 15));
	const spot = [POND.x - 6, POND.y + 30];
	farm(g, f, {
		time,
		lights: time === "night",
		crop: (col, row) => (date === 5 && orderOf(col, row) < Math.floor(sweep) ? -1 : stage),
		wet: (col, row) => on && date <= 5 && (t >= 12 || orderOf(col, row) <= Math.floor(sweep)) && t >= 2,
		front: (q) => {
			if (!on) farmer(q, f, ...HOME, "front");
			else if (working) {
				const p = onField(sweep);
				farmer(q, f, p.x, p.y, p.dir, { step: f * 2, can: date < 5, badge: true });
				if (date === 5) for (let i = 0; i < 3; i++) {
					const a = prog((t - 2 + i * 3) % 10, 0, 9);
					spr(q, "parsnip", lerp(p.x - 8, BIN[0] + 7, a), lerp(p.y - 20, BIN[1], a) - Math.sin(a * Math.PI) * 18);
				}
			} else if (fishing) {
				farmer(q, f, ...spot, "right", { badge: true });
				const bob = (f >> 2) % 2, bite = !over && t >= 9 && t < 14;
				for (let i = 0; i < 9; i++) R(q, spot[0] + 5 + i, spot[1] - 9 - i, 1, 1, "#7a4f25");
				for (let i = 0; i < 16; i++) R(q, spot[0] + 14 + Math.round(i * 0.5), spot[1] - 17 + i, 1, 1, "#fff6dc");
				R(q, spot[0] + 21, spot[1] - 2 + bob, 2, 2, "#d9452b");
				if (bite) spr(q, "fish", spot[0] + 18, spot[1] - 12 - Math.round(Math.sin(prog(t, 9, 14) * Math.PI) * 12));
			} else if (time !== "night") farmer(q, f, ...HOME, "front", { badge: true });
		},
	});
	const paid = date > 5 ? 1050 * (date === 6 ? prog(t, 1, 7) : 1) : 0;
	hud(g, true, 4, V.date.replace("{d}", date), (x, y) => {
		if (time === "night") spr(g, "minimoon", x, y);
		else {
			R(g, x + 1, y + 2, 6, 5, "#ffd23e");
			R(g, x + 2, y + 1, 4, 7, "#ffd23e");
		}
	}, 8);
	hud(g, true, 24, gold(650 + paid), (x, y) => spr(g, "coin", x, y), 8);
	if (date === 6 && !over && t >= 1 && t < 16) text(g, `+${gold(1050)}`, 312, 52 - (t >> 1), { align: "right", color: "#b6f28a", outline: "#3b1d08" });
	plaque(g, T.long.notes[0], f, Math.min(hudLeft(V.date.replace("{d}", 8), 8), hudLeft(gold(1700), 8)));
	const end = AWAY_START + AWAY_DAY * AWAY_DAYS;
	chat(g, f, [["you", V.awayYou, 6, 38], ["pilot", V.awayPilot, 42, 52], ["pilot", V.awayDone.replace("{g}", gold(1050)), end + 2, end + 18]]);
}

// The mine: each floor is drawn from its number. [floor, the frame it starts at]
const FLOORS = [[1, 14], [2, 60], [3, 86], [5, 104], [10, 116], [20, 125], [35, 133], [50, 140], [65, 147], [75, 154], [80, 162]];
const CAVES = [
	{ f: ["#6b5a4a", "#75634f", "#5f5042"], wall: "#3e3229", top: "#57463a", dark: "#2a211b" },
	{ f: ["#5a6f8a", "#657b96", "#4f637c"], wall: "#2e3b52", top: "#44546e", dark: "#1f2939" },
	{ f: ["#6a3f4a", "#754852", "#5c3540"], wall: "#3a1f2a", top: "#522c38", dark: "#27131b" },
];
const caves = new Map();
function cave(floor) {
	if (!caves.has(floor)) caves.set(floor, layer(W, H, (g) => {
		const p = CAVES[floor < 40 ? 0 : floor < 80 ? 1 : 2], r = rng(floor * 97 + 5);
		for (let y = 32; y < H; y += 16) for (let x = 0; x < W; x += 16) {
			R(g, x, y, 16, 16, p.f[0]);
			if (r() < 0.5) R(g, x + ((r() * 9) | 0), y + ((r() * 9) | 0), 7, 5, p.f[1]);
			if (r() < 0.4) R(g, x + ((r() * 11) | 0), y + ((r() * 11) | 0), 5, 4, p.f[2]);
			for (let i = 0; i < 3; i++) R(g, x + ((r() * 15) | 0), y + ((r() * 15) | 0), 2, 1, p.f[2]);
		}
		R(g, 0, 0, W, 36, p.wall);
		for (let x = 0; x < W; x += 16) {
			const h = 4 + ((r() * 7) | 0);
			R(g, x, 36, 16, 3, p.dark);
			R(g, x + 2 + ((r() * 6) | 0), 36, 5, h, p.wall);
			R(g, x + ((r() * 12) | 0), 8 + ((r() * 20) | 0), 6, 2, p.top);
			R(g, x + ((r() * 12) | 0), 4 + ((r() * 26) | 0), 3, 1, p.dark);
		}
		R(g, 0, 26, W, 2, p.top);
		const kinds = floor < 40 ? ["rock", "rock", "copper"] : floor < 80 ? ["rock", "copper", "goldore"] : ["rock", "goldore", "gemrock"];
		for (const y of [46, 62, 112]) for (let x = 8; x < W - 16; x += 24) if (r() < 0.45 && !(y === 46 && x < 48)) spr(g, kinds[(r() * 3) | 0], x + ((r() * 6) | 0), y + ((r() * 4) | 0));
		// the way in, on the wall
		R(g, 20, 18, 2, 28, "#7a4f25");
		R(g, 30, 18, 2, 28, "#7a4f25");
		for (let y = 20; y < 46; y += 5) R(g, 20, y, 12, 2, "#b8702e");
		// the way down
		R(g, 270, 86, 22, 14, p.dark);
		R(g, 272, 84, 18, 18, p.dark);
		R(g, 276, 80, 2, 16, "#7a4f25");
		R(g, 285, 80, 2, 16, "#7a4f25");
		for (let y = 83; y < 96; y += 4) R(g, 276, y, 11, 2, "#b8702e");
	}));
	return caves.get(floor);
}
const MINE_Y = 104, ROCKS = [118, 196];
const DARK = layer(W, H, () => {});
/** The dark of the mine, in three steps around a lantern at x,y. */
function lantern(g, x, y) {
	const q = DARK.getContext("2d");
	for (const [alpha, rad] of [[0.34, 78], [0.26, 50]]) {
		q.globalCompositeOperation = "source-over";
		q.clearRect(0, 0, W, H);
		R(q, 0, 0, W, H, `rgba(8,6,20,${alpha})`);
		q.globalCompositeOperation = "destination-out";
		for (let j = -rad; j <= rad; j++) {
			const w = Math.round(Math.sqrt(rad * rad - j * j));
			R(q, Math.round(x) - w, Math.round(y) + j, w * 2, 1, "#000");
		}
		g.drawImage(DARK, 0, 0);
	}
}
function mine(g, f) {
	let i = 0;
	while (i < FLOORS.length - 1 && f >= FLOORS[i + 1][1]) i++;
	const [floor, a] = FLOORS[i], last = i === FLOORS.length - 1, b = last ? a + 18 : FLOORS[i + 1][1];
	const p = f < a ? 0 : prog(f, a, b), kinds = floor < 40 ? ["copper", "rock"] : floor < 80 ? ["goldore", "copper"] : ["gemrock", "goldore"];
	g.drawImage(cave(floor), 0, 0);
	// one floor: walk to a rock, break it, to the next, break it, and down the ladder
	const hitA = p >= 0.22 && p < 0.42, hitB = p >= 0.58 && p < 0.78, goneA = p >= 0.42 || last, goneB = p >= 0.78 || last;
	if (!goneA) spr(g, kinds[0], ROCKS[0], MINE_Y - 13 + (hitA && (f >> 1) % 2 ? 1 : 0));
	if (!goneB) spr(g, kinds[1], ROCKS[1], MINE_Y - 13 + (hitB && (f >> 1) % 2 ? 1 : 0));
	for (const [gone, at, x, kind] of [[goneA, 0.42, ROCKS[0], kinds[0]], [goneB, 0.78, ROCKS[1], kinds[1]]]) {
		const q = prog(p, at, at + 0.16);
		if (!gone || last || q >= 1) continue;
		for (let k = 0; k < 5; k++) R(g, x + 8 + (k - 2) * (3 + q * 9), MINE_Y - 8 - Math.sin(q * Math.PI) * (6 + k * 2), 2, 2, k % 2 ? "#8e889c" : "#5f5a6e");
		if (kind !== "rock") spr(g, kind === "gemrock" ? "gem" : kind === "goldore" ? "coin" : "orebit", x + 4, MINE_Y - 14 - q * 16);
	}
	const bat = FLOORS[i][0] >= 20 && !last ? 150 + Math.sin(f / 3) * 30 : 0;
	if (bat) spr(g, (f >> 1) % 2 ? "bat" : "bat2", bat, 50 + Math.round(Math.cos(f / 4) * 6));
	let lamp = [250, MINE_Y];
	if (f < a) {
		// climbing down the way in
		lamp = [26, lerp(40, 60, prog(f, 2, a))];
		farmer(g, f, ...lamp, "back", { step: f, badge: true });
	} else if (last) farmer(g, f, 250, MINE_Y, "front", { badge: true });
	else {
		const x = p < 0.22 ? lerp(34, ROCKS[0] - 8, p / 0.22) : p < 0.42 ? ROCKS[0] - 8 : p < 0.58 ? lerp(ROCKS[0] - 8, ROCKS[1] - 8, (p - 0.42) / 0.16) : p < 0.78 ? ROCKS[1] - 8 : lerp(ROCKS[1] - 8, 281, (p - 0.78) / 0.17);
		const y = p < 0.1 ? lerp(60, MINE_Y, p / 0.1) : p > 0.93 ? lerp(MINE_Y, 96, (p - 0.93) / 0.07) : MINE_Y;
		const hit = hitA || hitB;
		lamp = [Math.min(x, 281), y];
		if (p < 0.97) farmer(g, f, Math.min(x, 281), y, p < 0.1 ? "front" : "right", { step: hit ? undefined : f * 2, pick: hit ? ((f >> 1) % 2 ? "down" : "up") : undefined, badge: true });
	}
	lantern(g, lamp[0], lamp[1] - 8);
	if (f >= a && f < a + 2 && i > 0) R(g, 0, 0, W, H, "rgba(0,0,0,.5)");
	const ore = Math.round(46 * prog(f, FLOORS[0][1] + 18, FLOORS[FLOORS.length - 1][1]));
	hud(g, false, 4, `×${ore}`, (x, y) => spr(g, "orebit", x, y), 8);
	const shown = last ? 80 : Math.round(lerp(floor, FLOORS[i + 1][0], i >= 3 ? p : 0));
	hud(g, true, 4, V.floor.replace("{n}", shown));
	plaque(g, T.long.notes[2], f, hudLeft(V.floor.replace("{n}", 80)), 4 + width("×46") + 24);
	const end = FLOORS[FLOORS.length - 1][1];
	chat(g, f, [["you", T.long.notes[2].say, 6, 30], ["pilot", V.minePilot, 36, 56], ["pilot", V.mineDone.replace("{n}", 46), end + 4, end + 22]]);
}

const LETTER_ICONS = ["parsnip", "sprout", "pick", "coin"];
function letter(g, f) {
	const time = f < 28 ? "night" : f < 40 ? "dawn" : undefined;
	farm(g, f, { time, lights: f < 28, crop: () => 1, flag: f >= 40 });
	if (f < 28) {
		spr(g, "moon", 296, 6);
		for (let i = 0; i < 3; i++) if ((f >> 3) % 4 > i) text(g, "z", 96 + i * 7, 22 - i * 7, { color: "#fff6dc" });
	}
	if (f >= 40 && f < 58) {
		const y = MAILBOX[1] - 18 - Math.round(Math.abs(Math.sin((f - 40) / 4)) * 5);
		R(g, MAILBOX[0] + 4, y, 7, 12, "#3b2313");
		R(g, MAILBOX[0] + 5, y + 1, 5, 10, "#ffd23e");
		text(g, "!", MAILBOX[0] + 6, y, { color: "#c0221a" });
	}
	plaque(g, T.long.notes[4], f);
	const p = outBack(prog(f, 56, 70));
	if (f < 56) return;
	const x = 36, w = 248, h = Math.round(144 * clamp(p, 0, 1.03)), y = 30;
	R(g, 0, 0, W, H, `rgba(0,0,0,${0.3 * prog(f, 56, 62)})`);
	pinned(g, x, y, w, h);
	if (f < 70) return;
	text(g, typed([V.letterHead], prog(f, 70, 80))[0] ?? "", x + 14, y + 10, { font: "head", color: "#5a1408", shadow: "#e9c48a" });
	R(g, x + 12, y + 28, w - 24, 1, "#c9a46a");
	R(g, x + w - 29, y + 6, 17, 17, "#c0221a");
	R(g, x + w - 28, y + 7, 15, 15, "#fdf0c6");
	spr(g, "botface", x + w - 26, y + 10);
	V.letterLines.forEach((line, i) => {
		const a = 84 + i * 15;
		if (f < a) return;
		spr(g, LETTER_ICONS[i], x + 12, y + 33 + i * 19, false, LETTER_ICONS[i] === "coin" ? 2 : 1);
		text(g, typed([line], prog(f, a, a + 12))[0] ?? "", x + 34, y + 35 + i * 19, { max: w - 46 });
	});
	if (f >= 146) {
		text(g, V.letterSign, x + w - 36, y + 118, { align: "right", color: "#6b4423" });
		spr(g, "bot", x + w - 30, y + 110 - (f < 152 ? 152 - f : 0));
	}
}

function end(g, f) {
	g.drawImage(WALL, 0, 0);
	sign(g, 160, 12, T.sign.tagline);
	const y = 100 + Math.round((1 - outBack(prog(f, 8, 22))) * 90), w = Math.max(width(V.free), width(V.url)) + 36, x = (W - w) >> 1;
	pinned(g, x, y, w, 44);
	text(g, V.free, 160, y + 8, { align: "center", color: "#5a1408" });
	text(g, V.url, 160, y + 23, { align: "center", color: "#2f7d32" });
	const hop = Math.round(Math.abs(Math.sin(f / 7)) * 6);
	spr(g, "bot", 20, 126 - hop, false, 2);
	spr(g, "star", 264, 110 + ((f >> 3) % 2) * 2, false, 2);
	[[36, 104], [300, 96], [246, 152], [70, 166]].forEach(([sx, sy], k) => {
		if (((f >> 2) + k) % 4 < 2) {
			R(g, sx, sy - 2, 1, 5, "#ffe27a");
			R(g, sx - 2, sy, 5, 1, "#ffe27a");
		}
	});
}

// ---------- the film: the scenes in order, with a tiled wipe between them
const SCENES = [[title, 100], [ask, 172], [buy, 220], [water, 198], [away, 252], [mine, 234], [letter, 212], [end, 120]];
const FRAMES = SCENES.reduce((a, s) => a + s[1], 0);
/** The picture the page shows before the video plays: the watering, half done. */
const POSTER = SCENES.slice(0, 3).reduce((a, s) => a + s[1], 0) + 104;
const WIPE = 7;
function wipe(g, p) {
	for (let y = 0; y < H; y += 16) for (let x = 0; x < W; x += 16) {
		const s = Math.round(clamp(p * 1.7 - ((x / 16 + y / 16) / 31) * 0.7) * 16);
		if (s > 0) R(g, x + 8 - (s >> 1), y + 8 - (s >> 1), s, s, "#3b1d08");
	}
}
function draw(i) {
	let f = ((i % FRAMES) + FRAMES) % FRAMES;
	for (const [scene, n] of SCENES) {
		if (f < n) {
			c.clearRect(0, 0, W, H);
			scene(c, f, n);
			if (f < WIPE) wipe(c, 1 - f / WIPE);
			if (f >= n - WIPE) wipe(c, (f - (n - WIPE) + 1) / WIPE);
			return;
		}
		f -= n;
	}
}
function still(i, zoom = 1) {
	draw(i);
	const k = zoom === 1 ? cv : layer(W * zoom, H * zoom, (g) => g.drawImage(cv, 0, 0, W * zoom, H * zoom));
	return k.toDataURL("image/png").slice(22);
}
function sheet(frames, cols = 4, zoom = 1) {
	const rows = Math.ceil(frames.length / cols), w = W * zoom, h = H * zoom;
	return layer(cols * (w + 4), rows * (h + 4), (g) => {
		R(g, 0, 0, cols * (w + 4), rows * (h + 4), "#000");
		frames.forEach((fr, k) => {
			draw(fr);
			g.drawImage(cv, (k % cols) * (w + 4), Math.floor(k / cols) * (h + 4), w, h);
		});
	}).toDataURL("image/png").slice(22);
}
c.imageSmoothingEnabled = false;
const ready = Promise.all(Object.values(FONTS).map((f) => document.fonts.load(f.css, "StardewPilot 春 Весна"))).then(() => document.fonts.ready);
