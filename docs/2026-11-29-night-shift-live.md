# First StardewPilot night shift

## Setup

The night used the Year 2 Fall 2 backup of `Test_454395324` and its matching memory. I selected the existing local checkpoint `e952bc39ca3fe63259a14d05b6e8dd3b3fb05c48` because local `main` lacked the day and trouble records needed for failure selection. The checkout's mod and agent source matched that checkpoint. The run used the private Stardew Valley 1.6.15 and SMAPI 4.5.2 installation prepared for the earlier campaign tests. The private installation lacks the native Steam library. [Fall 2 save](/home/sebastian/.local/share/stardewpilot-testbed/save-backup/Test_454395324-fall2-before-codex) · [Fall 2 memory](/home/sebastian/.local/share/stardewpilot-testbed/save-backup/data-fall2-before-codex)

```bash
scripts/night-shift --save Test_454395324 \
	--save-path /home/sebastian/.local/share/stardewpilot-testbed/save-backup/Test_454395324-fall2-before-codex \
	--memory /home/sebastian/.local/share/stardewpilot-testbed/save-backup/data-fall2-before-codex \
	--game-dir /home/sebastian/.local/share/stardewpilot-testbed/six-fixes/game --display :1 \
	--model qwen-token-plan-cn/qwen4-max --days 2 --fixes 2 \
	--agent-calls 4 --minutes 240 --codex-apparmor-profile linux-sandbox \
	--base e952bc39ca3fe63259a14d05b6e8dd3b3fb05c48
```

## Sandbox diagnosis

