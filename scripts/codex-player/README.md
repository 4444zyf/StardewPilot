# Codex player harness

Lets an outside agent (OpenAI Codex in the 2026-11-28 run) play through the mod's bridge tools, with the game clock
held while it thinks. See [the playtest report](../../docs/2026-11-28-codex-50-day-playtest.md).

- `keeper.ts`: stays connected to the bridge and reports the agent as busy, so the mod holds the clock between jobs.
  Run it once, in the background, while the game runs.
- `pilot.ts`: one tool call from the shell: `node pilot.ts tools`, `node pilot.ts get_status`,
  `node pilot.ts walk_to '{"location":"Town"}'`.
- `guard.sh`: restarts the game (`scripts/restart-game.sh`) or the keeper if either dies. Stop it before stopping the game.
- `PLAYBOOK.md`: the player's rules and the failure-log format.

The mod config for a run: `Launcher.Enabled` false (no pi copilot), `SelfPlay.Unattended` and
`Autopilot.FullSelfPlay` true, `Routines.StartThemselves` false; then turn self-play on once with
`node pilot.ts set_self_play '{"enabled":true,"goal":"..."}'`. The harness files live under the `codex` directory in
`$STARDEWPILOT_TESTBED` (default `$HOME/.local/share/stardewpilot-testbed`).
