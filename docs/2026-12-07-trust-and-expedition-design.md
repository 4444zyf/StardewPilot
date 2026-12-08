# Earned trust, the expedition, event answers, the proposal and the almanac

Date: 2026-12-07. Status: revised after an independent review the same day (see "Review" at the end). Built, reviewed, played in the game and fixed the same day: see [the playtest](2026-12-07-e2e-trust.md).

[The last round](2026-12-06-holiday-and-forecast-design.md) built the forecast, holiday mode, the farm film and the lesson scorecard. This doc proposes what to build next:

- **The almanac:** morning warnings about chances that are about to close.
- **Event answers:** the copilot answers the questions in cutscenes, instead of the mod taking the first answer.
- **Earned trust:** the spending limit follows the answers the player has given, and the holiday contract shows the copilot's record before the player says yes.
- **The expedition:** a mine run under a written contract, with a mining job that can eat and that leaves on time.
- **The proposal:** a campaign that goes from a first meeting to a wedding.

The review also found **one defect in today's build**, described in section 5: the copilot can give a bouquet, a wilted bouquet or a Mermaid's Pendant under the plain gift permission. It should be fixed first, whatever else is built.

Two ideas from my list are left out: going to festivals, and the fork over several days. The reasons are under "Not now".

**Words used here** (the earlier doc defines self-play, unattended, the seed, daily facts and the fork):

- **Question box:** the yes / always / no box the mod opens before a job ships, spends, gifts or donates (`Autopilot/Confirm.cs`). "Always" sets a standing permission for that kind. The box belongs to a running job: without a job it cannot be opened (`Confirm.cs:46`).
- **Spending limit:** `Autopilot.ConfirmSpendAbove`, 500g by default. A purchase at or under it is not asked about (`Autopilot/ConfirmStanding.cs:7`).
- **Campaign:** a goal the mod tracks with progress, steps and a deadline. There are five kinds: bundles, friendship, money, skill and mines. At most three run at once (`Memory/CampaignRules.cs:75`).
- **Unattended answers:** with unattended on, the mod skips every event that can be skipped about two seconds after it starts, and answers the questions of the others with the first answer (`Autopilot/Unattended.cs:69`, `:175`).

## Summary

| # | Feature | For whom | Size | Needs first |
| --- | --- | --- | --- | --- |
| 1 | The almanac | The player and the copilot | Small | Nothing |
| 2 | Event answers | The player | Small to medium | Nothing |
| 3 | Earned trust | The player | Small to medium | Nothing |
| 4 | The expedition, stage 1 | The player | Medium | Nothing |
| 5 | The proposal | The player | Medium | The gift defect fixed; event answers |

Order: the gift defect, then 1 to 5 as numbered. Reasons are under "Order".

## 1. The almanac

**What the player sees.** Up to three more lines in the morning briefing:

> Today is the last day to plant Melon seeds: they take 12 days and summer has 12 left. You own 14.
> 9 Corn plants will not ripen before winter.

**What exists.**

- The briefing (`Tools/DayBriefing.cs`) already has: crops that die tomorrow, checked on day 28 only (`:98`); bundle items that go out of season within three days; quests that end; a birthday today; "festival" as tomorrow's weather word.
- The arithmetic for planting deadlines exists in `Tools/CropKnowledge.cs:117` and `Memory/CampaignRules.cs:118`, and knows about crops that live through several seasons.
- In-game self-play already gets the briefing facts in its seed (`ModEntry.cs:972`). They are missing in two cases: when the briefing was already shown that day, and in scripted runs, which turn the morning briefing off (`scripts/selfplay/run.mjs:53`).

**What is new.** Four kinds of warning, computed by the mod:

