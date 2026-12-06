# Holiday mode, the forecast and the lesson scorecard

Date: 2026-12-06. Status: revised after an independent review the same day (see "Review" at the end). All four sections were built, reviewed, played in the game and fixed the same day: see [the playtest](2026-12-06-e2e-holiday.md).

[The last round](2026-12-05-fork-and-planner-design.md) built the fork, today's finds and the first farm planner. This doc proposes what to build next:

- **The forecast:** each morning the copilot says what it expects the day to bring, and the mod scores it at night. Over time this shows how far its plans can be trusted.
- **Holiday mode:** the player hands the farm over for several days under a written contract, and comes back to one report.
- **The farm film:** a picture of the farm each day, joined into a film of the farm growing.
- **The lesson scorecard:** the mod counts whether a trouble came back after the copilot wrote a lesson about it. It replaces night school, which the review showed to be large and weak as first drafted.

Three ideas from the same list are left out. The reasons are under "Not now".

**Words used here:**

- **Self-play:** the copilot plays by itself toward a standing goal (`set_self_play`, `Memory/SelfPlay.cs`). The goal is one text file per farm (`MemoryStore.Goal`).
- **The seed:** the text the agent gets at the start of each self-play day. It always carries the memory snapshot (`MemoryTools.Snapshot`).
- **Unattended:** the config switch `SelfPlay.Unattended`. With it the mod closes night screens, chooses professions and skips events (`Autopilot/Unattended.cs`). It also stops waiting for the player after 90 seconds, rests instead of switching off, and turns self-play back on after a restart (`ModEntry.cs`).
- **Standing permission:** a yes that holds without asking: `Autopilot.AlwaysAllow` per kind, or `Autopilot.FullSelfPlay` for all kinds (`Autopilot/ConfirmStanding.cs`). Four kinds are asked always: other players' things, saving a routine, approving a plan, removing a plan's trees (`Autopilot/Permission.cs`).
- **Daily facts:** `days/<date>.facts.json`, written by the mod for every day and final when the night's save is done: gold at start and at bed, shipping, farm purchases (backpack, tool upgrades, buildings, house), holdings value, energy, skills, friendship, mine depth, and who controlled the farmer for how many minutes (`Memory/DailyFacts.cs`).
- **Self-play record:** `selfplay/<date>.json`: tokens, requests, jobs, troubles, items bought and shipped, and what the mod decided for the player.
- **Trouble cause:** the name the mod gives to what a failed job was about, for example "a tree at (72,16) in Farm" or "the backpack was full during harvest" (`Trouble.Causes`). The names come from the mod, not from the model.
- **Lessons:** `lessons.md`, at most 12 lines of free text that the copilot rewrites as a whole (`write_lessons`).
- **The fork:** `scripts/what-if`. It plays two goals from one kept morning on private copies, with one or three repeats, and names a winner only when one branch's worst repeat beats the other's best.

**Measured costs.**

- A copilot day: 0.9–3.0M tokens, 17–29 real minutes, 27–58 model requests (seven summer days on 2026-11-24, the leagues on 2026-12-04 and 05).
- The same day played three times does not end the same. The smallest spread seen is a sixth of the day's gain (`qwen4-max`, 840g on about 5,000g). The fork's fishing repeats spread by about 30%, and `qwen3.8-flash` by half.
- A fork with three repeats per branch is six copilot days. The one measured took 6.2M tokens and about two hours (2026-12-06, a winter day at about 1M tokens). By the range above, six days can cost 5–18M.

## Summary

| # | Feature | For whom | Size | Needs first |
| --- | --- | --- | --- | --- |
| 1 | The forecast | The player, and the copilot itself | Small | Nothing |
| 2 | Holiday mode | The player | Medium to large | The forecast, for the report |
| 3 | The farm film | The player | Small | A one-hour check of the picture function |
| 4 | The lesson scorecard | The copilot | Small | Nothing |

Order: 1, 4, 2, then 3. Reasons are under "Order".

## 1. The forecast

**What the player sees.** One line in the morning letter after a copilot day:

> Yesterday I expected +3,800g to +4,600g. It was +4,120g. Last 14 forecasts: 9 inside the range, usually 400g too high.

