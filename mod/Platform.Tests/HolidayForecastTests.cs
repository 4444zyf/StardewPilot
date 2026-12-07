using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using StardewPilot;
using StardewPilot.Apprentice.Model;
using StardewPilot.Autopilot;
using StardewPilot.Memory;

internal static class HolidayForecastTests
{
    private static void Check(bool value, string message)
    {
        if (!value)
            throw new Exception(message);
    }

    private static DailyFacts Facts(int day = 1, ControlMinutes? control = null, bool commit = true) =>
        new DailyFacts(1, DayRecordRules.DateKey(day), "1", "Player", 4_000, 1_250, 500, Array.Empty<ShippedFact>(),
            0, 20, 100, new(0, 0, 0, 0, 0), new(0, 0, 0, 0, 0),
            new Dictionary<string, FriendshipChange>(), 0, control ?? new(0, 0, 400, 0, 100), false, false)
        { Committed = commit };

    private static DayForecast Forecast(int day = 1) =>
        new(DayRecordRules.DateKey(day), 620, new(-3_000, -2_500, -2_000), new[] { "plant_seeds", "harvest_crops" }, "Rain.");

    private static HolidayContract Contract(int cap = 0) =>
        new(Guid.NewGuid(), 1, 3, "Water the crop", true, false, false, cap, true, new[] { "(O)382" }, 10_000);

    private static HolidayStatus Status(HolidayContract contract) =>
        new(contract, HolidayCheckpoint.Start(contract.Id, new[] { new HolidayItem("(O)24", 1, 10) }),
            "/morning", true, 500, 2_000);

