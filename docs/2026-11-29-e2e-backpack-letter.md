# StardewPilot backpack and morning letter playtest

Run on 2026-11-29 in Stardew Valley 1.6.15 with SMAPI 4.5.2 and StardewPilot 0.4.1, on X display `:1`. The Release build succeeded with zero warnings and errors. The playtests used `scripts/selfplay-run` with a local outside player, unattended self-play, and full permissions. The Fall run used the Fall 2 backup. The English live checks used another copy of that backup with the vanilla mailbox backlog cleared. The Winter run used a staged copy of the Winter 24 backup with its vanilla mailbox backlog cleared before loading. TestKit set up gold, time, inventory, forage, experience, and replay positions on the copies.

## Bugs

### 1. Forage resumes on the wrong map and clears farm obstacles

On the Winter 24 copy, fill all 24 backpack slots and leave space in owned storage. Place Crocus at Bus Stop (7,23) and Winter Root at (8,23), beside the west warp. At 11am with unattended make-room on its default, call `collect_forage {"location":"BusStop","items":["Crocus","Winter Root"]}`.

The job stored 14 kinds and reported that it had returned. Its next walk toward (8,23) triggered the warp to Farm. It then tried to reach Bus Stop coordinates on the Farm, issued Pickaxe and Axe actions, and collected one Stone and one Wood. I used movement input to stop the job. It had collected neither forage item. The reproduction uses TestKit forage placed at the warp boundary. [Navigation trace](/home/sebastian/.local/share/stardewpilot-testbed/e2e/winter/SMAPI-1.txt:182) · [Job response](/home/sebastian/.local/share/stardewpilot-testbed/e2e/winter/player.log:35) · [Inventory audit](/home/sebastian/.local/share/stardewpilot-testbed/e2e/warp-forage-audit.txt)

### 2. The live Chinese mailbox consumes a letter without opening it

On the Winter 24 copy, ship one Crocus and one Winter Root, queue a Mining level 5 choice, switch the game to Chinese, and sleep in unattended self-play. On the live Winter 25 morning, open the farmhouse mailbox after clearing the three vanilla entries.

The mailbox interaction returned true and left no active menu. The next interaction said there was no mail. The mod had written a Chinese letter with all the expected facts. SMAPI logged an edit to `Data/mail.zh-CN` before saving. After saving, the request to invalidate `Data/mail` invalidated zero cache entries. Reloading the same morning and switching back to Chinese made one copy of the letter readable. [SMAPI trace](/home/sebastian/.local/share/stardewpilot-testbed/e2e/winter/SMAPI-1.txt:365) · [Mailbox transcript](/home/sebastian/.local/share/stardewpilot-testbed/e2e/zh-live.log) · [Mailbox after the failed open](/home/sebastian/.local/share/stardewpilot-testbed/e2e/letter-zh-live-after.png) · [Working letter after reload](/home/sebastian/.local/share/stardewpilot-testbed/e2e/letter-zh-reload.png)

### 3. Overflow can put minerals in the farmhouse fridge

Run the same Winter 24 full-backpack job with a Diamond in the backpack, a chest with room at Farm (66,16), and free slots in the farmhouse fridge. The job response reported "Put Diamond x1 in Fridge at (6, 4)." A live storage dump confirmed the Diamond in the fridge and free space in the farm chest. The design and `put_things_away` description specify an owned chest as the overflow destination. [Job response](/home/sebastian/.local/share/stardewpilot-testbed/e2e/winter/player.log:35) · [Storage dump](/home/sebastian/.local/share/stardewpilot-testbed/e2e/winter-retry.log)

## Runner

- **Pass.** The Fall run loaded `Selfplay3679cd33f178_454395324`, completed Fall 2, and stopped at its one-day limit on Fall 3. One SMAPI start and one outside-player start. It wrote two morning snapshots, one day record, and one archived SMAPI log. `result.json` reports 24,353g at start, 13,903g at the stopping morning, 10,000g in capital purchases, and 19 bridge requests. [Result](/home/sebastian/.local/share/stardewpilot-testbed/e2e/fall/result.json) · [SMAPI log](/home/sebastian/.local/share/stardewpilot-testbed/e2e/fall/SMAPI-1.txt)
- **Coverage limit.** The historical Codex baseline for Fall 2 through 4 was four full-backpack stops in 16 gathering jobs, or 25 per 100. The targeted Fall run had zero in two gathering jobs. I used fixtures and the outside player to keep the test local. The three-day pi/Qwen acceptance comparison and its run-wide item-loss check remain unverified. [Baseline calculation](/home/sebastian/.local/share/stardewpilot-testbed/e2e/baseline.json)
- SMAPI reported an OpenAL initialization error and unavailable Steam achievements. The game loaded and the bridge worked. No Steam process was present at the start of the playtest. [SMAPI log](/home/sebastian/.local/share/stardewpilot-testbed/e2e/fall/SMAPI-1.txt)

