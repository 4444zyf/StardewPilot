# What next after 0.4.1

Date: 2026-11-24. Status: proposal, revised after an independent review the same day (see "Review" at the end). Step 1 of the order, the unattended plumbing, was built and played in the game on 2026-11-24 (see "Built and played").

0.4.1 closed the 21 findings of the first self-play playtest. The mod now answers questions, runs chores, learns routines and plays a day with one intervention. This doc lists seven larger things we could do next, says what each needs, and proposes an order.

**Words used here:**

- **Self-play:** the F10 mode in which the copilot chooses the work.
- **Full self-play:** the config flag `Autopilot.FullSelfPlay`. It switches confirmations off and nothing else.
- **Unattended:** nobody at the keyboard or mouse, for days of game time.

## Where we stand

- **Self-play:** one day played twice. The second run needed one answer from the player (chickens in one-tile gaps) and went to bed at 2pm when the way to town stayed closed ([playtest findings](2026-11-23-playtest-findings.md)). Nothing longer than a day and a morning has been played, and a harness clicked through the night screens.
- **Not yet played in the game:** the walker's wait for animals, and the fix for mouse clicks cancelling the 6am routine.
- **Install:** a player needs SMAPI 4.5+, Node.js 22.19+ and pi 1.5+ (one `npm install -g`), then a start of the game, an edit of `config.json` (`Launcher.Enabled`, off by default), and a second start.
- **Reach:** GitHub releases and the website only. Not on Nexus Mods. `manifest.json` has no update keys, so SMAPI cannot tell a player that a new version exists.
- **Platforms:** developed on Linux. CI runs Ubuntu and Windows; macOS is untested, and no player has reported from Windows yet.

## The seven options

### 1. A full season, unattended

Give self-play one goal ("finish Summer with 50,000g") and let it play 28 days with nobody at the keyboard.

- **Why:** a single day hides everything that builds up: seasons changing, festivals, tool upgrades that take two days, a full backpack, money spent badly, memory files growing. It is the real test of the 0.4.1 fixes, and its log is the best demo the website could have.
- **It cannot run today.** Self-play ends or waits for a person in all of these cases:

  | What happens | Today | File |
  | --- | --- | --- |
  | Night screens (shipping, level-up) and any other menu | Self-play waits for ever; nothing closes them | `ModEntry.cs` (`SelfPlayNext`) |
  | Cutscenes and festival days | The same wait; no handling | `ModEntry.cs` |
  | Second halt in a row | Waits for a chat message, clock held, no time limit | `agent/src/index.ts` |
  | Two steps with no action | Self-play is switched off | `agent/src/index.ts` |
  | Daily request budget used up (default 120) | Self-play is switched off, and stays off next morning | `ModEntry.cs` |
  | A question box (ship, sell, gift, a large purchase) | Counts as "no" after two minutes, so nothing stalls but nothing ships either | `Autopilot/Confirm.cs` |
  | The same question inside a routine | Asked even in full self-play | `Autopilot/Confirm.cs` |
  | A mouse click or movement key outside a menu | Ends self-play, so a harness that clicks can end the run | `ModEntry.cs` |
  | The game or the agent restarts | Self-play is held in memory only and is lost; pi gives up after five quick failures | `Memory/SelfPlay.cs`, `wrapper/supervisor.ts` |
  | Rate limits from the model provider | No handling found | |

  Already handled: passing out and the stop time (`EnforceEndOfDay`), and context growth (a new session each day).
- **What it needs, in the mod and agent ("unattended plumbing"):**
  - close the night screens by itself while self-play is on, and skip events that can be skipped;
  - a time limit on waiting for the player, after which the copilot takes its own fallback (another job, or bed after a set hour);
  - self-play that turns itself back on at the start of the next day after a budget stop;
  - self-play state saved with the farm, so a restart goes on;
  - a rule for festival days (the simplest: stay home, do the farm work, sleep);
  - `go_to_bed` refused before a set hour while there is energy left, so a blocked afternoon is not thrown away;
  - a record per day in a file: gold, items shipped, halts with their reasons, waits that timed out, model requests and tokens, real minutes.