1. **Planting deadlines.** For each seed the player owns, the last day it can be planted and still be harvested. Shown on the last two days. The existing arithmetic is used. Only the filter on owned seeds and the trigger are new.
2. **Crops that will not finish.** Today's check on day 28 is extended: a crop in the ground whose remaining days, read from the crop itself so that speed-ups count, are more than the days left in its seasons. Places where crops ignore the season are left out. Shown once, on the first morning it is true.
3. **Shops closed tomorrow.** Only for a festival in the valley that starts before 7pm. The game closes shops for those only (`GameLocation.cs:12724`, `:10331`). The two night festivals give no warning.
4. **A fish about to leave.** A fish the player has not caught that cannot be caught next season, in a season's last three days. Naming an uncaught fish is a spoiler, so this line appears only with `TellMeEverything` on.

**Rules.**

- At most three almanac lines a day: today's deadline first, then tomorrow's, then the rest. The agent's wording rule already caps the spoken briefing at five lines (`agent/src/index.ts:711`).
- Which warnings were shown is kept in the save's data, so a replayed day shows them again and a later day does not.
- The facts are added in `DayBriefing.Build`, and to the memory snapshot for the two cases above.
- The letter gets one almanac line, after the forecast line, and only if both fit in the 640 characters that the copilot's note and the forecast line share (`Memory/MorningLetter.cs:269`).

**Done when:** each of the four warnings appears on a save prepared for it on the right day, and not on the day after; the fish line is absent with `TellMeEverything` off.

## 2. Event answers

**What the player sees.** In the morning letter, in place of "I answered … because nobody was there":

> Leah asked what I think of her sculpture. I said it was her best yet.

**Why.** Heart events are where friendship is won or lost by an answer. Today an unattended copilot skips them, and the mod answers the rest with whatever comes first.

**How it works.**

1. **Which events are played.** Unattended self-play keeps skipping events, with one exception: an event is not skipped while a friendship or marriage campaign names one of its characters. Events that cannot be skipped are played, as today.
2. **The question reaches the copilot as a pushed message.** The agent pulls its self-play steps after a turn ends (`agent/src/index.ts:328`), and it is usually in the middle of a turn when an event starts, because its own `walk_to` walked into it. So the mod pushes the question the way it pushes a chat message, which the agent receives as a steer while it runs (`index.ts:209`). The message holds the question, the numbered answers and the name of the speaker.
3. **The answer is a plain tool**, `answer_event`, with the number of an answer. It is not a job, because every job stops while an event runs (`Autopilot/JobRunner.cs:434`). It is exempt from the block that follows repeated failed actions (`index.ts:475`).
4. **Fallback.** With no answer in 60 real seconds, the mod takes the first answer, as today.
5. **The record.** The choice is noted as today (`EventAnswerChoice`), with who chose.

With unattended off, nothing changes: the player answers.

**Risks.**

- A played event costs real minutes while the clock stands. A campaign for one villager adds about one event per two hearts.
- The copilot answers from the question text alone. It does not know what the game scores. That is the same position a new player is in.

**Done when:**

- the cave choice, which cannot be skipped, is answered by the copilot, and by the mod after 60 seconds when the agent is stopped;
- with a friendship campaign for a villager, that villager's heart event is played and its question answered, and another villager's event is still skipped.

## 3. Earned trust

**What the player sees.** Sometimes a spend question has one more answer:

> Buy 20 Kale Seeds for 1,400g?
> Yes · Yes, and don't ask up to 1,200g · Always · No

And one more block on the holiday contract page:

> My record: 9 of the last 14 forecasts were in range. On the last holiday the contract refused 3 actions.

**Why.** Today trust has two settings: a fixed 500g limit, and "always", which removes every spend question for good. There is no step between them, and nothing tells the player when a step would be safe.

**What changed from my first idea.** I first proposed that good forecasts widen the copilot's permissions. That link is wrong. A forecast in range shows that the copilot knows what a day is worth. It does not show that a purchase was a good one. The only evidence about spending is what the player answered when asked. So the limit follows the answers, and the forecast record is shown where it does bear on the decision: before a holiday.

**How it works.**

