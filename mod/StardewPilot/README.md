# Daily records and The Other You

StardewPilot keeps these records in `data/<farm>/player-<farmerId>/` inside the mod directory.

- `days/<date>.facts.json` records the local farmer's morning and bedtime gold and holdings value, final shipping, friendship changes, farm upgrades, and campaign progress. The mod writes facts after the game saves. The `committed` field identifies those records.
- Facts track regular mine floors, Skull Cavern floors, and Quarry Mine visits separately. The legacy `deepestMine` field now holds the regular mine floor, or zero.
- Control minutes are recorded even with the apprentice diary disabled. Idle time counts toward the day's total.
- `selfplay/<date>.json` keeps its text job log and includes up to 200 typed job entries, plus the number omitted.
- `selfplay/<date>.timeline.jsonl` records job starts and ends, thinking and waiting, menu changes, warps, and bedtime. It starts when self-play takes over and writes each event as it happens. Thinking events cover pauses in the game clock between jobs.

Set `OtherYou.Enabled` to `true` in `config.json` to enable single-player replays. The mod snapshots the save and player memory after day start in `data/otheryou/mornings/<saveFolderName>/<date>/`. A saved day qualifies when the player spent at least 60% of all recorded game minutes playing by hand or directing jobs. The mod retains the three latest qualifying mornings awaiting a hand-off and keeps the successor to the latest of those mornings. It writes the morning date to `.committed` after it flushes pending memory.

Run the replay script with the game closed. At day start the mod reads the oldest unread `otheryou/<date>.json` hand-off in the player's memory folder and delivers a comparison letter. Opening it writes an `otheryou/<date>.read` receipt. Set `OtherYou.WriteLessons` to `true` to also record a lesson when the player shipped at least 500g and at least three times the replay's shipping value. Both settings default to `false`.

## What If and today's finds

