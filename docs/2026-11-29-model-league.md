# StardewPilot model league

## Setup

The league ran the installed StardewPilot 0.4.1 build in Stardew Valley 1.6.15, build 24356, with SMAPI 4.5.2 on display `:1`. Pi used the configured default `qwen-token-plan-cn/qwen4-max` and the Flash-tier `qwen-token-plan-cn/qwen3.8-flash` from the same provider. The deployed DLL's SHA-256 was `8a15455a48f8433328d2124efed927f97549ecf1fbf1d203058d971678822b2c`. [SMAPI startup](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/entry-1-run-1/SMAPI-1.txt)

Each repeat started with 24,353g and the same Year 2 Fall 2 morning and farm memory. It played Fall 2 and Fall 3 and stopped after saving Fall 4. The standing goal was "Earn as much gold as possible by the end of Fall 3, and keep the animals and crops tended each day." [Save backup](/home/sebastian/.local/share/stardewpilot-testbed/save-backup/Test_454395324-fall2-before-codex) · [Memory backup](/home/sebastian/.local/share/stardewpilot-testbed/save-backup/data-fall2-before-codex)

The runner enabled unattended play and full self-play, which grants standing permission to ship, sell, spend, gift, and trash. Both models used the installed 120-request daily budget, unlimited daily tokens, the 6pm early-bed threshold, and the unattended `store` make-room policy. The runner paused the clock while Pi thought and used its default 180-minute limit per repeat. [Runner options](/home/sebastian/projects/StardewPilot/scripts/selfplay/options.mjs) · [First run result](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/entry-1-run-1/result.json)

```sh
scripts/selfplay-league --save Test_454395324 \
	--save-path /home/sebastian/.local/share/stardewpilot-testbed/save-backup/Test_454395324-fall2-before-codex \
	--memory /home/sebastian/.local/share/stardewpilot-testbed/save-backup/data-fall2-before-codex \
	--days 2 --display :1 --permissions full \
	--entry pi:qwen-token-plan-cn/qwen4-max \
	--entry pi:qwen-token-plan-cn/qwen3.8-flash \
	--goal 'Earn as much gold as possible by the end of Fall 3, and keep the animals and crops tended each day.' \
	--out runs/league-2026-11-29
```

## Results

| Entry | Run | Stop | Days | End gold | Farm purchases (g) | End gold + purchases | Failed/day | Partial/day | Backpack stops / 100 gathering jobs | Collapses | Early beds | Requests/day | Tokens/day | Weather / luck |
| --- | --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| pi:qwen-token-plan-cn/qwen4-max | [1](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/entry-1-run-1/result.json) | day-limit | 2/2 | 27931 | 0 | 27931 | 0.50 | 1.00 | 0.00 | 0 | 0 | 31.00 (model) | 989219.50 | Y2-fall-02: Wind / 0<br>Y2-fall-03: Wind / -0.034 |
| pi:qwen-token-plan-cn/qwen4-max | [2](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/entry-1-run-2/result.json) | day-limit | 2/2 | 24328 | 0 | 24328 | 1.50 | 3.00 | 0.00 | 0 | 0 | 35.00 (model) | 1063160.00 | Y2-fall-02: Wind / 0<br>Y2-fall-03: Wind / -0.034 |
| pi:qwen-token-plan-cn/qwen3.8-flash | [1](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/entry-2-run-1/result.json) | day-limit | 2/2 | 24544 | 0 | 24544 | 0.50 | 2.50 | 0.00 | 0 | 0 | 35.00 (model) | 919031.50 | Y2-fall-02: Wind / 0<br>Y2-fall-03: Wind / -0.034 |
| pi:qwen-token-plan-cn/qwen3.8-flash | [2](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/entry-2-run-2/result.json) | day-limit | 2/2 | 23698 | 0 | 23698 | 2.00 | 3.00 | 0.00 | 0 | 0 | 37.50 (model) | 1118745.00 | Y2-fall-02: Wind / 0<br>Y2-fall-03: Wind / -0.034 |