1. **The answer record.** Nothing records the player's answers today (`Confirm.cs:117` only writes the config on "always"). The mod adds `trust/answers.json` per farm: for each spend question, the date, the amount, the job, whether self-play was on, and the answer. A box that ran out of time is recorded as "no answer", apart from a "no". The last 60 are kept.
2. **Which answers count.** Only `buy_items` questions asked while self-play was on, so that the purchase was the copilot's own idea. The vault payments and the backpack are spend questions too (`BundleDonations.cs:55`, `Macros.cs:738`), but a yes to them says nothing about the copilot's shopping. A purchase the player asked for in chat is the player's own order. Neither counts.
3. **The extra answer.** When a counted question opens, the mod looks at the last 10 counted answers. If none was a "no" and at least 5 were for more than the current limit, the box offers a limit: the fifth-largest approved amount, rounded down to 100g, and at most 5,000g. So the player has already approved at least five purchases at or above it.
   - The offer is an answer in a box that is opening anyway. No new box is needed, and the player is at the keyboard by definition.
   - There is nothing to decline. A player who ignores the answer sees it again on a later question.
4. **Where the earned limit applies.** To `buy_items` only, and only while a player is present. In unattended self-play and in a holiday the configured limit and the contract apply as today. The backpack, the vault and campaign purchases keep the configured limit.
5. **A daily total.** Purchases made under the earned limit add up over the day. Once they pass three times the limit, the next purchase is asked about. The total is kept in the save's data, so a replayed day starts it again. No such total exists today.
6. **Narrowing.** The earned limit is removed when the player answers "no" to two counted questions within 7 days. The letter says so in one line. A chat request ("ask me more") removes it too, through a tool.
7. **Where it is stored.** In `trust/limit.json` per farm, loaded into an unsaved property of the config, as the holiday state is (`ModConfig.cs:70`). `ConfirmSpendAbove` stays what the player set.
8. **The holiday page.** The contract text gains a record block: the forecast record line, if at least 3 forecasts are scored (`ForecastRules.RecordLine`), and the refusal count of the last holiday. The pager adds pages as needed (`Memory/HolidayContractText.cs:231`).

**Limits that stay.** The model never starts the offer and never words it. Kinds that are always asked stay so. A routine keeps asking every time. An invited farmhand keeps the host's permissions.

**Risks.**

- The copilot could ask for many purchases to build the record. This does not help it: the offered limit is an amount the player approved five times, and 5,000g is the ceiling.
- A player who clicks yes without reading earns a wide limit. The daily total bounds one day's damage at three times the limit.

**Done when:**

- five counted approvals above the limit make the extra answer appear with the right amount, and a "no" among the last ten removes it;
- a vault payment, a backpack purchase and a purchase asked for in chat do not change the record's count;
- under an earned limit a purchase below it is not asked, the daily total brings the question back, and an unattended run asks as before;
- two "no" answers in a week remove the limit and the letter says so;
- the holiday page shows the record block in all four languages.

## 4. The expedition

**What the player sees.** The player says "go to floor 80 today". The copilot answers with a contract, and the player says yes once:

> Expedition to floor 80. I turn back at 40% health or at 6:00pm. I may eat up to 6 of the Salad and Cheese in my backpack. If I die I can lose up to 3 stacks from my backpack, my sword among them, and up to 6,200g.

At the end one line: "Reached floor 78. Ate 4 Salad. Left at 6:00pm with 31 Iron Ore and 12 Coal."

**Why.** Mining is the only job where a mistake costs something that cannot be earned back the same day. Today's job avoids that by being timid, and timid mining is slow.

**What a death costs** (`Event.cs:217`, `Farmer.cs:3289`):

- gold: a random amount between 1/40 and 1/8 of the farmer's gold, at most 15,000g;
- items: at most three stacks, each lost with a chance of about one in five. A weapon can be one of them;
- the rest of the day: energy is cut to 2;
- one lost stack can be bought back from Marlon.

**What the job can do today** (`Autopilot/Mining.cs`, `Tools/ActionTools.cs:179`):

