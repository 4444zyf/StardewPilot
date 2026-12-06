# Unattended self-play

Run from the repository with Node 22.19+, Python 3, Linux `flock`, and SMAPI. Close the game first. Pi needs a model signed in through the copilot settings page. Codex needs a signed-in `codex` CLI.

```sh
scripts/selfplay-run --save Test_454395324 --days 3 --player pi \
  --model provider/model --goal "Finish the fall bundles" --dry-run

scripts/selfplay-league --save Test_454395324 \
  --save-path /path/to/fall-2-save-folder --memory /path/to/fall-2-memory-folder \
  --entry pi:provider/model --entry codex:MODEL --goal "Finish the fall bundles" --dry-run
```

Remove `--dry-run` to play. A league defaults to 28 days per repeat and three repeats per entry. Set `--days` for a shorter league and `--repeats N` for more repeats. Use `--repeats 1` for a single sample without verdicts. The league copies the starting save and memory once for all entries. Include the campaign in that starting memory to compare progress toward the same target.

Use `--out` to name the league folder. Run `scripts/selfplay-league --resume LEAGUE_DIR` to continue an interrupted private repeat or start the next repeat. The league reads `league.json` and rebuilds `table.md` from completed results. The table includes campaign progress or finish dates and repeat ranges. The verdict requires the worst repeat to beat the other entry's best repeat on the stated metric.

Give each entry its own goal and label with quoted JSON, for example `--entry '{"label":"Mining","player":"pi","model":"provider/model","goal":"Mine for ore today"}'`. The global `--goal` still applies to entries with no goal.

To compare preinstalled builds, use `--profile shared` and pass entries as JSON. For example, use `--entry '{"label":"build A","player":"pi","model":"provider/model","gameDir":"/path/to/game A"}'`. An interrupted shared repeat cannot use runner resume.

## Profiles and inputs

- Both commands default to a private profile. They build StardewPilot from the working tree in Release with deployment disabled and stage it in `RUN_DIR/private/mods`. Other installed mods are copied there too. Pass `--testkit` to include the installed TestKit.
- Private saves and SMAPI logs live in `RUN_DIR/private/config/StardewValley`. StardewPilot's config and memory live in `RUN_DIR/private/mods/StardewPilot`. Its wrapper settings and bridge file live in `RUN_DIR/private/config/StardewPilot`. Bubblewrap makes the game install read-only and mounts the pi sign-in files read-only under `RUN_DIR/private/pi`. The runner checks hashes of the real Saves and the installed StardewPilot directory before and after play.
- A private run defaults to the Steam-free game under `$STARDEWPILOT_TESTBED/six-fixes/game`. The testbed defaults to `$HOME/.local/share/stardewpilot-testbed`. Use `--game-dir` or `GAME_DIR` to select a different Steam-free copy. The runner starts a private Xvnc display. Use `--display` for an existing display. Private play requires Bubblewrap and uses the existing `linux-sandbox` profile if the default namespace is unavailable. A runner-owned display requires Xtigervnc, xauth and xdpyinfo.
- For tests, `STARDEWPILOT_GAME_DIR` and `STARDEWPILOT_SAVES_DIR` stand in for the player's own install and Saves folder, for the runner and Other You alike. Point them at a sandbox copy to try Other You without touching the real game.
- `--profile shared` uses the installed game and the active XDG profile. The installed mod must write the memory commit marker for the runner to archive days. `--display` or `DISPLAY` selects X11, defaulting to `:1`. `--smapi-log` or `SMAPI_LOG` selects the log to collect. The runner restores the settings it temporarily changes in shared mode.
- `--saves-dir` or `SAVES_DIR` selects the source directory. Use `--save-path` to select a specific backup folder. A save from the active profile uses the installed farm memory by default. With a backup, use `--memory PATH` or `--empty-memory`. The default for backups named `NAME-SUFFIX` is a sibling `data-SUFFIX` directory. For other names, it is a sibling `memory` directory. `--memory` accepts a farm directory, an enclosing backup directory, a `player-ID` directory, or a kept Other You morning's `memory` directory.
- Ordinary new runs remove files dated on or after their starting morning from the memory copy. Undated notes and habits are kept. Other You and resume use the archived morning memory as copied. Full self-play is the default. `--permissions configured` uses the mod's `AlwaysAllow` settings. With no `--goal`, the run uses the copied memory's standing goal.
- For a trusted executable use `--player outside --player-command 'your-command'`. It runs in the output folder and can call `"$SELFPLAY_PILOT" tools` or `"$SELFPLAY_PILOT" TOOL '{"argument":"value"}'`. Make one call at a time. The runner holds the clock between jobs. The executable can write a run-wide token total as `{"tokens":123}` to `$SELFPLAY_USAGE`.