- **What it needs outside:** a harness that starts the game and touches nothing; full self-play, or the `AlwaysAllow` permissions, so that shipping and buying happen; a backup of the save before the run, and the game stopped after it.
- **Cost:** unknown, and the playtests recorded no real time, requests or tokens. The upper bound on requests is the budget: 28 × 120 = 3,360. A game day is about 14 minutes at the default clock, longer with the clock held while the model thinks. The first day of the run is a measurement, not a start.
- **Risks:** it stalls on day 3 and we learn little past that. So run in stages: 1 day measured, 3 days, fix, 7 days, fix, then 28.
- **Done when:** 28 days pass with no input, and the findings are written up like the first playtest.

### 2. An install with nothing extra to install

The release zip works after unzipping: no global npm package, no config edit, and if possible no Node.js.

- **Why:** each extra requirement loses players, and Node plus a global npm package is far outside what a mod user expects. It is the precondition for option 3.
- **Choices, cheapest first:**
  1. **Bundle pi.** Ship the agent's production `node_modules` in the zip; Node.js stays the one requirement. Measured: about 25.7 MB gzipped, 15,431 files. pi's native parts already come prebuilt for Windows, Linux and macOS.
  2. **Also ship a Node.js binary** per platform. Size not measured; expect tens of megabytes each, and one zip per platform.
  3. ~~Compile the agent into one executable.~~ Dropped: the supervisor starts pi with `process.execPath`, the wrapper loads pi's files from disk, and the agent ships as TypeScript run by Node itself. It would be a rewrite, and an unsigned executable in a Mods folder is what antivirus tools distrust.
- **What choice 1 needs:**
  - pi moved from `devDependencies` to `dependencies`, and the build copying `node_modules` into the zip (today it copies `agent/src` and `package.json` only);
  - `pi-locate.ts` looking in the mod's own folder first (today: the PATH or an explicit path);
  - pi's version check and install telemetry switched off in the environment the supervisor gives it, and that stated in the README; a mod should not phone home on a player's behalf;
  - a licence notice file: pi is MIT but ships no LICENSE file, and the tree has 37 Apache-2.0 and 13 BSD-3-Clause packages;
  - the launcher on by default, or a first-run question in the game ("Start the copilot with the game?");
  - a message in the game, not only in the SMAPI log, when Node.js is missing or too old;
  - `MinimumApiVersion` raised from 4.0.0 to the 4.5 the README asks for.
- **Risks:** pi updates often and a bundled copy goes stale, so the mod must say which pi it ships and how to use a newer one. Thousands of small files unzip slowly on Windows.
- **Done when:** on a clean Windows machine with the game, SMAPI and Node.js only, unzip, start, press F8, type `/settings`, and the settings page opens. A person does this, not CI.

### 3. Publish on Nexus Mods

- **Why:** it is where Stardew players look for mods.
- **What it needs:**
  - option 2 first, and a short video;
  - a mod page built from the README and `website/assets/shots`;
  - a plain statement that the mod sends game state to the model the player chooses, and that a model costs money or needs a local one;
  - the AI label. The review found press reports that Nexus requires mods to be marked AI-generated or AI-assisted since 3 November 2026, and lets users filter on it. That covers how this mod was written, not only what it does. Not verified at the source; read Nexus's own rules before writing the page, including any rule on mods that call outside services;
  - a decision on who answers comments and bug reports.
- **Not needed for update checks:** SMAPI update keys also accept GitHub. One line in `manifest.json` gives players update notices now.
- **Risks:** part of the community is hostile to AI mods. Publishing is public and hard to take back: it stays the owner's decision, made in their own words.
- **Done when:** the page is live and labelled, and SMAPI reports updates for it.

### 4. A real farmhand in co-op

The copilot joins as a second player with its own body, instead of driving yours.

