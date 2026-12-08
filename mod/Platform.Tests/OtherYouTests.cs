using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using StardewPilot;
using StardewPilot.Memory;

internal static class OtherYouTests
{
    private const string Date = "Y2-fall-03";

    public static IEnumerable<(string name, Action run)> All()
    {
        yield return ("player day counts asked and idle and requires 60% of all minutes", () =>
        {
            Check(new ControlMinutes(25, 35, 20, 10, 10).IsPlayerDay(), "the exact threshold qualifies");
            Check(!new ControlMinutes(25, 35, 20, 10, 11).IsPlayerDay(), "one more minute of idle disqualifies the day");
            Check(!new ControlMinutes(0, 0, 0, 0, 500).IsPlayerDay(), "idle all day does not qualify");
            Check(!new ControlMinutes(0, 0, 0, 0, 0).IsPlayerDay(), "no controlled minutes does not qualify");
        });

        yield return ("daily facts JSON preserves the hand-off fields and adds commit, mine, and death data", () =>
        {
            var facts = Facts() with
            {
                Committed = true, Deaths = 2, PassedOut = false, MineDepths = new(40, 12, true), DeepestMine = 40, HoldingsStart = 100L, HoldingsAtBed = 350L,
                Friendship = new Dictionary<string, FriendshipChange> { ["Abigail"] = new(0, 25) },
                FarmPurchases = 2000, FarmPurchaseDetails = new(2000, 0, 0, 0),
            };
            facts = facts.WithShipping(new[] { new ShippedFact("Melon", 2, 600) });
            using var json = JsonDocument.Parse(facts.Serialize());
            var root = json.RootElement;
            Check(root.EnumerateObject().Select(property => property.Name).ToHashSet().SetEquals(new[]
            {
                "version", "date", "farmerId", "farmer", "moneyStart", "moneyAtBed", "shippedValue", "shipped", "farmPurchases",
                "energyAtBed", "maxEnergy", "skillsStart", "skillsAtBed", "friendship", "deepestMine", "control", "playerDay", "multiplayer",
                "committed", "deaths", "passedOut", "mineDepths", "campaigns", "farmPurchaseDetails", "holdingsStart", "holdingsAtBed",
            }), "exact top-level keys");
            Check(root.GetProperty("farmerId").GetString() == "9223372036854775807", "64-bit farmer id is a string");
            Check(root.GetProperty("control").ValueKind == JsonValueKind.Null && !root.GetProperty("playerDay").GetBoolean(), "legacy facts can have null control");
            Check(root.GetProperty("shippedValue").GetInt32() == 600, "shipping total");
            Check(root.GetProperty("deaths").GetInt32() == 2 && !root.GetProperty("passedOut").GetBoolean(), "deaths are distinct from passing out");
            JsonElement item = root.GetProperty("shipped")[0];
            Check(item.GetProperty("item").GetString() == "Melon" && item.GetProperty("count").GetInt32() == 2
                && item.GetProperty("value").GetInt32() == 600 && item.EnumerateObject().Count() == 3, "item, count and value");
            var copy = JsonSerializer.Deserialize<DailyFacts>(facts.Serialize(), DailyFacts.Json)!;
            Check(copy.SkillsStart == facts.SkillsStart && copy.Friendship["Abigail"] == new FriendshipChange(0, 25)
                && copy.DeepestMine == 40 && copy.MineDepths == new MineDepths(40, 12, true) && copy.Committed
                && copy.HoldingsChange == 250 && copy.FarmPurchaseDetails == new FarmPurchaseCosts(2000, 0, 0, 0), "read the same facts back");
            var watched = facts with { Control = new ControlMinutes(20, 40, 10, 30, 0), PlayerDay = true };
            using var watchedJson = JsonDocument.Parse(watched.Serialize());
            var control = watchedJson.RootElement.GetProperty("control");
            Check(control.EnumerateObject().Select(property => property.Name).ToHashSet().SetEquals(
                new[] { "hand", "asked", "selfPlay", "scheduled", "idle" }), "exact control keys");
            Check(control.GetProperty("selfPlay").GetInt32() == 10, "self-play time");
        });

        yield return ("replay comparison counts shipping and purchases, and reports only skill and mine activity", () =>
        {
            var player = Facts() with
            {
                MoneyStart = 3000, MoneyAtBed = 1250, FarmPurchases = 2000, FarmPurchaseDetails = new(2000, 0, 0, 0),
                ShippedValue = 600, DeepestMine = 40,
                Friendship = new Dictionary<string, FriendshipChange> { ["Linus"] = new(22, 20), ["Abigail"] = new(0, 25) },
                SkillsAtBed = new(100, 0, 0, 0, 0),
            };
            var copilot = Facts() with
            {
                ShippedValue = 200, DeepestMine = 121,
                Friendship = new Dictionary<string, FriendshipChange> { ["Abigail"] = new(0, 25), ["Sam"] = new(4, 5) },
            };
            var replay = new OtherYouReplay(1, Date, player, copilot, null, null, false);
            string[] lines = OtherYouRules.Compare(replay, I18n.Get, name => name).ToArray();
            string backpackPrice = 2000.ToString("N0", CultureInfo.CurrentCulture);
            Check(lines.SequenceEqual(new[]
            {
                "Gold earned, counting what was shipped overnight: you 850g, me 200g.",
                "Shipping value: you 600g, me 200g.",
                $"You also bought: a backpack upgrade ({backpackPrice}g).",
                "Friendship change with Abigail: you 25, me 25.",
                "Friendship change with Linus: you -2, me 0.",
                "Friendship change with Sam: you 0, me 1.",
                "Farming XP gained: you 100, me 0.",
                "The Mines: you reached floor 40. I didn't go down.",
                "Skull Cavern: I reached floor 1. You didn't go down.",
                "Energy at bedtime: you 25/270, me 25/270.",
                I18n.Get("otheryou.one-try"),
            }), string.Join("\n", lines));
            Check(OtherYouRules.HasShippingLesson(player, copilot) && !OtherYouRules.HasShippingLesson(player, copilot with { ShippedValue = 201 })
                && !OtherYouRules.HasShippingLesson(player with { ShippedValue = 499 }, Facts()), "shipping lesson thresholds");
        });

        yield return ("idle comparison omits empty activity and preserves legacy purchase and failure totals", () =>
        {
            var facts = Facts() with { Friendship = new Dictionary<string, FriendshipChange> { ["Linus"] = new(20, 20) } };
            var replay = new OtherYouReplay(1, Date, facts, facts, null, null, false);
            string[] lines = OtherYouRules.Compare(replay, I18n.Get, name => name).ToArray();
            Check(lines.SequenceEqual(new[]
            {
                "Gold earned, counting what was shipped overnight: you 0g, me 0g.",
                "Shipping value: you 0g, me 0g.",
                "Friendship stayed the same.",
                "Energy at bedtime: you 25/270, me 25/270.",
                I18n.Get("otheryou.one-try"),
            }), string.Join("\n", lines));

            var legacy = replay with
            {
                Copilot = facts with { FarmPurchases = 2000, MoneyAtBed = -1000 },
                CopilotFailed = new[] { "collect_forage finished with problems." },
            };
            string[] legacyLines = OtherYouRules.Compare(legacy, I18n.Get, name => name).ToArray();
            string price = 2000.ToString("N0", CultureInfo.CurrentCulture);
            Check(legacyLines.Contains($"I also bought: farm upgrades ({price}g).")
                && legacyLines.Contains("Unfinished jobs without details: 1.")
                && !legacyLines.Any(line => line.Contains("collect_forage")), "show known legacy facts");
        });

        yield return ("replay activity uses the longest jobs and localizes unfinished outcomes", () =>
        {
            var player = Facts() with { Control = new ControlMinutes(120, 50, 0, 0, 10) };
            var replay = new OtherYouReplay(1, Date, player, Facts(), new[]
            {
                Job("walk_to", "done", 300),
                Job("fish", "done", 100),
                Job("fish", "done", 80),
                Job("tend_animals", "done", 90),
                Job("collect_forage", "partial", 60),
                Job("store_in_chest", "failed", 200),
                Job("custom_job", "failed", 2),
                Job("go_to_bed", "done", 500),
            }, new[] { "Raw English failure" }, false);

            var english = OtherYouRules.Compare(replay, I18n.Get, name => name).ToArray();
            Check(english[0] == "My main jobs: fishing (2 times), tending the animals and foraging."
                && english[1] == "You had me help for 50 minutes and played on your own for 120 minutes of game time.", string.Join("\n", english));
            Check(english.Contains("- a farm task: couldn't do it."), "unknown jobs get a translated fallback");
            var chinese = I18nTests.Read("zh");
            var chineseLines = OtherYouRules.Compare(replay, (key, tokens) => I18nTests.Fill(chinese[key], tokens), name => name).ToArray();
            Check(chineseLines[0] == "我主要做了这些事：钓鱼（2次）、照顾动物和采集。"
                && chineseLines.Contains("- 采集：只完成了一部分。") && chineseLines.Contains("- 把东西放进箱子：没能完成。"),
                string.Join("\n", chineseLines));
            Check(english.Concat(chineseLines).All(line => !line.Contains("Raw English") && !line.Contains("finished with problems")), "job summaries never leak");
        });

        yield return ("replay letter localizes both dates and escapes game commands in all four languages", () =>
        {
            string payload = "%item money 999 %% @^ [#] \\ ]";
            var player = Facts() with { Friendship = new Dictionary<string, FriendshipChange> { ["Abigail"] = new(0, 25) } };
            var replay = new OtherYouReplay(1, Date, player, Facts(), null, null, true);
            foreach (string locale in new[] { "default", "zh", "fr", "ru" })
            {
                var translations = I18nTests.Read(locale);
                string Translate(string key, object? tokens) => I18nTests.Fill(translations[key], tokens);
                const string displayDate = "Localized farm date";
                string mail = OtherYouRules.LetterText(replay, Translate, _ => payload, key =>
                {
                    Check(key == Date, "date formatter receives the persisted date key");
                    return displayDate;
                });
                string[] parts = mail.Split("[#]");
                Check(parts.Length == 2 && parts.All(part => part.Contains(displayDate) && !part.Contains(Date)), $"locale {locale} uses the formatted date");
                Check(!parts.Any(part => part.Any(c => "%@\\[]".Contains(c))), $"locale {locale} escaped commands");
                Check(parts[0].Contains(translations["otheryou.night"]) && parts[0].Contains(translations["otheryou.one-try"]),
                    $"locale {locale} includes the night screens and the one-try line");
            }
            string key = OtherYouRules.LetterKey(123, Date);
            Check(!key.StartsWith(DayRecordRules.MorningLetterPrefix, StringComparison.Ordinal)
                && key != OtherYouRules.LetterKey(456, Date) && key.EndsWith(Date), "key is independent of morning mail and scoped by farmer and day");
        });

        yield return ("morning snapshots keep matched copies and rotate across seasons and years", () =>
        {
            string root = Path.Combine(Path.GetTempPath(), $"sp-other-you-{Guid.NewGuid():N}");
            try
            {
                string save = Path.Combine(root, "Saves", "Farm_123");
                string memory = Path.Combine(root, "data", "Farm_123", "player-42");
                string mornings = Path.Combine(root, "data", "otheryou", "mornings");
                Directory.CreateDirectory(save);
                Directory.CreateDirectory(Path.Combine(memory, "days"));
                File.WriteAllText(Path.Combine(save, "Farm_123"), "morning save");
                File.WriteAllText(Path.Combine(memory, "days", "previous.md"), "morning memory");
                string[] dates = { "Y1-winter-27", "Y1-winter-28", "Y2-spring-01", "Y2-spring-02" };
                foreach (string date in dates)
                {
                    MorningSnapshots.Copy(mornings, save, memory, date, "42", 1000);
                    File.WriteAllText(Path.Combine(memory, "days", date + ".facts.json"),
                        (Facts() with { Date = date, Committed = true, PlayerDay = true }).Serialize());
                    MorningSnapshots.Finish(mornings, "Farm_123", memory);
                }
                string parent = Path.Combine(mornings, "Farm_123");
                string latest = Path.Combine(parent, dates[^1]);
                Check(Directory.GetDirectories(parent).Select(Path.GetFileName).ToHashSet().SetEquals(dates.Skip(1)), "the three latest kept mornings");
                Check(File.ReadAllText(Path.Combine(latest, "save", "Farm_123")) == "morning save"
                    && File.ReadAllText(Path.Combine(latest, "memory", "days", "previous.md")) == "morning memory", "both copies published together");
                using var metadata = JsonDocument.Parse(File.ReadAllText(Path.Combine(latest, "morning.json")));
                var info = metadata.RootElement;
                Check(info.GetProperty("date").GetString() == dates[^1] && info.GetProperty("farmerId").GetString() == "42"
                    && info.GetProperty("money").GetInt32() == 1000 && info.GetProperty("saveFolderName").GetString() == "Farm_123"
                    && info.GetProperty("copiedAt").GetDateTime().Kind == DateTimeKind.Utc, "morning metadata");
                File.WriteAllText(Path.Combine(memory, "days", "previous.md"), "new memory");
                MorningSnapshots.Copy(mornings, save, memory, dates[^1], "42", 1000);
                Check(File.ReadAllText(Path.Combine(latest, "memory", "days", "previous.md")) == "morning memory", "reload keeps the original morning");
                MorningSnapshots.Copy(mornings, save, memory, "Y2-spring-03", "42", 1500);
                File.WriteAllText(Path.Combine(memory, "days", "Y2-spring-03.facts.json"),
                    (Facts() with { Date = "Y2-spring-03", Committed = true }).Serialize());
                MorningSnapshots.Finish(mornings, "Farm_123", memory);
                Check(Directory.GetDirectories(parent).Select(Path.GetFileName).ToHashSet().SetEquals(dates.Skip(1).Append("Y2-spring-03")),
                    "keep the latest qualifying morning's successor");
                Directory.CreateDirectory(Path.Combine(memory, OtherYouRules.FolderName));
                File.WriteAllText(Path.Combine(memory, OtherYouRules.FolderName, dates[1] + ".json"), "{}");
                MorningSnapshots.Copy(mornings, save, memory, "Y2-spring-04", "42", 1000);
                File.WriteAllText(Path.Combine(memory, "days", "Y2-spring-04.facts.json"),
                    (Facts() with { Date = "Y2-spring-04", Committed = true, PlayerDay = true }).Serialize());
                MorningSnapshots.Finish(mornings, "Farm_123", memory);
                Check(Directory.GetDirectories(parent).Select(Path.GetFileName).ToHashSet().SetEquals(dates.Skip(2).Append("Y2-spring-04")),
                    "handed-off mornings do not displace pending mornings");
                Check(Directory.GetFileSystemEntries(save).Length == 1, "only reads the source save");
            }
            finally
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
            }
        });