- at most 20 floors per call, starting from the deepest elevator floor;
- it takes a ladder if one shows, and breaks the nearest rocks until one appears;
- it fights a monster next to the farmer with the sword;
- it leaves by the ladder up when health is under 30% or energy is low. Health is checked once per turn of its loop, not while it walks to a rock or a ladder (`Mining.cs:59`, `:112`);
- self-play interrupts it at bedtime (`BedtimeRules.cs:24`), and outside self-play it stops at 11:30pm (`ModEntry.cs:651`). Both are too late to walk home from floor 80.

It cannot eat, place a staircase or use a bomb.

**A defect to fix on the way.** The job enters at the deepest floor reached, and that number includes Skull Cavern floors (`Mining.cs:44`, `MineShaft.cs:3431`). A player who has been to cavern floor 10 sends the job to level 130. The entry floor must be capped at 120.

**Three stages.**

| Stage | Adds | Size |
| --- | --- | --- |
| 1 | Eating, a leave-by time, a target floor, health checked while walking, the contract and the result | Medium |
| 2 | Staircases on a floor with no ladder after a set number of rocks, and bombs | Medium |
| 3 | The Skull Cavern: no elevator, holes that drop several floors, flying monsters | Large |

Only stage 1 is proposed now. Stage 3 waits for a measurement: ten stage 1 runs on floors 80 to 120 with no death.

**Stage 1, how it works.**

1. **The contract** is a job, `start_expedition`: a target floor up to 120, a turn-back health from 30 to 70 percent, a leave-by time no later than 8:00pm, and the foods it may eat with a count. The food comes from the backpack only. The mod builds the text and asks in a yes / no box with no "always".
2. **The stake line** is built by the mod: three stacks, the weapon named, and the largest gold loss for the gold the farmer carries.
3. **Eating.** When health is under the turn-back value plus 15 points, or energy is under the reserve, the job eats the allowed food that restores the least health that is still enough. The game does not let a farmer be hurt while eating (`Farmer.cs:7320`), and the mod can start a bite without the game's "Eat?" box (`Farmer.eatObject`). With no allowed food left, the job leaves.
4. **Health is checked on every step of a walk**, so the turn-back value holds as written.
5. **Leaving.** At the turn-back health, at the leave-by time, at the target floor, or with a full backpack. Leaving means the ladder up.
6. **One expedition a day.** After one ends for health, food or time, `start_expedition` and `explore_mines` are both refused until the next day. `explore_mines` otherwise stays as it is, for short runs without a contract.
7. **A death.** The job cannot report it: it is stopped as a cutscene before the game removes anything. So the mod reads the game's list of lost items (`Farmer.itemsLostLastDeath`) and the gold afterwards, and puts them in the next self-play step and the letter. Today a death and passing out share one flag (`ModEntry.cs:538`). The daily facts gain a count of deaths of their own.
8. **The other places that name the mining job** learn the new one: the bedtime rule, the day record, the forecast's job list, Other You and the day log.
9. **The mines campaign** stays as it is. Its morning step names the next multiple of five, and an expedition is how the copilot gets there.
10. **In a holiday** an expedition is refused in this version.

**Risks.**

- Unattended self-play skips events after two seconds. If the death scene can be skipped, the skip might come before the loss is applied. This is checked in play, before anything else.
- Monsters that surround the farmer during a bite are still there after it.

**Done when:**

- with health set to 50% on floor 41, a run with a 40% turn-back and a target of 60 eats, and ends with one of the stated reasons in its result;
- a run with a leave-by time of 4:00pm is out of the mines by 4:20pm;
- a death, forced in a test, shows the lost items and gold in the next step and in the letter;
- ten runs on floors 80 to 120, on ten game days, end with no death. With one or more, stage 3 is not started and the turn-back rule is reworked.

## 5. The proposal

**The defect in today's build.** `give_gift` asks with the gift permission for any item (`Autopilot/Macros.cs:1432`). With "always" for gifts, with full self-play, or in a holiday that allows gifts, the copilot can hand over a Bouquet or a Mermaid's Pendant with no question. The same is true of the Wilted Bouquet, which ends a relationship, and of the pendant that makes Krobus a roommate. Afterwards the job reports a failure, because these items do not count as the day's gift (`Macros.cs:1454`), so the copilot may try again. A pendant given too early costs friendship each time (`NPC.cs:2211`).

