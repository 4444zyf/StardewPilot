# 50 days played by Codex through the mod

Date: 2026-11-28. A different model played the dev save for 50 game days using only the mod's tools, and its failures were recorded and fixed. The player was OpenAI Codex `gpt-6.1-terra` at medium reasoning; Claude supervised.

The days ran from Y2 Fall 2 to Winter 23 and took about 10.5 hours of real time. Money went from 24,353g to 159,728g. The player logged 19 failures. The supervisor found 4 more in the mod's records and logs. 16 fixes went in during the run, 14 of them checked in the game. A few things are still open (below).

The raw logs are in [the appendix](2026-11-28-codex-50-day-playtest-log.md). The harness is in `scripts/codex-player/`.

## Setup

- **The player.** Codex called the mod's bridge tools from the shell (`pilot.ts`), the same 60 tools the mod's own copilot uses. It was not allowed to touch the game, the mod or the save in any other way.
  - It played in runs of 5 game days, each a fresh Codex task.
  - Its memory between runs was a notes file it kept itself.
  - It logged every mod failure in a fixed format: call, result, what was expected, kind, workaround.
- **The mod.**
  - The launcher was off, so the pi copilot did not start.
  - Self-play was on with `Unattended` and `FullSelfPlay`, so the night screens and events were handled and no question boxes waited for a person.
  - Routines did not start themselves.
- **The clock.** A small keeper process stayed connected to the bridge and reported the agent as "busy". The mod then held the game clock whenever no job was running, so the player's thinking cost no game time.
- **The supervisor.** It watched the game every minute and read the mod's day records (`selfplay/<date>.json`) and the SMAPI log. It fixed failures and loaded each fix at the next 5-day boundary, the morning save. A guard script restarted the game or the keeper if either died.

## The runs

| Run | Game days | Money at the end | Failures logged | Fixes loaded after it |
| --- | --- | --- | --- | --- |
| 1 | Fall 2–5 | 27,842g | 1 | (the game and keeper were killed by a T3 server restart during Fall 6; reloaded Fall 6) |
| 2 | Fall 6–10 | 50,128g | 4 | ship_items names, screens at day start, jammed walker, Traveling Cart |
| 3 | Fall 11–15 | 71,621g | 1 | cart days |
| 4 | Fall 16–21 (six days; the fair) | 92,589g | 0 | |
| 5 | (refused to start: run 4 was still playing) | | 0 | |
| 6 | Fall 22–26 | 114,879g | 3 | leaving the mines, fishing spots, store_in_chest |
| 7 | Fall 27–Winter 3 | 119,392g | 0 | |
| 8 | Winter 4 (stopped on Winter 5 after a collapse in the mines) | 122,948g | 8 | coop troughs, retreat from the mines, screens a job waits for |
| 9 | Winter 5–9 | 137,211g | 0 | |
| 10 | Winter 10–14 | 145,668g | 1 | unhurtable monsters |
| 11 | Winter 15–19 (the Night Market) | 154,451g | 0 | sword aim, Night Market beach |
| 12 | Winter 20–23 | 159,728g | 0 | |

Things seen for the first time:
- a change of season with nobody at the keyboard (Fall to Winter);
- two festivals: the Stardew Valley Fair (Fall 16) and the Festival of Ice (Winter 8);
- the Night Market;
- the Traveling Cart;
- mining to floor 9;
- winter animal feeding from hay;
- a collapse in the mines.

What the mod's day records count over the 46 days with a record:
- 363 jobs done, 66 failed and 157 partly done;
- 111 of the partly done jobs stopped because the backpack was full (fishing 61, animals 24, harvesting 22, foraging 4);
- 41 times `go_to_bed` was refused because it was too early.

Both of those last two are the mod reporting correctly, but they shaped the play most (see "Still open").

## Failures and fixes

Each line gives the failure, the cause, the fix, and whether the fix was checked in the game.