- **Why:** it is the picture people have of a "farm helper", and it ends the fight over the one farmer (you move, it stops).
- **Others may have done it.** The review found listings for "Stardew Valley Companions" (AI agents as player 2 or 3 through SMAPI) and "Copilot Plays Stardew Valley". Only the listings were seen, not the code. The spike starts by reading them.
- **What it needs:** a second farmer the mod can drive. Two ways, both unproven:
  - a second game process with its own SMAPI, joined over LAN, with the mod in "body only" mode. Today both processes would use the same port and the same `bridge.json`. A farmhand's game is also said to hold only the locations that have players in them, which would break tools that read every map (the item finder); to be checked;
  - local split-screen, where a second farmer exists in the same process. Whether that works without a second controller is not known.
- **Cost:** large. `Game1.player` appears 207 times, `AgentState` is static, and nothing is kept per screen. In multiplayer the clock does not stop while the model thinks.
- **Done when (one-week spike):** a second farmer, driven by the mod, waters one crop on the host's farm.

### 5. Finish the bundle planner

Most of this exists. `get_bundle_plan` covers crops, fish and shop stock with the last day in season; the briefing has a last-chance line at three days or less; self-play's day seed carries the same facts; remixed bundles are read from the save and the Joja route is detected.

- **What is left:**
  - sources the plan does not read: forage, artisan goods, animal products;
  - a longer view than three days ("plant this by the 10th to have it in time");
  - bundles the player cannot see yet.
- **Cost:** small. Data and pure functions, easy to test.
- **Done when:** on a fresh save the plan names a source for every item of the visible bundles, and self-play collects one item whose window is closing without being told.

### 6. Routines you can share

Export a taught routine as a file, import someone else's, later a page on the website to browse them.

- **Why:** teach by showing makes routines; sharing makes them worth more than one farm.
- **What it needs:** routines are already JSON. Steps name chests by a `modData` id and places by map and tile, which do not exist on another farm. So import needs a "fit to this farm" pass: ask which chest, which building.
- **Risks:** an imported routine is someone else's instructions run on your save. Import must go through the same validation as a taught one, show the playback, and ask in the game before saving.
- **Done when:** a routine taught on one save runs on a different farm layout after import.

### 7. Voice

Hold a key and speak instead of typing in the F8 chat.

