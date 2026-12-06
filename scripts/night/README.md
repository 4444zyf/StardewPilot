# Night shift

Run on Linux x86-64 or arm64 with Node 22.19+, Python 3, Git, .NET, `flock`, Landlock ABI 3+, libseccomp, bubblewrap, TigerVNC's `Xtigervnc` for replays, and a Codex CLI with named permission profiles and `--ignore-user-config`. Use a private SMAPI game copy with the native Steam library removed. Close the game before running live play. A dry run can run while the game is open.

```sh
scripts/night-shift --save Test_454395324 --model provider/model --game-dir /path/to/steamless-game --dry-run
scripts/night-shift --save Test_454395324 --model provider/model --days 3 --game-dir /path/to/steamless-game
```

Use a dev save. The runner accepts the save, memory, game, display, and permissions options described in [Unattended self-play](../selfplay/README.md). A historical save needs matching `--memory` or `--empty-memory`. The night uses private SMAPI logs and chooses their location. Set `PI_CODING_AGENT_DIR` if your signed-in pi setup lives outside the copilot's usual `StardewPilot/pi` directory. The player uses read-only mounts of its sign-in files and places lock files in its private profile. The Codex client uses its existing sign-in or `OPENAI_API_KEY`. Have the necessary .NET packages in the local NuGet cache before launching.

On an AppArmor host that restricts unprivileged user namespaces, pass `--codex-apparmor-profile PROFILE` if an existing profile permits namespace setup. The supervisor enters that profile before the namespace launcher. It checks that the fix role can write its workspace, the review role cannot, and neither role can read an outside credential canary or open IP sockets.

## Play, fix, and replay

The supervisor pins local `main` by default. Pass `--base COMMIT` to test a different local commit. The supervisor builds with SMAPI deployment and zipping disabled and plays a copy of the save and memory. Play and each replay use separately staged builds under SMAPI's `--mods-path` and private config, saves, memory, and log directories. Replays use a private display and network namespace with loopback for the bridge. The play runner archives the morning memory with the save. The source commit must include the mod features that record each day's outcomes.

Selection correlates structured trouble, terminal job outcomes and SMAPI watchdog/crash diagnostics by day and job. It pairs exact summaries first and uses job order when the remaining occurrence counts agree. Each matched occurrence contributes its most specific cause to the ranking. Selection skips failures already in `open.json`.

The fix agent edits an isolated worktree and may run unit tests and non-deploying builds there. Its shell can read the worktree, the supplied evidence, and the local toolchain. It has a private home, no Git remote, an allowlisted environment, and no network access. The credential store lives outside these paths. The Codex client retains its model connection. The CLI disables web search, MCP servers, apps, plugins, hooks, browser and computer tools, and delegation. A second Codex invocation reviews the patch and reads the evidence with a read-only workspace. Both calls send their prompts and working context to the model provider.

The patch gate compares staged Git blobs and modes. It protects confirmation and permission code, watchdog and diagnostic signals, failure translations, build and package files, existing tests and test wiring, and replay infrastructure. The candidate build uses a fresh checkout of the approved tree. The gate's checks are conservative and reviewers still check for semantic suppression.

For a replay, the fix agent writes an ordered `replay.json` to its worktree. The supervisor validates it and removes it before staging the patch. A plan contains the exact name of the failing Autopilot job, a distinctive substring of its failed summary, and serial bridge calls or supported [TestKit](../testkit/README.md) fixtures.

```json
{
  "job": "gather",
  "failure": "could not walk",
  "steps": [
    { "fixture": "stand 40 12" },
    { "tool": "gather", "args": {} }
  ]
}
```

Both phases use the same plan and the same snapshot and memory inputs. The supervisor records phase exit codes, DLL hashes, input and plan hashes, and the job assertion in `replay-evidence.json`. A **checked** proposal requires a single matching failed or partial terminal outcome before the fix, a successful terminal outcome for that job after the fix, clean replay exits, and review approval. A reviewed proposal without a runnable replay is **not checked**. A failed agent, build, replay or review phase exits nonzero and produces an **attempt failed** report entry. Policy or review rejections also exit nonzero.

## Reports, limits, and recovery

The default output is `runs/night`. Use `--out PATH` to change it. The UTC date report links each night's artifacts and reports the source base and tooling checkout. The tooling fingerprint covers the commit plus tracked changes and untracked files used by the launcher, runner, bridge client, and TestKit. TestKit is compiled from a staging copy and installed only in private replay profiles. To inspect a retained branch, run `git -C WORKTREE show` with the reported worktree path. Remove an entry from `open.json` to reconsider that failure. The supervisor reconciles missing or moved proposals under the output lock.

The defaults are three days, three fixes, six hours total, three hours of play, 240 observed pi requests, six fix/review calls, and one million observed coding tokens. Adjust them with `--days`, `--fixes`, `--minutes`, `--play-minutes`, `--requests`, `--agent-calls`, and `--agent-tokens`. Calls are counted at dispatch. Requests and tokens are observed usage and an in-flight response can exceed a budget. The supervisor checks remaining wall time, calls and observed tokens before each coding or review dispatch and stops further live dispatches when usage is unavailable. A build has a three-minute cap, a replay has a five-minute runner budget plus bounded shutdown, and an agent call has a 30-minute cap. Cleanup has separate bounds and runs after the nightly deadline when needed.

Live play holds the same profile guard as the runner and league. The journal records the guarded process, staged profiles and any pending branch promotion. A process guard stops process groups and reaps descendants that start separate sessions. Cleanup removes the private profiles and reconciles pending promotions with the local branch and `open.json`. After an uncatchable supervisor exit, restart the same night or run:

```sh
scripts/night-shift --recover --out /path/to/night
```

## Archived runs and custom agents

A fixture directory can contain `days/`, `snapshots/`, `SMAPI-N.txt` or `SMAPI-latest.txt`, and `result.json`. Any live game can keep running during fixture analysis.

```sh
scripts/night-shift --fixture-run /path/to/archive --dry-run
scripts/night-shift --fixture-run /path/to/archive --out /tmp/night-report
scripts/night-shift --fixture-run /path/to/archive --out /tmp/night-report \
  --agent-command /path/to/fake-agent --fixes 1
node --test scripts/night/fixtures.test.mjs
```

Dry runs create no reports or worktrees. Fixture mode cannot run play, build, or replay. A custom fixture agent runs offline. An explicit `--i-accept-unrestricted-agent` allows a trusted custom command to run with network access, and live custom agents require this flag. Use it only for tools you trust with the files they can read. The command has the brief on stdin and receives `NIGHT_ROLE`, `NIGHT_FIXTURE`, `NIGHT_BRIEF`, `NIGHT_EVIDENCE`, and `NIGHT_RESULT`. The reviewer writes its JSON verdict to `NIGHT_RESULT`. Live custom calls emit Codex-style `turn.completed` lines with `usage.input_tokens` and `usage.output_tokens` for budget tracking.