1. **`ship_items` took plain names and said "Nothing to ship."**
   - Cause: the tool takes `[{"item": ...}]`. Plain names were silently dropped. pi checks arguments against the schema, so the mod's own copilot never hit this; any other caller did.
   - Fix: plain names are accepted. A malformed or empty list is an error naming the entry.
   - Checked: yes.
2. **`ship_items` with "Egg" or "Large Egg" skipped the brown ones.**
   - Cause: two items share each name, and a name resolved to one id.
   - Fix: a plain name matches every item shown or known by that name, in `ship_items` and `give_gift` (`take_from_chest` and `store_in_chest` already did).
   - Checked: yes, no repeat.
3. **Three jobs stopped at once on the morning of Fall 5** ("A menu or dialogue opened"). Not logged by the player.
   - Cause: the date had changed while the night's shipping summary was still on screen. The job runner treated a screen that was open before the job as one the job ran into.
   - Fix: a job asked for under an open screen waits up to 30 seconds for it to close, then fails naming it.
   - Checked: yes.
4. **"No progress for 15 seconds" at (51,8), three times** (`tend_animals`, `water_crops`, `walk_to`).
   - Cause: the farmer pushed against the pet, which gives a little. The game's walker never gave up, so the mod's stall handling never ran, and the watchdog ended the job.
   - Fix: no new tile for 4 seconds counts as a stall, so the walker goes around or slips past.
   - Checked: yes, no repeat.
5. **`buy_items` at the Traveling Cart: "Internal error: The given key 'Traveler' was not present".**
   - Cause: the cart had no entry and no counter tile.
   - Fix: the cart is a shop. Its counter is found from the game's cart tile, and it is open Fridays and Sundays until 8pm. An unknown shop id gets a message listing the shops.
   - Checked: yes, the Pufferfish and Sandfish purchases worked.
6. **The cart fix refused on a Friday** ("only on Fridays and Sundays").
   - Cause: `Forest.travelingMerchantDay` is only set once someone has entered the forest that day.
   - Fix: the mod asks the game's own rule, `ShouldTravelingMerchantVisitToday()`.
   - Checked: yes.
7. **No way out of a mine floor** ("No known way from UndergroundMine4").
   - Cause: mine floors have no warps. The way out is the ladder up ("Leave the mines?").
   - Fix: a walk that starts on a mine floor climbs the ladder and leaves.
   - Checked: yes ("leaving mine level 6 by the ladder", then on to the Mountain).
8. **`fish` in Town caught nothing, "no spot worked".**
   - Cause: the six nearest shore tiles were one stretch (90,6–10) where no cast landed, and four misses ended the job.
   - Fix: after a miss, spots within 6 tiles are skipped, and up to 40 spots are considered.
   - Checked: yes, no repeat.
9. **`store_in_chest` with `[{"item":...,"count":...}]` said done and stored nothing.**
   - Cause: the tool took names only and turned objects into JSON text.
   - Fix: names or `{"item"}` entries are accepted (whole stacks). A direct call that stores nothing fails naming the items. Routine steps keep "done", because an empty backpack is normal there.
   - Checked: yes.