**The fix, needed with or without the campaign.** Giving any of these four items gets its own permission kind, asked every time with no "always", refused in a holiday, and judged by the change in the relationship, not by the gift count.

**What the player sees.** The player says "I want to marry Leah by the end of fall". Each morning the campaign shows the stage and the next step:

> Leah: 6 of 8 hearts. Next: talk to her, and give the Salad you own. Then a bouquet from Pierre's.

**What exists.** A friendship campaign tracks hearts up to the game's cap, with a deadline, the daily talk, a loved gift the player owns, and the birthday (`Memory/Campaigns.cs:391`). The cap is 8 hearts for someone the farmer is not dating, 10 when dating and 14 when married.

**What is new.** A sixth campaign kind, `marriage`, for one villager. The mod reads the stage from the game and never finds it by trying:

| Stage | Condition in the game | Who does it |
| --- | --- | --- |
| 1. Meet | The villager is known | The copilot |
| 2. 8 hearts | 2,000 points | The copilot: talk and gifts |
| 3. Bouquet | Bought at Pierre's, given | The copilot, after a yes |
| 4. 10 hearts | 2,500 points | The copilot |
| 5. House | The first upgrade: 10,000g and 450 wood in the backpack at Robin's, then three days of building | The player. The mod has no job for Robin's upgrades |
| 6. Pendant | 5,000g from the Old Mariner. He stands on the east beach only if the farmer arrives in rain before 7pm | The copilot, as a new job and a new place where gold leaves |
| 7. Proposal | The pendant given | The copilot, after a yes |
| 8. Wedding | Three days later, moved past festival days | The game |

**Rules.**

- The campaign is refused if the farmer is married, engaged or has a roommate, or if the villager is not free.
- Stage 6 says "waiting for rain" on dry days. The pace line counts the three days of building, the three days to the wedding, and one week of gifts per heart. A deadline that needs rain in a season without it is called unreachable.
- The pendant purchase is a spend site: it is asked about above the spending limit, and a holiday's gold cap covers it.
- Only the player chooses the villager.

**A hazard for older builds.** The campaign file is read as empty if any entry has a kind the build does not know (`CampaignRules.cs:30`). A save with a `marriage` campaign, opened with today's build, would lose all its campaigns. The new build must drop only the unknown entry. That protects every later step back, not a step back to today's build, and the release notes must say so.

**Done when:**

- with "always" for gifts and with full self-play, a bouquet, a wilted bouquet and both pendants are each asked about, and refused in a holiday;
- each stage is read correctly from a save prepared for it;
- the pendant is bought on a rainy day and not looked for on a dry one;
- an unknown campaign kind in the file leaves the other campaigns in place.

## Not now

- **Going to festivals.** I listed this as medium. It is large, because nothing the copilot does works inside a festival today:
  - every job stops on its first tick there (`JobRunner.cs:434`);
  - `talk_to` finds the real villager, not the festival's stand-in;
  - festival shops are not among the nine shops `buy_items` knows, and would be a sixth place where gold leaves;
  - the way out is a walk off the map and a confirmation that is not a question box;
  - the game's clock stands still in a festival, so no bedtime rule would ever get a stalled copilot out;
  - the first-answer rule would say yes to the Winter Star gift and open a menu that cannot be closed by key;
  - a poor item in the Luau soup costs friendship with the whole town.

  The four festivals that are ordinary maps are not free either: only the Night Market has a route, and the mod has no job for the bus to the desert. Festivals deserve their own doc, after event answers have been played.
- **The fork over several days.** Three reasons:
  - It is not small. One day is assumed in the script, in the mod's check of the result and in the letter (`what-if.mjs:61`, `Memory/WhatIfRules.cs:17`).
  - The spread is already measured. In the 3-day league of 2026-12-05, three equal runs of `qwen4-max` differed by 9,099g on gains of 11,000g to 20,000g. A three-day fork could name a winner only when the branches differ by more than that.
  - It costs 18 copilot days: 24.2M tokens and six hours when measured.
