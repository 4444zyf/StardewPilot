import assert from "node:assert/strict";
import test from "node:test";
import { fitGameWindow } from "./private.mjs";

test("waits for the Stardew window and fits it to the private display", () => {
  const env = { DISPLAY: ":90" };
  const calls = [];
  const run = (file, args, options) => {
    assert.equal(file, "xdotool");
    assert.equal(options.env, env);
    calls.push(args);
    if (calls.length === 1) return { status: 1, stdout: "" };
    if (calls.length === 2) return { status: 0, stdout: "1048576\n" };
    return { status: 0 };
  };
  assert.equal(fitGameWindow(env, run), false);
  assert.equal(calls.length, 1);
  assert.equal(fitGameWindow(env, run), true);
  assert.deepEqual(calls, [
    ["search", "--onlyvisible", "--name", "^Stardew Valley 1"],
    ["search", "--onlyvisible", "--name", "^Stardew Valley 1"],
    ["windowmove", "1048576", "0", "0", "windowsize", "--sync", "1048576", "1280", "720"],
  ]);
});