Each repeat stopped at the same saved morning. Gold includes overnight shipping. The game started once per official repeat. [Generated league table](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/table.md)

### Daily records

| Entry | Run | Fall day | Weather | Luck | Failed | Partial | Requests | Tokens |
| --- | ---: | ---: | --- | ---: | ---: | ---: | ---: | ---: |
| qwen4-max | 1 | [2](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/entry-1-run-1/days/Y2-fall-02.json) | Wind | +0.000 | 1 | 2 | 32 | 1,228,442 |
| qwen4-max | 1 | [3](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/entry-1-run-1/days/Y2-fall-03.json) | Wind | -0.034 | 0 | 0 | 30 | 749,997 |
| qwen4-max | 2 | [2](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/entry-1-run-2/days/Y2-fall-02.json) | Wind | +0.000 | 2 | 4 | 40 | 1,184,694 |
| qwen4-max | 2 | [3](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/entry-1-run-2/days/Y2-fall-03.json) | Wind | -0.034 | 1 | 2 | 30 | 941,626 |
| qwen3.8-flash | 1 | [2](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/entry-2-run-1/days/Y2-fall-02.json) | Wind | +0.000 | 1 | 3 | 37 | 981,551 |
| qwen3.8-flash | 1 | [3](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/entry-2-run-1/days/Y2-fall-03.json) | Wind | -0.034 | 0 | 2 | 33 | 856,512 |
| qwen3.8-flash | 2 | [2](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/entry-2-run-2/days/Y2-fall-02.json) | Wind | +0.000 | 3 | 3 | 37 | 1,141,366 |
| qwen3.8-flash | 2 | [3](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/entry-2-run-2/days/Y2-fall-03.json) | Wind | -0.034 | 1 | 3 | 38 | 1,096,124 |

### Repeat variation

Max's **3,603g** repeat gap exceeded both same-repeat gaps between models, which were **3,387g** and **630g**. Flash's own repeats differed by **846g**. Flash repeat 1 finished 216g above Max repeat 2, so the two models' observed ranges overlap.

Both Max repeats spent 2,400g on seeds. Repeat 1 shipped 5,978g across the two days, and repeat 2 shipped 2,375g. The entire 3,603g difference came from shipping. Flash repeat 1 spent 480g less on seeds and shipped 366g more than Flash repeat 2. All eight played days used the same weather and luck for their respective dates. [Max repeat 1 day records](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/entry-1-run-1/days) · [Max repeat 2 day records](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/entry-1-run-2/days) · [Flash repeat 1 day records](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/entry-2-run-1/days) · [Flash repeat 2 day records](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/entry-2-run-2/days)

Flash used the fewest recorded tokens in repeat 1 and the most in repeat 2. The job and usage columns reflect the games each model played, including different routes and job counts. The day records use the in-game date when each response or job was counted. The session audit also captures responses after bed.

## Runner and environment

Steam and SMAPI both exited during the preliminary Fall 2 attempt. The log ends during `water_crops` without a StardewPilot exception. The runner restarted SMAPI and continued from the last save, but the next start could not load Steam. I interrupted that attempt, restarted Steam on `:1`, and reran the league from the source backups. The cause of the process exits is unknown. [Interrupted result](/home/sebastian/.local/share/stardewpilot-testbed/league-audit.UvFb66/interrupted-league/entry-1-run-1/result.json) · [Last action before exit](/home/sebastian/.local/share/stardewpilot-testbed/league-audit.UvFb66/interrupted-league/entry-1-run-1/SMAPI-1.txt:284) · [Steam error after recovery](/home/sebastian/.local/share/stardewpilot-testbed/league-audit.UvFb66/interrupted-league/entry-1-run-1/SMAPI-2.txt:53)

