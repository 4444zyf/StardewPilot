# Interesting features after the 50-day run

Date: 2026-11-29. Status: revised after an independent review the same day (see "Review" at the end). Sections 0, 1 and R built on 2026-11-29 by Codex agents, reviewed, played in the game and fixed: see [the playtest](2026-11-29-e2e-backpack-letter.md) and [the re-check](2026-11-29-e2e-recheck.md). Sections 3, 4 and 2 built, reviewed, played and fixed the same day: see [the league](2026-11-29-model-league.md), [the live night shift](2026-11-29-night-shift-live.md) and [the campaigns playtest](2026-11-29-e2e-campaigns.md). See the donation spike below.

The mod has now played 64 unattended game days: 14 by its own copilot and 50 by Codex ([run 1](2026-11-24-what-next-design.md), [run 2](2026-11-25-learning-from-trouble-design.md), [the Codex run](2026-11-28-codex-50-day-playtest.md)). This doc proposes what to build on that: one repair that must come first, a runner, four new features, and two ideas that are not new.

**Words used here:**

- **Self-play:** the F10 mode in which the copilot chooses the work.
- **Unattended:** nobody at the keyboard, for days of game time (`SelfPlay.Unattended`).
- **Day record:** the file the mod writes per self-played day (`selfplay/<date>.json`): money, jobs, failures, requests, tokens, real minutes, and what the mod did for the absent player.
- **Gathering jobs:** `fish`, `harvest_crops`, `collect_forage`, `tend_animals`, `explore_mines`.

## Summary

| # | Feature | For whom | Size | Needs first |
| --- | --- | --- | --- | --- |
| 0 | Room in the backpack, bed guard, hay | Every self-play player | Medium | Nothing |
| 1 | The morning letter | The player | Small to medium | Typed day-record entries (part of 1) |
| R | The runner | Us; needed by 3 and 4 | Medium | Nothing |
| 3 | The model league | The player (which model) and us | Small, given R | R |
| 4 | The night shift | Us | Large | R, a committed testkit |
| 2 | Campaigns | The player | Large | A donation spike |

Order: 0, 1, R, 3, 4, 2. Reasons under "Order".

## 0. Room in the backpack (first)

**The evidence, by player.** Counted per job in the day records:

| Days | Player | Full-backpack stops | Days |
| --- | --- | --- | --- |
| Summer Y2 | the mod's own copilot (pi) | 5 | 13 |
| Fall Y2 | Codex | 84 | 28 |
| Winter Y2 | Codex | 35 | 23 |

The large numbers are Codex's, which fished all day. The mod's own copilot hit the limit far less, but it also gathered less. Either way the mod never makes room, and on the dev save it cannot: `put_things_away` ran 16 times in the 64 days and 13 ended "The big chest on the farm (68,17) is full", because an item goes only to the chest already holding its kind (`Autopilot/Macros.cs`, the put-away plan) and the toolbar row (12 of 24 slots) is never touched.

What exists: `put_things_away`, `ship_items` (keeps one of each item a bundle needs), the trouble digest. Nothing buys a backpack: Pierre's backpack is a tile action (`BuyBackpack`), not shop stock, so `buy_items` cannot reach it. The dev save has 24 slots; the next size (36) costs 10,000g.

Parts, most effective first:

