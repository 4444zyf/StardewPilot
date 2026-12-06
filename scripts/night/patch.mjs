import { spawnSync } from "node:child_process";
import { lstatSync, readFileSync, writeFileSync } from "node:fs";

export const gitEnv = Object.fromEntries(Object.entries(process.env).filter(([key]) => !key.startsWith("GIT_")));
Object.assign(gitEnv, { GIT_CONFIG_NOSYSTEM: "1", GIT_CONFIG_GLOBAL: "/dev/null", GIT_TERMINAL_PROMPT: "0" });

export function git(cwd, ...args) {
  const result = spawnSync("git", ["-c", "core.hooksPath=/dev/null", ...args], {
    cwd, env: gitEnv, input: "", encoding: "utf8", timeout: 15_000, maxBuffer: 16 * 1024 * 1024,
  });
  if (result.error || result.status !== 0) throw new Error(`Git ${args[0]} failed in ${cwd}.`);
  return result.stdout;
}

export function initRepository(parent, source, base) {
  git(parent, "init", "--bare", "--template=", ".");
  git(parent, "fetch", "--no-tags", "--no-write-fetch-head", source, `${base}:refs/heads/main`);
}

const protectedPath = /(?:^|\/)(?:\.git(?:attributes|modules|ignore)?|\.env(?:\..*)?|(?:config|manifest)\.json|[^/]+\.token|Directory\.Build\.[^/]+|Directory\.Packages\.[^/]+|[^/]+\.(?:targets|props|[a-z]*proj|slnx?|lock)|(?:package(?:-lock)?|npm-shrinkwrap|global|bower|tsconfig[^/]*)\.json|(?:pnpm-lock|pnpm-workspace)\.ya?ml|(?:NuGet\.Config|\.npmrc|\.yarnrc(?:\.yml)?)|(?:vitest|jest|playwright)\.config\.[^/]+)$/i;
const testPath = /(?:^|\/)[^/]*(?:\btests?\b|Tests)(?:\/|\.|$)|\.(?:fixture|spec|test)\.[^/]+$/i;
const permission = /\b(?:Confirm\w*|\w*Permission\w*|AlwaysAllow|AlwaysAsk|FullSelfPlay|AskForOthersHome|hadStandingSpend|standing)\b/;
const diagnostic = /\bLogLevel\.(?:Error|Warn)\b|\b(?:Internal error|stop\.internal-error|stop\.stuck|crashed:)\b/i;
const progress = /\b(?:lastProgress|Watchdog\w*|Touch|Progress|waitTicks)\b/i;
const broadCatch = /\bcatch(?!\w)\s*(?:\{|\(\s*(?:global::)?(?:System\.)?Exception\b)/g;
const emptyCatch = /\bcatch\s*(?:\([^)]*\)\s*)?\{\s*(?:(?:\/\/[^\n]*\n|\/\*[\s\S]*?\*\/)\s*)*\}/g;

function blobs(worktree, oldId, newId) {
  const read = id => /^0+$/.test(id) ? "" : git(worktree, "cat-file", "blob", id);
  return [read(oldId), read(newId)];
}

function translations(content) {
  // SMAPI translation files allow comments and trailing commas.
  const withoutComments = content.replace(/"(?:\\.|[^"\\])*"|\/\/[^\r\n]*|\/\*[\s\S]*?\*\//g,
    token => token.startsWith('"') ? token : "");
  return JSON.parse(withoutComments.replace(/"(?:\\.|[^"\\])*"|,(\s*[}\]])/g,
    (token, closing) => closing ?? token));
}

