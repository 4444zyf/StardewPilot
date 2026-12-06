# Learning from trouble

Date: 2026-11-25. Status: built, and played for seven unattended days on 2026-11-25 (Summer 23 to Fall 1, year 2). The problems that run found are recorded below; all but three are fixed.

This is option 4 of [What next after 0.4.1](2026-11-24-what-next-design.md). Run 1 of that doc's 7-day stage had one to four halts a day, mostly with the same causes.

## The idea

After each self-played day the copilot reads what went wrong, and keeps short rules for itself ("When ..., do ..., because ..."). It follows them the next morning, and changes a rule when the same trouble comes back despite it.

## The trouble digest (mod, no model)

- **What is recorded.** Every job that fails or only partly works in self-play goes into the day record (`selfplay/<date>.json`, `troubles`). Each entry holds:
  - date, time, job and map;
  - the summary, plus the first problem when the summary is only "finished with problems";
  - what was in the way (`blockedBy`);
  - whether it was a festival day.
- **The causes.** `Memory/Trouble.cs` is pure code and tested without the game. It turns each failure into causes:
  - Things that stay put keep their tile: "a tree at (72,16) in Farm".
  - Animals and villagers move, so they count by name: "an animal (Zasko) in Farm".
  - Walls and water are left out: they are the map, not trouble.
  - Failures with nothing in the way count by kind: the farmer got stuck, the backpack was full, or a job's own message with the numbers taken out.
  - On a festival day, every cause says so ("on a festival day"), so a closed map is not taken as a lesson about ordinary days.
- **The digest.** It covers the last three self-played days and keeps causes seen in two or more failed jobs. Up to eight are listed, those seen on the most days first. Each comes with its count of failed jobs, its count of days and one example.

## Lessons (the copilot)

- **The `lessons.md` file.** It sits in the farm's memory folder, is saved with the game, and holds at most 12 lines. `write_lessons` replaces it whole.
- **The morning message** shows the lessons and the digest. In self-play it asks the copilot to learn from causes that came back on two or more days, before planning. It should write or change lessons, preferring to fix a cause once (for example `clear_way` that stone early in the morning) over avoiding it.
- **A reminder.** If such causes exist and no lessons were written today, `write_day_plan` answers with `lessonsDue`, so the work does not start without them.
- **Unattended runs** add a line to the message: nobody is at the keyboard, so never ask the player to do anything.

## Run 2: seven days with lessons

The setup was the same as run 1: the same dev save, `Unattended` and `FullSelfPlay` on, and the goal "as much gold as possible by the end of Summer". Nobody touched the game. I restarted it once, on the morning of Summer 24, to load the lessons reminder.

Run 1's records were backfilled with `troubles` (parsed from their job lines), so the digest had something on day one.

| | Run 1 (Summer 16–22) | Run 2 (Summer 23–Fall 1) |
| --- | --- | --- |
| Failed jobs | 39 (5.6 a day) | 8 (1.1 a day; 5 of them on the festival day) |
| Partly done jobs | 14 | 10 |
| Halts | 10 | 1 (the festival day) |
| Real minutes a day | 22 | 20 |
| Requests a day | 46 | 38 |
| Tokens a day | 1.6M | 1.1M |
| Money | 5,045g → 8,761g | 8,761g → 24,353g |

Most of the gain came from fixing the walker (below), not from the lessons. The lessons cannot be credited on their own from one run.

What the lessons did:
- **Summer 24.** The copilot wrote nine lessons before planning, all from real trouble. Examples: "tend animals at 6am before the chickens wander onto the paths"; "when fishing fills the backpack, walk back and ship mid-day"; "use the qualified ids for the two kinds of egg".
- **Summer 26 and 27.** No cause repeated, so it wrote none; that is correct.
- **Fall 1.** It rewrote them after the festival day. New: "when a route fails twice, switch task at once, because three failures block all actions"; "Pierre is closed on Wednesdays"; "do not go to bed before 6pm"; travel times between maps. The weather lesson ("trust the day's facts over old notes") came from a storm its notes had not expected.

