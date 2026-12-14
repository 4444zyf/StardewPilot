/* For Cloudflare Pages only: answers partial requests ("Range: bytes=0-1") for the video tour.
   Pages answers a ranged request for a static file with the whole file, and Safari will not play a video without
   partial answers. website/build.ts copies this to dist/_worker.js and routes only /assets/video/* to it; every other
   path stays a plain static file. On a host that answers ranges by itself, this file is not needed. */
export default {
	async fetch(request, env) {
		const res = await env.ASSETS.fetch(request);
		const range = /^bytes=(\d*)-(\d*)$/.exec(request.headers.get("Range")?.trim() ?? "");
		if (request.method !== "GET" || res.status !== 200 || !range || (range[1] === "" && range[2] === "")) {
			const whole = new Response(res.body, res);
			if (res.status === 200) whole.headers.set("Accept-Ranges", "bytes");
			return whole;
		}
		const bytes = await res.arrayBuffer(), size = bytes.byteLength;
		// "bytes=-500" is the last 500 bytes; "bytes=500-" is from 500 to the end.
		const start = range[1] === "" ? Math.max(0, size - Number(range[2])) : Number(range[1]);
		const end = range[1] === "" || range[2] === "" ? size - 1 : Math.min(Number(range[2]), size - 1);
		const headers = new Headers(res.headers);
		headers.set("Accept-Ranges", "bytes");
		if (start > end || start >= size) {
			headers.set("Content-Range", `bytes */${size}`);
			headers.delete("Content-Length");
			return new Response(null, { status: 416, headers });
		}
		headers.set("Content-Range", `bytes ${start}-${end}/${size}`);
		headers.set("Content-Length", String(end - start + 1));
		return new Response(bytes.slice(start, end + 1), { status: 206, headers });
	},
};