All four official repeats reached the day limit with one SMAPI start per repeat. Steam signed in on every official start. OpenAL reported that it could not initialize the audio device. The runner scripts required no edits. [Runner log](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/runner.log) · [OpenAL warning](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/entry-1-run-1/SMAPI-1.txt:7)

## Mod bugs

### Planting selects plots that already have crops

On Fall 2, harvest the wheat, buy ten Cranberry Seeds, and call `plant_seeds {"seeds":"Cranberry Seeds","count":10}` on the Farm. Both Max repeats and Flash repeat 2 planted the same eight tiles and returned "Planted 8 of 10." Max and Flash both retried the remaining seeds in repeat 2 and planted zero. The walk trace includes (65,19) and (63,19), both occupied by existing crops in the before and after saves. The fallback tile selector accepts any HoeDirt, so those plots count toward the requested total before the planting loop skips them. [Tool calls and responses](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/planting-evidence.jsonl) · [Crop tiles in saved mornings](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/planting-tile-evidence.txt) · [Fallback tile selector](/home/sebastian/projects/StardewPilot/mod/StardewPilot/Autopilot/Macros.cs:489) · [SMAPI trace for the retry](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/entry-1-run-2/SMAPI-1.txt:427)

### Beach forage reports coral as the blocker on an unrepaired bridge route

On the Fall 2 copy, enter the Beach from Town and call `collect_forage`. Both Max repeats and Flash repeat 1 reported two unreachable items and listed "an object (Coral) at (77,21)" as the blocker. The starting save has an unrepaired Beach bridge and two spawned corals on the far side, including the one named in the report. The failure identifies the forage item and omits the route constraint. [Save and trouble record](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/beach-blocker-evidence.txt) · [Repeat 1 SMAPI trace](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/entry-1-run-1/SMAPI-1.txt:451) · [Repeat 2 day record](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/entry-1-run-2/days/Y2-fall-02.json)

### Pi can act after bed and the counters cross the day boundary

Run self-play through the evening with a model that continues its turn after `go_to_bed`. In Max repeat 1 the Fall 2 Pi session issued two responses totaling 122,710 tokens after the bed tool finished. The Fall 3 record counted both responses. In Flash repeat 2, the Fall 2 session tried to take a fish from a chest after the Fall 3 save. The failed job landed in the Fall 3 record. In Flash repeat 1 the Fall 3 session issued a `walk_to` response with 40,853 tokens after the Fall 4 save. The runner stopped that job, and the day records omit its usage because Fall 4 was outside the scoring window. The table reports the recorded play days. [Pi session and day-record audit](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/pi-usage-audit.jsonl) · [Fall 3 failed job trace](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/entry-2-run-2/SMAPI-1.txt:639) · [Fall 4 job trace](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/entry-2-run-1/SMAPI-1.txt:1412)

## Verification and cleanup

All four starting snapshots matched fresh copies of the source save after the runner's farm rename and self-play flag reset. Each repeat recorded Fall 2 and Fall 3, and its saved Fall 4 gold matched `result.json`. The Pi sessions confirmed each assigned model. [Result verification](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/result-verification.txt)

SMAPI stopped and the runner released its lock. Steam remains on display `:1`. The mod and Pi wrapper settings match their original bytes. The launcher is on, unattended mode is off, and full self-play is off. All pre-existing saves and farm memory, including both source backups, match their pre-run SHA-256 hashes. The isolated run copies and evidence remain local. [Cleanup verification](/home/sebastian/projects/StardewPilot/runs/league-2026-11-29/cleanup-verification.txt)

## Fixes