        yield return ("clock pause drops during a job inside a busy turn", () =>
        {
            bool Holds(bool job) => SelfPlayTimeline.HoldsClock(true, false, true, false, true, job);
            Check(Holds(false) && !Holds(true) && Holds(false), "the busy turn pauses only between jobs");
            Check(!SelfPlayTimeline.HoldsClock(true, true, true, false, true, false), "multiplayer cannot pause");
            Check(SelfPlayTimeline.HoldsClock(true, false, false, true, true, false), "self-play waits for a reply");
        });

        yield return ("mine depth distinguishes regular mines, Skull Cavern, and Quarry Mine", () =>
        {
            var depths = new MineDepths().Visit(40).Visit(5).Visit(121).Visit(123).Visit(77377);
            Check(depths == new MineDepths(40, 3, true), "all depths are independent");
            Check(new MineDepths().Visit(77377) == new MineDepths(0, 0, true), "Quarry Mine does not affect floor numbers");
        });

        yield return ("farm purchases count backpack upgrades from capacity changes", () =>
        {
            Check(DayRecordRules.BackpackGoldBetween(12, 24) == 2000, "first upgrade");
            Check(DayRecordRules.BackpackGoldBetween(24, 36) == 10000, "second upgrade");
            Check(DayRecordRules.BackpackGoldBetween(12, 36) == 12000, "both upgrades on the same day");
            Check(DayRecordRules.BackpackGoldBetween(36, 36) == 0, "already owned");
        });