**Why.** The copilot plans every day and nothing checks the plan. A forecast with a score answers a question the player has before handing over a week: does it know what a day on this farm is worth? It also gives the copilot a fact about itself that it cannot get any other way.

**When it is made: the morning, not bedtime.** The first idea was a forecast before sleeping. Two things speak against it. The agent's session is replaced every day, so the model that forecasts at night is not the one that plans the next morning. And the weather, the luck and the day's forage are known only in the morning. So the forecast is made with the day plan, in the same model request.

**What is forecast.** The day's **gold change with shipping**: gold at bed minus gold at the start, plus the value in the shipping bin. The copilot can see every part of it, and the daily facts hold it. The fork's combined result is not used here: it includes the change in holdings value, which no tool shows to the copilot. The number can be negative. A day that buys 2,750g of seeds is a correct forecast of about −2,750g.

**How it works.**

1. **The tool.** `write_day_plan` gains an optional `forecast` object:
   - `gold`: the expected gold change with shipping, as `low`, `expected` and `high`;
   - `jobs`: a list of job tool names the plan intends, from a fixed list (`harvest_crops`, `explore_mines`, and so on), not free text;
   - `risk`: one sentence on what is most likely to go wrong.
2. **One forecast per day.** The mod keeps the first forecast of the day and its game time, in `forecasts/<date>.json`. `write_day_plan` can be called again and the plan is replaced as today, but a later forecast is ignored. A forecast written after the first job of the day is kept and marked "not scored".
3. **Scoring, in the mod, with no model.** After the night's save, the mod writes the score next to the forecast:
   - the real gold change with shipping, and whether it fell inside the range;
   - the error of `expected`, in gold;
   - for each named job, whether its last run that day ended done.
4. **The record.** A rolling view over the last 14 scored days: how many fell inside the range, the middle error in gold with its direction, and the middle width of the ranges.
5. **Back to the copilot.** The record is one line in the memory snapshot, which every seed carries. `get_day_briefing` is not used for this: self-play does not call it.
6. **The letter.** The morning letter gains the line above. The letter has 640 characters and already drops the copilot's note when room is short (`MorningLetter.cs:267`). The forecast line is dropped before the note. A config switch `Forecast` turns the feature off.

**Which days are scored.** Only days that were the copilot's from the first minute to bed:

- no minutes played by hand or by asked jobs (`ControlMinutes.Hand` and `Asked` are both 0);
- self-play still on when the day ended.

`PlayerDay` is not enough for this. It is false whenever the player's share is under 60% of the day, so three hours of hand play in the morning would still count as the copilot's day.

**A range that is always right.** A model can make every forecast "−50,000g to +50,000g" and be inside the range every day. Two guards:

- the record shows the middle width of the ranges, so wide ranges are visible;
- a range wider than the larger of 1,500g and the size of `expected` is not accepted. The plan is saved all the same, and the tool's answer says the forecast was not taken and why. The 1,500g floor keeps small and negative days possible.

**Cost.** No extra model request. The forecast adds a few dozen tokens to the plan.

**Done when:**

- A self-play day with a forecast is scored after the night's save, and the next morning's letter shows the line, in all four languages.
- The snapshot carries the record after three scored days.
- A day with any hand play is marked "not scored" and does not change the record.
- A second forecast the same day does not replace the first.
- A range that is too wide is not taken, and the plan is still saved.
- The switch removes the tool field, the snapshot line and the letter line.

## 2. Holiday mode

**What the player sees.** In chat: "Run the farm until Spring 8. Spend at most 5,000g. Don't give gifts." The copilot calls `start_holiday`, and the mod, not the model, writes the contract into a question box:

> **Holiday until Spring 8 (7 days).**
> Goal: keep the crops and animals alive, earn what you can.
> May: ship what the farm gains from today on; buy up to 5,000g in total.
> May not: give gifts, donate to bundles, ship or give what you own today.
> Stops early if: 15M tokens are used, or two days pass with no finished job.
> About 2 to 3.5 real hours and 6 to 21M tokens. Keep the game open. A click or a movement key in the game pauses the holiday.

After the yes the copilot plays. When the holiday ends the game clock stops. The mailbox holds one letter, and the chat holds the full report.

**What exists.** Almost all of the playing:

- unattended plumbing, restart, budgets per day, festival rule, bedtime guard (built 2026-11-24, seven days played with no input; festival days were played in later runs);
- the self-play record per day, daily facts, job entries, troubles;
- a letter per day. Each morning's letter replaces the one before, so the mailbox never holds more than one (`MorningLetter.cs:155`).

What does not exist is a player-facing way to start it. Today a multi-day run means editing `config.json` by hand: `SelfPlay.Unattended`, then `Autopilot.FullSelfPlay` or the `AlwaysAllow` switches. Those stay on after the run. There is no end date, no total spending limit, no list of things to leave alone, no stop at the end, and no single report.

**Parts.**

1. **The contract.** `holiday/contract.json` in the farm's memory folder:
   - the last day (at most 28 days ahead);
   - the goal for the holiday. While a holiday is active the goal is read from the contract, and `goal.txt` is not touched;
   - three kinds, each allowed or not: ship, give gifts, donate to bundles. Selling to shops and trashing are not in the contract: no job does either today;
   - a spending cap for the whole holiday;
   - the floor and the protected list (part 5);
   - a token cap for the whole holiday.
2. **Starting.** `start_holiday` is a job, because a question box needs a job context. It writes a draft contract. The mod builds the question text from the draft file, with the cost estimate, so the player approves what will be enforced and not the model's wording. The new permission kind `StartHoliday` is never skipped, also with `FullSelfPlay` on, and the box has no "always" answer. `end_holiday` ends a holiday from chat.
3. **The contract is the only permission while a holiday is active.** It allows and it forbids. Adding it as one more source of standing permission would not work: `HasStanding` says yes for `FullSelfPlay` before anything else, so a contract that forbids gifts would still give them. So a holiday changes the check itself:
   - a kind the contract allows goes ahead without a question;
   - anything else fails at once with the reason. No question box is opened, since a box waits two real minutes for nobody. This covers the questions inside routines, saving a routine and other players' things;
   - `FullSelfPlay`, `AlwaysAllow`, the 500g `ConfirmSpendAbove` allowance and a campaign's own donation permission (`Campaigns.cs:76`) are all ignored until the holiday ends;
   - two places read `FullSelfPlay` directly and must go through the same check (`RoutineService.cs:60`, `RoutineScheduler.cs:220`).

   The unattended behaviour is read in 13 places. These change to one accessor that is true when the switch is on or a holiday is active. Nothing is written to `config.json`.
4. **The spending cap.** Gold leaves in five places: `Buy`, `BuyBackpack` and the confirm helper (`Macros.cs:731`, `812`, `830`), and the vault bundle twice (`BundleDonations.cs:52`, `161`). Each checks the cap first and fails with the reason when the purchase would pass it. Vault gold counts toward the cap, though it is recorded as `goldPaid` and not as a purchase.
5. **What the copilot may not give away.** The first draft said "nothing it takes out of a chest". That cannot be checked: taking from a chest merges the stack into the backpack and nothing records where an item came from (`Macros.cs:1168`). Two rules replace it:
   - **The floor.** At the start, the mod counts every item the farm holds, by item and quality, in the backpack and all chests. During the holiday the copilot may ship, give or donate only what is above that count. What the farm gains is the copilot's to ship. What the player owned on the day they left stays.
   - **The protected list.** Item ids the player names. These are also not put into machines and not used in crafting.

   Items leave in four places, and each gets the check: `Ship` (`Macros.cs:1002`), the overflow shipping of make-room (`MakeRoom.cs:118`), `Gift` (`Macros.cs:1404`) and bundle donation (`BundleDonations.cs:60`, `169`). The floor does not cover machines: the copilot may smelt ore the player owned and ship the bars, unless the ore is on the protected list. The contract text says so.
6. **Plans.** Plan approval already answers "wait for the player" when unattended (`FarmPlanner.cs:192`). A plan approved before the holiday is built as usual.
7. **Stopping, and holding the clock.** A holiday ends:
   - on the morning after the last day;
   - when the token cap is reached;
   - after two days in a row with no finished job. Playing on would only spend tokens.

   With self-play off the game does not stop by itself. The clock runs, the farmer passes out at 2am, and the next day starts (`PassOutNewDay`). A player back eight hours later would find weeks gone and the animals unfed. So when a holiday ends, the mod holds the clock, as it does while the copilot thinks, until the player touches the game.