## Fall 2

| Check | Result | Evidence |
| --- | --- | --- |
| Buy the 36-slot backpack | Pass | At 10am, `buy_backpack` returned `backpackSlots:36` and a 10,000g purchase. Gold dropped from 24,353g to 14,353g. The Fall 3 snapshot persisted 36 slots. |
| Closed, insufficient gold, already largest | Pass | At 8am the tool reported that Pierre's was closed. At 10am with 4,353g it named the 10,000g price. After purchase it reported that the backpack was already at its largest size. |
| Overflow into an owned chest | Pass | The matching chest at Farm (66,18) held 36 stacks, including Coffee ×999. `put_things_away {"includeToolbar":true,"items":["Coffee"]}` reported moving Coffee ×6 into the empty owned chest at (66,16). The destination gained six, the backpack lost six, and the matching chest stayed at 999. |
| Free slots in the self-play step brief | Pass | `selfplay/next` said "26 free backpack slots" after the purchase. Inventory had 10 occupied slots out of 36. |
| Put purchased hay into the silo | Pass | Bought Hay ×12 for 600g. `tend_animals {"building":"Coop"}` returned `hayStored:12`. The saved silo count rose from 32 to 44. The first shop attempt used a debug spawn point in Forest and failed to route. Retesting inside the ranch succeeded. |
| Limit early bedtime refusals | Pass | At 5pm and 270/270 energy, `go_to_bed` refused twice and started sleep on the third call. The day record shows `bedTime:1700`, `events["bed-refused"]:2`, and `earlyBed:{"time":1700,"energyLeft":270}`. |
| Day record fields | Pass | `collapsed:false`, `bedTime:1700`, `fullBackpackStops:0`, two purchase choices, and Farming level 5 with Tiller in both `choices` and `overnightChoices`. `bought` totals were 10,000g for the backpack and 600g for hay. `shipped` and `shippingTally` each listed Egg ×3 for 150g. |

[Tool and fixture transcript](/home/sebastian/.local/share/stardewpilot-testbed/e2e/fall-observations.log) · [Fall 2 day record](/home/sebastian/.local/share/stardewpilot-testbed/e2e/fall/days/Y2-fall-02.json)

## English morning letter

**Pass.** Reopened the same Fall 3 save copy with the launcher disabled. The saved mailbox had 57 older vanilla letters. After opening those, interacting with the farmhouse mailbox opened the farmhand letter in `LetterViewerMenu`. It showed Farming level 5, Tiller, 150g for three eggs, and the backpack and hay for a combined 10,600g. The next mailbox interaction said "You don't have any mail." [Letter](/home/sebastian/.local/share/stardewpilot-testbed/e2e/letter-en.png) · [Empty mailbox](/home/sebastian/.local/share/stardewpilot-testbed/e2e/letter-en-after.png) · [Mailbox interaction log](/home/sebastian/.local/share/stardewpilot-testbed/e2e/english-replay.log)

**Pass on the live morning.** On the separate Fall run, the letter opened without a reload and showed 150g for three eggs. After saving, SMAPI invalidated one asset named `Data/mail` and edited it again when the mailbox opened. The first fixture attempt warped before the farmer finished waking up. The retry walked out of the farmhouse through `walk_to`. Both runners handled the stop signal and archived their records. [Live English letter](/home/sebastian/.local/share/stardewpilot-testbed/e2e/letter-en-live-verified.png) · [Interaction log](/home/sebastian/.local/share/stardewpilot-testbed/e2e/en-live-verified.log) · [Run result](/home/sebastian/.local/share/stardewpilot-testbed/e2e/fall-live-verified/result.json) · [SMAPI log](/home/sebastian/.local/share/stardewpilot-testbed/e2e/fall-live-verified/SMAPI-1.txt)

## Winter 24 and 25