- **Staircases, bombs and the Skull Cavern:** stages 2 and 3 of the expedition, after stage 1 has been measured.
- **A job for Robin's house upgrade.** Until then, stage 5 of the proposal is the player's.
- **Two copilots on one farm**, and **the copilot as a character**: unchanged from the last doc.

## Order

1. **The gift defect.** It is in the build people have, and it is one check in one job.
2. **The almanac.** Small, no risk, useful on the first morning.
3. **Event answers.** The proposal needs it.
4. **Earned trust.** Its record needs days of play to fill, so it should start early.
5. **The expedition, stage 1.** The largest piece of new play. It starts with the entry-floor fix.
6. **The proposal.** Last, because it stands on 1 and 3 and can only be played over weeks of game time.

## Open questions

1. Is 5,000g the right ceiling for an earned limit?
2. Should the earned limit apply in unattended self-play after all? I left it out because nobody sees those purchases.
3. Should the expedition be allowed in a holiday once stage 1 has ten clean runs?
4. Should the copilot stay away from a campaign villager's heart event until the player is present, instead of answering it alone?

## Review

An independent agent checked the first draft against the mod, the agent, the scripts and the decompiled game on 2026-12-07. It ran nothing. I checked its main findings in the sources before changing the doc. Corrections made:

1. **Event answers.** Unattended self-play skips an event before a question can appear. The skip rule now has an exception for campaign villagers.
2. **Event answers.** The mod cannot send a step: the agent pulls steps between turns. The question is now pushed like a chat message, and the answer is a plain tool, not a job.
3. **Festivals.** No job runs inside a festival, and six more parts were missing. Moved to "Not now" with the list.
4. **Earned trust.** A box the mod opens by itself has no job to belong to, stops the first job of the day, and in an unattended run would count a timeout as a "no". The offer is now one more answer in a spend question that is opening anyway.
5. **Earned trust.** Vault payments, the backpack and purchases the player ordered were counted as evidence. Only the copilot's own `buy_items` questions count now. The limit no longer applies when nobody is present, and it has a ceiling.
6. **Expedition.** The cost of a death was wrong: it is at most three stacks, a share of the gold and the rest of the day, and a weapon can be lost. The stake line was rewritten.
7. **Expedition.** I had the eating risk the wrong way round: a farmer cannot be hurt while eating. The real gap is that health is not checked during a walk.
8. **Expedition.** "No rule about the time of day" was wrong. Two rules exist, both too late for a deep floor. The leave-by time stays, with a latest value.
9. **Expedition.** The one-run rule could be walked around through `explore_mines`. The job cannot report a death. The entry floor can land in the Skull Cavern today. The line "I take nothing from the chests" was a promise that cannot be checked, and was dropped.
10. **Proposal.** The bouquet and both pendants can be given today under the plain gift permission. This is now a defect to fix first.
11. **Proposal.** The pendant is not shop stock, the Mariner appears only in rain before 7pm, the house takes three days to build, and the mod has no job for it. The stage table says who does what. The campaign file's handling of unknown kinds was added.
12. **The long fork.** Not small, its spread was already measured, and my measuring run could not have measured it. Moved to "Not now".
13. **Almanac.** Self-play does get the briefing facts in most cases. Planting arithmetic and the festival word exist. The fish line was a spoiler. Shops close only for day festivals in the valley. 640 characters is the budget for the note and the forecast line, not for the letter.
14. **Words.** The question box is never opened for selling or trash: those kinds have no call site.

Not verified:

- which heart events can be skipped, the bouquet's price, and the days of the passive festivals (the game's content data is not readable in the decompiled copy);
- whether the death scene can be skipped;
- whether the last holiday's refusal counts are kept after it ends;
- the crop fields that hold the remaining days;
- whether it can rain in winter.

The extra answer in the spend box, the one-expedition rule and the stage table were written after the review and have not been reviewed.
