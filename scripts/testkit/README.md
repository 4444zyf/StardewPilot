# StardewPilot TestKit

TestKit sets up fixtures in disposable replay saves. Night shift builds a staging copy with deployment disabled, installs the output into each replay's private SMAPI mods directory, and creates a fresh command directory with owner-only permissions.

The game receives `NIGHT_TK_DIR`, `NIGHT_REPLAY_ID`, and `NIGHT_SAVE_ID`. The save ID is the copied save's exact folder name. TestKit enables polling when all three settings are available. Each command file contains the replay ID, save ID, and command on separate lines. TestKit checks both IDs and the currently loaded save before dispatch. It returns `ok …` or `error …` to the same private directory.

The replay player receives the same IDs and command directory. The helper sends one command at a time and waits for a fresh response.

```sh
scripts/testkit/tk 'where' 'time 900' 'stand 40 12' 'where'
```

Common fixtures include `where`, `stand X Y`, `time HHMM`, `money DELTA`, and `item QUALIFIED_ID [COUNT [QUALITY]]`. See [ModEntry.cs](ModEntry.cs) for the command implementations and [replay.mjs](../night/replay.mjs) for the night replay allowlist.