8. **Pausing.** A click or a movement key outside a menu ends self-play today (`ModEntry.cs:696`). In a holiday it pauses the holiday. The chat offers to go on or to end it.
9. **The window.** In single-player the game skips its update when the window is not in front and its "pause when out of focus" option is on (`Game1.cs:3902`). The mod turns that off only for the farmhand's guest game. A holiday turns the option off and puts it back at the end. The old value is stored in the contract, so a crash does not lose it.
10. **Surviving a restart.** The contract has two kinds of state, and they are saved differently:
    - gold spent, the floor and the day counters go with the night's save, like other memory. When a day is replayed after a crash, they go back with it;
    - tokens used and the state (active, paused, ended) are written at once. Otherwise a crash loop would forget its tokens every time and never reach the cap.

    Today's resume depends on a flag set when a day ends (`ModEntry.cs:275`). A crash on the first day would leave no flag. A holiday resumes from the contract.
11. **The way back.** At the start the mod copies the save and the memory folder as they are on disk. That is the farm as of that morning. If the holiday starts at noon, the hours played by hand that morning are not in the copy, and the contract text says so. The copy is exempt from the pruning in `MorningSnapshots.Finish`, which today deletes every morning that is not a player's day. Putting it back is done by hand outside the game, with the save and the memory together. The report says where the copy is. The mod does not overwrite a live save.
12. **The homecoming letter and the report.** The daily letters go on as they are. On the last morning the homecoming letter takes the daily letter's place. It holds the headline, and the report holds the rest (`holiday/<first-day>-report.md`, also shown in chat):
    - days played, gold and holdings at the start and the end (daily facts);
    - gold spent against the cap, by item (the self-play records; they hold no shop name);
    - the five largest shipments;
    - skills and friendship changes, campaign and plan progress;
    - what the mod decided for the player (professions, skipped events);
    - what was refused under the contract, by kind;
    - the forecast record over the holiday;
    - the three most frequent trouble causes;
    - tokens and real time used, and why the holiday ended.

**Safe defaults.** When the player names no limits, the contract proposes: ship yes; gifts and donations no; spending cap 0g; the floor on. The player widens it by saying so.

**Cost.** From the measured days: 7 days are 6–21M tokens and 2 to 3.5 real hours. 28 days are 25–84M tokens and 8 to 14 hours. The mod puts the estimate in the question, and the token cap is part of what the player approves.

**Limits of the first version.**

- Single-player only.
- The game must stay open on the player's machine. This is not a cloud service.
- A game crash or a lost provider connection ends the playing until someone starts the game again. Then the holiday goes on.
- One holiday at a time.

**Risks.**

- **Many days of small mistakes add up.** The cap, the floor, the safe defaults and the copy are the guards.
- **The copilot stalls and burns tokens.** The two-day rule and the token cap bound it.
- **The contract check has many sites.** Five for gold, four for items, two for machines and crafting. One missed site is a hole. Each site gets a fixture test.

**Done when:**

- `start_holiday` shows the contract text from the file, starts only after the yes, also with `FullSelfPlay` on, and ends by itself on the right morning.
- With `FullSelfPlay` on and gifts forbidden, a gift job fails at once and no question box opens.
- `config.json` is byte-identical before and after, and the game's focus option is back to its old value.
- A purchase past the cap fails at each of the five sites, and with a cap of 0g a 100g purchase fails.
- An item at its floor is not shipped, given or donated at each of the four sites, and one above the floor is.
- After the holiday ends the clock does not move for ten real minutes with no input.
- Touching the game pauses the holiday, and the chat can resume it.
- Stopping the game on the first day and starting it again goes on with the holiday, with the tokens of the lost day still counted.
- Three days with no input end with one letter and a report, in all four languages.
- The copy is still there after the holiday and after a night's pruning.

## 3. The farm film

**What the player sees.** A folder of pictures, one of the whole farm per day, and a script that joins them into a short film: the farm from the first spring to today, with the date in a corner.

**How the game takes a picture.** `Game1.takeMapScreenshot` renders a whole map to a PNG file. Read from the game's source:

- It draws the map the farmer is on. The private form takes a location, but uses it only for the size (`Game1.cs:16613`). The pixels come from the normal draw of the current map (`Game1.cs:16680`). So the farm cannot be pictured from inside the farmhouse.
- It runs on the main thread: about nine full draws for a standard farm, then the PNG encoding. The game stalls for that time.
- Everything on screen is in the picture: the farmer, the weather, the light of that hour, and what mods draw into the world.
- The file goes to the game's own screenshot folder. The folder cannot be chosen.
- The file is opened without being cut to length and is not closed (`Game1.cs:16710`). A second picture under the same name can leave old bytes at the end, and the file may not be complete on disk at once.

**How it works.**

- The mod takes the picture the first time the farmer steps onto the farm each day, before 9am. On a day the farmer comes out later, no picture is taken: evening light next to morning light would make the film flicker.
- The file is named by save and date. An existing file of that name is deleted first.
- The mod's own drawings (plan ghosts, guide marks) are switched off for the moment of the picture. Other mods' drawings may appear.
- `scripts/farm-film` takes the screenshot folder as an argument and joins a save's pictures with ffmpeg, which the highlight reel already uses (`scripts/selfplay/reel.mjs`). It is run with the game closed.
- A config switch `FarmFilm`, off by default, because of the stall and the disk space.

**Check first (one hour).** Take one picture on the farm at scale 0.25. Measure the stall and the file size. Check that the file is complete while the game still runs, and where the folder is on Linux.

**Done when:** seven days in a row produce seven pictures with matching framing, the script produces a film from them, a day the farmer comes out after 9am has no picture, and with the switch off no picture is taken.

## 4. The lesson scorecard

**What it is.** The copilot writes lessons for itself when a trouble cause comes back on two or more days. The prompt tells it to "change the ones that did not stop a trouble" (`MemoryTools.cs:97`), but nothing tells it which ones those are. The scorecard does: for each cause the copilot was asked to write a lesson about, the mod counts the failures with that cause before and after.

In the seed:

> Lessons written on Winter 20:
> "a tree at (72,16) in Farm": 6 failures in the 5 days before, 1 in the 5 days since.
> "the backpack was full during fish": 4 before, 5 since. The lesson did not stop it: change it.

**How it works.**

1. When `write_lessons` is called, the mod records the date and the causes that were due at that moment, in `lessons/history.json`. The causes are the mod's own names, so no lesson text has to be matched or marked. `lessons.md` stays free text.
2. Each morning the mod counts, for each recorded cause, the failures in the five copilot days before the write and in the copilot days since, up to five. The trouble records per day already exist.
3. The seed shows the causes of the last two writes with their counts. A cause with as many failures since as before gets the sentence "the lesson did not stop it".
4. Nothing is removed or rewritten by the mod. The copilot decides what to do with the numbers.

**What it does not show.** The count compares different days. A cause can stop because the tree was cut, because the season changed, or because the copilot did other work. The seed says "since", not "because". It is a prompt for the copilot to look again. It proves nothing.

**Cost.** No model request and no run. A few lines in the seed.

**Done when:**

- A `write_lessons` call on a day with due causes records them.
- Five copilot days later the seed shows before and after counts that match the trouble records.
- Days the player played are not counted on either side.
- A cause with no failures before and none since is not shown.

## Not now

- **Night school** (testing a lesson by playing yesterday with it and without it). The review found that it is a large piece of work with a weak judge:
  - A branch "without the lesson" writes the lesson again. Its memory still holds the troubles, and the seed and `write_day_plan` both tell the copilot to write lessons from them. It needs a switch in the mod and the agent that freezes lessons for a run.
  - The league gives all entries one memory copy (`league.mjs:17`). Two branches with different lessons need a memory per entry.
  - Lessons have no identity. The file is rewritten as a whole each time, so a mark inside it would be read as lesson text. A removed lesson would be written again the next morning.
  - The morning of the day is not kept. A lesson is written after 6am, and the kept morning does not contain it.
  - A lesson about one blocked tile moves a day's gold by far less than the spread between equal runs. Almost every test would end "no difference seen" at 5–18M tokens. With three repeats the fork's rule also names a winner between equal branches about 1 time in 10, so a harmless lesson would be removed 1 time in 20.

  If it is built later, it should judge by failed and partial jobs with the lesson's cause, not by gold, and never remove a lesson on one test. The scorecard gives the cheap half of the answer first.