## Results, resume, and recording

Runs default to three days and 180 wall-clock minutes. `--requests N` counts observed model requests for pi and pilot bridge calls for outside players. Pi reports after model responses, so in-flight requests can exceed the cap. Time and request stops can end a day before it saves.

Each run writes `result.json`, day records and available facts and timelines under `days/`, morning saves and matching memory under `snapshots/`, and a SMAPI log per game start. Gold at the day limit includes overnight shipping. Farm-purchase gold includes backpack, building, and tool upgrades recorded in saved daily facts. The league marks missing prices and missing backpack-stop counters as incomplete. Older day records can also lack collapse or bedtime information. Check `environmentWarnings` for audio and Steam warnings from SMAPI.

```sh
scripts/selfplay-run --resume RUN_DIR --dry-run
scripts/selfplay-run --resume RUN_DIR
```

Resume restores the latest complete save and memory pair of a private run, then appends to the same run folder. After the initial archive, the runner publishes a morning only when the mod's `.committed` marker matches the save date. Resume rejects symlinks in the run tree. Archives created by older builds may lack markers and need a new run. It uses the original day target, a fresh wall-clock allowance, and the remaining request budget. It checks the staged DLL, the model, and, on a live resume, a fresh Release build. Play after the last saved morning is discarded. The launcher recovers interrupted children and settings where possible. Use `scripts/selfplay-run --recover` for old shared settings journals.

Pass `--record` to capture the runner-owned display at 10 fps. The runner refuses to record a display supplied with `--display`. Install `imageio-ffmpeg` in the testbed's `tools-venv`. Each game start writes `recording-N.mp4` and `recording-N.start.json`.

```sh
scripts/reel RUN_DIR [--date Y2-fall-03] [--out FILE]
scripts/reel RUN_DIR [--date Y2-fall-03] --clips
```

The reel defaults to the latest available timeline. It drops the time when the agent holds the game clock, runs the early part of jobs at 6×, and captions job ends at normal speed. If the completed timeline has under a minute of usable footage, it holds the last frame to reach a minute. Failure clips cover up to 30 seconds on each side of each failed or partial job, limited by the recording. Reels and clips go in the run folder by default. `clips.json` maps recorded failure events to files. Night shift also renders and links clips for its selected failures when a recording covers them.

## Other You and old run copies

```sh
scripts/other-you --dry-run
scripts/other-you [--save NAME] [--date Y2-fall-03] [--model PROVIDER/MODEL]
scripts/selfplay/leftovers.mjs --list --manifest leftovers.json
scripts/selfplay/leftovers.mjs --delete --manifest leftovers.json --yes
```

Other You requires a kept morning, committed single-player facts, and a real save dated after the replay day. Close SMAPI before running it. It uses the configured permissions and model, and stores its replay and log under `runs/other-you/DATE/`. It locks the hand-off path and publishes only if the comparison file is absent. An interrupted invocation releases its lock, and the next invocation reports the stale owner. Other You removes the kept morning after publication unless a pending fork still needs it. A dry run validates the inputs without writing files.

The leftover manifest lists old `Selfplay*` and `Recheck*` save and memory paths, sizes, modification times, and directory listing hashes. Review the manifest before passing it to `--delete --yes`. Deletion skips entries that have changed, moved, or become symlinks. Steam Cloud may sync save deletions.

## What If

Ask the copilot to try two choices for the next morning. Sleep through to that morning and close SMAPI, then run from the checkout.

```sh
scripts/what-if --dry-run
scripts/what-if [--save NAME] [--model PROVIDER/MODEL] [--repeats 1|3] [--requests N] [--minutes N]
```

Use `--save` if multiple farms have pending questions. Each branch plays one private game day with full permissions. Pass `--model` to override the configured Pi model. Request and minute limits apply to each repeat. One repeat per branch costs about 2–4M tokens and 45–60 minutes in total. Three cost about 6–13M tokens and 2.5–3 hours. Two repeats are refused because equally good branches would show a winner by chance about one time in three.

If interrupted, rerun with only the same save selection to resume with the recorded settings. Results are under `runs/what-if/SAVE/DATE/QUESTION_ID/`. The script leaves the kept morning and writes the comparison to the farm's `whatif/DATE.json`. The letter reports gold and holdings changes separately. For three repeats, the lowest sum of gold change (including shipping), farm purchase costs and holdings change must beat the other branch's highest sum to name a winner.