`WhatIf` enables single-player questions about tomorrow and delivery of the comparison letter. For costs, prerequisites, and how to resume an interrupted fork, see the [runner instructions](../../scripts/selfplay/README.md#what-if).

`TodaysFinds` adds forage counts and Traveling Cart stock to the morning letter when a letter is due. It flags items that match open bundles or active campaigns. Both switches default to `true` in the mod's `config.json`.

## Daily forecasts and lesson scorecard

`Forecast` defaults to `true`. When it is enabled, `write_day_plan` accepts a `forecast` with `gold.low`, `gold.expected`, `gold.high`, `jobs`, and `risk`. Gold is the expected change from morning to bed plus shipping. The mod scores the first accepted forecast after the game saves if it arrived before the first job and self-play finished the day without hand play or asked jobs.

The next morning letter can show the result. After three scores, the copilot's seed includes the latest 14 scored forecasts, the number inside the range, the median error, and the median range width. `write_lessons` records which trouble causes prompted each rewrite. The seed compares failures across five copilot days before and up to five after each of the last two rewrites.

## Holiday mode

In single-player copilot chat, give the copilot a last day, a goal, and any limits. For example, ask it to water the crops and ship new produce through Spring 8, with a 500g budget and no gifts. Close chat and review the in-game contract before selecting **Yes**. Leave the game open. Click or move outside a menu to pause, then ask to resume or end the holiday in chat.

| Tool | Purpose |
| --- | --- |
| `start_holiday` | Propose a contract for up to 28 days, including today. The last day is inclusive. |
| `resume_holiday` | Continue a paused holiday with the existing limits. |
| `end_holiday` | End the holiday and write the homecoming report. |

By default the contract permits shipping above the starting stock, forbids gifts and bundle donations, and caps spending at zero. The stock floor tracks each item and quality across the backpack and chests. Machines and crafting can use stock unless the contract protects the item ID. The default total token cap is three million per day. The holiday ends at the token cap, after two played days in a row without finished work, or the morning after the last day. Input releases the clock after it ends.

The mod resumes an active holiday from `holiday/contract.json` after a restart. The report appears in chat and under `holiday/<first-day>-report.md`. It gives the location of the retained morning copy of the save and memory. To restore that copy, close the game and replace the save and memory together.

## Farm film

`FarmFilm` defaults to `false`. Enable it to capture the whole farm on your first arrival before 9 a.m. each day. The game can pause briefly for each screenshot. It writes the PNGs to its screenshot folder with names such as `StardewPilot-FarmFilm-Farm_123--Y1-spring-01.png`.

Close the game before encoding. Use the game's screenshot folder and the save name shown in the PNG filenames.

```bash
scripts/farm-film "/path/to/Screenshots" Farm_123 farm.mp4
```

The script uses the testbed ffmpeg from `imageio-ffmpeg` and DejaVu Sans from the system. It sorts pictures by game date and captions each frame.

## Routines learned from self-play

The morning letter can offer one routine from the last seven self-play day records with typed jobs. The same 3–12 consecutive jobs must finish successfully with matching arguments on at least three distinct days. Buying, shipping, and gifts break a sequence. The mod prefers longer sequences, then sequences seen on more days. Steps already saved as a routine are skipped.

Read the letter and say yes in copilot chat. Select **Yes** in the in-game confirmation to save the routine. Accept the offer during the same morning session. The tool requires a focused game window and refuses while `SelfPlay.Unattended` is enabled.

The copilot can choose a saved routine during self-play when its steps fit the plan and involve no buying, shipping, or gifts. Scheduled routines still wait while self-play is active. Each completed self-play routine run adds a `{name, steps}` entry to that day's `routineRuns`. The next letter estimates requests saved by adding steps minus one for each completed run.

### Play-test a learned routine in a sandbox

Use a private SMAPI game copy and an unused display and bridge port. Run these commands from the repository root.

```bash
dotnet build mod/StardewPilot -c Release -p:EnableModDeploy=false
ROUTINE_SANDBOX="$(python3 scripts/seed-learned-routine.py)"
python3 -m zipfile -e 'mod/StardewPilot/bin/Release/net6.0/StardewPilot 0.4.1.zip' "$ROUTINE_SANDBOX/Mods"
cat > "$ROUTINE_SANDBOX/Mods/StardewPilot/config.json" <<'JSON'
{
  "Port": 45871,
  "SelfPlay": { "MorningLetter": true, "Unattended": false }
}
JSON
```

The script copies `Selfplaye66c2d2e1850_454395324` from the reel's Winter 25 snapshot into the sandbox's `config/StardewValley/Saves`. It seeds Winter 22–24 under `Mods/StardewPilot/data/Selfplaye66c2d2e1850_454395324/player-1763540715447651397/selfplay`. Each record uses three completed jobs copied from the reel's Winter 24 record.

1. In the same shell, set `ROUTINE_GAME` to the absolute path of your private game copy and `ROUTINE_DISPLAY` to your sandbox display. Launch that copy with the staged mods and saves.

   ```bash
   (
     cd "$ROUTINE_GAME" &&
     DISPLAY="$ROUTINE_DISPLAY" XDG_CONFIG_HOME="$ROUTINE_SANDBOX/config" \
       ./StardewModdingAPI --mods-path "$ROUTINE_SANDBOX/Mods"
   )
   ```

2. Connect the copilot using the sandbox profile and load the copied farm on Winter 25. Open the StardewPilot morning letter. It may be behind the save's older mail. You can check the generated text at `letters/Y2-winter-24.txt` next to `selfplay`. The English letter offers **animals and machines** for three jobs on three days. The jobs are tending the animals, tending machines in the Farm Cave, and putting things away.
3. Close the letter, press **F8**, and type `yes, save animals and machines`. Select **Yes** in the game's question. Check for the three steps in `routines.json` next to `selfplay`.
4. In chat, ask the copilot to start self-play with the goal of tending animals, tending the Farm Cave machines, and putting things away. Ask it to use saved routines that fit that goal. Look for `run_routine` in the SMAPI log or the day's `selfplay/Y2-winter-25.timeline.jsonl`.
5. Finish the day after all three steps succeed. Check for `{"name":"animals and machines","steps":3}` in `selfplay/Y2-winter-25.json` under `routineRuns`. One completed run adds an estimate of two requests saved to the next morning's letter.

## Farmhand

The farmhand runs in a second Linux game process and plays next to the host. Plan for about 600 MB of resident memory per game, plus each copilot's memory. The clock keeps running while copilots think in multiplayer.

### Prepare the game copies

1. Install the same StardewPilot build in the host and guest copies. Use a Steam-free Stardew Valley 1.6.15 copy with SMAPI for the guest. The guest executable must be `StardewModdingAPI` and the mod folder must be `Mods/StardewPilot`.
2. Choose a separate Linux configuration directory for the guest. Set up the guest copilot's credentials and model under that profile before inviting it. With the wrapper, the model preferences are in `<guest profile>/StardewPilot/agent.json`. You can use the guest's existing signed-in profile.
3. Configure the host's `Farmhand` options. Build a cabin or choose an offline farmhand with a cabin. Load the farm through **Co-op > Host** with LAN connections enabled.

| `Farmhand` key | Default | Purpose |
| --- | --- | --- |
| `AutoJoin` | `false` | Guest setting. Join once from the title screen. Restart the guest to retry after a failure. |
| `Host` | `127.0.0.1` | LAN address used by standalone auto-join. An invitation sets this to loopback. |
| `Farmer` | empty | Preferred offline farmer name. If unavailable, use an existing unbound farmhand or create `Helper` in a new slot. |
| `GuestGameDir` | empty | Absolute path to the guest game copy. |
| `GuestConfigDir` | empty | Absolute path to the guest's `XDG_CONFIG_HOME`. |
| `Display` | empty | Display for the guest. Empty uses the host's `DISPLAY`. |

An invitation updates the guest's `Mods/StardewPilot/config.json`. It enables auto-join, the copilot launcher, and unattended self-play. It disables developer auto-load and clock freeze, morning briefings, automatic routines, and Other You. It sets the bridge port to the host port plus one and generates a separate bridge token. Leave that port free. Other launcher settings and the wrapper profile come from the guest. If you later use the guest copy for regular play, set `Farmhand.AutoJoin` to `false`.

### Invite, assign work, and dismiss

Open StardewPilot chat and enter `/invite_farmhand Tend the animals and visit the mines.` You can use the chat commands without a host copilot connection.

| Chat command | Bridge tool | Tool arguments |
| --- | --- | --- |
| `/invite_farmhand [goal]` | `invite_farmhand` | Optional `goal` |
| `/farmhand_goal <goal>` | `farmhand_goal` | Required `goal` |
| `/dismiss_farmhand` | `dismiss_farmhand` | None |

The guest starts self-play when its copilot connects. It follows the host's `Autopilot.AlwaysAllow.Spend`, `.Ship`, and `.Gift` settings. The host's `Autopilot.FullSelfPlay` grants all three. Without a host allowance, the guest refuses the corresponding job, including purchases below its local confirmation threshold.

The host grants claims for crop, forage, animal, machine, and chest work by the two copilots. A job reports targets it leaves to the other farmer. Claims cover StardewPilot jobs and end with the job, on disconnect, or when a 30-second lease goes stale. Manual farm work remains available to either player.

The invited guest follows the existing multiplayer bedtime rules. Dismissal asks it to go to bed and disconnect. The host stops the child process if it has not exited within 50 seconds. The host saves progress with the normal overnight save.

### Run the co-op testbed

Use the sandbox host at `$HOME/.local/share/stardewpilot-testbed/play-20261204` and its Steam-free guest at `$HOME/.local/share/stardewpilot-testbed/coop-guest`. Close any testbed game copies first. Run these commands from the repository root.

```bash
TB="$HOME/.local/share/stardewpilot-testbed"
P="$TB/play-20261204"
G="$TB/coop-guest"
GamePath="$G/game" dotnet build mod/StardewPilot -c Release -p:EnableModDeploy=false
for copy in "$P" "$G"; do
  python3 -m zipfile -e 'mod/StardewPilot/bin/Release/net6.0/StardewPilot 0.4.1.zip' "$copy/game/Mods"
done
"$P/tools/coop.sh" display
```

Use the testbed guest's signed-in wrapper profile. The spike used the isolated `"$G/config/StardewPilot"` wrapper settings and its existing pi sign-in. Keep the guest's `Launcher.UseWrapper` enabled. Keep `Dev.FreezeTime` off in both copies.

If the test save needs a cabin, run `"$P/tools/reset.sh" en` to restore the sandbox fixture. Start the sandbox SMAPI in a terminal so you can enter its console commands.

```bash
(cd "$P/game" && env -u SteamAppId -u SteamGameId DISPLAY=:8 XDG_CONFIG_HOME="$P/config" ./StardewModdingAPI)
```

Load Test Farm. Enter `debug forcebuild Cabin 75 18` in the SMAPI console and then `debug sleep`. Wait for Winter 26 to save and quit the sandbox host. You can reuse a co-op-ready fixture that already has an available cabin.

Set the sandbox host configuration using its existing bridge token. The test plan below grants spending and denies shipping and gifts for the guest.

```bash
python3 - "$P" "$G" <<'PYTHON'
import json
import sys
from pathlib import Path

host, guest = map(Path, sys.argv[1:])
path = host / "game/Mods/StardewPilot/config.json"
config = json.loads(path.read_text()) if path.exists() else {}
config["Port"] = 45782
config["Farmhand"] = {
    "AutoJoin": False,
    "Host": "127.0.0.1",
    "Farmer": "Guesty",
    "GuestGameDir": str(guest / "game"),
    "GuestConfigDir": str(guest / "config"),
    "Display": ":8",
}
config.setdefault("Dev", {}).update(AutoLoadSave="", FreezeTime=False)
config.setdefault("Launcher", {})["Enabled"] = False
autopilot = config.setdefault("Autopilot", {})
autopilot["FullSelfPlay"] = False
autopilot.setdefault("AlwaysAllow", {}).update(Spend=True, Ship=False, Gift=False)
path.write_text(json.dumps(config, indent=2) + "\n")
PYTHON
"$P/tools/coop.sh" host
```

Select **Co-op > Host > Test Farm** on display `:8`. Start the guest through the host bridge.

```bash
coop="$P/tools/coop.sh"
"$coop" hcall get_status '{}'
"$coop" hcall invite_farmhand '{"goal":"Tend the animals, then make a trip to the mines. Leave the crops and shipping to the host."}'
```

Wait for StardewPilot chat on the host to show that the guest joined. Run `"$coop" gcall get_status '{}'` and check for `"multiplayer":"guest"`. Check the guest's SMAPI log at `"$G/config/StardewValley/ErrorLogs/SMAPI-latest.txt"` if startup fails. The invitation sets the guest's bridge port to `45783`, `Farmhand.AutoJoin` to `true`, `Farmhand.Host` to `127.0.0.1`, and `Farmhand.Farmer` to `Guesty`.

- Leave the guest working while you play the host. Change its assignment with `"$coop" hcall farmhand_goal '{"goal":"Collect forage on the farm, then tend the animals."}'`.
- On a map with ready crops or forage, give both copilots the same job while the first job is still running. Verify one leaves the claimed targets to the other. Put a shippable item and a gift in the guest's bag to test that the host policy refuses both, even with the guest's local `FullSelfPlay` enabled.
- Send the host to bed with `"$coop" hcall go_to_bed '{}'` while the guest is outside. Wait for both farmers to sleep and for the host's save to advance before checking the save date.
- To test new-farmer creation, use a fixture with an empty cabin and no available existing unbound farmhand. Set the host's `Farmhand.Farmer` to an empty string before starting it. Expect the guest to join as `Helper`.
- To test dismissal, run `"$coop" hcall dismiss_farmhand '{}'` while the guest is working. Check that the guest disconnects and its process exits. Quit the host in the game menu after the test.