| Check | Result | Evidence |
| --- | --- | --- |
| Default unattended make-room | Pass away from the warp | A full 24-slot backpack stopped a Bus Stop gather at 11:20pm. At 11am, with Crocus at (18,23) and Winter Root at (20,23), the job stored 14 kinds, shipped zero, returned to (16,23), and picked up Crocus ×2 and Winter Root ×1. The only net changes across the backpack and inspected storage were those three forage items. The end brief reported 12 free slots. |
| Winter 4pm bed guard | Pass | SMAPI's day-start trace showed zero dry farm crops. At 3:50pm with 266/270 energy, `go_to_bed` named 4pm as the earliest time. The 4pm retry slept. The record has `bedTime:1600`, one `bed-refused`, and `earlyBed:null`. |
| Positive backpack stop count | Pass | The 11:20pm `collect_forage` returned `fullBackpackStop:true`. The record has `fullBackpackStops:1`. The jobs that made room did not raise this count. |
| Localized overnight facts | Pass | The day record names Mining level 5 and Miner in Chinese. The two rows in `shipped` total 136g. `shippingTally` records 番红花 ×1 for 66g and 冬根 ×1 for 70g. |
| Chinese mailbox on the live morning | Fail | After clearing the three vanilla entries, the next mailbox action consumed the farmhand entry without opening a viewer. The letter text was on disk. See bug 2. |
| Chinese rendering and duplicate check after reload | Pass | After reloading Winter 25 and switching back to Chinese, the mailbox opened one readable letter with Mining level 5, Miner, both item names, and 136g. The next mailbox interaction said there was no mail. |

[Winter retry transcript](/home/sebastian/.local/share/stardewpilot-testbed/e2e/winter-retry.log) · [Inventory audit](/home/sebastian/.local/share/stardewpilot-testbed/e2e/winter-retry-audit.txt) · [Winter 24 day record](/home/sebastian/.local/share/stardewpilot-testbed/e2e/winter/days/Y2-winter-24.json) · [Chinese letter after reload](/home/sebastian/.local/share/stardewpilot-testbed/e2e/letter-zh-reload.png) · [Mailbox interactions after reload](/home/sebastian/.local/share/stardewpilot-testbed/e2e/zh-reload.log)

The Winter runner reached its two-day limit on Winter 26 with two day records, three morning snapshots, two archived SMAPI logs, and 18 bridge requests. I terminated the outside player once to retry manually and the game once to reload Winter 25. The runner restarted both and resumed the same save. Its result reports two game starts, three player starts, one backpack stop in three gathering jobs, and one collapse. [Run result](/home/sebastian/.local/share/stardewpilot-testbed/e2e/winter/result.json) · [Restart log](/home/sebastian/.local/share/stardewpilot-testbed/e2e/winter/SMAPI-2.txt)

**Pass.** After reading the letter, I completed one storage job on Winter 25 and set the clock to 2am with the bedtime watchdog delayed for the copy. The in-game pass-out trace reported `passed out True`. The day record has `collapsed:true` and `bedTime:null`. The runner takes 2600 from the watcher log for that day's reported time. The ending save includes exactly one `StardewPilot.Day.Y2-winter-24` key in `mailReceived`. [Fixture log](/home/sebastian/.local/share/stardewpilot-testbed/e2e/winter-collapse.log) · [Pass-out trace](/home/sebastian/.local/share/stardewpilot-testbed/e2e/winter/SMAPI-2.txt:147) · [Winter 25 day record](/home/sebastian/.local/share/stardewpilot-testbed/e2e/winter/days/Y2-winter-25.json)

## Load without StardewPilot

**Pass.** I copied the Winter 26 snapshot into an isolated Stardew Valley profile and loaded it with SMAPI pointed at an empty mods directory. The save still contained the read StardewPilot mail key. SMAPI reported zero loaded mods and loaded the copy into Winter 26. [SMAPI log](/home/sebastian/.local/share/stardewpilot-testbed/e2e/without-mod-profile/StardewValley/ErrorLogs/SMAPI-latest.txt) · [Loaded save](/home/sebastian/.local/share/stardewpilot-testbed/e2e/without-mod-loaded.png)

## Cleanup

The game is stopped and the runner released its lock. The installed config matches its backup byte-for-byte. The launcher is enabled, unattended is off, and full self-play is off. The original Winter 24 save and its memory match their backups byte-for-byte. Re-cloning the Fall 2 source produced the same bytes as the first Fall snapshot. The report is the only repository file I wrote. [Verification output](/home/sebastian/.local/share/stardewpilot-testbed/e2e/cleanup.txt)