10. **`tend_animals` "No path to tile (8,3)" in the coop, seven times on Winter 4–5.**
    - Cause: putting out hay, the trough at (8,3) sits behind the auto-grabber between two other troughs, so no straight neighbour is free. That one trough failed the whole job.
    - Fix: troughs and the hay hopper are reached from a corner when no side is free (the game's reach includes diagonals). A trough still out of reach is skipped and reported.
    - Checked: yes (4 animals petted, 3 hay put out).
11. **A collapse in the mines on Winter 5** (−6,768g, items lost).
    - Cause: `explore_mines` stopped at 27/100 health on floor 3 and left the farmer there. Only the clock is held while the player thinks; the monsters keep moving.
    - Fix: when the job stops for health or energy, it first leaves the mines by the ladder.
    - Checked: yes ("Energy is low: stopped on floor 8 and left the mines").
12. **After the collapse, the rescue dialogue and the lost-items list blocked every job**, and the player gave up after one day.
    - Cause: a job waited for the screen to close, while the unattended helper only clears screens when no job is running.
    - Fix: the helper also clears dialogue and other screens that a waiting job needs, the other screens after 10 seconds instead of 60.
    - Checked: not played again (no further collapse).
13. **`explore_mines` stood on one tile of floor 3 for three game hours** (793 sword swings).
    - Cause: every swing counted as progress, so the watchdog never fired. A monster that took no damage kept the job busy forever.
    - Fix: after 6 swings that do not lower a monster's health, the job leaves it alone and reports it.
    - Checked: yes.
14. **The swings were missing** (found by the supervisor when fix 13 fired on a Green Slime).
    - Cause: the job fought monsters within 1.6 tiles, diagonals included, and faced their tile. A sword only hits in front of the farmer.
    - Fix: face the monster along the larger distance, and swing only when it is in front within reach.
    - Checked: yes. In a test run almost every swing hurt, and the slimes died (24 → 0). Fix 13 stays as a backstop for the rare miss at the edge of reach.
15. **"Could not reach Pelican Beach: every route was blocked" on the Night Market's first day.** Found by the supervisor in the day record.
    - Cause: on market days the way into the beach leads to the map `BeachNightMarket`. The walker checked arrival by map name.
    - Fix: `BeachNightMarket` counts as the beach in route planning and arrival, and "Beach" resolves to it on market days, so fishing uses the right map.
    - Checked: built, not played (the market is over this year).
16. **The "Closed a … left open for a minute" note was wrong after fix 12.** It now says "nobody answered". Wording only.

Not mod failures, but recorded:
- **The T3 server restarted** during Fall 6 and killed the game and the keeper. Run 1 stopped as told; a guard script restarted everything from then on.
- **The supervisor's own mistake.** It started run 5 while run 4 was still playing (run 4 went one day over). Run 5 saw someone else playing and correctly refused. From then on each run started only after the previous one's completion notice.

## Still open

- **The full backpack is the biggest drag on play.**
  - It stopped 111 jobs, and the big chest on the farm was full 10 times.
  - Every job reports it correctly, but nothing makes room. A player would ship or store mid-job, or carry a bigger backpack.
  - Possible next steps:
    - fishing, harvesting and foraging could ship sellables or store into the nearest chest when full (with permission);
    - the briefing could suggest the backpack upgrade (Pierre, 2,000g; the farm had 150,000g);
    - `put_things_away` could say which chest to add.
- **The early-bed guard was asked 41 times.**
  - The player kept trying to sleep early on short winter days.
  - The refusal names other work, but the player did not take it, so each refusal was a wasted call.
  - In winter, the guard could let the farmer sleep early when nothing in the day's plan is left.
- **No tool puts hay into the silo.**
  - `tend_animals` feeds from backpack hay first, so the animals were fed. But bought hay stays in the backpack and takes space.
  - The game stores hay when the farmer uses the silo while holding it (`BuildingSilo`); a small `store_hay` step would do it.
- **Event answers.** An event's question is still answered with its first answer, as in the earlier run. No lasting choice came up in these 50 days.
- **Not tried in these 50 days:**
  - teaching or running a routine;
  - crafting;
  - most of the bundle tools beyond reading them;
  - `tend_machines` with artisan goods: the farm had no furnace and almost no machines.

  The player's own list of what got in its way most:
  - animal tending around the coop (fix 10);
  - stalls and unsafe exits in the mines (fixes 7, 11, 13, 14);
  - unclear item formats in the shipping and chest tools (fixes 1, 2, 9).

  All of these are fixed.

## Tests

- **Mod:** 47/47 (`dotnet run --project mod/Platform.Tests`). Every fix also builds into the release mod; the changes are game code that the test project cannot load.
- **Agent:** 48/48.
- **Save and config.** The dev save is at Y2 Winter 24. The save from before the run is `/home/sebastian/.local/share/stardewpilot-testbed/save-backup/Test_454395324-fall2-before-codex`, with the data beside it. The mod config is back to its normal state: launcher on, unattended and full self-play off.