    private static void Locales(Action<string> check)
    {
        try
        {
            foreach (string lang in new[] { "default", "fr", "ru", "zh" })
            {
                var strings = I18nTests.Read(lang);
                I18n.Lookup = (key, tokens) => I18nTests.Fill(strings[key], tokens);
                check(lang);
            }
        }
        finally { I18nTests.UseEnglish(); }
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("forecast: score committed gold with shipping and last job outcomes", () =>
        {
            var forecast = Forecast();
            var jobs = new Dictionary<string, bool> { ["plant_seeds"] = true, ["harvest_crops"] = false };
            Check(ForecastRules.Finish(forecast, Facts(commit: false), true, jobs).Score == null, "wait until saved");
            var score = ForecastRules.Finish(forecast, Facts(), true, jobs).Score!;
            Check(score.Actual == -2_250 && score.Inside && score.Error == -250, "negative forecast math");
            Check(score.JobsDone["plant_seeds"] && !score.JobsDone["harvest_crops"], "last attempts");
        });
        yield return ("forecast: hand play, asked work, late forecasts and stopped self-play stay out of the record", () =>
        {
            var jobs = new Dictionary<string, bool>();
            var hand = ForecastRules.Finish(Forecast(), Facts(control: new(1, 0, 400, 0, 0)), true, jobs);
            var asked = ForecastRules.Finish(Forecast(), Facts(control: new(0, 1, 400, 0, 0)), true, jobs);
            var stopped = ForecastRules.Finish(Forecast(), Facts(), false, jobs);
            var late = ForecastRules.Finish(Forecast() with { NotScored = "Submitted after the first job." }, Facts(), true, jobs);
            var unscored = new[] { hand, asked, stopped, late };
            Check(unscored.All(day => day.NotScored != null && day.Score == null), "eligibility");
            Check(ForecastRules.Record(unscored) == null, "unscored days have zero weight");
        });
        yield return ("forecast: guard width, order and fixed job names", () =>
        {
            var forecast = Forecast();
            Check(ForecastRules.Validate(forecast.Gold, forecast.Jobs, forecast.Risk) == null, "negative plan fits");
            Check(ForecastRules.Validate(new(-50_000, 0, 50_000), forecast.Jobs, forecast.Risk) != null, "wide range");
            Check(ForecastRules.Validate(new(5, 0, 10), forecast.Jobs, forecast.Risk) != null, "order");
            Check(ForecastRules.Validate(forecast.Gold, new[] { "do whatever" }, forecast.Risk) != null, "free text jobs");
        });
        yield return ("forecast: first valid forecast and plan updates remain independent", () =>
        {
            string plan = "";
            DayForecast? saved = null;
            string? Write(string text, Func<DayForecast> proposal, bool selfPlay = true, bool afterFirstJob = false) =>
                ForecastRules.WritePlan(() => plan = text, () => saved, forecast => saved = forecast,
                    enabled: true, selfPlay, afterFirstJob, proposal);

            Check(Write("Plant", () => Forecast() with { Gold = new(-50_000, 0, 50_000) })?.Contains("wider") == true
                && plan == "Plant" && saved == null, "an invalid range still saves the plan");
            Check(Write("Fish", () => throw new FormatException("Invalid input.")) == "Forecast refused: Invalid input."
                && plan == "Fish" && saved == null, "malformed input still saves the plan");
            Check(Write("Prep", () => throw new Exception("unexpected parse"), selfPlay: false) == "Forecast skipped: self-play is off."
                && plan == "Prep" && saved == null, "a plan outside self-play has no forecast");
            var first = Forecast();
            Check(Write("Water", () => first) == "Forecast accepted." && plan == "Water" && saved == first, "first forecast accepted");
            Check(Write("Harvest", () => throw new Exception("unexpected parse")) == "Kept the first forecast for today."
                && plan == "Harvest" && saved == first, "later plan preserves the first forecast");
            saved = null;
            Check(Write("Store", () => first, afterFirstJob: true)?.Contains("not scored") == true
                && plan == "Store" && saved?.NotScored == "Submitted after the first job.", "late first forecast is kept unscored");
        });
        yield return ("forecast: three-day seed record, 14 scored days and localized letter with note priority", () =>
        {
            var scored = Enumerable.Range(1, 16).Select(day => ForecastRules.Finish(Forecast(day), Facts(day), true,
                new Dictionary<string, bool>())).ToArray();
            Check(ForecastRules.Record(scored.Take(3)) is { Count: 3, Inside: 3, MedianError: -250, MedianWidth: 1000 }, "seed record");
            Check(ForecastRules.Record(scored) is { Count: 14 }, "window");
            Locales(language =>
            {
                string line = ForecastRules.LetterLine(scored[2], ForecastRules.Record(scored.Take(3))!);
                Check(line.Contains((-2250).ToString("N0")) && line.Contains("250") && line.Contains(1000.ToString("N0")), language);
                Check(ForecastRules.FitsLetter(line, new[] { "A short note" }), "fits");
                Check(!ForecastRules.FitsLetter(line, new[] { new string('a', 630) }), "drop forecast first");
                Check(ForecastRules.SeedLine(true, () => ForecastRules.Record(scored.Take(2))) == null, "two days stay out of seed");
                string? seed = ForecastRules.SeedLine(true, () => ForecastRules.Record(scored.Take(3)));
                Check(seed == ForecastRules.RecordLine(ForecastRules.Record(scored.Take(3))!), "three scored days enter seed");
                var unevenWidths = ForecastRules.Record(new[] { scored[0], scored[1] with { Gold = new(-3000, -2500, -1999) } });
                Check(unevenWidths is { MedianWidth: 1000.5 } && ForecastRules.RecordLine(unevenWidths).Contains(1001.ToString("N0")), "whole gold in report");
            });
        });
        yield return ("forecast: feature switch ignores submissions and omits seed and morning letter lines", () =>
        {
            var day = ForecastRules.Finish(Forecast(), Facts(), true, new Dictionary<string, bool>());
            var record = new ForecastRecord(3, 3, 0, 1000);
            bool written = false;
            Check(ForecastRules.WritePlan(() => written = true, () => throw new Exception("unexpected forecast read"),
                _ => throw new Exception("unexpected forecast write"), enabled: false, selfPlay: true, afterFirstJob: false,
                () => throw new Exception("unexpected forecast parse")) == null && written, "plan is still written");
            Check(ForecastRules.SeedLine(false, () => record) == null && ForecastRules.SeedLine(true, () => record) != null, "seed switch");
            Check(ForecastRules.MorningLine(false, () => day, () => record) == null
                && ForecastRules.MorningLine(true, () => day, () => record) != null, "morning letter switch");
        });
        yield return ("lessons: due causes have a dated write, and score uses five copilot days each way", () =>
        {
            string cause = "the backpack was full during fish";
            var write = LessonScorecard.Note(DayRecordRules.DateKey(8), new[] { new TroubleCause(cause, 2, 2, ""), new("absent", 2, 2, "") });
            string? saved = null;
            void Save(LessonWrite note) => LessonScorecard.Record(note,
                () => saved == null ? null : JsonSerializer.Deserialize<List<LessonWrite>>(saved, DailyFacts.Json),
                history => saved = JsonSerializer.Serialize(history, DailyFacts.Json));

            var empty = LessonScorecard.Note("Y1-spring-09", Array.Empty<TroubleCause>());
            Save(empty);
            Check(saved == null, "empty write does not create history");
            Save(write);
            string? withCause = saved;
            Save(empty);
            Check(saved == withCause && saved != null, "empty write leaves existing history unchanged");
            var recorded = JsonSerializer.Deserialize<List<LessonWrite>>(saved!, DailyFacts.Json)!.Single();
            Check(recorded.Date == "Y1-spring-08" && recorded.Causes.SequenceEqual(new[] { cause, "absent" }), "recorded causes");
            var days = Enumerable.Range(1, 16).Select(day =>
            {
                string date = DayRecordRules.DateKey(day);
                bool copilot = day is not (2 or 12);
                var trouble = new TroubleEntry { Date = date, Job = "fish", FullBackpackStop = true };
                return new LessonDay(date, copilot, Enumerable.Repeat(trouble, day == 4 ? 2 : copilot ? 1 : 10).ToArray());
            });
            LessonScore result = LessonScorecard.Score(new[] { recorded, empty, empty with { Date = "Y1-spring-10" } }, days).Single();
            Check(result.DaysBefore == 5 && result.DaysSince == 5 && result.Causes.SequenceEqual(new[] { new LessonCount(cause, 6, 5) }), "count only five copilot days and omit zero causes");
            string line = LessonScorecard.Seed(new[] { result })!;
            Check(line.Contains("6 failures in the 5 copilot days before, 5 in the 5 since"), line);
        });
        yield return ("holiday: full self-play cannot skip approval or allow forbidden gifts and donations", () =>
        {
            ModConfig config = new();
            config.Autopilot.FullSelfPlay = true;
            Check(PermissionRules.AlwaysAsk(Permission.StartHoliday) && !Confirm.HasStanding(config, Permission.StartHoliday), "yes/no only");
            config.Holiday = new(Status(Contract()), null);
            Check(!Confirm.HasStanding(config, Permission.Gift) && !Confirm.HasStanding(config, Permission.Donate)
                && !Confirm.HasStanding(config, Permission.SaveRoutine) && Confirm.HasStanding(config, Permission.Ship), "contract overrides full self-play");
        });
        yield return ("holiday: a paused contract can resume only on the player's yes", () =>
        {
            var paused = Status(Contract(500)) with { State = HolidayState.Paused, Tokens = 1500 };
            var config = new ModConfig();
            config.Autopilot.FullSelfPlay = true;
            config.Holiday = new(paused, null);
            Check(PermissionRules.AlwaysAsk(Permission.ResumeHoliday) && !Confirm.HasStanding(config, Permission.ResumeHoliday), "FullSelfPlay cannot grant resume");
            Check(HolidayRules.BlocksJobWhilePaused(paused, "walk_to")
                && !HolidayRules.BlocksJobWhilePaused(paused, HolidayRules.ResumeJob), "only the resume question job can run while paused");
            Check(HolidayRules.Resume(paused, false) == null, "no, close, or timeout leaves the holiday paused");
            Check(HolidayRules.Resume(paused, true) == paused with { State = HolidayState.Active }, "yes resumes the same contract and usage");
            Check(HolidayRules.Resume(paused with { State = HolidayState.Ended }, true) == null, "an ended contract cannot resume");
        });
        yield return ("holiday: localized terms retain the contract and the question stays short", () =>
        {
            var draft = Contract(int.MaxValue) with { FirstDay = 85, LastDay = 112, Goal = new string('W', 240), TokenCap = 84_000_000 };
            var contract = JsonSerializer.Deserialize<HolidayContract>(JsonSerializer.Serialize(draft, DailyFacts.Json), DailyFacts.Json)!;
            Locales(language =>
            {
                string season = language switch { "fr" => "hiver", "ru" => "зима", "zh" => "冬季", _ => "Winter" };
                string Date(bool shortFormat) => HolidayContractText.Date(contract.LastDay, _ => season, shortFormat);
                string terms = HolidayContractText.Terms(contract, Date(false), _ => "Coal");
                string[] lines = terms.Split('\n');
                Check(lines.Length == 7 && lines[0].Contains(Date(false)) && lines[0].Contains("28") && lines[1].Contains(contract.Goal), language);
                Check(lines[2].Contains(I18n.Get("ask.yes")) && lines[2].Contains(I18n.Get("ask.no")) && lines[2].Contains(2147483647.ToString("N0")), language);
                Check(lines[3] == I18n.Get("holiday.floor-on") && lines[4].Contains("Coal") && !lines[4].Contains("(O)382") && lines[5].Contains(84000000.ToString("N0"))
                    && lines[6] == I18n.Get("holiday.instructions"), language);
                var unrestricted = contract with { KeepFloor = false, Protected = Array.Empty<string>() };
                string otherTerms = HolidayContractText.Terms(unrestricted, Date(false), _ => throw new Exception("no protected items"));
                Check(otherTerms.Contains(I18n.Get("holiday.floor-off")) && otherTerms.Contains(I18n.Get("holiday.none-items")), language);

                string question = HolidayContractText.StartQuestion(contract, Date(true));
                string[] questionLines = question.Split('\n');
                Check(questionLines.Length == 2 && questionLines.All(line => line.Length <= 35)
                    && question.Contains(Date(true)) && question.Contains(2147483647.ToString("N0")), question);

                foreach (var (width, height) in new[] { (1136, 672), (720, 352) })
                {
                    // Use a fixed-width metric to check pagination without loading the game or fonts.
                    int Width(string text) => text.Length * 24;
                    int Height(string text) => text.Split('^').Length * 54;
                    var pages = HolidayContractText.Pages(terms, width, height, Width, Height);
                    Check(pages.Count > 1 && pages.All(page => Height(page) <= height && page.Split('^').All(line => Width(line) <= width)), language);
                    Check(string.Concat(pages).Where(c => c != '^' && !char.IsWhiteSpace(c))
                        .SequenceEqual(terms.Where(c => !char.IsWhiteSpace(c))), "pagination keeps every term in order");
                }
            });
        });
        yield return ("routines: holidays suppress schedules and refused starts stay manual for the day", () =>
        {
            var status = Status(Contract());
            Check(HolidayRules.BlocksScheduledRoutines(status)
                && HolidayRules.BlocksScheduledRoutines(status with { State = HolidayState.Paused })
                && HolidayRules.BlocksScheduledRoutines(status with { State = HolidayState.Ended, HoldClock = true }), "active, paused, and held holidays suppress schedules");
            Check(!HolidayRules.BlocksScheduledRoutines(null)
                && !HolidayRules.BlocksScheduledRoutines(status with { State = HolidayState.Ended }), "ordinary play can run routines");

            var record = new RunRecord();
            var walk = new Routine { Name = "long walk", When = new() { At = 600, Start = RoutineSchedule.Self } };
            var other = new Routine { Name = "other walk", When = new() { At = 600, Start = RoutineSchedule.Self } };
            var routines = new[] { walk, other };
            const string today = "Y1-spring-01", tomorrow = "Y1-spring-02";
            List<Routine> Due(string date) => RoutineSchedule.Due(routines, date, "Mon", false, 600, record, _ => true);
            record.Reconcile(today);
            Check(RoutineSchedule.NextAutomatic(Due(today), record) == walk, "first routine can start");
            record.RecordAutomaticAttempt(walk.Name);
            Check(!record.RanToday(walk.Name) && Due(today).Contains(walk), "a refused start can still be offered");
            Check(RoutineSchedule.NextAutomatic(Due(today), record) == other, "a refused routine cannot restart and does not block the next one");
            record.Reconcile(tomorrow);
            Check(RoutineSchedule.NextAutomatic(Due(tomorrow), record) == walk, "the next day permits a new attempt");
        });
        yield return ("holiday: seed serializes the contract and remaining limits in the agent's field names", () =>
        {
            var status = Status(Contract(500)) with { Tokens = 850, State = HolidayState.Paused };
            var run = new HolidaySession(status, status.Start with { Spent = 350 });
            var seed = JsonSerializer.SerializeToElement(HolidayRules.Seed(run));
            Check(seed.GetProperty("state").GetString() == "paused" && seed.GetProperty("lastDay").GetString() == "Y1-spring-03", "state and last day");
            Check(seed.GetProperty("ship").GetBoolean() && !seed.GetProperty("gifts").GetBoolean()
                && !seed.GetProperty("donate").GetBoolean(), "allowed item actions");
            Check(seed.GetProperty("goldLeft").GetInt64() == 150 && seed.GetProperty("tokensLeft").GetInt64() == 9150, "remaining limits");
            Check(seed.GetProperty("keepFloor").GetBoolean() && seed.GetProperty("protected")[0].GetString() == "(O)382", "item floor and protection");
            Check(HolidayRules.Seed(new HolidaySession(status with { State = HolidayState.Ended }, null)) == null, "ended contract omitted");
        });
        yield return ("holiday: in-game confirmation and activation call sites present in order", () =>
        {
            string confirm = Source("Autopilot/Confirm.cs");
            int require = confirm.IndexOf("HolidayChecks.Require(cfg, kind);\n            answer", StringComparison.Ordinal);
            Check(require >= 0 && require < confirm.IndexOf("createQuestionDialogue", StringComparison.Ordinal), "contract check precedes question call");
            string start = Source("ModEntry.Holiday.cs");
            int approval = start.IndexOf("!this.memory.DraftMatches(contract)", StringComparison.Ordinal);
            int read = start.IndexOf("this.memory!.ReadHolidayDraft()", StringComparison.Ordinal);
            int review = start.IndexOf("HolidayContractText.Terms(contract", StringComparison.Ordinal);
            int wait = start.IndexOf("while (Game1.activeClickableMenu == termsBox)", StringComparison.Ordinal);
            int ask = start.IndexOf("Confirm.AskPlayer", StringComparison.Ordinal);
            Check(read >= 0 && read < review && review < wait && wait < ask && ask < approval
                && approval < start.IndexOf("this.config.Holiday = new(status", StringComparison.Ordinal), "read the draft, wait through review, then confirm the same draft");
            Check(start.Contains("ChatLog.Add(ChatSender.System, terms)") && start.Contains("HolidayContractText.StartQuestion(contract, shortDate)"), "retain the terms in chat and show a short question");
            string resume = start[start.IndexOf("private IEnumerable ResumeHoliday", StringComparison.Ordinal)..];
            int approved = resume.IndexOf("HolidayRules.Resume(holiday.Status, approved)", StringComparison.Ordinal);
            Check(resume.Contains("Permission.ResumeHoliday") && resume.Contains("answer => approved = answer, allowAlways: false")
                && approved >= 0 && approved < resume.IndexOf("this.PersistHoliday(resumed)", StringComparison.Ordinal), "only the in-game answer allows the resume");
        });
        yield return ("holiday: shared spend rule and confirmation honor the remaining cap", () =>
        {
            var config = new ModConfig();
            config.Autopilot.FullSelfPlay = true;
            config.Holiday = new(Status(Contract()), null);
            Check(!HolidayRules.AllowsSpend(config.Holiday.Contract, 0, 100), "zero cap");
            Check(!Confirm.CanSpendWithoutAsking(config, DayRecordRules.BackpackPrice(12)!.Value), "zero cap blocks backpack advice");
            config.Holiday = new(Status(Contract(500)), null);
            config.Holiday.Paid("Seeds", 450);
            Check(!HolidayRules.AllowsSpend(config.Holiday.Contract, config.Holiday.Checkpoint.Spent, 51)
                && HolidayRules.AllowsSpend(config.Holiday.Contract, config.Holiday.Checkpoint.Spent, 50), "remaining cap");
            Check(!Confirm.CanSpendWithoutAsking(config, 51) && Confirm.CanSpendWithoutAsking(config, 50), "confirmation uses same cap");
        });
        foreach (var (site, file, calls) in new[]
        {
            (HolidaySpendSite.Buy, "Macros.cs", 2),
            (HolidaySpendSite.Backpack, "Macros.cs", 2),
            (HolidaySpendSite.Confirm, "Macros.cs", 1),
            (HolidaySpendSite.VaultApproval, "BundleDonations.cs", 1),
            (HolidaySpendSite.VaultPayment, "BundleDonations.cs", 1),
        })
            yield return ($"holiday: {site} in-game spend call site present", () =>
                Check(Source("Autopilot/" + file).Split($"HolidayChecks.Spend(this.Cfg, HolidaySpendSite.{site},").Length - 1 == calls,
                    "spend calls present"));
        foreach (var (site, file, permission, allowLess) in new[]
        {
            (HolidayItemSite.Ship, "Macros.cs", Permission.Ship, true), (HolidayItemSite.Overflow, "MakeRoom.cs", Permission.Ship, true),
            (HolidayItemSite.Gift, "Macros.cs", Permission.Gift, false), (HolidayItemSite.Bundle, "BundleDonations.cs", Permission.Donate, false),
        })
        {
            yield return ($"holiday: {site} preserves the item and quality floor", () =>
            {
                HolidayStatus status = Status(Contract());
                int? Remove(string id, int quality, long holdings, int count) => HolidayRules.RemovalCount(count,
                    HolidayRules.Surplus(status.Contract, status.Start, id, quality, holdings), allowLess);
                Check(HolidayRules.RemovalPermission(site) == permission, "applicable contract permission");
                Check(Remove("(O)24", 1, 10, 1) == (allowLess ? 0 : null), "at floor");
                Check(Remove("(O)24", 1, 11, 1) == 1, "above floor");
                Check(Remove("(O)24", 1, 11, 2) == (allowLess ? 1 : null), "request exceeds surplus");
                Check(Remove("(O)24", 0, 1, 1) == 1, "independent quality");
                Check(Remove("(O)382", 0, 100, 1) == (allowLess ? 0 : null), "protected regardless of floor");
            });
            yield return ($"holiday: {site} in-game removal call site present", () =>
                Check(Source("Autopilot/" + file).Contains($"HolidayChecks.Removal(this.Cfg, HolidayItemSite.{site},"), "removal call present"));
        }
        yield return ("holiday: runtime permissions leave config bytes unchanged and protect listed machine and craft inputs", () =>
        {
            ModConfig config = new();
            string bytes = JsonSerializer.Serialize(config);
            config.Holiday = new(Status(Contract()), null);
            Check(config.IsUnattended && JsonSerializer.Serialize(config) == bytes, "runtime-only settings");
            Check(HolidayRules.Protected(config.Holiday.Contract, "(O)382"), "protected coal");
            Check(!HolidayRules.Protected(config.Holiday.Contract, "(O)24"), "floor alone does not protect crafting inputs");
        });
        yield return ("holiday: machine and craft protection call sites present", () =>
        {
            Check(Source("Autopilot/Chores.cs").Contains("RequireUnprotected(this.Config") &&
                Source("Autopilot/Crafting.cs").Contains("RequireUnprotected(config"), "both consumption paths");
        });
        yield return ("holiday: restart keeps immediate tokens, restores saved spending and checks the end morning", () =>
        {
            HolidayStatus status = Status(Contract(500)) with { Tokens = 9_000 };
            var saved = status.Start with { Spent = 100, Days = 1, IdleDays = 1 };
            var run = new HolidaySession(status, saved);
            run.Paid("Seeds", 50);
            var reloaded = JsonSerializer.Deserialize<HolidayStatus>(JsonSerializer.Serialize(run.Status))!;
            Check(new HolidaySession(reloaded, saved).Checkpoint.Spent == 100 && reloaded.Tokens == 9_000, "restart split persistence");
            Check(new HolidaySession(reloaded, null).Checkpoint.Spent == 0 && reloaded.PreviousFocusPause, "first-day crash and focus option");
            Check(HolidayRules.Stop(reloaded, saved, 3) == null && HolidayRules.Stop(reloaded, saved, 4) == HolidayEnd.Date, "inclusive last day");
            Check(HolidayRules.Stop(reloaded with { Tokens = 10_000 }, saved, 2) == HolidayEnd.Tokens, "token stop");
        });
        yield return ("holiday: paused days stay out of day counts and stall checks", () =>
        {
            HolidayStatus active = Status(Contract());
            HolidayStatus paused = active with { State = HolidayState.Paused };
            var one = HolidayRules.FinishDay(active, active.Start, finishedJob: false);
            var two = HolidayRules.FinishDay(active, one, finishedJob: false);
            Check(one is { Days: 1, IdleDays: 1 } && two is { Days: 2, IdleDays: 2 }, "active days with no finished jobs counted");
            Check(HolidayRules.FinishDay(paused, one, finishedJob: true) == one, "paused at day end leaves the counters alone");
            Check(HolidayRules.FinishDay(paused, one, finishedJob: false) == one, "hand play leaves the counters alone");
            Check(HolidayRules.FinishDay(active, one, finishedJob: true) is { Days: 2, IdleDays: 0 }, "finished active job resets idle streak");
            Check(HolidayRules.Stop(active, two, 3) == HolidayEnd.Stalled && HolidayRules.Stop(paused, two, 3) == null, "stall is active only");
            Check(HolidayRules.Stop(paused, two, 4) == HolidayEnd.Date, "paused holidays can expire");
        });
        yield return ("holiday: tokens begin at approval even when earlier usage arrives late", () =>
        {
            HolidayStatus approved = Status(Contract()) with { ApprovedAt = 10_000 };
            Check(HolidayRules.AddUsage(approved, "Y1-spring-01", 1000, 9_999) == approved, "pre-approval request");
            Check(HolidayRules.AddUsage(approved, "Y1-spring-01", 1000, null) == approved, "unattributed usage for a new holiday");
            var used = HolidayRules.AddUsage(approved, "Y1-spring-01", 800, 10_001);
            Check(used.Tokens == 800, "first day after approval");
            var paused = used with { State = HolidayState.Paused };
            Check(HolidayRules.AddUsage(paused, "Y1-spring-01", 200, 10_002).Tokens == 1000, "in-flight usage may arrive after pause");
            Check(HolidayRules.AddUsage(approved with { ApprovedAt = 0 }, "Y1-spring-01", 200, null).Tokens == 200, "old status loads compatibly");
        });
        yield return ("holiday: unattended end holds the clock until input and pause never holds it", () =>
        {
            HolidayStatus active = Status(Contract());
            HolidayStatus paused = active with { State = HolidayState.Paused };
            Check(!HolidayRules.HoldsClock(active, true) && HolidayRules.HoldsClock(active, false), "active availability");
            Check(!HolidayRules.HoldsClock(paused with { HoldClock = true }, false, agentHoldsClock: true), "paused overrides both holds");
            HolidayStatus ended = HolidayRules.Finish(active, HolidayEnd.Date, 4, "/report.md");
            Check(HolidayRules.HoldsClock(ended, false) && !HolidayRules.HoldsClock(HolidayRules.ReleaseClock(ended), false), "input releases unattended hold");
            Check(!HolidayRules.HoldsClock(HolidayRules.Finish(paused, HolidayEnd.Date, 4, "/report.md"), false), "expiry during pause leaves time running");
            Check(!HolidayRules.HoldsClock(HolidayRules.Finish(active, HolidayEnd.Player, 3, "/report.md"), false), "manual end leaves time running");
        });
        yield return ("holiday: localized homecoming and trouble wording in four languages", () =>
        {
            Locales(language =>
            {
                string letter = HolidayRules.Letter(new(3, 123456, 9876, HolidayEnd.Date));
                Check(letter.Contains("123456") && letter.Contains("9876") && letter.Contains("[#]"), language);
                string trouble = I18n.Get("holiday.trouble-cause", new { cause = "stump", count = 7 });
                Check(trouble.Contains("stump") && trouble.Contains("7"), language);
            });
        });
        yield return ("holiday: starting copy stays intact through ordinary morning pruning", () =>
        {
            string temp = Path.Combine(Path.GetTempPath(), "pilot-holiday-" + Guid.NewGuid().ToString("N"));
            try
            {
                string save = Path.Combine(temp, "Farm_1"), memory = Path.Combine(temp, "memory"), mornings = Path.Combine(temp, "mornings");
                Directory.CreateDirectory(save);
                Directory.CreateDirectory(Path.Combine(memory, "days"));
                File.WriteAllText(Path.Combine(save, "Farm_1"), "save");
                File.WriteAllText(Path.Combine(memory, "days", "Y1-spring-01.facts.json"), Facts().Serialize());
                string holiday = MorningSnapshots.CopyHoliday(mornings, save, memory, "Y1-spring-01", "1", 100, Guid.NewGuid());
                MorningSnapshots.Copy(mornings, save, memory, "Y1-spring-01", "1", 100);
                MorningSnapshots.Finish(mornings, "Farm_1", memory);
                Check(!Directory.Exists(Path.Combine(mornings, "Farm_1", "Y1-spring-01")), "ordinary copy pruned");
                Check(File.Exists(Path.Combine(holiday, "save", "Farm_1")) &&
                    File.Exists(Path.Combine(holiday, "memory", "days", "Y1-spring-01.facts.json")), "save and memory kept");
            }
            finally { Directory.Delete(temp, recursive: true); }
        });
        yield return ("farm film: seven first visits, stable names, no late or disabled frame", () =>
        {
            var rules = new FarmFilmRules();
            for (int day = 1; day <= 7; day++)
            {
                string date = DayRecordRules.DateKey(day);
                Check(!rules.Visit(true, false, date, 610), "only the farm");
                Check(rules.Visit(true, true, date, 620) && !rules.Visit(true, true, date, 630), "one frame each day");
                Check(FarmFilmRules.FileStem("Farm Å_123", date) == $"StardewPilot-FarmFilm-Farm_Å_123--{date}", "stable save and date");
            }
            Check(!rules.Visit(true, true, "Y1-spring-08", 900), "late");
            Check(!rules.Visit(false, true, "Y1-spring-09", 620) && !new ModConfig().FarmFilm, "disabled");
            Check(FarmFilmRules.FileStem("Farm Å!日🌱_123", "Y1-spring-02") == "StardewPilot-FarmFilm-Farm_Å_日___123--Y1-spring-02", "UTF-16 save stem matches the film script");
        });
    }

    private static string Source(string path) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "../../../../StardewPilot", path));
}
