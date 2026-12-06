# Brave features: a mirror, a second farmer, and the long league

Date: 2026-12-04. Status: revised after an independent review the same day (see "Review" at the end). H, F, 1, 3 (runner and league changes, not a long league run) and 4 built the same day by Codex agents, reviewed, played in the game and fixed: see [the playtest](2026-12-04-e2e-brave.md). The spikes for 5 and 6 are not started, and 2 stays postponed. On 2026-12-05 the long league was run in a cut-down form, 3 days by 3 repeats instead of 7 days, at the user's choice: see [section 5 of the fork playtest](2026-12-05-e2e-fork.md). The live voice half of 5 is still open: this machine has no audio device.

[The last round](2026-11-29-interesting-features-design.md) built the backpack fixes, the morning letter, the runner, the model league, the night shift and campaigns. This doc proposes what to build on them: urgent housekeeping, two small foundations, four features and two spikes, and one idea postponed for lack of data.

**Words used here:**

- **Day record:** `selfplay/<date>.json`, written only for days self-play was on (`ModEntry.cs:812`).
- **Activity log:** `activity/<date>.json`, written by the apprentice watcher (on by default). It cuts each day into slices by map and by who was in control: `hand`, `asked`, `self-play`, `scheduled`, `idle`. Only `hand` slices record what was done, bought, given and said (`Watcher.cs:351`). Other slices record jobs and mine depth only.
- **The player's day:** a day mostly in `hand` or `asked` control, meaning the player chose the work, by hand or by asking for jobs.
- **Runner:** `scripts/selfplay-run`. It plays a copy of a save with a chosen player and model and writes morning save snapshots and a `result.json`. It always sets `Unattended: true` (`scripts/selfplay/run.mjs:39`) and refuses to run while any SMAPI process is running.
- **Steam-free copy:** a private game copy with the Steam library removed (`/home/sebastian/.local/share/stardewpilot-testbed/six-fixes/game`). The night shift requires one. It cannot unlock Steam achievements, which a playtest on the real install did on 2026-11-29.

**Measured costs.** Every cost below is based on these:

- A pi day in the league used 30–40 model requests and 0.75–1.2M tokens, across both `qwen4-max` and `qwen3.8-flash`. That is about 30k tokens per request.
- On the dev save, pi days ranged from 0.36M to 3.0M tokens. Summer 16 used 3.0M, at 52k per request.
- A pi day took 11–27 real minutes.
- Two repeats of the same 2 days with the same model ended 3,603g apart, on a Fall Y2 farm with 24k gold.
- The machine has 6 cores, 5.8 GB of RAM (about 2.5 GB free) and no audio device.

## Summary

| # | Feature | For whom | Size | Needs first |
| --- | --- | --- | --- | --- |
| H | Move the testbed out of `/tmp`; keep run copies out of the real saves | Us | Small, **urgent** | Nothing |
| F | Foundations: typed job entries and a daily facts record | 1, 3, 4 | Small | Nothing |
| 1 | The other you: the copilot replays your day, a letter compares | The player | Medium | H, F, one real player's day |
| 4 | The highlight reel and failure clips | The player and us | Small to medium | H (private display), F, ffmpeg |
| 3 | The long league: a season per model | Us, and the choice of model | Small in code, large in time and tokens | H, runner resume with memory |
| 6 | The farmhand: the copilot as a second farmer in co-op | The player | Large | A guest spike |
| 5 | Talk to it out loud | The player | Medium | A speech spike on a machine with audio |
| 2 | Routines learned from the copilot's own days | The player | Medium | Postponed: needs about 14 pi days of typed job entries |

Order: H now, then F, 1, 4, 3, the spike for 6, the spike for 5. Feature 2 waits for data. Reasons are under "Order".

## H. Housekeeping (urgent)