- **Why:** typing pauses play; speaking does not. It suits controller players.
- **What it needs:** microphone capture in the agent process, speech to text (local or the provider's), a push-to-talk key, the text shown in the chat before it is sent.
- **Risks:** a new platform-specific dependency, right when option 2 is trying to remove them. Local speech models are large.
- **Done when:** "water the crops" spoken in English and Chinese starts the job.

## Compared

| # | Option | For the player | Effort | Unknowns | Needs first |
| --- | --- | --- | --- | --- | --- |
| 1 | Full season unattended | Trust; a demo | Medium: mod work, then machine time | Model cost; what breaks | The unattended plumbing |
| 2 | Nothing extra to install | Can try it at all | Medium | Windows; stale pi | Nothing |
| 3 | Nexus Mods | Can find it | Small | Community; Nexus rules | 2 |
| 4 | Co-op farmhand | A new way to play | Large | Whether it is possible | A spike |
| 5 | Finish the bundle planner | A long goal | Small | Few | Nothing |
| 6 | Shared routines | More from routines | Medium | Fitting to another farm | Nothing |
| 7 | Voice | Hands stay on the game | Medium | Dependencies | 2 |

## Proposed order

1. **0.4.2: the unattended plumbing**, plus the free items: a GitHub update key, `MinimumApiVersion`, the bedtime guard. Useful to every self-play player, not only to the run.
2. **The season run in stages** (1 day measured, then 3, 7, 28), with the rest of option 5 folded in so the run has a purpose beyond gold. Its fixes go into 0.4.x.
3. **0.5.0: option 2, choice 1** (bundle pi). Choice 2 only if testers still stumble over Node.js.
4. **Option 3**, once a person has installed 0.5.0 on Windows from the zip.
5. **Option 4 as a one-week spike** whenever there is appetite; decide after it.
6. Options 6 and 7 wait for players to ask.

## Built and played (2026-11-24)

Step 1 of the order, for 0.4.2.

### What was built

- **`SelfPlay.Unattended`** (off by default). While self-play is on, the mod (`Autopilot/Unattended.cs`):
  - closes the shipping summary and the level-up screens;
  - chooses professions from a fixed table (Tiller, Artisan, Fisher, Gatherer, Miner, Fighter and their usual follow-ups) and says so in the chat;
  - clicks through plain dialogue;
  - answers an event's question with its first answer;
  - skips skippable events;
  - closes a game question nobody answered after 30 seconds, and any other menu left open for a minute;
  - never touches the mod's own questions, a running job's menus or the save screen.
- **Waiting with a limit.** After a second halt, self-play still waits for the player, but unattended it goes on after `SelfPlay.WaitForPlayerSeconds` (90). The next step carries a note not to retry what failed.
- **Rest instead of stop.**
  - Two steps with nothing done: unattended, self-play rests two game hours with the clock running instead of switching off.
  - The daily budget running out: in all modes, self-play now rests for the day and goes on the next morning. The farmer still goes to bed at the stop time.
- **Self-play survives a restart.** Unattended, a flag saved with the farm turns self-play back on after the save is loaded.
- **A bedtime guard.** In self-play, `go_to_bed` is refused before `SelfPlay.EarliestBedTime` (6pm) while a quarter of the energy is left. The refusal names other work.
- **Festival days** add a line to each self-play step: work on the farm and keep away from the festival's map.
- **A record per day**, saved with the game in the mod's data folder (`selfplay/<date>.json`). It holds:
  - money, the shipping bin's value, energy left;
  - requests, tokens and real minutes;
  - counts of jobs, halts, timed-out waits and rests;
  - everything the mod did for the absent player. The night screens are listed in the next day's record.
- **`manifest.json`:** a GitHub update key, and `MinimumApiVersion` 4.5.0.
- **Tests:** two agent tests (the wait times out; idle rests or pauses). Agent 47/47, mod 43/43.

### What the game showed

The run used the dev save, Summer 16 to 22 of year 2 (the 3-day and 7-day stages), with `Unattended` and `FullSelfPlay` on, and a goal of "as much gold as possible by the end of Summer". Nobody touched the game. I restarted it four times in the first three days to load fixes found on the way; each restart also tested the resume. Summer 19 to 22 ran without a restart.

| Day | Real minutes | Requests | Tokens | Money at night | Shipping bin | The mod acted for the player |
| --- | --- | --- | --- | --- | --- | --- |
| Summer 16 | 27 | 58 | 3.0M | 4,205g | 712g | Level-up (Fishing 2), shipping summary |
| Summer 17 | 23 (after a restart) | 56 | 1.4M | 4,917g | 1,586g | Level-ups (Farming, Fishing 3), shipping summary |
| Summer 18 | 24 | 45 | 1.5M | 3,753g (after 2,750g of seeds) | 1,127g | A heart event skipped (318560), shipping summary |
| Summer 19 | 19 | 39 | 1.4M | 4,580g | 640g | Level-up (Fishing 4), shipping summary |
| Summer 20 | 20 | 36 | 1.2M | 5,080g | 1,239g | Shipping summary |
| Summer 21 | 23 | 54 | 1.7M | 6,319g | 1,222g | Fishing level 5: chose Fisher; shipping summary |
| Summer 22 | 17 | 37 | 0.9M | 7,541g | 1,220g | Shipping summary |

Over the seven days money went from 5,045g to 8,761g on the morning of Summer 23.

The table puts each night's screens on the day before them; the records list them in the next day's record.

- **Cost.** A day takes 17 to 27 real minutes and 36 to 58 requests, under half the default budget of 120. Each request costs 25,000 to 50,000 tokens, so a 28-day season is roughly 1,300 requests, 40M tokens and 10 hours.
- **Worked in the game:**
  - the night screens closed on all seven nights;
  - the profession was chosen (Fisher, checked in the save);
  - the event was skipped four seconds after it began;
  - the wait for the player ended by itself after 90 seconds ("Nobody answered");
  - self-play came back on after each of three restarts;
  - every day ended in bed and the next began on its own.
- **Found on the way and fixed:**
  - **Night screens were missing from the record.** They come after the day's record is written. They now open the next day's record.
  - **Buying from Marnie, Robin or Clint always failed** ("Could not find the counter"). Their counters ask "Supplies / Animals / Leave" first, which `buy_items` did not handle. It now answers "Supplies" or "Shop". Checked at Marnie's after the run: one hay for 50g. Robin's and Clint's counters use the same answer but were not tried.
  - **Chickens in one-tile gaps.** When no path is left except through a farm animal, the walker now walks into it. The game's own push (`FarmAnimal.farmerPushing`) lets the farmer through after about a second. On Summer 17 this got the farmer to the coop.
  - **A lying pet stopped the walker for minutes.** A pet lying down blocks the tile above it too, and "go around" only avoided the tile it stood on. It now avoids every tile a villager's, pet's or animal's body covers.

### Still open

- **Halts.** Most days had one or two halts, and Summer 21 had four, with 13 failed jobs. Most were chickens or trees boxing in the crop plot and the house; `clear_way` usually got the farmer out within the hour.
- **The farm itself.** This save's house sits in a ring of trees. `walk_to` never cuts trees, so a plain trip to Marnie's fails until `clear_way` opens a way. The copilot learns this again every morning. A note in the farm's memory, or a one-off clearing, would save that time.
- **The first run's mine event.** On the first attempt the farmer walked into the mine at 12:20pm and an event held the game for four minutes. That build had no logging, so the cause is unknown. The fixed build skipped event 318560 at once.
- **Not seen yet:**
  - a festival day (Summer 28, the Dance of the Moonlight Jellies, is the next);
  - a budget rest;
  - an idle rest (the copilot always found something to do).
- **Restarts are a test, not proof.** Restarts were deliberate. A crash at night, or a lost connection that pi does not recover from (five quick failures), has not been tried.

## Open questions

- Which model and budget for the season run? The playtests used the Qwen plan; its rate limits over a long run are not known.
- When a wait for the player times out, what is the fallback: the next job, or bed?
- Is a zip of about 26 MB acceptable?
- Who is the first Windows tester?

## Review (2026-11-24)

An independent review checked the first draft against the code and public sources. Its findings, and what changed:

- **Must fix, accepted:**
  - **The season run was listed as needing nothing first.** Full self-play only skips confirmations. Menus, cutscenes, the second halt, idle steps and the budget all end or stall self-play. Option 1 now has the table of stops and a list of mod work, and that work is step 1 of the order.
  - **Question boxes do not wait for the player.** They count as "no" after two minutes. The doc now says an unattended run without permissions would never ship or buy.
  - **The bundle planner mostly exists.** Option 5 is now "finish" it, with a small effort and only the missing sources and the longer view.
  - **"Nothing like it exists" for the co-op farmhand** was unsupported; two similar projects are listed. The claim is gone and the spike starts with them.
  - **Nexus's AI label** was missing from option 3.
- **Should fix, accepted:**
  - **The single executable** does not fit how the agent starts pi. Dropped.
  - **Bundling pi** now has its measured size and the code changes it needs, the wider licence notices, and pi's version check and telemetry switched off.
  - **macOS** was implied as supported; it is now marked untested.
  - **The cost of the run** had no data behind it. The doc now gives only the request bound and makes day 1 a measurement.
  - **The co-op cost list** now names the shared port, the static state and the 207 uses of `Game1.player`.
  - **Update checks do not need Nexus.** A GitHub update key is now in 0.4.2.
- **Consider, accepted:** the new order (plumbing first, option 5 folded into the run); `MinimumApiVersion`; the clearer "done when" for option 2; the bedtime guard.
- **Spot-checked by the author in the code:** the confirmation time limit and the full self-play rule (`Confirm.cs`), the budget stop and the menu wait (`ModEntry.cs`), the idle stop (`index.ts`), `process.execPath` (`supervisor.ts`), the empty `UpdateKeys`, the CI platforms.
- **Not verified by anyone:** the Nexus rule and the two similar projects at their source; Node.js binary sizes; the antivirus claim; split-screen without a second controller; which locations a farmhand's game holds; the Qwen plan's rate limits.