        yield return ("timeline flushes JSON lines while recording and pairs thinking events", () =>
        {
            string path = Path.Combine(Path.GetTempPath(), $"sp-timeline-{Guid.NewGuid():N}.jsonl");
            int game = 720;
            var timeline = new SelfPlayTimeline(() => game, message => throw new Exception(message));
            try
            {
                timeline.Start(path);
                timeline.Think(true);
                timeline.Think(true);
                timeline.Think(false);
                timeline.Record("job-start", job: "fish");
                game = 730;
                timeline.Record("job-end", job: "fish", outcome: "partial", summary: "First bite.\nThe line snapped.",
                    label: OtherYouRules.JobLabel("fish", I18n.Get));
                string[] lines = File.ReadAllLines(path);
                Check(lines.Length == 4, "flush each event and omit repeated thinking states");
                using var begin = JsonDocument.Parse(lines[0]);
                var first = begin.RootElement;
                Check(first.GetProperty("kind").GetString() == "think-start" && first.GetProperty("game").GetInt32() == 720
                    && first.GetProperty("real").GetDateTime().Kind == DateTimeKind.Utc
                    && first.EnumerateObject().Count() == 3, "thinking has the two times and event kind");
                using var end = JsonDocument.Parse(lines[^1]);
                var last = end.RootElement;
                Check(last.GetProperty("game").GetInt32() == 730 && last.GetProperty("kind").GetString() == "job-end"
                    && last.GetProperty("job").GetString() == "fish" && last.GetProperty("outcome").GetString() == "partial"
                    && last.GetProperty("label").GetString() == "fishing"
                    && last.GetProperty("summary").GetString() == "First bite.\nThe line snapped.", "job end keeps the localized label and report");
                timeline.EndDay();
                timeline.Record("menu-open", menu: "ShippingMenu");
                using var dayEnd = JsonDocument.Parse(File.ReadAllLines(path)[^1]);
                Check(dayEnd.RootElement.GetProperty("kind").GetString() == "day-end", "no events after bedtime");
            }
            finally
            {
                timeline.Reset();
                File.Delete(path);
            }
        });