Seen for the first time in this run:
- the festival day (Summer 28, the Moonlight Jellies);
- the change of season: on Fall 1 it cleared the dead summer crops, bought fall seeds on the right day and planted them;
- level-ups on six nights;
- an event question answered by the mod.

## Problems found, and what was done

Found before run 2, by replaying run 1's failures in the game:

1. **The way off the farm was "blocked" every day.** Fixed.
   - The east exit has several warp tiles. The route planner always picked (80,18), which trees and bushes wall in. After a failure it also ruled out every warp tile within three tiles, including the open (80,16).
   - Same debris, same message, seven times in five days.
   - Now a walk to a map edge takes the first warp tile of that exit with a way to it.
   - Checked: farmhouse to Town in 20 game minutes, after failing every time before.
2. **Wild trees closed the house in.** Fixed.
   - `walk_to` never cut trees, so the copilot needed `clear_way` every morning.
   - On the player's own farm, walking now cuts the fewest wild trees needed when there is no other way. A tree costs as much as 30 steps around it.
   - Fruit trees and tapped trees are never cut. `Autopilot.CutTreesInTheWay` (on by default) turns this off.
3. **The pathfinder gave up on long routes with trees.** Fixed. It counted stale queue entries against its limit of 40,000; now each tile is expanded once.
4. **Wedged by a festival crowd for seven game hours** (run 1, Summer 21, the Trout Derby). Fixed.
   - When the walk stalls with villagers on every side, the farmer slips past them, as the game itself does after a collision.
   - The game drops this as soon as the farmer has moved away.
5. **Map names.** Fixed. "CindersapForest" was refused; names are now matched without spaces, case or apostrophes.
6. **`walk_to` onto a chest or the shipping bin always failed.** Fixed: it now walks next to them.
7. **The copilot asked an absent player to "move the farmer with WASD".** Fixed: the unattended line in the morning message (above).

Found in run 2:

8. **No lessons on day one.** Fixed. The copilot read the instruction and went straight to its plan; it now gets the `lessonsDue` reminder.
9. **The festival day went badly.** Fixed.
   - Summer 28 had 5 failed jobs, 6 partly done jobs, 71 requests and the one halt.
   - The copilot tried to fish at the Beach while the festival was being set up. The game turned it back with a dialogue four times. It then tried other ways and blamed the bushes.
   - It wrote a wrong lesson: "the east Town exit is permanently bush-blocked".
   - Now:
     - Today's festival map is left out of route planning until the festival starts.
     - A walk there fails at once with the reason: "Pelican Town is closed today until 9:00am: the festival is being set up there."
     - A walk through it (Pierre's, past Town) says the same.
     - In unattended self-play the map stays out of bounds until the festival ends. Entering starts the festival, and only a player can take part or leave: "The festival is on in Pelican Town until 3:00pm, and nobody is here to take part".
     - Each self-play step names the closed map and the time.
     - Festival-day trouble is marked as such in the digest.
   - Checked in the game on the Fall 16 fair, before and after 9am; the save was restored afterwards.
10. **An event's lasting choice was made silently.** Fixed in code, not played.
    - Demetrius's cave event asks mushrooms or fruit bats; the mod answered with the first answer, "Mushrooms", as designed.
    - It also logged the answer twice, because it clicked again while the box was still opening.
    - Now each box is answered once, after it has opened, and the chat says what was chosen.
    - Choosing for an absent player is still the rule: nothing else lets the event go on.

Still open:

11. **A lesson can be wrong.** The festival lesson above is still in this save's `lessons.md`. Nothing checks a lesson against the game; only the next trouble can change it. A later step could show each lesson's evidence, or drop lessons whose cause has not been seen for a week.
12. **The copilot's own timing.**
    - It went to Pierre's before 9am once.
    - It bought seeds with a full backpack twice.
    - Its fishing filled the backpack despite its own lesson.
    - These are the model's choices, recorded in the digest; no mod change.
13. **Run 1's walking failures did not come back in run 2**, but this is one save. Farms with other layouts have not been tried.

## Tests

- Mod: 47/47, including four new digest tests (causes, kinds, repeats, festival days).
- Agent: 48/48, including a new morning-message test (lessons, trouble, unattended).
