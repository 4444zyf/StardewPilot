# The fork and the farm planner

Date: 2026-12-05. Status: revised after an independent review the same day (see "Review" at the end). Sections 1 (the fork) and 3 (today's finds) were built, reviewed, played in the game and fixed the same day: see [the playtest](2026-12-05-e2e-fork.md). Section 2 (the planner, first version) was built, reviewed, played and fixed on 2026-12-05 and 06: sections 6 and 7 of the playtest.

[The last round](2026-12-04-brave-features-design.md) built the Other You replay, the reel, the league changes, the farmhand and learned routines. This doc proposes what to build next:

- **The fork** answers "what if?" before the day is played: the copilot plays two choices on private copies of the save, and a letter compares them.
- **The farm planner** lets the copilot change the shape of the farm: it drafts a layout, shows it as ghosts on the ground, and builds it over several days after the player approves.
- **Today's finds** is a small addition to the morning letter. It replaces the scouting idea, which the review settled without a spike.

Three other ideas from the same list are left out for now. The reasons are under "Not now".

**Words used here:**

- **Runner:** `scripts/selfplay-run`. It plays a copy of a save in a private profile and writes `result.json`, day records and daily facts. It refuses to start while any SMAPI process is running (`scripts/selfplay/run.mjs:274`). It builds the mod from this repo (`scripts/selfplay/private.mjs:38`) and needs a Steam-free game copy (`scripts/selfplay/options.mjs:147`).
- **League:** `scripts/selfplay-league`. It runs several entries from one starting save with repeats, resumes a missing repeat, and names a winner only when one entry's worst repeat beats the other's best (`scripts/selfplay/league.mjs`).
- **Daily facts:** `days/<date>.facts.json`, written by the mod for every day (`Memory/DailyFacts.cs`): gold at start and at bed, shipping, farm purchases, energy, skill experience, friendship changes, mine depth. It does not record items gained.
- **Job entries:** the typed list of jobs in a day record, each with a job name, an outcome and a summary (`Memory/JobEntries.cs`).
- **Hand-off:** a JSON file a script writes into the farm's memory folder, which the mod turns into a letter.
- **Branch:** one of the choices in a fork, played as its own run.

**Measured costs.** From the league on 2026-12-04, from the Winter 24 backup at 159,728g:

- A copilot day used 27–36 model requests and 1.06–2.14M tokens, and took 21–29 real minutes.
- Three repeats of the same day with `qwen4-max` gained 4,403–5,243g: a spread of 840g, about a sixth of the gain.
- Three repeats with `qwen3.8-flash` gained 2,186–4,276g: a spread of 2,090g, about half of the best gain.
- Earlier, two repeats of the same 2 days ended 3,603g apart on a farm with 24k gold.

## Summary

| # | Feature | For whom | Size | Needs first |
| --- | --- | --- | --- | --- |
| 1 | The fork: two choices played, one letter | The player, on a dev machine for now | Small to medium | A holdings value in the daily facts; a goal per league entry |
| 2 | The farm planner: draft, ghosts, build | The player | Large | A half-day spike (craft, draw, check a placement) |
| 3 | Today's finds in the morning letter | The player | Small | Nothing |

Order: 1, 3, the spike for 2, then 2. Reasons are under "Order".

## 1. The fork

**What the player sees.** In chat: "Tomorrow, should I mine or fish?" The copilot answers that it can try both, and names the cost in real minutes and tokens. The player goes to bed and closes the game, and starts `scripts/what-if`. The next time the game is opened, the mailbox holds a letter:

> You asked: mine or fish?
> **Mining:** gold +310, things kept worth +2,900g, reached floor 45, energy 12 of 270 at bed.
> **Fishing:** gold +4,250, things kept worth +0g, fishing +410 xp, energy 140 of 270 at bed.
> Each was played once, so this is one sample of each, not a verdict.

The player still chooses. Nothing from either branch reaches the real save.

**Dev machine only, for now.** The runner builds the mod from the repo and needs a Steam-free copy of the game. A player who installed the release has neither. So the first version is for this machine and for anyone who has cloned the repo. Packaging the runner for players is its own piece of work and is not in this doc.

**How it works.**

1. **Asking.** A new tool `ask_what_if` takes a question and two branches, each with a short label and a goal sentence. The mod writes `whatif/pending.json` in the farm's memory folder at once, with the date of the morning it is about. Other memory files are written only when the day is saved (`Memory/MemoryStore.cs:405`), and a question must survive quitting without sleeping. One question can be pending. A later one replaces it.
2. **The morning save.** The fork needs the save as it is at the start of the day in question, which exists once the player has slept. The mod copies a morning's save and memory today only when Other You is enabled and the game is single-player (`ModEntry.cs:1020`), and `MorningSnapshots.Finish` later drops mornings that were not a player's day and keeps only three. The fork changes both: a morning is copied whenever a question is pending for it, and `Finish` leaves a morning with an unanswered question alone. If the morning is gone anyway, the script says so and clears the question.
3. **Playing.** `scripts/what-if` is a thin caller of the league. The league gains a goal per entry (today `--goal` is one for all entries, `league.mjs:21`). The script starts a league from the kept morning with one entry per branch, one day, full permissions. Full permissions matter: a branch that sells must be allowed to sell. Repeats, resume of an interrupted branch and the verdict rule come from the league as they are.
4. **Keeping the question out of the branches.** A kept morning's memory is copied to the run as it is (`run.mjs:328`). The script removes `whatif/` from the copy, so a branch copilot does not read the question it is part of.
5. **The hand-off.** The script writes `whatif/<date>.json`: the question, and for each branch its label, goal, daily facts per repeat, job entries, failed jobs, tokens and real minutes. It does not delete the kept morning.
6. **The letter.** The fork gets its own letter class, folder, mail key prefix and config switch. The Other You letter cannot be reused as it is: it requires the player's facts, exits when Other You is off, and removes other keys with its own prefix (`Memory/OtherYouLetter.cs:56,86,134`). The shared parts (mail asset edit, receipt, language change, first in the mailbox) move to a common helper. `Deliver` runs at day start, which also happens after a load, so the letter arrives on the morning it is about. When both letters are due, the fork comes first: it is about today.

**What "better" means.** Gold alone would mislead. A mining day ends with ore in a chest and little gold. So the daily facts gain a **holdings value**: the sale value of everything in the backpack and the farm's chests, at the start of the day and at bed. The letter shows gold change and holdings change apart. This is a small change to `DayFactsRecorder` and it also improves the Other You letter.

**Noise.** The league numbers above show that a single run decides nothing: two identical `qwen3.8-flash` runs can differ by half a day's gain. The rules:

- With one repeat per branch (the default), the letter shows the facts of each branch and says they are one sample each. It names no winner.
- With `--repeats 3`, the league's rule applies: a winner is named only when the worst repeat of one branch beats the best of the other. With equal branches this rule still names a winner by chance about 1 time in 10, and the letter says how many repeats it rests on.
- Two repeats are not offered for a verdict. With equal branches the rule would name a winner 1 time in 3.

**Cost.** Two branches, one repeat: 2–4M tokens and 45–60 real minutes. Three repeats: 6–13M tokens and about 2.5–3 hours. The copilot states the estimate when the question is asked.

**Limits of the first version.**

- Single-player saves only.
- One day per branch. Questions that pay off over several days ("sell the gold bars or keep them for sprinklers?") wait for a later version.
- Two branches.
- The letter lists each branch's jobs as they were. It does not judge whether a branch followed its goal. The player can see that from the list.
- The branches share the save's seed, so daily luck, weather and shop stock match. Mine layouts, ore and fish bites do not (see section 3). That is part of the noise.

**Done when:**

- A question asked in chat, then `scripts/what-if` with the game closed, produces a letter on the next launch with both branches' facts, in all four languages.
- The holdings value appears in the daily facts and in the letter.
- One repeat names no winner. Three repeats name one only by the league's rule.
- A branch run's memory contains no `whatif/` folder.
- The real Saves folder and the installed mod's data folder, apart from the `whatif` hand-off, are byte-identical before and after.
- Interrupting the script between branches and running it again plays only the missing branch.

## 2. The farm planner

**What the player sees.** In chat: "Put quality sprinklers on the south field and a stone path from the house to the barn." The copilot replies with a draft: 12 quality sprinklers, 46 stone path tiles, 9 tiles to clear. On the farm the draft is drawn as half-transparent sprites on the tiles it would use. The copilot lists what is missing: "You have 5 quality sprinklers and can craft 3 more. 4 are missing: 4 iron bars, 4 gold bars, 4 refined quartz." The player approves or drops the draft. After approval the copilot builds it over the next days, a part each day, and the morning letter reports progress: "South field: 34 of 67 placed. Waiting for 4 iron bars."

**What exists and what is new.**

- **Exists:** tilling (`plant_seeds` clears and hoes, `Macros.cs:441`; `use_tool` accepts the hoe), placing a held item (`Actions.PlaceHeld` calls the game's `Utility.tryToPlaceItem`, `Actions.cs:127`), clearing debris and wild trees (`clear_way`), taking from chests, counting owned items across chests (`Tools/ItemFinder.cs`).
- **New:** crafting, drawing in the world (the only draw hook today is the HUD, `ModEntry.cs:331`), the plan itself, a reachability check on a map that does not exist yet, and two permission kinds.

**Parts.**

1. **Reading the farm.** A new read tool `get_farm_layout` returns, for a rectangle of the farm, which tiles are tillable, tilled, planted, blocked, water or walkable. The model asks for regions, not the whole map. Blocked covers three different things in the game: objects, terrain features (flooring and paths are terrain features, not objects) and fences, which are their own class.
2. **Layout helpers in the mod.** The model should not place 60 tiles one by one. The mod computes two shapes and the model picks and positions them:
   - a sprinkler grid for an area and a sprinkler type, with coverage counted;
   - a path between two points, one or two tiles wide.
3. **The plan.** `plans/<id>.json` in the farm's memory folder: a title, a list of entries (item, tile, kind: place, till or clear), a state per entry (waiting, done, blocked with a reason) and the plan's state (draft, approved, paused, done). One plan is active at a time.
4. **Checks before a draft is shown.**
   - An entry is refused on a tile that holds a crop, a tree, a building or anything that is not debris. The game has no "placed by the player" flag. Debris is what the game itself marks as weeds, breakable stone or twigs, and forage is marked as spawned. Everything else is treated as the player's.
   - The plan must leave the house door, the shipping bin, the mailbox, the greenhouse door, every building door and the farm's exits reachable. `Navigation.ReachableTiles` floods the live map from the farmer's tile (`Navigation.cs:636`). It gains a variant that starts at the house door and takes a set of tiles to treat as blocked.
5. **The ghosts.** A `RenderedWorld` hook draws each waiting entry's sprite at half opacity on its tile, with a red tint on blocked tiles. It is shown while a draft waits for approval and can be toggled with a key after that.
6. **Approval.** `Confirm` is a yes/no box inside a running job, and full self-play skips every kind except two (`Confirm.cs:38`). The planner adds two kinds that are never skipped, like `SaveRoutine`: approving a plan, and removing trees. `clear_way` cuts wild trees today without asking. Inside a plan, each tree is listed and needs the second yes, because a removed tree cannot be put back.
7. **Crafting.** A new job `craft_items`. The review read the game's crafting menu: besides creating the item and consuming the ingredients, it notifies quests, adds to the farmer's count for that recipe, and checks achievements. The job does all five, so a crafted item counts as it does from the menu. `RecipeKnowledge` counts what can be crafted from the backpack only (`RecipeKnowledge.cs:56`). It gains the chest-aware count the game already offers.
8. **Building.** A new job `build_plan` works through waiting entries nearest first until energy, time or materials run out. It takes items from chests, crafts what the approved plan lists, clears, tills and places. `tryToPlaceItem` returns true even when the placement itself failed, and needs the farmer within reach, so the job reads the tile after each placement and marks the entry done only when the item is there.
9. **Staying correct.** Each morning the mod checks the waiting entries again. A tile the player has since used is marked blocked and skipped, and the letter says how many were skipped. Picking up a placed item does not put its entry back to waiting: the player's change wins.
10. **Materials.** The missing list comes from the item search and the recipe counts above. The copilot can offer to set a campaign for the missing materials with the existing `set_campaign`.

**First version scope.**

- The Farm map only, single-player, no farmhand.
- Sprinklers and paths, plus the tilling and clearing they need.
- Later: scarecrows, chests, machines, fences, single-tile edits by the model, interiors ("40 kegs in the shed"), farm buildings through Robin, moving what is already placed.

**Risks.**

- **Co-op.** `put_things_away` needed a desync fix yesterday (`Macros.cs`, `PutInto`). Placement in co-op is likely to need the same care, which is why the first version is single-player.
- **A bad layout.** The model may draft something legal and ugly. The ghosts and the approval step are the guard: nothing is built from a draft.
- **Token cost of reading the map.** A 20 by 20 region is 400 cells. The helpers exist so that the model reads one or two regions and asks for a shape.

**Spike first (half a day).** Two unknowns in the smallest form, tried in the game:

1. craft one sprinkler from materials in a chest, and check the recipe count and the quest notification;
2. draw one sprinkler ghost and one path ghost on tiles, since a path is a terrain feature and may draw differently.

**Done when:**

- A sprinkler grid and a path asked for in chat appear as ghosts, with a correct count of items needed, owned, craftable and missing.
- Approving builds them over two or more days, and the morning letter reports the count each day.
- A plan that would cut off a building door is refused with the reason.
- Tree removal is asked for apart, also in full self-play, and is not done without its own yes.
- A tile the player used in the meantime is skipped and reported.
- Ghosts, prompts and letter lines exist in all four languages.

## 3. Today's finds in the morning letter

The scouting idea was to play tomorrow on a copy overnight and report what it found. The review read the game's sources and answered it without a spike:

| Fact | Same on a copy as on the real day? | Why |
| --- | --- | --- |
| Shop and travelling cart stock | Yes | Seeded from the save and the day (`ShopBuilder.cs:34`) |
| Today's forage | Yes, and already in the morning save | Spawned overnight (`GameLocation.cs:15166`) |
| Weather | Yes, and already in the morning save | Decided the night before |
| Mine layout and ore | No | Unseeded random (`MineShaft.cs:77`) |
| Fish and bites | No | The game's running random (`GameLocation.cs:13966`, `FishingRod.cs:816`) |

Everything that reproduces is already in the live game on the morning itself. So no copy, no run and no model are needed, and the overnight scouting run is dropped.

What remains is small and free: the morning letter gains a "today's finds" part, read from the live game at day start:

- forage by map, as counts ("Forest: 3 leeks, 1 dandelion");
- the travelling cart's stock on the days it is there, with the items the open bundles or an active campaign need marked.

A config switch turns it off, for players who would rather find things themselves. The cart items whose conditions use the running random were not traced in the review, so the build checks the listed stock against the cart in the game.

**Done when:** on a spring morning with the cart present, the letter lists forage counts that match what is on the ground and cart stock that matches the cart, in all four languages, and the switch removes the part.

## Not now

- **Two copilots on one farm.** The farmhand works for one guest. A second needs a third game process, and this machine has about 2.5 GB free with roughly 600 MB per game. Worth doing on a larger machine.
- **A standing year plan.** Campaigns already hold one goal with progress. A year plan is several campaigns plus a weekly check, and its hard decisions are forks. Build the fork first and see how much of the year plan is left to build.
- **The copilot as a character.** Cheap and visible, but it adds no capability.

## Order

1. **The fork.** The league already does the playing, repeating, resuming and judging. The new code is the holdings value, the goal per entry, the tool, the script and the letter.
2. **Today's finds.** A day's work, no dependencies, and it gives the player something new while the planner is built.
3. **The planner spike.** Half a day.
4. **The planner.** The layout tool, helpers, checks and ghosts first, with no building, so a draft can be judged in the game. Then `craft_items` and `build_plan`.

## Open questions

1. Should the fork also compare against the player's own day, when the player then plays that day? It would join the fork and Other You into one letter.
2. Should packaging the runner for players (no repo, no Steam-free copy) be planned? Without it the fork and Other You stay dev-machine features.
3. In the planner, may the copilot craft from materials in chests once the plan's approval lists them, or should it ask again at crafting time? The draft assumes the approval is enough.
4. Should a plan be allowed to remove crops? The draft says no: only debris and, with its own yes, trees.

## Review

An independent agent checked the first draft against the code, the playtest report and the decompiled game on 2026-12-05. It ran nothing in the game. Corrections made:

1. The morning copy is not kept every morning: it needs Other You enabled and is pruned at save. The fork now copies and keeps a morning with a pending question.
2. Daily facts hold no items, so gold alone could not rank a mining day. The holdings value was added, and the example letter no longer quotes ore counts.
3. The quarter-of-the-gain threshold was unsound: two identical `qwen3.8-flash` runs differ by more. One repeat now names no winner, two repeats are not offered, three use the league's rule.
4. The Other You letter cannot carry a fork hand-off. The fork has its own letter class, folder, key and switch.
5. The fork is dev-machine only, since the runner builds from the repo. The launcher option and its open question were removed.
6. The fork duplicated the league. It is now a thin caller of the league with a goal per entry.
7. The pending question would have reached the branch runs through the memory copy. The script strips it. The question is written at once, not at save.
8. Tilling and placing already exist. Only crafting and world drawing are new, and the spike shrank.
9. `tryToPlaceItem` reports success when placement failed. The build job checks the tile.
10. Crafting through the game's methods skips the quest, count and achievement steps of the menu. The job does them.
11. Full self-play skips confirmations, and `clear_way` cuts trees unasked. Two never-skipped permission kinds were added.
12. The reachability check works only on the live map from the farmer's tile. A variant with assumed-blocked tiles was added, and the mailbox, greenhouse and exits joined the list.
13. Recipe counts ignore chests, paths are terrain features, fences are their own class, and there is no player-placed flag. The parts were corrected.
14. The scouting spike was answered from the sources and replaced by "today's finds".
15. Scope was cut: one-day forks, no compliance check, and sprinklers and paths only in the planner.

Not verified: nothing was run in the game; that SMAPI raises day start after a load comes from its documentation; cart items with random conditions were not traced; fence and flooring drawing code was not read.