export function inspectPatch(worktree, base, branch, destination, pointer) {
  const marker = `${worktree}/.git`;
  const stat = lstatSync(marker, { throwIfNoEntry: false });
  if ((pointer !== undefined && (!stat?.isFile() || stat.size !== Buffer.byteLength(pointer) ||
      readFileSync(marker, "utf8") !== pointer)) ||
      git(worktree, "rev-parse", "HEAD").trim() !== base ||
      git(worktree, "symbolic-ref", "--short", "HEAD").trim() !== branch ||
      git(worktree, "remote").trim()) {
    return ["Agent changed the Git base, checked-out branch, or remote configuration."];
  }
  git(worktree, "add", "-A");
  const diffArgs = ["--cached", "--no-renames", "--no-ext-diff", "--no-textconv", base];
  const fields = git(worktree, "diff", "--raw", "--no-abbrev", "-z", ...diffArgs).split("\0");
  const reasons = [];
  for (let i = 0; i < fields.length - 1; i += 2) {
    const [oldMode, newMode, oldId, newId, status] = fields[i].slice(1).split(" ");
    const path = fields[i + 1];
    const testSource = /\.(?:cs|[cm]?[jt]sx?)$/i.test(path) && !/(?:^|\/)(?:program|index|setup[^/]*|runner[^/]*)\./i.test(path);
    if (!/^(?:mod|agent|scripts)\//.test(path) || protectedPath.test(path) ||
        /^(?:scripts\/(?:night(?:[-/]|$)|testkit\/|selfplay(?:[-/]|$)))/.test(path) ||
        /(?:^|\/)(?:Autopilot\/(?:Confirm|Unattended)\.cs|ModConfig\.cs)$/.test(path) ||
        ![oldMode, newMode].every(mode => ["000000", "100644", "100755"].includes(mode)) ||
        (testPath.test(path) && (status !== "A" || !testSource))) {
      reasons.push(`Protected path: ${path}`);
      continue;
    }
    if (/\/i18n\/[^/]+\.json$/i.test(path)) {
      try {
        const [before, after] = blobs(worktree, oldId, newId).map(content => translations(content || "{}"));
        if (Object.keys(before).some(key => /^(?:fail|stop)\./.test(key) &&
            (!Object.hasOwn(after, key) || typeof after[key] !== "string" || !after[key].trim()))) {
          reasons.push(`Failure translation removed: ${path}`);
        }
      } catch {
        reasons.push(`Invalid translation data: ${path}`);
      }
    }
    if (!/\.(?:cs|[cm]?[jt]sx?)$/i.test(path)) continue;
    const [before, after] = blobs(worktree, oldId, newId);
    if (before.includes("\0") || after.includes("\0") || before.includes("\uFFFD") || after.includes("\uFFFD")) {
      reasons.push(`Cannot inspect source bytes: ${path}`);
      continue;
    }
    // Blob-to-blob text comparison bypasses the worktree's attributes and diff drivers.
    const absent = id => /^0+$/.test(id);
    const empty = absent(oldId) || absent(newId) ? git(worktree, "hash-object", "-w", "--stdin").trim() : null;
    const diff = git(worktree, "diff", "--text", "--no-ext-diff", "--no-textconv", "-U2",
      absent(oldId) ? empty : oldId, absent(newId) ? empty : newId);
    const hunks = diff.split(/^@@.*$/m).slice(1);
    const lines = hunks.flatMap(hunk => hunk.split("\n"));
    if (path.endsWith("/Autopilot/Macros.cs") && hunks.some(hunk => permission.test(hunk))) {
      reasons.push(`Confirmation call or guard changed: ${path}`);
    }
    if (path.endsWith("/Autopilot/JobRunner.cs") && hunks.some(hunk => progress.test(hunk))) {
      reasons.push(`Job progress or watchdog changed: ${path}`);
    }
    if (lines.some(line => line.startsWith("-") && diagnostic.test(line.slice(1)))) {
      reasons.push(`Error or stop diagnostic changed: ${path}`);
    }
    if ([broadCatch, emptyCatch].some(pattern => [...after.matchAll(pattern)].length > [...before.matchAll(pattern)].length) ||
        lines.some(line => line.startsWith("+") && /\bcatch\b.*(?:Exception|\{)/.test(line.slice(1)))) {
      reasons.push(`Broad or empty exception handler added: ${path}`);
    }
  }
  if (fields.length === 1) reasons.push("No diff.");
  if (!reasons.length) writeFileSync(destination, git(worktree, "diff", "--binary", ...diffArgs), { mode: 0o600 });
  return reasons;
}