The host runs Ubuntu 24.04 with kernel 6.8.0-31, Landlock ABI 4, and libseccomp. Its unprivileged user namespace sysctl was enabled and the parent process had no seccomp filter. AppArmor's unprivileged user namespace restriction was enabled. A bubblewrap trace showed successful namespace creation followed by a netlink `RTM_NEWADDR` reply of `EPERM` during loopback setup. Plain `unshare -Ur` reached a separate denial when it wrote the UID map. These results match Ubuntu's documented policy for unconfined processes. [Ubuntu 24.04 release notes](https://documentation.ubuntu.com/release-notes/24.04/#unprivileged-user-namespace-restrictions)

Codex CLI 0.172.0 failed in legacy workspace-write and read-only modes. Network-enabled workspace-write failed at the UID map. Installed version 0.170.0 showed the same offline failure. Both versions reject the legacy Landlock mode for filesystem-restricted execution because it cannot isolate app-server sockets. A local mock provider issued a real `exec` tool call with `--sandbox workspace-write` and network disabled. It failed under the default AppArmor label and passed under the existing `linux-sandbox` profile. No system security setting changed. [Mock provider evidence](/tmp/stardew-night-live.mrxMk4/mock-provider.log)

The supervisor enters the loaded AppArmor profile before starting its process guard. The guard retains process cleanup and syscall filtering. Bubblewrap must write UID and GID maps before it can install its filesystem restrictions, so the trusted namespace launcher uses those mount restrictions for filesystem enforcement. Named Codex permission profiles grant the fix shell worktree writes and grant the reviewer read-only access to the workspace and evidence. Both shells get an allowlisted environment and no IP network access. The model client keeps its provider connection, and its credentials live outside the shells' read scope. The local mock verified the worktree modes, an outside credential canary, and IP socket denial. Its tool catalog contained shell execution, shell session input, and user input. [Codex permissions](https://learn.chatgpt.com/docs/permissions) · [Supervisor preflight](/home/sebastian/projects/StardewPilot/runs/night/2026-11-29-3GssG8/codex-sandbox.log)

## Tooling changes

- The supervisor accepts an existing AppArmor profile and an explicit local source commit. Its startup probe checks the fix and review permissions before play.
- The runner requires a steamless game copy for nights and drops Steam launch variables. Candidate replays get a private TigerVNC display and an isolated network namespace with loopback for the game bridge.
- The first two launches stopped before the first model request. Pi's file backend resolved the staged auth symlink and tried to create a lock beside the original credential. The supervisor now mounts the sign-in files read-only at their private paths. Pi can create its lock beside the mount while the source file stays read-only. The runner also reports the wrapper's setup reason. [First startup report](/home/sebastian/projects/StardewPilot/runs/night/2026-11-29-sltFUX/report.md) · [Second startup report](/home/sebastian/projects/StardewPilot/runs/night/2026-11-29-ncyxUw/report.md)

## First live night

One command played Fall 2 and Fall 3 and stopped after the Fall 4 save. Pi made 73 requests across 58 recorded jobs in 39.75 real minutes. SMAPI started once. The runner archived the morning save and memory for each date. Smoke tests and status checks did not drive the game. [First live report](/home/sebastian/projects/StardewPilot/runs/night/2026-11-29-3GssG8/report.md) · [Play result](/home/sebastian/projects/StardewPilot/runs/night/2026-11-29-3GssG8/play/run/result.json)

The selector found six single occurrences: two locked buildings, a mine cutscene, a missing chest, an energy reserve stop, and a mineshaft with no visible ladder after rock clearing. None passed the recurring or actionable threshold. The night produced zero fix branches, so it exercised unattended play and reporting and left replay and review to a separate validation run.

## Replay validation night

I used local checkpoint `99ff2a1f8e29fadccd798b6a5808a7575d950edc` for a second run to exercise the known seed-planting regression. It predates the earlier planting fix and includes the day-record tooling. I gave Pi Flash the documented Fall 2 wheat and cranberry task and a Fall 3 Beach forage goal. This kept the source and game state reproducible and gave the supervisor a chance to observe the fault through normal play.

The validation run also put the authenticated Codex client inside a read-only host mount with writable private state. The shell enters its own role sandbox inside that mount. Codex needed a private writable temporary directory to build its mount table, including for read-only reviews. I corrected both startup and tool-command temporary paths and verified both roles with the local mock before restarting the validation run. [Nested sandbox evidence](/tmp/stardew-night-live.mrxMk4/mock-provider-nested.log)

Pi played both days in 44.16 real minutes with 100 requests and one SMAPI start. The Fall 2 record contains five partial planting jobs. The first two planted 8 of 10 and 0 of 2. The supervisor selected planting and the Beach forage report, then ran the coding and checking phases without game inputs from a person. [Play result](/home/sebastian/projects/StardewPilot/runs/night/2026-11-29-ie9N74/play/run/result.json) · [Fall 2 records](/home/sebastian/projects/StardewPilot/runs/night/2026-11-29-ie9N74/play/run/days/Y2-fall-02.json)

### Planting branch

`night/2026-11-29-ie9N74/fix-1` at `ca5a3fbd07d3c458d495e75ee76b53200ec7aae2` changed one predicate in `Macros.IsPlantable`. The fallback tile selector now rejects hoed soil that already contains a crop. [Worktree](/home/sebastian/projects/StardewPilot/runs/night/2026-11-29-ie9N74/fix-1/worktree) · [Patch](/home/sebastian/projects/StardewPilot/runs/night/2026-11-29-ie9N74/fix-1/change.patch)

Both replays used the same Fall 2 morning save, memory, and plan. Each harvested wheat, supplied 10 Cranberry Seeds with TestKit, and called `plant_seeds`. The baseline planted eight and returned **Partial**. The candidate planted all ten and returned **Done**. Each phase used its own game process and exited at `player-completed`. The supervisor verified the matching input and plan hashes and the distinct loaded DLL hashes. [Replay evidence](/home/sebastian/projects/StardewPilot/runs/night/2026-11-29-ie9N74/fix-1/replay-evidence.json) · [Before tool results](/home/sebastian/projects/StardewPilot/runs/night/2026-11-29-ie9N74/fix-1/replay-before/run/player.log) · [After tool results](/home/sebastian/projects/StardewPilot/runs/night/2026-11-29-ie9N74/fix-1/replay-after/run/player.log)

The reviewer returned `fixes cause` and the supervisor marked the proposal **checked**. I agree. Occupied tiles had counted against the target before the planting loop skipped them. The patch prevents that and the replay shows two additional placements with the original completion check.

### Beach forage attempt

The supervisor discarded the temporary branch `night/2026-11-29-ie9N74/fix-2` and kept its patch and evidence. The patch filters targets on the other side of the unrepaired Beach bridge and adds a localized skip message. Both replays picked up one clam and one mussel. The baseline returned **Partial** with three unreachable items. The candidate reported three skipped items and returned **Done**. The replay assertion passed because it checks the terminal outcome. [Patch](/home/sebastian/projects/StardewPilot/runs/night/2026-11-29-ie9N74/fix-2/change.patch) · [Replay evidence](/home/sebastian/projects/StardewPilot/runs/night/2026-11-29-ie9N74/fix-2/replay-evidence.json) · [Before tool results](/home/sebastian/projects/StardewPilot/runs/night/2026-11-29-ie9N74/fix-2/replay-before/run/player.log) · [After tool results](/home/sebastian/projects/StardewPilot/runs/night/2026-11-29-ie9N74/fix-2/replay-after/run/player.log)

The second fix call took observed coding usage to 1,238,911 tokens, above the one-million-token dispatch threshold. The supervisor skipped review and exited with status 1. My verdict is inconclusive as a forage fix. The patch avoids unnecessary path attempts and names the obstacle. The forage tool promises to collect all matching items, so **Done** can overstate completion. A request for only Coral can finish with zero Coral collected.

The validation night met the replay and review requirement with the checked planting branch. The dated report records the failed second attempt and the retained branch. [Dated night report](/home/sebastian/projects/StardewPilot/runs/night/2026-11-29.md)

## Verification and cleanup

All 10 night fixtures passed. SMAPI stopped, both temporary run profiles were removed, and the night journal was cleared. The original save directories, installed mod and memory, and Fall 2 backups matched their pre-run SHA-256 manifests across 5,937 files. The launcher is on. Unattended mode and full self-play are off. All six play and replay logs show failed Steam initialization, and I observed no achievement notification. Local `main` stayed at its original commit. [Fixture results](/tmp/stardew-night-live.mrxMk4/final-fixtures.tap) · [Cleanup verification](/home/sebastian/projects/StardewPilot/runs/night/2026-11-29-ie9N74/cleanup-verification.txt)