        yield return ("typed job entries have an independent cap and count all dropped entries", () =>
        {
            var jobs = new JobEntries<Dictionary<string, object?>>();
            var args = new Dictionary<string, object?> { ["count"] = 2, ["target"] = "fish", ["opts"] = new[] { true, false } };
            DateTime start = new(2026, 12, 4, 8, 0, 0, DateTimeKind.Utc);
            for (int i = 0; i < 204; i++)
                jobs.Add(new JobEntry<Dictionary<string, object?>>(720 + i, start, start.AddSeconds(30), "fish", args, "partial", "Two bites.")
                {
                    Label = OtherYouRules.JobLabel("fish", I18n.Get),
                });
            Check(jobs.Entries.Count == 200 && jobs.Dropped == 4, "cap and dropped count");
            Check(jobs.Entries[0].GameTime == 720 && jobs.Entries[^1].GameTime == 919, "keep the first 200 jobs in order");
            using var json = JsonDocument.Parse(JsonSerializer.Serialize(jobs.Entries[0], DailyFacts.Json));
            var entry = json.RootElement;
            Check(entry.EnumerateObject().Select(p => p.Name).ToHashSet().SetEquals(new[] { "gameTime", "realTime", "realEnd", "job", "args", "outcome", "summary", "label" })
                && entry.GetProperty("label").GetString() == "fishing" && entry.GetProperty("summary").GetString() == "Two bites."
                && entry.GetProperty("realEnd").GetDateTime() > entry.GetProperty("realTime").GetDateTime()
                && entry.GetProperty("args").GetProperty("opts")[1].ValueKind == JsonValueKind.False, "job times and nested JSON args");
            jobs.Clear();
            Check(jobs.Entries.Count == 0 && jobs.Dropped == 0, "reset both counts for a new day");
        });
    }

    private static JobEntry<JsonElement> Job(string name, string outcome, int duration) =>
        new(600, DateTime.UnixEpoch, DateTime.UnixEpoch.AddSeconds(duration), name, default, outcome, "Raw English job summary.");

    private static DailyFacts Facts() => new(1, Date, "9223372036854775807", "Farmer", 1000, 1000, 0, Array.Empty<ShippedFact>(),
        0, 25, 270, new SkillExperience(0, 0, 0, 0, 0), new SkillExperience(0, 0, 0, 0, 0),
        new Dictionary<string, FriendshipChange>(), 0, null, false, false);

    private static void Check(bool ok, string message)
    {
        if (!ok)
            throw new Exception(message);
    }
}