**The testbed lives in `/tmp`, and `/tmp` ages out.** systemd cleans `/tmp` at boot and removes files untouched for 30 days (`/usr/lib/tmpfiles.d/tmp.conf:11`, `D /tmp 1777 root root 30d`). `/home/sebastian/.local/share/stardewpilot-testbed` holds 2.2 GB, some of it from 2026-11-15 and 16, so files can start disappearing around mid-December even without a reboot. It holds:
- the Fall 2 save and memory backups the league was played from;
- the Steam-free copy the night shift needs, and the guest game copy;
- the decompiled game sources;
- the release zips;
- a Python venv.

Move it to `~/.local/share/stardewpilot-testbed/` with a README listing what each folder is and what depends on it. The move covers:
- `scripts/codex-player/` (`guard.sh:3,7`, `pilot.ts:2-3`, `PLAYBOOK.md`, its README), which hard-code `/home/sebastian/.local/share/stardewpilot-testbed`;
- the 181 `/home/sebastian/.local/share/stardewpilot-testbed` evidence links in 8 docs, rewritten to the new path;
- the dev-environment memory, which names `/home/sebastian/.local/share/stardewpilot-testbed` helpers;
- the venv, rebuilt, since a venv does not survive a move.

**Run copies are reaching the real saves.** The real Saves folder holds 23 copies (`Selfplay…_454395324` from the runner, `Recheck…` from end-to-end scripts), and the installed mod's data folder holds 23 matching farm folders. All of them show up in the game's Load menu. The folder contains `steam_autocloud.vdf`, so Steam Cloud likely syncs them, and deleting them may sync too.
- The runner plays in a private profile by default (its own saves, mods and config folders, as the night shift does), with `--profile shared` kept for runs that must use the real install. A private profile needs the pi sign-in. Reuse the night shift's read-only bind of the sign-in files and `PI_CODING_AGENT_DIR`.
- The end-to-end scripts that made the `Recheck…` copies move to a private profile too.
- The old copies are deleted only after the user confirms the list.

**Done when:** a reboot loses nothing a doc or script points to, and a runner run and an end-to-end script each leave the real Saves folder and the installed mod's data folder byte-identical (hashed before and after).

## F. Foundations

Two small recording changes that features 1, 3 and 4 all need, and that are worth having on their own.

1. **Typed job entries.** The day record's `jobs` are text lines (`7:20am tend_animals: done`) with no arguments (`SelfPlay.cs:160`), capped at 60 per day (`SelfPlay.cs:159`). Record each job as `{gameTime, realTime, job, args, outcome}` and keep the text line for the letter. The night shift's failure matching gets exact arguments too.
2. **A daily facts record, every day.** `days/<date>.facts.json` is written at bedtime whether or not self-play ran. It holds:
   - money at day start and at bed, and the shipping tally (`ObserveShipping` exists);
   - energy at bed;
   - experience per skill at start and at bed;
   - friendship points per villager that changed;
   - the deepest mine level reached.

   Today none of this is recorded for a player's day. Energy at bed is not in any file, and the save files would need new XML parsing (`scripts/selfplay/save.py` reads money and dates only).

**Done when:** `Platform.Tests` covers both records' contents, and a day played on a save copy writes both with numbers that match the next morning's save.

## 1. The other you

After a day you played, the copilot plays that same day from the same morning. The next morning a letter compares the two days.

> You made 1,240g and talked to Abigail and Linus. From the same morning I made 1,910g, but I never left the farm, so nobody's friendship moved. You reached floor 40 in the mines; I stopped at 12 when I ran out of energy. This was one try: the fish and the luck of the moment would differ on another, so the gold doesn't say which of us played better.

**Why it's interesting.** Self-play has been either a replacement for the player or a test bench. This makes it a mirror: the player sees what the copilot does with their exact day, and the copilot gets a fresh comparison every day.