1. **`buy_backpack`.** A new job: walk to Pierre's (open hours), use the backpack tile, answer the game's question, wait out the "hold up the item" screen. It is a purchase over `ConfirmSpendAbove`, so it asks, or follows `FullSelfPlay` / `AlwaysAllow.Spend`. It refuses with a clear reason when the backpack is already the largest, the money is short, or the shop is closed.
2. **Suggest it, but only where it can happen.** The self-play step and the briefing name the upgrade when the backpack stopped two or more gathering jobs in the last three self-played days (summed over all jobs, not per job as the digest does) and the farm holds at least three times the price. When spending would be refused (unattended without `FullSelfPlay` or `AlwaysAllow.Spend`), it is not suggested to the copilot; it goes into the morning letter for the player instead.
3. **Overflow when putting away.** `put_things_away` (and the make-room step below) puts an item that fits no chest of its kind into any of the player's own chests with a free slot, nearest first, and the report says so: "The fish chest is full: put Sardine x6 in the chest at (70,17)." The player's sorting still wins when there is room.
4. **Free slots in the step brief.** Each self-play step carries the free slots next to time, energy and money (`ModEntry.cs`, the step brief), so the copilot sees it before it starts a gathering job. A job only reports at its end, so a warning from the job itself would come too late.
5. **Make room during a job** (`Autopilot.MakeRoom`: `off`, `store`, `store-and-ship`; default `off`, and `store` in unattended self-play).
   - When a gathering job (not `explore_mines`) fills the backpack, it walks home, puts things away as in part 3, and walks back to where it was. At most once per job, and only when the round trip fits before the stop time.
   - `store-and-ship` also ships what fits no chest, and only with the standing permission to ship or `FullSelfPlay`. Items a bundle needs are never shipped by this step.
   - The report says what it did: "Went home at 1:20pm, stored 14 kinds, went back; 31 fish in all."

**Bed guard.** `go_to_bed` was refused 41 times. The day plan is free text, so "nothing left in the plan" cannot be checked. Instead, with facts the mod has:
- In winter, when no crop on the farm needs water (outside the greenhouse), the earliest bed time is 4pm instead of `EarliestBedTime`.
- The guard refuses at most twice a day. A third call is allowed, and the day record counts it as an early bed (time and energy left), so the trouble digest can show a habit of it.

**Hay into the silo.** In `tend_animals`, after feeding: when the backpack holds hay and a silo on the farm has room, walk to the silo with the hay as the held item and use it (the game's `BuildingSilo` action stores it). The report says how much went in.

**Done when:**
- `buy_backpack` buys the 36-slot backpack in the game, and refuses when it should;
- a 3-day unattended run from the Fall 2 backup save with the mod's own copilot has fewer full-backpack stops per 100 gathering jobs than the same days had (baseline from the Codex run's Fall 2–4 records, stated in the report), with no lost items;
- the guard never refuses more than twice a day;
- hay bought in the run ends up in the silo.

## 1. The morning letter

After a day the copilot played, a letter waits in the farm's mailbox the next morning, in the game's own letter screen.

> Dear Sebastian,
>
> Yesterday I sold 14 fish and 9 eggs for 3,120g. The Traveling Cart had a Pufferfish, so I bought it for the Specialty Fish bundle (1,000g).
>
> Zasko stood in the coop door again and I waited ten minutes for her. Mining reached level 5 last night; I chose Miner for you, because nobody was there to choose.
>
> Your farmhand

- **Why:** unattended play makes choices for the player (a profession, an event's answer, a purchase). Today they are in a JSON file and a chat line that has scrolled away.
- **When:** the morning after a day with at least one self-play job. Not after a day played by hand.

**What the letter needs, which the record lacks today:**
- **Typed choices.** `actedForPlayer` is English strings capped at 40 and mixed with "Closed the shipping summary". The day record gets a typed list `choices`: `{kind: profession|event-answer|purchase|question-closed, values...}`, with no screen-closing noise.
- **The night's choices.** Level-ups happen after the day record is written. The mod writes the letter at day start, after the night screens, so it includes them.
- **Sold and bought.** The record gets per-day totals from the jobs: items shipped (name, count, value), items bought (name, count, price). The shipping bin's night tally is read from the game at day start.

**Who writes it.** The mod builds the facts at day start. The copilot's night summary (`write_day_summary`) gets an optional field `letter` for tone and the one or two things it thinks matter; the mod puts the facts the copilot could not know (the night's choices, the tally) first. Without a model, or with no `letter`, the mod writes a plain letter from i18n templates in the game's language (en, zh, fr, ru).