- **The expedition contract** (a mine run with a target floor, a turn-back health and a food allowance). `explore_mines` goes down at most 20 floors and leaves when health falls under 30% or energy is low. It cannot eat, use bombs or enter the Skull Cavern. Those are the real work, and a contract on top of today's job would promise more than the job can do. It belongs in its own doc about mining.
- **The co-op farmhand.** I listed it as new. It is not: the farmhand was built on 2026-12-04 ([design](2026-12-04-brave-features-design.md), section 6). What is still open there is a live playtest of the automated invitation.

## Order

1. **The forecast.** Small, no dependencies, and the holiday report reads its record.
2. **The lesson scorecard.** Small and free, and independent of the rest.
3. **Holiday mode.** The largest gain for a player. The contract check and its sites first, with fixtures. Then the clock, the restart state and the copy. Then the report.
4. **The farm film.** Independent and small. It can be built at any point after its check, and a holiday is the best material for it.

## Open questions

1. Should the forecast also run on the player's own days, as "what I would expect from this day", to compare with what the player did?
2. Should a click on the game window pause a holiday, as proposed, or should the first click after the window comes to the front be ignored, so that looking does not interrupt?
3. Should the floor also cover machines and crafting, so that nothing the player owned is used up at all? That is safer and makes the copilot less useful: it could not smelt stored ore.
4. Should the scorecard reach the player, as a line in the letter, or stay between the mod and the copilot?

## Review

An independent agent checked the first draft against the mod, the scripts, the agent and the decompiled game on 2026-12-06. It ran nothing. I checked its main findings in the sources before changing the doc. Corrections made:

1. **Farm film.** The private picture function cannot render a map the farmer is not on. The picture is now taken on the first step onto the farm, and the doc states the stall, the file handling and what ends up in the picture.
2. **Holiday.** Nothing stopped the game after a holiday ended, so days would have gone on passing. The mod now holds the clock.
3. **Holiday.** The game pauses when its window is not in front. The holiday turns that option off and restores it.
4. **Holiday.** A contract added as one more standing permission could not forbid anything while `FullSelfPlay` or `AlwaysAllow` is on, and the 500g allowance and campaign donations went around it. The contract is now the only permission while active, and a forbidden kind fails at once without a box.
5. **Holiday.** Sell and trash gate nothing in the code. They were dropped. The four sites where items leave and the five where gold leaves are listed.
6. **Holiday.** "Nothing taken from a chest" cannot be told apart. The floor replaces it.
7. **Holiday.** The token cap and the resume did not survive a restart. The state is now saved in two ways, and the resume reads the contract.
8. **Holiday.** There was no first morning to pin unless Other You is on. The copy is made at the start and exempted from pruning.
9. **Holiday.** The mailbox never holds more than one daily letter, so the reason for dropping them was wrong. They stay, and the homecoming letter takes the last one's place.
10. **Holiday.** Purchases are in the self-play records, not in the daily facts, and hold no shop name. Vault gold was added to the cap.
11. **Holiday.** The yes is now bound to text the mod builds from the contract file, the start is a job, and the box has no "always".
12. **Forecast.** `PlayerDay` does not mean the copilot played the whole day. Scoring now needs zero hand minutes and self-play on at the end, and only the first forecast of the day counts.
13. **Forecast.** The combined result is often near zero or negative and includes holdings the copilot cannot see. The forecast is now gold change with shipping, the width rule has a 1,500g floor, errors are in gold, and a refused forecast no longer loses the plan.
14. **Forecast.** Self-play does not call `get_day_briefing`. The record goes into the memory snapshot.
15. **Forecast.** Planned jobs are now a fixed list of tool names. The letter line was cut to one, and the example agrees with the 14-day record.
16. **Night school.** Six separate problems (see "Not now"). It was moved out and the lesson scorecard was added in its place.
17. **Numbers.** 28 days are 25–84M tokens, not "about 40M". The 6.2M fork was one cheap winter day. "A sixth of the gain" is the smallest spread seen, not the usual one. The three-repeat fork ran on 2026-12-06.

Not verified: the default of the game's focus option and the screenshot folder on Linux (the files are not in the decompiled copy); the real stall and file size of a map picture; whether holding the clock after a holiday works with the game's own 2am rule when the holiday ends late in a day; how many days of trouble records are kept. The scorecard and the floor were written after the review and have not been reviewed.