**Parts.**
1. **Keep the morning.** At day start the mod copies the save and the memory folder into `otheryou/mornings/` in the mod's data folder, never in Saves, because of Steam Cloud. At bedtime it keeps the copy only if the day was the player's day: at least 60% of its time in `hand` or `asked` slices. It always keeps the latest kept morning and its next morning, and at most 3 days in all. (The game's own `<name>_old` holds the previous save, but the next day's save replaces it, so it is not used.)
2. **`scripts/other-you`.** Runs only while the game is closed; the runner aborts if any SMAPI process starts. It takes the latest kept morning and runs the runner for one day:
   - in a private profile, on the Steam-free copy, on a private display;
   - with the player's configured model and permissions (`--permissions configured`), not full self-play;
   - unattended, because nobody is there to answer the night screens. The letter says the copilot also answered them.
3. **The hand-off.** The runner may not write into the real memory. When the run ends, `scripts/other-you` writes one file, `otheryou/<date>.json`: both days' facts records, the copilot's typed job entries and its failed jobs. The mod reads it at the next day start. The night shift already archives memory beside each save. Moving that into the runner gives this script the copy's facts record.
4. **The comparison.** A pure function in the mod (covered by `Platform.Tests`) turns the two facts records into lines: gold plus farm purchases, shipped value, friendship points per villager, experience per skill, mine depth, energy at bed, and the jobs the copilot failed. The model writes none of the words.
5. **The letter.** It is a new letter kind next to the morning letter. The morning letter is sent only after self-played days (`DayRecordRules.cs:43-44`, `selfPlayJobs > 0`), and `Deliver` sends only yesterday's letter and removes other dated letters from the mailbox (`MorningLetter.cs:131-133`).
   - The new letter is sent at the next day start after the result is ready and names the date it is about.
   - It has its own read receipt.
   - It never ranks: in-day randomness (fishing and anything else that uses `Game1.random`) differs between runs, and the measured spread between repeats is larger than a day's income early in the game. It reports differences and always says "one try".
   - The morning itself (weather, luck, forage spawns, and geode results, which follow the number of geodes cracked, `Utility.cs:6623`) is the same for both days.
6. **A lesson, optionally.** When the copilot fell clearly short where the player did well (for example, the player shipped 3× more), one line goes into `lessons.md` under the existing lesson rules. Off by default.

**Cost.** One pi day per player's day, 0.4–3M tokens and 11–27 minutes. Off by default (`OtherYou.Enabled`), at most once per game day.

**Not in this version:** co-op (the replay plays one farmer alone), and running alongside the player's game.

**First, one real player's day.** None of the 56 activity logs on the dev save has any `hand` or player-chosen time. A tester plays one day on a copy, by hand or by asking for jobs. That day is both the test case and the check that the 60% rule recognises a real player's day.

**Done when:** after that day, `scripts/other-you` runs, the letter arrives at the next day start in the game in English and in Chinese, every number in it matches the two facts records, and the real save, memory, Saves folder and Steam achievements are unchanged.

## 4. The highlight reel and failure clips

After a self-played day: a 60–120 second video with captions taken from the typed job entries, such as "9:40am caught a Catfish in the rain" or "stuck at the beach bridge for 20 minutes". For us: a clip of 30 seconds either side of each failed job, linked from the night shift's report and the trouble digest. Today we read SMAPI logs to guess what the farmer did.

**Parts.**
1. **The timeline.** Mostly F's typed entries, which carry real time. Add the pauses for model thinking (the clock is held while the model thinks, so a raw recording is full of still frames), menus and warps.
2. **Recording.** Only runs in a private profile on a private Xvnc display are recorded. Never `:1`: that is the user's own VNC desktop and the runner's default display, and the night shift's live play uses it too. Those runs need a private display first, as replays already have. ffmpeg's `x11grab` records at 10 fps. Software GL rendering plus recording on 6 cores is the CPU risk, so measure the run's real minutes with and without recording.
3. **Cutting.** `scripts/reel` drops paused stretches, speeds walking up 6×, keeps job ends at normal speed, and burns in captions in a font that matches the game's look (see the site style). Output: `runs/.../reel-<date>.mp4`, local only.

**Needs:** ffmpeg, not installed. Either install it with apt (sudo, through the secret prompt) or use a static build in the testbed folder.