- **Planting.** The fallback selector admitted occupied HoeDirt before the planting loop could reject it. `plant_seeds` now tries empty tilled plots first, tills eligible empty ground as needed, and counts each successful placement. On the Fall 2 copy the job planted all ten Cranberry Seeds. The Fall 3 save contains ten new Cranberry plants, including two on newly tilled plots. The crops at (63,19) and (65,19) survived. [Planting code](/home/sebastian/projects/StardewPilot/mod/StardewPilot/Autopilot/Macros.cs:359) · [Tool result](/home/sebastian/.local/share/stardewpilot-testbed/six-fixes/final-planting.json) · [Save and backpack audit](/home/sebastian/.local/share/stardewpilot-testbed/six-fixes/live-audit.txt)
- **Beach forage.** A generic path failure reported the target coral as a blocker. Navigation now checks the unrepaired bridge before planning a crossing. On the Fall 2 Beach, the job skipped both eastern corals and reported “The broken Beach bridge blocks access to the eastern shore.” [Bridge check](/home/sebastian/projects/StardewPilot/mod/StardewPilot/Autopilot/Navigation.cs:292) · [Beach state](/home/sebastian/.local/share/stardewpilot-testbed/six-fixes/beach-before.json) · [Tool result](/home/sebastian/.local/share/stardewpilot-testbed/six-fixes/beach-result.json)
- **Bedtime and usage.** Pi's termination hint only stopped a batch when every tool result requested termination. The game also used the response date for usage. The job runner now blocks new jobs during the walk to bed and overnight. Pi closes the old turn, and the bridge records usage against the request date. In the live test a competing job was refused during the walk and an old-dated job was refused after the save. A response held until Fall 3 added one request and 42 tokens to the saved Fall 2 record. Fall 3 counted one request from its fresh Pi session. [Job guard](/home/sebastian/projects/StardewPilot/mod/StardewPilot/Autopilot/JobRunner.cs:281) · [Pi request and turn handlers](/home/sebastian/projects/StardewPilot/agent/src/index.ts:364) · [Game events](/home/sebastian/.local/share/stardewpilot-testbed/six-fixes/late-game-events.jsonl) · [Bed refusal](/home/sebastian/.local/share/stardewpilot-testbed/six-fixes/bed-job-refusal.json) · [Recorded usage at save](/home/sebastian/.local/share/stardewpilot-testbed/six-fixes/record-at-save.json) · [Updated Fall 2 record](/home/sebastian/.local/share/stardewpilot-testbed/six-fixes/campaign-mods/StardewPilot/data/FixCampaign_454395324/player-1763540715447651397/selfplay/Y2-fall-02.json)

With the real Pi runtime and a local scripted provider, `selfplay-run` played Fall 2 and reached the Fall 3 day limit in one launch. The provider returned `get_status`, `go_to_bed`, and `walk_to` in one batch. Bed succeeded, Pi rejected the walk with “The day is over,” and the old turn stopped without a second provider request. The next request belonged to the fresh Fall 3 session. The runner recorded one request and 42 tokens for Fall 2. A separate zero-count planting call left its one seed in the backpack. [Runner result](/home/sebastian/.local/share/stardewpilot-testbed/six-fixes/runner/result.json) · [Pi transcript extract](/home/sebastian/.local/share/stardewpilot-testbed/six-fixes/runner-pi-audit.jsonl) · [Provider requests](/home/sebastian/.local/share/stardewpilot-testbed/six-fixes/runner-model-requests.jsonl) · [Zero-count check](/home/sebastian/.local/share/stardewpilot-testbed/six-fixes/runner-release.log)

The Release build deployed with zero warnings and errors. Platform tests passed 66 of 66, agent tests passed 50 of 50, and TypeScript checking passed. SMAPI is stopped. The installed config, original saves, and original memory match their pre-run bytes. Steam stayed running separately, and no achievement notifications appeared during the isolated replays. [Build](/home/sebastian/.local/share/stardewpilot-testbed/six-fixes/build.log) · [Platform tests](/home/sebastian/.local/share/stardewpilot-testbed/six-fixes/platform-tests.log) · [Agent tests](/home/sebastian/.local/share/stardewpilot-testbed/six-fixes/agent-tests.log) · [Cleanup verification](/home/sebastian/.local/share/stardewpilot-testbed/six-fixes/cleanup.txt)
