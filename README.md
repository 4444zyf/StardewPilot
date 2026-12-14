<div align="center">

<img src="website/assets/readme/banner.png" alt="StardewPilot: a copilot for your farm" width="860">

**An AI copilot mod for Stardew Valley.**

Ask it anything, hand it the chores, or teach it your routine by doing it once. Give it a long goal, or the farm for a week while you are away. It plays the way a player does, and asks before anything that matters.

[![Release: v0.5.0](https://img.shields.io/badge/release-v0.5.0-e07a1f)](https://github.com/4444zyf/StardewPilot/releases/latest)
![Stardew Valley 1.6](https://img.shields.io/badge/Stardew%20Valley-1.6-5fae2d)
![SMAPI ≥ 4.5](https://img.shields.io/badge/SMAPI-%E2%89%A5%204.5-c98a4a)
![Node ≥ 22.19](https://img.shields.io/badge/node-%E2%89%A5%2022.19-8fd18b)
[![Licence: MIT](https://img.shields.io/badge/licence-MIT-f2b84b)](LICENSE)

[Website](https://getstardewpilot.pages.dev) · [Video tour](https://getstardewpilot.pages.dev/#tour) · [Introduction](#introduction) · [What's new](#whats-new) · [Features](#features) · [Installation](#installation) · [Usage](#usage) · [Settings](#settings) · [Tools](#tools) · [Contributing](#contributing)

English · 简体中文 · Français · Русский in the game

<img src="website/assets/shots/en/chat-window.png" alt="The StardewPilot chat in the game, answering what Abigail likes" width="860">

</div>

## <img src="website/assets/readme/bot.svg" width="32" alt=""> Introduction

StardewPilot is a copilot that lives in your game. It has two parts: a SMAPI mod that shows the game to an AI agent and carries out its actions, and the agent itself, which runs beside the game on your computer with the model you choose. It can:

1. **Answer** questions from your running game: crops, gifts, fish, recipes, bundles, where your things are.
2. **Guide** you with tips and warnings, and a short briefing each morning.
3. **Do chores** you ask for: watering, harvest, planting, shopping, shipping, fishing, the mines, animals and machines.
4. **Play by itself** toward a goal you set, a whole day at a time.
5. **Learn your habits** by keeping a diary of what you do by hand.
6. **Learn a routine** you show it once, and run it on request or on a schedule.
7. **Chase a long goal** across seasons: a Community Center room, six hearts, a wedding, a mine floor, a sum of gold.
8. **Mind the farm while you are away**, under a contract you sign in the game, and write to you about it.

A few ideas shape it:

- **The model plans; fixed code does the work.** The model decides what to do. Routines written in C# walk the farmer, spend energy and game time, and use the game's own menus, the way a player would.
- **Some rules the model cannot override.** Shipping, gifts, bundle donations and large purchases ask you in the game; a bouquet or a pendant always does. Moving stops it at once. At 11:30pm the farmer goes to bed. These are enforced in the mod, not asked of the model.
- **It answers from the game, not the wiki.** Knowledge tools read the running game's data and functions, so answers match your save and version.
- **Your keys stay out of the game.** The bridge listens only on 127.0.0.1 behind a token. Sign-ins and API keys live in the agent's own folder; the game never sees them.

> [!NOTE]
> Played and tested on Linux. **Windows: automated tests pass; not yet played by a person.** macOS should work but is untested. If you try it on Windows, please fill in the [Windows test report](https://github.com/4444zyf/StardewPilot/issues/new?template=windows-test.yml).

## <img src="website/assets/readme/heart.svg" width="32" alt=""> What's new

New in [v0.5.0](https://github.com/4444zyf/StardewPilot/releases/tag/v0.5.0). Each feature was played in the real game before it went in; the playtest reports are in [`docs/`](docs/).

- **[Holiday mode](#holiday-mode).** "Run the farm until Spring 8, spend at most 5,000g, no gifts." You read the contract and sign it in the game. The copilot plays every day until then, only ships what the farm gained while you were gone, and leaves a homecoming letter and a report.
- **[Campaigns](#campaigns) and marriage.** Name a long goal, or the villager you want to marry. A board on <kbd>F8</kbd> tracks hearts, the bouquet, the house, the pendant and the wedding day. A bouquet or a pendant is never given without your yes.
- **[The expedition](#the-expedition).** "Go to floor 80 today." A contract names the floor, when to turn back, the leave-by time, the food it may eat and what you could lose. In ten playtest runs it reached floors 85 to 89 and never fell.
- **[The farm planner](#the-farm-planner).** "Quality sprinklers on the south field, a stone path to the barn." The draft appears on the farm as see-through sprites. You approve it, and it is crafted and built over the next days.
- **[The morning letter](#the-morning-letter).** After a day the copilot played, a letter in your mailbox: what it sold and bought, what it chose for you, its forecast and how it went, today's finds, and the almanac's last chances.
- **[Earned trust](#earned-trust).** After you have said yes to enough of its own purchases, the spend question offers "don't ask up to 1,200g". The limit has a hard cap, and two "no"s in a week take it away.
- **[Event answers](#event-answers).** When nobody is at the keyboard, the copilot answers festival and cutscene questions, and plays the heart events of the villager you are courting instead of skipping them.
- **[The farm film](#the-farm-film)** (opt-in). One picture of the whole farm each morning, so you can watch a season go by.

<p align="center">
<img src="website/assets/shots/common/pendant.png" alt="The game asks before the copilot gives Leah the Mermaid's Pendant" width="49%"> <img src="website/assets/shots/common/film.png" alt="The farm film: the same farm in winter and in spring" width="49%">
</p>

## <img src="website/assets/readme/star.svg" width="32" alt=""> Features

| | |
| --- | --- |
| **Private chat** | <kbd>F8</kbd> opens a chat only you see; it never goes to the shared co-op chat. In single-player the clock stops while it is open and while the agent thinks. |
| **Tips and warnings** | Rule checks notice things worth saying (crops still dry in the evening, a birthday or festival, rain tomorrow, low energy far from home) and the agent words them. Warnings that must land before you act appear at once: a Community Center bundle item dropped in the shipping bin or sold to a shop, being out after midnight, energy almost gone. |
| **Morning briefing** | Weather, luck, birthdays, what is ready, last chances, yesterday's result, today's habit and routines, today's forage and the Traveling Cart items a bundle needs, and the almanac: the last day to plant the seeds you own, crops that will not ripen in time, shops closed tomorrow. |
| **Autopilot** | Walks between maps and runs tasks: planting, watering, harvest, forage, shopping, shipping, chests, animals, machines, talking and gifts. <kbd>F9</kbd> switches it off and on. |
| **Fishing and the mines** | Finds open water, casts and plays the fishing minigame. Goes down mine floors, breaks rocks for ladders, and fights monsters next to the farmer. |
| **Self-play** | <kbd>F10</kbd> or "play by yourself, goal: earn 5,000g by summer". It plans each morning, plays the day, writes a summary and goes to bed, within a daily model budget. |
| **Apprentice mode** | A diary of what you do by hand, and the habits in it: your usual morning, bedtime, rainy days and weekdays, each with its evidence ("10 of 12 days"). |
| **Put my things away** | Empties the backpack into your own chests the way you already sort them. |
| **Teach by showing** | Say "watch me", do a task once, and name it. It plays back the steps it would run; you can change them before saving. |
| **Routines that start themselves** | "Do my truffle run every morning", "offer my town run at 4pm on Fridays". Offered when due and started with <kbd>F7</kbd>, or at 6am by itself if you touch nothing. |
| **Campaigns** | Long goals with a board on <kbd>F8</kbd>: a Community Center room, hearts, marriage, gold, a skill, a mine floor. Up to three at once; the first leads each day's plan. |
| **Holiday mode** | The copilot runs the farm for up to 28 days under a contract you sign in the game, and writes you a homecoming letter. |
| **The expedition** | A deep mine run under a contract: target floor, turn-back health, leave-by time, the food it may eat. |
| **The farm planner** | Sprinkler grids and paths drafted as ghosts on your farm, built after you approve. <kbd>F6</kbd> shows or hides the ghosts. |
| **Morning letter** | After a self-played day: sales, purchases, choices made for you, the copilot's gold forecast and how it went. |
| **Learned routines** | When the copilot repeats the same jobs on 3 of 7 days, the letter offers to save them as a routine. |
| **Languages** | The mod's own text follows the game's language: English, 简体中文, Français and Русский. The copilot answers in the language you write in. |
| **Any model** | A subscription (ChatGPT Plus/Pro, GitHub Copilot and others), an API key, or a local model (Ollama, llama.cpp, any OpenAI-compatible service), set up on a settings page. |
| **Memory you can read** | Notes, goals, plans, day summaries and the diary are plain files in the mod folder. |

<p align="center">
<img src="website/assets/shots/en/morning.png" alt="6am: a routine you taught it is about to start by itself" width="49%"> <img src="website/assets/shots/en/ask.png" alt="The game asks before a routine's schedule changes" width="49%">
<img src="website/assets/shots/zh/chat-window.png" alt="The chat in Chinese" width="49%"> <img src="website/assets/shots/fr/chat-window.png" alt="The chat in French" width="49%">
</p>

### Campaigns

Ask the copilot to track a long-term target. Try “finish the Crafts Room,” “reach six hearts with Leah by Winter 1,” or “save 100,000g by the end of Fall.” You can also track a skill level or a floor in the Mines. The first of up to three active campaigns leads the day plan.

Open the private chat with <kbd>F8</kbd>, then select **Campaigns**. The board shows progress, up to three next steps, and approaching deadlines. The morning letter shows the leading campaign and any milestones. A campaign ends when it reaches its target.

For a Community Center campaign, approve item donations in the game prompt if you want the copilot to hand them in. Vault payments follow the spend permission. Ask the copilot to list your campaigns or clear one at any time.

In chat, name the villager you want to marry. Confirm the marriage campaign in the game. The board tracks hearts, the bouquet, the house upgrade, the pendant, and the wedding date. The copilot buys the Mermaid's Pendant from the Old Mariner (on the beach, on a rainy day) under the usual spending rules; the house upgrade is left to you. A Bouquet, Mermaid's Pendant or Void Ghost Pendant is never given without a yes in the game, even with standing permission for gifts or full self-play, and the question has no "don't ask again". The courted villager's heart events are played, not skipped.

**Downgrade compatibility.** Before returning to a build that predates marriage campaigns, clear active marriage campaigns or back up the farm's `campaigns.json`. Older builds can read the entire campaign list as empty if it contains a marriage campaign.

### Holiday mode

Tell the copilot how long you will be away and what it may do: "run the farm until Spring 8, spend at most 5,000g, no gifts". The full contract opens in the game for you to read, and then asks one yes or no (never "don't ask again", even with full self-play). Single-player only.

| Term | Default |
| --- | --- |
| Shipping | allowed |
| Gifts | not allowed |
| Bundle donations | not allowed |
| Total spending | 0g |
| Keep today's stock | on: it ships, gives or donates only what the farm gained during the holiday, and keeps protected items out of machines and crafting |
| Model tokens | at most 3M per day |
| Length | up to 28 days, today included |

While the holiday runs, the contract is the only permission: your standing permissions and `FullSelfPlay` do not apply, and anything the contract forbids fails at once without a question. The copilot answers night screens and event questions itself. The holiday ends the morning after its last day, at the token cap, or after two days in a row with no finished job; the clock then waits until you touch the game. Moving or clicking pauses it, and only you can resume it. A holiday survives a restart of the game.

You come home to a letter in the mailbox and a report in the chat (also in `holiday/<first-day>-report.md`): gold, what was shipped and bought, what it chose for you, and what went wrong. A copy of the save and the memory from the first morning is kept, in case you want the farm back as it was; restoring it is up to you.

### The expedition

"Go to floor 80 today." The game shows a contract with one yes or no:

- the target floor (1 to 120; it never goes into the Skull Cavern);
- the health at which it turns back (30% to 70%), and the time it leaves by (8pm at the latest);
- the food it may eat, from the backpack only, with counts;
- the stake: your best weapon, up to three stacks of what you carry, and the most gold you could lose if the farmer is knocked out.

It eats when health drops near the turn-back line, and leaves at the target, the health line, the leave-by time, when the food runs out, or when the backpack is full. One expedition a day; after one ends for health, food or time, the mines are closed to the copilot until tomorrow. It refuses to start with a full backpack, and during a holiday. In ten playtest runs it reached floors 85 to 89 and was never knocked out; most runs ended when the food ran out.

### The farm planner

"Quality sprinklers on the south field, and a stone path to the barn." The copilot drafts the plan, and the farm shows it as see-through sprites where each piece will go. The game asks you to approve it (always, even with full self-play), with a second question that names every tree it would cut. A plan that would block a door is refused. After approval it crafts what is missing (asking before it takes materials from your chests) and builds over the next days; the briefing and the letter say how far it got ("3 of 5 placed, waiting for 2 Iron Bars"). <kbd>F6</kbd> (`PlanGhostsKey`) hides and shows the ghosts. Sprinklers and paths on the Farm map, single-player for now.

### The morning letter

After a day with self-play jobs, a letter from the copilot waits in your mailbox (`SelfPlay.MorningLetter`). It says what it sold and bought, any choice it made for you, and the day's numbers. It can also carry:

- **The forecast.** Each self-played morning the copilot predicts the day's gold as a range. A day is scored only if the copilot played all of it, and the letter keeps count: "the last 10 forecasts: 7 in range".
- **Today's finds.** Forage by map, and Traveling Cart items an open bundle or campaign needs.
- **The almanac.** The last day to plant the seeds you own, and crops that will not ripen before the season ends.
- **Who answered** an event question while you were away, and what a knock-out in the mines cost.
- **A routine to keep.** When the copilot ran the same jobs on 3 of the last 7 days, the letter offers to save them as a routine. Say yes in the chat, then yes in the game.

### Earned trust

Purchases the copilot makes for itself in self-play ask when they cost more than `Autopilot.ConfirmSpendAbove` (500g). When your last 10 answers to such questions hold no "no" and at least 5 yeses, the question offers a fourth answer: "Yes, and don't ask up to 1,200g", where the amount comes from what you already approved. The rules:

- The earned limit is at most 5,000g, and purchases under it may total at most three times the limit in one day.
- It never covers purchases you ordered in the chat, campaign purchases, the backpack, the Community Center vault, the pendant, or any question that is always asked. It is not used in unattended play or on holiday.
- Two "no"s within 7 days remove it, and the letter says so. "Ask me more" in the chat removes it at once.
- `ConfirmSpendAbove` in your `config.json` is never changed. The answers are kept in `trust/` in the memory folder.

### Event answers

When nobody is at the keyboard (unattended self-play or a holiday), the copilot answers the questions in festivals and cutscenes. If it has not answered in 60 seconds, the mod takes the first answer. The heart events of a villager named in a friendship or marriage campaign are played instead of skipped. The morning letter says who chose what.

### The farm film

Set `FarmFilm` to `true`, and the first time you reach the farm before 9am each day, the mod saves one picture of the whole farm in the game's screenshot folder. Side by side, they show a season go by. Each picture pauses the game for about two seconds and takes about 2 MB.

## <img src="website/assets/readme/book.svg" width="32" alt=""> How it works

```
┌──────────── Stardew Valley + SMAPI ────────────┐        ┌──────────────── agent (pi) ────────────────┐
│                                                │        │                                            │
│  StardewPilot mod (C#)                         │  JSON  │  StardewPilot extension (TypeScript)       │
│   game state ─► knowledge tools                │◄─RPC──►│   only the Stardew tools; pi's shell and   │
│   jobs ─► fixed routines that play the game    │  over  │   file tools are off                       │
│   rules ─► questions, stop, bedtime            │  Web-  │                                            │
│   chat window, tips, briefing, diary           │ Socket │  wrapper: settings page, sign-ins, restarts│
│   memory files (Mods/StardewPilot/data)        │ (local,│                                            │
│                                                │ token) │          ─► the model you choose           │
└────────────────────────────────────────────────┘        └────────────────────────────────────────────┘
```

- **Bridge mod** (`mod/`, C#, [SMAPI](https://smapi.io/)): exposes game state and actions over a local, token-protected WebSocket. It speaks JSON-RPC with MCP method names (`initialize`, `tools/list`, `tools/call`), so other agent frameworks can use it too.
- **Agent** (`agent/`, a [pi](https://github.com/earendil-works/pi) extension, TypeScript): runs alongside the game and uses the bridge as its only tools. It enables only the Stardew tools, blocks every other tool call, and replaces pi's coding system prompt.
- **Wrapper** (`agent/src/wrapper/`): started by the mod, it runs pi for you and serves the copilot settings page.
- Each game day starts a fresh agent session, seeded from the memory files.

The full plan is in [the design](docs/2026-11-15-agent-copilot-design.md).

## <img src="website/assets/readme/can.svg" width="32" alt=""> Installation

### For players

You need Stardew Valley 1.6 on PC, [SMAPI](https://smapi.io/) 4.5+, [Node.js](https://nodejs.org/) 22.19+ and [pi](https://github.com/earendil-works/pi) 1.5+:

```sh
npm install -g --ignore-scripts @earendil-works/pi-coding-agent
```

1. Download the [latest release](https://github.com/4444zyf/StardewPilot/releases/latest) and unzip it into the game's `Mods` folder.
2. Start the game with SMAPI once. The SMAPI console shows `Bridge listening on 127.0.0.1:45781`, and the mod writes its `config.json`.
3. In `Mods/StardewPilot/config.json`, set `Launcher.Enabled` to `true` and start the game again. The copilot now starts with the game.
4. Set up the model (below), then press <kbd>F8</kbd> and ask "what should I do today?".

### Set up the model

No terminal needed: in the game, press <kbd>F8</kbd> and type `/settings`. The copilot settings page opens in your browser:

- **Sign in** with a subscription, add an API key, or add a custom or local endpoint (Ollama, llama.cpp, any OpenAI-compatible service).
- **Choose a model**, press **Test** (it checks that the model can call tools), then **Save and restart copilot**.

You can also set up before starting the game: `node <mod folder>/agent/src/wrapper/main.ts setup` opens the same page.

Claude works with an Anthropic API key only: Anthropic's terms do not allow a Claude Pro/Max subscription in other apps, so the copilot does not offer that sign-in.

Sign-ins are stored by pi in the copilot's own pi folder (`~/.config/StardewPilot/pi`, or `%APPDATA%\StardewPilot\pi` on Windows), separate from any other use of pi. Advanced settings on the page can switch to your normal `~/.pi/agent` instead. The page only listens on 127.0.0.1 and needs the private link the game opens.

### From source

You also need the .NET 6 SDK or newer.

```sh
dotnet build mod/StardewPilot -c Release   # builds the mod, copies it into the game's Mods folder, writes an installable zip
cd agent && npm install
```

On first run the mod writes a random token into its `config.json`, and writes the port and token to a connection file readable only by you (`~/.config/StardewPilot/bridge.json`, or `%APPDATA%\StardewPilot\bridge.json` on Windows). Then either turn on the launcher as above, or start pi yourself from the repo root and sign in with pi's own `/login`:

```sh
pi --no-builtin-tools -e ./agent/src/index.ts
```

`--no-builtin-tools` keeps pi's shell and file tools off. Type `/stardew` to check the game connection.

### Something wrong?

Type `pilot_diagnose` in the SMAPI console. It prints a self-check (versions, whether Node and pi were found, the copilot's state) without keys, tokens or links, ready to paste into an issue.

## <img src="website/assets/readme/bubble.svg" width="32" alt=""> Usage

| Key | What it does |
| --- | --- |
| <kbd>F8</kbd> | Opens the private chat (`ChatKey`) |
| <kbd>F9</kbd> | Switches the autopilot off and on |
| <kbd>F10</kbd> | Starts or stops self-play |
| <kbd>F7</kbd> | Starts the routine on offer |
| <kbd>F6</kbd> | Shows or hides the farm planner's ghosts (`PlanGhostsKey`) |

Ask things like "what should I do today?", "what does Abigail like?", "which crops need water?", "plant my parsnip seeds and water them" or "buy 5 cauliflower seeds".

### Rules the model cannot override

- At 11:30pm work stops and the farmer goes to bed.
- Tool use stops before energy runs out.
- Shipping, gifting, bundle donations and purchases over 500g ask you first in an in-game question ("Yes", "Yes, and don't ask again", "No"). Using a chest in another farmer's house always asks.
- A Bouquet, Mermaid's Pendant or Void Ghost Pendant always asks, with no "don't ask again". So do a marriage campaign, a holiday, an expedition and a farm plan.
- The copilot's own purchases can earn a limit under which they no longer ask ([earned trust](#earned-trust)); purchases you order in the chat still ask.
- On holiday the contract replaces the questions: what it does not allow fails at once.
- Moving or using a tool yourself stops the autopilot at once (on holiday it pauses the holiday); so does a cutscene, festival or dialogue.
- After three failed actions in a row the agent must stop and explain.

### Tips and warnings

Rule checks in the mod notice things worth saying, and the agent words each tip in the game's language; it appears in the upper left. If no agent is connected, or it does not answer within 45 seconds, a fixed text is shown instead. Warnings that must land before you act are shown at once as fixed text, without waiting for the model.

### Self-play

Press <kbd>F10</kbd>, or ask "play by yourself, goal: earn 5,000g by summer". Without a goal the copilot follows a balanced first-year checklist. Each morning it writes a short plan for the day (shown in the chat; change it by telling the copilot), works through it, writes a summary at bedtime and goes to sleep. Moving, or pressing <kbd>F10</kbd> again, hands control back. A daily model budget (`SelfPlay.DailyRequestBudget`) caps the cost; when it runs out, self-play rests for the rest of the day (the farmer still goes to bed at the stop time) and goes on the next morning.

To let it play for days with nobody at the keyboard, the simplest way is [holiday mode](#holiday-mode). Or set `SelfPlay.Unattended` and `Autopilot.FullSelfPlay` to `true`. The mod then answers the screens a player would: the shipping summary and level-ups at night (professions are chosen from a fixed table and named in the chat), dialogue, and skippable events, and the copilot answers event questions ([event answers](#event-answers)). It goes on by itself when nobody answers, and self-play comes back on after the game is started again. Each self-played day leaves a record in the mod's data folder (`selfplay/<date>.json`): gold, requests, tokens, real minutes, halts, and everything the mod did for the absent player. The copilot learns from it: each morning it sees the causes that keep failing its jobs (the same tree in the way, a full backpack) and keeps its own short lessons (`lessons.md`, at most 12) that it follows and revises. Festival maps are left alone while the festival is set up, and, unattended, until it ends.

### Apprentice mode

The copilot keeps a diary of what you do by hand, one line per stretch on one map (for example "6:00-8:40 the farm: Watering Can 44 swings, harvested Parsnip x15, petted 6 animals"), plus your bedtime. From the last two weeks it works out your habits: your usual morning in order, your usual bedtime, and what you do on rainy days or a given weekday. Each habit carries its evidence ("10 of 12 days").

- Say "do my usual morning" and the copilot runs the matching jobs in your order.
- Say "put my things away" and it empties your backpack into your own chests the way you already sort them: each item to the chest that holds most of it, else the one with most of its kind. Tools, the toolbar row and anything with no chest of its kind stay; mini-shipping bins and hoppers are never used.
- The morning briefing mentions the habit for the day ahead ("rain today; you usually fish at the mountain lake"), and offers your usual morning once, the first time it notices it.
- In self-play it plays your way; a goal you set still comes first.

Only what you do yourself counts, never what the copilot did. A habit is never permission: shipping, selling, gifting and spending still ask. The diary is plain files in the memory folder (`activity/<date>.json`, `habits.md`), kept for 56 game days. The model you chose sees the lines in its day notes and through two tools, as it sees other game state; nothing goes anywhere else. Type `/forget habits` in the chat to delete it all, or set `Apprentice.Enabled` to `false` to stop watching.

### Teach by showing

Say "watch me", do a task once by hand, and say "that's my truffle run". A line in the upper left shows while the copilot watches. It plays back what it saw and the steps it would run ("1. pick up every Truffle on the farm; 2. collect from every Oil Maker on the farm and refill them with Truffle; 3. store all Truffle Oil in the chest at (63,26)"). You can drop a step, change a count, or widen a step to all of its kind; then the game asks you to confirm, and "do my truffle run" runs it as one job.

- Steps are learned from what you do by hand for jobs that can be undone: watering, harvesting, forage, animals, machines, chests and talking. Buying, shipping and gifts only become steps when you ask the copilot to do them during the lesson, and in a routine they ask you every time, whatever your standing permissions say.
- Each step covers only the kinds you touched: the truffles, not the daffodils.
- A routine stops at the first step that fails or that you say no to, and is not started in the hour before work stops. Self-play never runs a routine that buys, ships or gifts.
- Chests are remembered by an id written into the chest, so a chest that was knocked aside is still found.
- A lesson works even with `Apprentice.Enabled` off, and is dropped at the end of the day.

Routines are saved at once in `routines.json` in the memory folder; you can edit the file, and it is checked again every time a routine runs.

### Routines that start themselves

"Do my truffle run every morning", "offer my town run at 4pm on Fridays", "my indoor chores when it rains". The game asks you to confirm the schedule, and it starts the next day.

- When a routine is due, a line in the upper left offers it, and <kbd>F7</kbd> (`Routines.StartKey`) starts it; the offer stays for two game hours.
- A 6am routine you set to start "by itself" starts after a five-second count, but only while you have touched nothing since waking, the farmer is at home or on the farm, and it is not a festival day. Any key, mouse movement or step cancels that for the day and leaves the offer.
- Nothing is offered while the copilot is thinking, during a lesson, in self-play, in the mines, or with the autopilot off. A routine runs at most once a day, whoever started it.
- Routines that buy, ship or gift can only be offered, and a routine that started by itself never opens a question: a step that would ask fails instead.
- At the work stop time a scheduled routine just stops; the farmer is not walked to bed.
- Starts and results show as a short message (a failure at the same step as last time goes only to the chat), and the copilot is told what ran. The morning briefing names today's routines.

"Stop doing my truffle run every morning" removes a schedule; `Routines.StartThemselves: false` turns all of them off.

### Languages

The mod's own text (the chat window, tips and warnings without the copilot, questions, routine messages, the morning briefing's fixed text) follows the game's language: English, Chinese (简体中文), Russian and French, from `i18n/` in the mod folder. Other game languages show English. The copilot replies in the language you write in. Text only the copilot reads (tool results, the diary, `habits.md`) stays English.

### Memory

Memory lives in `Mods/StardewPilot/data/<farm>/player-<id>/` as plain files you can read and edit: `notes.md`, `goal.txt`, `plan.md`, `lessons.md` and `days/<date>.md`, with `campaigns.json`, `routines.json`, `plans/` (farm plans), `forecasts/`, `trust/`, `holiday/` and `selfplay/` (one record per self-played day) beside them. It follows the game's save: what the copilot writes during a day is kept only if the day is saved (you sleep), just like the game. Each game day starts a fresh agent session seeded from these files.

## <img src="website/assets/readme/clock.svg" width="32" alt=""> Settings

In the mod's `config.json`:

| Setting | Default | Meaning |
|---|---|---|
| `ChatKey` | `F8` | Opens the chat |
| `Chattiness` | `Important` | `Off`, `Important` or `Talkative` |
| `MaxTipsPerDay` | `6` | Proactive tips per game day (warnings do not count) |
| `Warnings` | `true` | Instant fixed-text warnings |
| `TellMeEverything` | `false` | Allow spoilers about content the save has not reached |
| `MorningBriefing` | `true` | A short briefing at the start of each game day (off when `Chattiness` is `Off`) |
| `Forecast` | `true` | In self-play, the copilot predicts each day's gold and the morning letter scores it |
| `TodaysFinds` | `true` | Forage and Traveling Cart finds in the briefing and the letter |
| `WhatIf` | `false` | Dev: keep single-player mornings so `scripts/what-if` can play two choices for tomorrow and mail a comparison. Needs a repo checkout and a second, Steam-free copy of the game; while off, the copilot does not offer it |
| `FarmFilm` | `false` | One picture of the whole farm each morning, in the game's screenshot folder |
| `PlanGhostsKey` | `F6` | Shows or hides the farm planner's ghosts |
| `PauseWhileThinking` | `true` | Single-player: stop the clock while the agent thinks (not while it acts) |
| `Autopilot.ToggleKey` | `F9` | Switches the autopilot off and on |
| `Autopilot.StopWorkAt` | `2330` | Game time when work stops and the farmer goes to bed |
| `Autopilot.MakeRoom` | `off`, or `store` in unattended self-play | On a full backpack, fishing, harvesting, foraging, and animal chores can take one storage trip if there is time to return. `store-and-ship` can ship leftovers with standing shipping permission and keeps bundle items. Set `off` to disable trips in unattended play |
| `Autopilot.MinEnergy` | `10` | Tool use stops before energy drops below this |
| `Autopilot.ConfirmSpendAbove` | `500` | Purchases above this ask first (an [earned limit](#earned-trust) can cover the copilot's own purchases; this setting is never changed) |
| `Autopilot.AlwaysAllow` | all `false` | Standing permissions: `Ship`, `Sell`, `Spend`, `Gift`, `Trash` |
| `Autopilot.FullSelfPlay` | `false` | No confirmations at all (other players' things in co-op still ask) |
| `Autopilot.CutTreesInTheWay` | `true` | On your own farm, when wild trees close every way, walking cuts the fewest needed (never fruit or tapped trees) |
| `SelfPlay.ToggleKey` | `F10` | Starts or stops self-play |
| `SelfPlay.DailyRequestBudget` | `120` | Model requests per game day (0 for no limit). When it runs out, self-play rests until tomorrow |
| `SelfPlay.DailyTokenBudget` | `0` | Model tokens per game day (0 for no limit) |
| `SelfPlay.FollowMyHabits` | `true` | Self-play follows the habits the copilot learned by watching you |
| `SelfPlay.Unattended` | `false` | Nobody at the keyboard: close the night screens, choose professions, click through dialogue and skippable events, stop waiting for an answer after `WaitForPlayerSeconds`, rest instead of stopping when there is nothing to do, and turn self-play back on after a restart. Use with `Autopilot.FullSelfPlay`, or shipping and buying count as "no" |
| `SelfPlay.WaitForPlayerSeconds` | `90` | Unattended: how long self-play waits for an answer after getting stuck twice |
| `SelfPlay.EarliestBedTime` | `1800` | With at least a quarter of the farmer’s energy left, the first two early bedtime requests are refused. In winter, the guard allows bed from 4pm if no outdoor farm crop needs water |
| `SelfPlay.MorningLetter` | `true` | Put a letter with sales, purchases, and choices made for you in your mailbox after a day with self-play jobs |
| `Apprentice.Enabled` | `true` | Keep a diary of what you do and learn your habits (files stay in the mod's data folder) |
| `Routines.StartThemselves` | `true` | Offer scheduled routines when due, and let a 6am routine set to "by itself" start when you touch nothing after waking (schedules stay saved when off) |
| `Routines.StartKey` | `F7` | Key or controller button that starts the routine on offer |
| `Launcher.Enabled` | `false` | Start the agent together with the game (one-click) |
| `Launcher.UseWrapper` | `true` | Start pi through the wrapper, which serves the settings page. `false` starts pi directly |
| `Launcher.NodeCommand` | `node` | The Node.js executable that runs the wrapper |
| `Launcher.PiCommand` | `pi` | The pi executable |
| `Launcher.Model` | empty | Optional first model, for example `openai/gpt-5`. After that the settings page decides |

In co-op, automatic storage uses eligible chests and fridges in your farmhouse or cabin. It can also use chests you own outside other players' homes. This rule applies to overflow too. The host skips unowned shared chests.

In local split-screen, the copilot, self-play records, and morning letters are available on the primary screen only.

## <img src="website/assets/readme/parsnip.svg" width="32" alt=""> Tools

The agent's only tools come from the bridge. The knowledge tools answer from the running game: its data files, and its own functions where it has one (machine output, sell prices, craftable counts, the Collections page). Each result says which parts were computed by the mod instead (for example "possible now" for fish and gold per day for crops). The mod does not read the wiki.

<details>
<summary><b>Knowledge tools</b> (29)</summary>

| Tool | What it returns |
|---|---|
| `get_status` | Date, time, weather, money, energy, location, held item, menu or event state |
| `get_inventory` | Backpack slots with items, quality and prices |
| `get_location` | A map's exits, buildings, NPCs, forage, machines and chests |
| `get_crops` | Crops by type: ready, need water, dead, days to harvest |
| `get_calendar` | Festivals and birthdays this season, tomorrow's weather |
| `get_relationships` | Hearts, talked today, gifts this week for every villager met |
| `get_gift_tastes` | A villager's loved, liked, disliked and hated gifts |
| `get_item_info` | Item prices and categories; seed seasons and growth times |
| `get_skills` | Skill levels, experience, professions |
| `get_quests` | Quest log and special orders |
| `get_bundles` | Community Center bundles, once the farmer can read them |
| `get_shop_stock` | What a shop sells today, with prices |
| `get_fish_info` | Where, when and in what weather a fish bites; which fish a map has and which can bite now |
| `get_crop_plan` | Crops for a season: seed prices, growth, sell price, harvests left, gold per day |
| `get_recipes` | Cooking and crafting recipes: ingredients, known or not, how learned, how many can be made now |
| `get_machine_info` | What a machine accepts and what it makes from an item, and how long it takes |
| `get_collections` | Collections progress and what can still go to the museum |
| `get_npc_schedule` | Where a villager is now and the rest of today's plan |
| `find_items` | Where the player's things are: backpack, chests on every map, fridges, the Junimo chest, ready machine output |
| `get_gift_ideas` | Gifts the player owns that a villager loves or likes, and gifts left today and this week |
| `get_bundle_plan` | What the bundles still need, what the player has, where to get the rest and until when |
| `get_day_briefing` | Today's overview: weather, luck, birthdays, what is ready, last chances, yesterday's result |
| `get_animals` | Farm animals, pets and their buildings: petted, produce ready, feeding spots, hay |
| `get_activity_log` | What the player did on recent days, as the mod watched it (today so far included) |
| `get_habits` | The player's habits with their evidence: usual morning, bedtime, rainy days and weekdays |
| `list_campaigns` | Active campaigns with progress, next steps and deadlines |
| `get_farm_layout` | Part of the farm as tile rows, with existing sprinkler coverage |
| `get_plan` | The farm plan: draft or approved, what is placed, what is missing |
| `list_routines` | The player's saved routines, with their steps in words, whether each can run, and each schedule with today's state |

</details>

<details>
<summary><b>Actions</b> (each returns done, partly done or failed, with a reason)</summary>

| Tool | What it does |
|---|---|
| `walk_to` | Walks to a map, a tile or a villager, across maps through doors and map edges |
| `water_crops` | Waters every dry crop, refilling the can at the nearest water |
| `harvest_crops` | Harvests ready crops (hand or scythe) |
| `plant_seeds` | Uses empty soil, or clears and tills new soil near the house, plants, then waters |
| `collect_forage` | Picks up forage on a map |
| `buy_items` | Walks to the shop and buys through the shop menu; respects opening hours |
| `buy_backpack` | Buys the next backpack upgrade at Pierre’s during shop hours. Follows the usual spending permissions |
| `ship_items` | Puts items in the shipping bin (asks first; keeps one of any bundle item) |
| `store_in_chest`, `take_from_chest` | Moves items between the backpack and a chest; takes from fridges and the Junimo chest too, optionally by quality |
| `put_things_away` | Puts the backpack away into your own chests, following how you already sort them. If matching chests have no room, uses the nearest owned chest with an open slot |
| `tend_animals` | Picks up eggs and grabber contents, puts out hay, pets the animals and the pet, milks or shears, and stores spare hay in a silo with room (not after 7pm) |
| `tend_machines` | Collects ready machine output on a map, and can refill one kind of machine with an item |
| `talk_to`, `give_gift` | Talks to or gifts a villager (gifting asks first) |
| `fish` | Finds open water, casts, strikes and plays the fishing minigame |
| `explore_mines` | Goes down mine floors: takes ladders, breaks rocks to find them, fights monsters next to the farmer; stops at low health or energy |
| `go_to_bed` | Walks home and sleeps |
| `clear_way` | Walks to a tile, cutting wild trees and stumps and clearing weeds, stones and twigs on the way (never fruit or tapped trees) |
| `use_tool`, `interact` | Low-level fallbacks on one tile; `use_tool` reports what was on the tile before and after the swing |
| `stop_autopilot` | Stops the current action |
| `start_lesson`, `end_lesson` | "Watch me": records what the player does, then proposes a routine from it |
| `save_routine`, `forget_routine` | Saves the proposed routine (with the player's changes, after an in-game yes), or deletes one |
| `run_routine` | Runs a saved routine, its steps one after another as one job |
| `set_campaign`, `clear_campaign` | Starts a long goal (after an in-game yes), or ends one |
| `donate_to_bundle` | Walks to the Community Center and donates an item to a bundle (asks like a gift), or pays the Vault in gold under the spend rules |
| `buy_mermaid_pendant` | Buys the pendant from the Old Mariner on a rainy beach |
| `start_expedition` | Proposes a deep mine run under a contract, and runs it after an in-game yes |
| `plan_sprinkler_grid`, `plan_path`, `discard_plan` | Drafts a farm plan, shown as ghosts on the farm |
| `approve_plan`, `build_plan`, `craft_items` | Asks you to approve the plan, then crafts what is missing and places it |
| `start_holiday`, `resume_holiday`, `end_holiday` | Proposes a holiday contract, resumes a paused one (after an in-game yes), or ends it |
| `answer_event` | Picks an answer to a festival or cutscene question when nobody is at the keyboard |
| `save_learned_routine` | Saves a job sequence the copilot repeated, after your yes |
| `remove_earned_spend_limit` | Removes the earned purchase limit ("ask me more") |
| `schedule_routine`, `unschedule_routine` | Gives a routine a schedule (offered when due, or by itself at 6am; after an in-game yes), or removes it |

</details>

Memory and self-play tools include `read_memory`, `write_notes`, `write_lessons`, `write_day_plan` (with an optional gold `forecast`), `write_day_summary`, and `set_self_play`. The optional `letter` field on `write_day_summary` adds a short note to the next morning’s letter.

## <img src="website/assets/readme/sprout.svg" width="32" alt=""> Documentation

The design documents explain why each part works the way it does:

- [Agent copilot](docs/2026-11-15-agent-copilot-design.md): the overall plan and build order
- [Settings and sign-in](docs/2026-11-15-agent-settings-and-login-design.md) · [Knowledge tools and Windows](docs/2026-11-15-knowledge-and-windows-design.md)
- [Daily helpers and chores](docs/2026-11-16-daily-helpers-and-chores-design.md) · [Apprentice mode](docs/2026-11-16-apprentice-mode-design.md) · [Habits in the briefing](docs/2026-11-16-habits-in-the-briefing-design.md) · [Put it away my way](docs/2026-11-16-put-it-away-my-way-design.md)
- [Teach by showing](docs/2026-11-17-teach-by-showing-design.md) · [Routines that start themselves](docs/2026-11-17-routines-that-start-themselves-design.md)
- [Learning from trouble](docs/2026-11-25-learning-from-trouble-design.md) · [The letter, campaigns and the runner](docs/2026-11-29-interesting-features-design.md)
- [The fork and the farm planner](docs/2026-12-05-fork-and-planner-design.md) · [Holiday mode, the forecast and the farm film](docs/2026-12-06-holiday-and-forecast-design.md) · [Earned trust, the almanac, event answers and the expedition](docs/2026-12-07-trust-and-expedition-design.md)
- Every feature has a playtest report next to its design (`docs/*-e2e-*.md`)

## Project layout

| Path | What |
| --- | --- |
| `mod/StardewPilot/` | The SMAPI mod: bridge, tools, autopilot jobs, guide, apprentice, memory, `i18n/` |
| `mod/Platform.Tests/` | Tests for the mod's system-specific code, without the game |
| `agent/` | The pi extension, the wrapper (settings page and pi supervisor), and their tests |
| `website/` | The project website, [getstardewpilot.pages.dev](https://getstardewpilot.pages.dev), in four languages ([its README](website/README.md)) |
| `docs/` | Design documents |
| `scripts/` | Dev scripts |

## Development

- CI (GitHub Actions, Linux and Windows) runs the agent and wrapper tests, the wrapper against the real pi, and the mod's system-specific code (`mod/Platform.Tests`). The game itself cannot run in CI.
- `dotnet run --project mod/Platform.Tests`: tests the mod's system-specific code (config folder, private files, status file, starting the agent, the bridge listener, `pilot_diagnose`, translations) without the game.
- `cd agent && npm install && npm test`: tests the extension offline against recorded bridge messages (`agent/test/fixtures`), and the wrapper's settings server and pi supervisor with fakes.
- `node agent/test/ci/wrapper-smoke.ts`: starts the wrapper with the installed pi in a throwaway folder, signs in with a made-up key, and checks that pi starts and stops with it.
- `node agent/src/wrapper/main.ts status`: shows the wrapper's state and model.
- `scripts/restart-game.sh`: rebuilds the mod and restarts the game (Linux; starts SMAPI directly, so Steam need not run).
- `node website/build.ts`: builds the website into `website/dist`.
- `node website/video.ts`: renders the website's video tour (needs a headless Chrome and ffmpeg).
- A release build (`dotnet build mod/StardewPilot -c Release`) also writes an installable zip next to the DLL.
- Dev options in the mod's `config.json`: `Dev.AutoLoadSave` (a save folder name to load at the title screen), `Dev.FreezeTime` and `Dev.WatchJobsAsHand`. The runner, the model league, the night shift, What If, Other You and the highlight reel are dev tools in `scripts/`; they need a second, Steam-free copy of the game.

## Status and roadmap

Steps 1 to 4 of the build order work: the read-only bridge, the in-game guide (private chat overlay, proactive tips, instant warnings), the commanded autopilot, and self-play toward a goal you set. From step 5: fishing (including the minigame), a basic mines-and-combat routine, and a one-click launcher.

- **v0.5.0** (latest, on GitHub, not on Nexus): holiday mode, campaigns and marriage, the expedition, the farm planner, the morning letter with the forecast, today's finds and the almanac, earned trust, event answers, learned routines, the lesson scorecard and the farm film. See [What's new](#whats-new).
- **v0.4.1**: teach by showing, routines that start themselves, the mod in four languages (English, 简体中文, Français, Русский), `clear_way`, and the fixes from a self-play playtest (doors, paths, bedtime, self-play stops, the diary).
- **v0.4.0**: daily helpers (morning briefing, item finder, gift ideas, bundle plan), animal and machine chores, apprentice mode and "put my things away".
- **v0.3.1** removed the Claude Pro/Max sign-in, which Anthropic's terms do not allow in other apps.
- **v0.3.0** added knowledge tools that answer from the running game, Windows fixes tested in CI, and `pilot_diagnose`.

## Contributing

- **Bugs:** open an [issue](https://github.com/4444zyf/StardewPilot/issues) with the output of `pilot_diagnose` from the SMAPI console.
- **Windows players:** the [Windows test report](https://github.com/4444zyf/StardewPilot/issues/new?template=windows-test.yml) is the most useful thing you can send right now.
- **Translations:** the mod's text is in `mod/StardewPilot/i18n/`, the website's in `website/locales/`. Corrections from native speakers are welcome; a test checks that every language has the same keys.

## Acknowledgements

Built on [SMAPI](https://smapi.io/) and [pi](https://github.com/earendil-works/pi). The website and README use the [Fusion Pixel](https://github.com/TakWolf/fusion-pixel-font) and [Jersey](https://fonts.google.com/specimen/Jersey+15) fonts (SIL Open Font License); the pixel art is drawn for this project.

StardewPilot is an unofficial fan-made mod. It is not affiliated with or endorsed by ConcernedApe. Stardew Valley is a trademark of ConcernedApe LLC.

## Licence

MIT. See [LICENSE](LICENSE).