**Done when:** a 1-day run produces a reel under two minutes whose captions match the job times, the run's real minutes rise by less than 20%, and a night shift report links a clip for each failure it chose.

## 3. The long league

The first league found that 2 days cannot separate two models: one model's two repeats differed by more than the two models did. The next league runs longer, repeats more, and reports spread.

**Shape.**
- Each entry plays one season (28 days) from the same morning, with a campaign as the goal (for example, "the Fall Crops and Quality Crops bundles by Fall 28") plus gold.
- At least 3 repeats per entry. The table shows every repeat and the range. A model is named better only when its worst repeat beats the other's best; otherwise the table says "no difference shown".
- Metrics: the campaign's finish day (or how far it got), gold plus farm purchases, failed and partial jobs per day, requests, tokens and real minutes per day, collapses.

**Cost.** 2 entries × 3 repeats × 28 days = 168 pi days. That is at least 170M tokens (and up to about 500M at the dev save's 3.0M peak day) and 30–75 hours. At one 12-hour night per repeat, that is about 6 nights. Check the Qwen plan's daily and monthly limits first. A first league of 7 days × 3 repeats costs a quarter of that.

**Runner changes.**
- **Resume across nights, with memory.** The runner's morning snapshots hold the save only. It restarts within a run (`run.mjs:256`) but has no resume, and lessons and notes change during a run. Move the night shift's memory archive into the runner. `--resume RUN` then continues from the last morning's save and memory, and refuses when the build or model changed.
- **The Steam-free copy by default** (`--no-steam` exists). A preliminary league run was lost when Steam and SMAPI exited together and Steam would not load again.
- A different seed per repeat cannot be set. Repeats differ by in-day randomness and the model's choices, which is what we want to measure.

**Done when:** a 7-day, 3-repeat, 2-entry league runs across nights using resume, and its table names a winner by the rule above or says "no difference shown".

## 6. The farmhand

The copilot joins your farm as a second farmer and works beside you, instead of taking over your character.

**What exists.** On 2026-11-16 a second game copy (`/home/sebastian/.local/share/stardewpilot-testbed/guestgame`, its own config folder) joined the dev farm with `debug netjoin 127.0.0.1` (`/home/sebastian/.local/share/stardewpilot-testbed/co-guest.sh`), and the mod's bridge in that copy answered `get_status` with `"multiplayer":"guest"`. That copy still has Steam (`libsteam_api.so`, `SteamAppId=413150`). The host was the real install, and the build was older. The mod has guest-aware code: chest ownership, routine records in the player's home, shared or separate wallets.

**Known limits.**
- The host must load the save through Co-op > Host. `debug nethost` on a loaded single-player save crashed the join (dev-environment notes). So the farmhand cannot be invited into a running single-player session; the player starts the day as co-op host.
- The runner requires single-player (`run.mjs:325`). The farmhand needs its own small supervisor.
- Some jobs assume the main player. For example, only the host cuts trees in the way (`Navigation.cs:521`).
- The day ends when every farmer sleeps. The farmhand's self-play refuses bed before `EarliestBedTime` (6pm), so it needs a rule: when the host is in bed, the farmhand goes too.
- Both farmers can walk to the same crop. Jobs need claims: each job claims the tiles and objects it will work, and the two mods share claims through SMAPI multiplayer messages.
- Memory: two games at about 600 MB each plus two pi agents fit in 2.5 GB free only just. Token use doubles on days the farmhand works.

**Spike (two days).**
1. Repeat the join with a Steam-free guest and a host loaded through Co-op > Host, on a copy of the dev save with a cabin, in private profiles.
2. Let the guest copilot self-play one full day while a tester plays the host. List what breaks, and measure memory use.

**Spike result (2026-12-04, [playtest](2026-12-04-e2e-brave.md) sections 14 and 17):** a Steam-free guest joined a co-op host and its copilot worked a full day beside the host, with 1.8–1.9 GB of memory still available. In the first run the night never started: the farmhand stayed out past 2am, walked into a one-time cutscene it could not answer and froze there. Fixed the same day: self-play now follows the other farmers to bed (and goes by 12:30am in any mode) and skips a cutscene that blocks bedtime once everyone else is asleep; re-checked in co-op (sections 18–19): the host slept at about 7:20pm, the farmhand was in bed by 8:10pm, and Winter 27 began.

**Built 2026-12-04.** See the [farmhand setup and live test](../mod/StardewPilot/README.md#farmhand) for auto-join, work assignments, host permissions, claims, and dismissal. The automated flow awaits a live playtest.

**Scope after the spike.**
- **`invite_farmhand`.** Starts the guest copy (Steam-free, no audio, its own display, set not to pause when its window is unfocused), joins, and takes a free cabin.
- **The work split.** The host's chat assigns the work ("you take the animals and the mines"). That becomes the farmhand's standing goal.
- **Permissions.** The guest's spending, shipping and gifts follow the host player's `AlwaysAllow` settings.

**Done when:** a player plays a full day as host while the farmhand tends animals and goes to the mines, no tile is worked by both, both go to bed, and the night saves cleanly.

## 5. Talk to it out loud

Hold a key or controller button in the game, speak, and let go. The copilot gets it as a chat message, answers in the overlay, and speaks a short reply.

**This machine cannot test it.** It has no audio device (OpenAL fails to open one), VNC carries no sound, and only `parecord` is installed. The spike runs on a machine with a microphone and speakers, or against recorded audio files for the recognition half only.

**Spike questions.**
1. Does the Qwen plan the copilot uses cover speech recognition and synthesis on the same key, or do they need separate DashScope billing? The fallback is local whisper.cpp and Piper: free per use, and the voice never leaves the machine.
2. Where does capture happen? The agent side is likely simpler than the game: the mod sends "key down" and "key up" over the bridge, and the agent records with PipeWire or PulseAudio.
3. Is it under 3 seconds from releasing the key to the job starting, for a short command in English and in Chinese?

**Then.** A push-to-talk key in the config and on the controller (the campaign board's controller path shows how), a microphone mark in the overlay, spoken replies of at most two sentences, and no speech in unattended play.

**Done when:** on a machine with audio, "water the crops then go fishing" spoken in English and in Chinese starts the right jobs within 3 seconds and the reply is heard.

See the [recorded-file voice spike](2026-12-04-voice-spike.md) for the cloud probes, local tests, and latency budget.

## 2. Routines learned from the copilot's own days

The idea: find job sequences the copilot repeats, offer them as routines the player approves, and save model requests.

**Built 2026-12-04.** The morning letter offers repeats for player approval. Self-play can choose saved routines with no costly steps, and the day record tracks their estimated request savings. A [sandbox fixture](../mod/StardewPilot/README.md#play-test-a-learned-routine-in-a-sandbox) is ready for a live play-test.

**Why this was postponed.** There was little to learn from:
- Of the dev save's 64 day records, 50 are the Codex run, played while the mod changed under it. Only 14 are pi days.
- Using the rule "3–12 jobs, all done, same order, on 3 of the last 7 days", ignoring arguments and keeping to jobs a routine may run, only 1 to 4 three-job sequences qualify across all 64 days (for example `tend_animals`, `harvest_crops`, `water_crops`). Matching arguments too leaves almost none.
- The most a routine saves is about 2 requests a day out of 30–40, and requests per day varied from 31 to 37.5 between league repeats. A short A/B run could not show the saving.

**Original implementation requirements** (about 14 pi days with F's typed job entries):
- Exclude steps that cost something: `buy_items`, `ship_items` and `give_gift` (`Lesson.cs:329`). Self-play refuses any routine containing one (`RoutineService.cs:664`).
- A new way to save a routine from day records. `save_routine` saves only an `end_lesson` proposal (`RoutineService.cs:282-290`). The new path would reuse its in-game approval question.
- A prompt change. The memory snapshot tells the copilot to run a routine "only when the player asks for it" (`MemoryTools.cs:128`), and scheduled routines never start during self-play (`RoutineScheduler.cs:249`).
- Count the saving directly (routine runs × (steps − 1)) instead of an A/B run.

## Order

1. **H now.** Parts of the testbed can start ageing out of `/tmp` in about two weeks, and every later feature needs runs that keep out of the real saves.
2. **F.** Small, testable without the game, and needed by 1, 3 and 4.
3. **1.** The most novel feature for the player. It needs H, F and one real player's day, and reuses the runner and the letter.
4. **4.** Its failure clips make the night shift and the league easier to read. It needs H's private display.
5. **3.** Little code, but it takes nights and tokens. Start it once resume with memory works and the plan's limits are known.
6. **The spike for 6.** A decision point: build only if a Steam-free guest and a co-op host hold for a full day.
7. **The spike for 5,** on another machine. Drop it if no such machine exists.
8. **2.** Built with a sandbox fixture. Live play-test pending.

## Open questions

1. What daily and monthly limits does the Qwen plan have? They decide the long league's size and how often the other you can run.
2. Should the other you run on its own when the game closes (a user timer), or only on command?
3. ffmpeg: install with apt (sudo), or keep a static build in the testbed?
4. Is there a machine with a microphone and speakers for the voice spike?
5. Should `invite_farmhand` offer to build a cabin, or require one?
6. May the 23 run copies in the real Saves folder be deleted, given that Steam Cloud may sync the deletion?

## Review

An independent agent checked the first draft against the code, the dev save's records and logs, `/home/sebastian/.local/share/stardewpilot-testbed` and the saves. Corrections folded in above:

1. **Feature 2 had no material.**
   - 50 of the 64 records are Codex days.
   - Only 1–4 three-job sequences repeat.
   - The example routine contained `ship_items`, which counts as costly, so self-play would never run it.
   - Self-play is told not to run routines.
   - `save_routine` accepts only lesson proposals.
   - The feature is postponed; its typed job entries moved to F.
2. **The activity log cannot carry the comparison.** Copilot slices record only jobs and mine depth. Experience, friendship and energy at bed were recorded nowhere. This led to F's facts record.
3. **No real player's day exists.** 0% `hand` time in 56 activity logs. Feature 1 now counts `asked` time too and needs one real day first.
4. **The morning letter is sent only after self-played days** and only for yesterday. Feature 1 got its own letter kind.
5. **Keeping the morning only for player's days** cannot be decided at day start. The copy is now made every morning and dropped at bedtime. `--alongside` was dropped because the runner aborts when any SMAPI process runs.
6. **The runner always plays unattended,** may not write into the real memory, and does not collect the copy's activity. Feature 1 got a hand-off file and says it answered the night screens.
7. **"No script hard-codes `/home/sebastian/.local/share/stardewpilot-testbed`" was false** (`scripts/codex-player`, 181 doc links, the venv). `/tmp` also ages out after 30 days. H is now urgent and wider.
8. **The randomness claim was wrong.**
   - `Game1.cs:7837` seeds the next day overnight; it is not the in-day seed.
   - Geodes are deterministic by count.
   - Fishing varies.
   - The letter never ranks, since a fixed 3,603g threshold means nothing early in the game.
9. **The guest join was not Steam-free and was not a co-op host.** Converting a running single-player session crashes, the runner is single-player only, and bed rules conflict. All three are now listed in feature 6's known limits and spike.
10. **Recording on `:1` would capture the user's desktop.** Private displays and a CPU check were added.
11. **This VM has no audio device,** and `pw-record` is not installed. The voice spike moved to another machine.
12. **The cost figures were adjusted:**
    - the token range covers both models;
    - the 170M estimate is a floor, since dev-save days reached 3.0M tokens;
    - requests per job run 0.97–1.6, not one.
13. **Resume needs memory snapshots,** and Steam Cloud may sync deletions in Saves. Both were added.
