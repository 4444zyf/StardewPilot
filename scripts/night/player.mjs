import { spawnSync } from "node:child_process";
import { readJson } from "../selfplay/files.mjs";

const { NIGHT_PLAN, NIGHT_NODE, NIGHT_TK, SELFPLAY_COPY_NAME, SELFPLAY_PILOT } = process.env;
for (const step of readJson(NIGHT_PLAN).steps) {
  const args = step.fixture ? [NIGHT_TK, [step.fixture]] : [NIGHT_NODE, [SELFPLAY_PILOT, step.tool, JSON.stringify(step.args)]];
  const child = spawnSync(...args, { env: { ...process.env, NIGHT_SAVE_ID: SELFPLAY_COPY_NAME }, stdio: "inherit", timeout: 270_000 });
  if (child.status !== 0) {
    process.exitCode = 1;
    break;
  }
}