**How (mod):**
- The text is served through SMAPI's content pipeline as an entry of `Data/mail`, key `StardewPilot.Day.<date>`, and the key is added to the player's mailbox at day start.
- The letter format uses several characters: `^` (line break), `@` (farmer's name), `%` and `[`…`]` (items and commands), `${`…`}$` (gender), `¦`, and `< = > $ \` +`, which draw as icons. The mod removes or replaces each in the text. It ends the letter with a `[#]` title so the collections tab shows it by name.
- The screen paginates, so no cutting is needed; the mod still caps the length at a few hundred characters for readability.
- **Only the newest unread letter.** When a new letter is added, an older unread StardewPilot letter is removed from the mailbox. Reloading the same day does not add it twice.
- The game moves a read key into `mailReceived`. An unknown key (the mod removed) is harmless by the game's code: the mailbox drops it and the collections tab skips it. Texts older than a year are dropped from the mod's store.
- In co-op it goes only to the player whose copilot played.
- **Setting:** `SelfPlay.MorningLetter`, on by default.

**Done when:** after an unattended day the letter is in the mailbox, opens and reads correctly in English and Chinese, names every choice made for the player including the night's, and the save loads with the mod removed.

## R. The runner

The Codex run was held together by hand: back up the save, write the config, start the game, start the players, watch, collect, stop, restore. `scripts/codex-player/` has a keeper, a one-call pilot, a guard loop and a playbook, with hard-coded paths (`/home/sebastian/.local/share/stardewpilot-testbed/codex`, display `:1`). The runner makes it one command:

```
scripts/selfplay-run --save Test_454395324 --days 3 --player pi --goal "..." --out runs/<date>-<name>
```

- **It never writes the original save.** It copies the save and its memory folder to a new save name and plays the copy, so a crash leaves the original as it was.
- It writes the mod config for the run (`Unattended`, `FullSelfPlay` or the `AlwaysAllow` set, named in the result) and puts the old one back, also after a crash (`trap`).
- `pi` uses the mod's own copilot; with the wrapper, the model choice is the settings page's, so the runner sets that choice and records it. `codex:<model>` and other outside players call the bridge tools from the shell, as in the Codex run.
- It starts the game, waits for the bridge, starts the player, and restarts either if it dies (the guard).
- **A snapshot per morning.** It copies the save folder at each day start into the run folder, so a failure can be replayed from that morning.
- It stops at the day count, a real-time limit or a request limit, then stops the game.
- **Output:** the day records, the SMAPI log, the morning snapshots, and `result.json`: money at start and end, jobs done/failed/partly done, full-backpack stops per 100 gathering jobs, collapses, early beds, halts, requests, tokens and real minutes (tokens only for `pi`; outside players report their own if they can), plus the luck and weather of each day.
- The day record gets a `collapsed` flag (passed out or knocked out) and the bed time, so these are not read from capped job lines.
- Paths and the display come from arguments or the environment, not from `/home/sebastian/.local/share/stardewpilot-testbed`.
- It never commits, pushes or uploads anything.

## 3. The model league

The same save, the same days, the same goal, different models (or the same model and two builds of the mod). A table at the end.

- **Why:** the settings page lets a player choose a model, and we cannot tell them which is good enough. And whether a change to the mod made play better is judged today by reading logs.
- **What is compared:** gold at the end plus the value of what was bought for the farm (backpack, buildings, tools); failed and partly done jobs per day; collapses and early beds; requests and tokens per day.
- **Runs are not repeatable in detail.** The game seeds each new day partly from the steps taken, so luck and weather diverge after the first day or two. The runner records them per day and the table shows them; every entry is run twice and both results are shown, never an average.
- **The window.** From the Fall 2 backup save (an ordinary week with a festival on day 15, not in it), three days per run to begin with. A game day takes 11–27 real minutes with pi (mean about 20), so a three-day run is about an hour.
- **Output:** `runs/league-<date>/table.md` and the result files. Local only; the website is a separate decision each time.
- **Done when:** two entries (two models, or one model and two builds) have two runs each over the same days, and the table is written. If the two runs of one entry differ more than the entries do, that is the finding.

## 4. The night shift

While you sleep, a model plays a copy of the dev save. The mod records what failed, and a coding agent proposes fixes on local branches. In the morning there is a report and a set of proposals.

1. **Play.** The supervisor builds pinned local `main` with deployment disabled. It plays N days with pi in a private SMAPI mods directory and XDG profile. It archives each morning's save and memory.
2. **Collect and choose.** The supervisor correlates day trouble records and SMAPI traces by job occurrence. The most specific cause contributes to the count. It chooses up to three recurring or actionable failures that have no open proposal.
3. **Fix.** An offline agent shell edits source in a worktree. Local tests and builds use worktree outputs and deployment disabled. The agent can submit a declarative replay plan.
4. **Gate and replay.** The supervisor checks the candidate's raw staged blobs for protected paths, build and test wiring, and suppression. It builds the approved tree and runs both replay phases in separate private profiles with the same morning inputs and plan. TestKit is staged there with a private command directory and verifies the replay and loaded save IDs before acting.
5. **Review and report.** The review agent sees the diff and read-only supervisor evidence. A checked proposal requires clean phase exits, the original job failure before, and success for that job after. A reviewed proposal without a runnable replay is marked not checked. Failed attempts are recorded separately. `runs/night/<date>.md` includes the source base and tooling fingerprint.
6. **Recover.** The supervisor journals owned processes, staged profiles and branch promotion under a lock. Cleanup reaps the process groups and their descendants, removes the private profiles, and reconciles retained branches with `open.json`. The installed mod, source saves and source memory are outside the night’s write scope.

The model provider receives the agent context. The default Codex shell has no Git remote or network, and the CLI disables additional network tools. Live custom agents require an explicit opt-in. Request and token budgets are observed limits. The supervisor checks the remaining budget before dispatch and gives orchestration and cleanup their own time limits.

## 2. Campaigns

A goal that spans seasons, with a board that shows how far it is. "Finish the Crafts Room." "Six hearts with Leah by Winter 1." "100,000g by the end of Fall."

- **What exists:** a standing goal (one line of text), a plan per day, `get_bundle_plan`, `get_relationships`, `get_gift_ideas`.
- **What is missing:** nothing measures the goal; nothing puts an item into a bundle; nothing remembers across days what was tried.

### The design

- **A campaign is structured.** `set_campaign` takes a kind and a target, which the mod checks:

  | Kind | Target | The mod measures |
  | --- | --- | --- |
  | `bundles` | one Community Center room, or all | bundles done, items missing, which are in a chest already, the last day for each |
  | `friendship` | a villager and hearts. The cap is 8 before dating, 10 while dating or for a non-datable villager, and 14 for a spouse. | points, gifts this week, birthday, loved gifts on hand |
  | `money` | gold and a date | money, the seven-day average, what a day must bring |
  | `skill` or `mines` | a level or a floor | where it stands |

- **The mod computes, the model words.** The day's facts carry each campaign's progress, pace and what closes soon. At most three campaigns; the first leads.
- **`donate_to_bundle`** (new job). Deposits only work in the Community Center's own bundle menu (the pause-menu view does not allow them), through the area's lock, the slot clicks and partial stacks; a finished bundle plays the room's reward and animation. Rooms open in the game's order. **A spike comes first:** donate one item to one bundle on the dev save from code, and see what the menu needs.
  - It gives items away for good, so it asks like a gift; a `bundles` campaign asks once when it is set and keeps the answer.
  - The Vault's bundles are paid in gold: a spend, under the spend permission, never the campaign's.
- **The board** is a new screen opened from the chat window (the chat has no tabs today): each campaign with a bar, the next three steps, what closes soon. One line goes into the morning letter.
- **Milestones** (a finished bundle, a new heart): one chat line and a line in the next letter. A met target ends the campaign.
- **Permissions stay as they are.** Gifts for a friendship campaign ask as gifts do now. Learned gifting habits still never enter the self-play seed (apprentice mode's rule).

### Donation spike

The Stardew Valley 1.6 decompile shows CommunityCenter.checkBundle acquiring the room’s mutex before creating JunimoNoteMenu. The room update releases that lock when no menu is open. The job walks to the in-world note and opens the menu in the lock callback. It checks the game’s room unlock rule and note tile before and after the walk. The game opens the Crafts Room first, then the Pantry and Fish Tank after one bundle, the Boiler Room after two, the Bulletin Board after three, and the Vault after four.

The game’s Bundle matcher selects the ingredient. The menu holds partial stacks for one slot and returns them if there are too few. The job validates the combined backpack count, deposits through the menu, and returns any unspent cursor items before yielding. Menu completion sets the reward flag, checks for newly unlocked notes, and schedules the room restoration on exit. The game leaves the reward available for the player to claim. Vault payments use the same menu’s purchase button and the spend confirmation.

The spike was checked against the decompiled game and compiled with deployment disabled. A live donation, reward, restoration, and split-stack check still needs a copied save.

### Risks

- **Selling what a bundle needs.** `ship_items` keeps one of each bundle item today; a stack the bundle needs (99 Wood) is not kept. With a `bundles` campaign on, the full count is kept.
- **A campaign that cannot be met this year:** the mod says so with the next date.
- **The goal text, the campaigns and the day plan disagree:** the goal is the player's words, campaigns are measured, the plan is today.

Done when: with a `bundles` campaign on one room and nobody at the keyboard, self-play finishes one bundle whose items it had to grow, catch or buy, and the board shows it.

## Not new

- **Watch me and learn.** Apprentice mode watches the player and finds habits, teach by showing turns a shown task into a routine, and self-play follows the habits when asked to. Still missing, from apprentice mode's own list: which items the player keeps or sells, and whom they talk to.
- **A farmhand in co-op.** Option 4 of the [earlier doc](2026-11-24-what-next-design.md), unchanged: a one-week spike.

## Order

1. **0, the backpack**, with the bed guard and the hay step: the 0.4.2 release, with everything the three runs fixed.
2. **1, the letter.** The first thing here a player will notice.
3. **R, the runner.** The Codex harness turned into one command, with snapshots and a result file. Its first use is the end-to-end test of 0 and 1.
4. **3, the league.** The runner called several times and a table.
5. **4, the night shift.** Needs the runner's snapshots and the committed testkit. The replay is its check, not the league.
6. **2, campaigns,** starting with the donation spike. Largest for the player, most new game code.

## Open questions

1. Should `MakeRoom` be on in ordinary self-play too, or only unattended? (Built: only unattended by default.)
2. Is the letter signed "Your farmhand", or by a name the player gives the copilot? (Built: "Your farmhand", i18n.)
3. Which models go into the first league? Those signed in on this machine.
4. Where does the night shift run: this machine at night, or a second one?

## Review

An independent agent reviewed the first version on 2026-11-29 against the code, the day records and the decompiled game. Changes made:

1. **The league's fairness claim was wrong:** the game seeds each day partly from steps taken, so weather and luck diverge. Runs now record them.
2. **`MakeRoom: store` would not have made room on the dev save** (13 of 16 put-aways ended "chest full"). Added overflow into any chest, and made the backpack purchase the first part.
3. **The headline number was Codex's**, not the mod's own copilot's. The table by player is in; the "done when" is per 100 gathering jobs, from the Fall 2 save, against a stated baseline.
4. **The letter's facts were not in the record:** night choices come after it, nothing typed, no sold or bought items. Added typed choices, sold/bought totals, and a letter built at day start.
5. **"No open line in the plan" could not be computed** (free text). The bed guard now uses facts the mod has.
6. **Donation is larger than stated:** the real menu, the room order, the Vault paid in gold, no tab in the chat. Campaigns are Large with a spike first.
7. **Night shift rested on things that do not exist:** per-day saves, a committed testkit, one game folder for parallel fixes, a path list. All addressed; fixes run one at a time.
8. **The runner** must play a copy of the save, set the wrapper's model, record collapses and bed times, and state its permissions.
9. **`buy_backpack` would loop unattended** without spend permission; it is now suggested only when spending is allowed.
10. **A warning from the job comes after the job;** free slots go into the step brief.
11. **Letter format:** more special characters, the `[#]` title, keep only the newest unread, no double add on reload; `mailReceived` is set by the game on read.
12. **Timings and costs:** pi days take 11–27 real minutes.
13. **Order:** the runner is its own item; the night shift no longer depends on the league.
14. Smaller: the bundle keep exists for one item only; `BundleHelper`/`BundlePlan`, not the item finder; the digest counts per job; friendship hearts cap at 8 for datable villagers.
