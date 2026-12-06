using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using StardewPilot;
using StardewPilot.Memory;

internal static class WhatIfTests
{
    private const string Date = "Y2-spring-01";

    public static IEnumerable<(string name, Action run)> All()
    {
        yield return ("what-if schedules the next morning across a year and validates both choices", () =>
        {
            var first = new WhatIfBranch(" Mine ", " Collect ore. ");
            var second = new WhatIfBranch("Fish", "Fish at the beach.");
            var question = WhatIfQuestion.Create("Y1-winter-28", " Mine or fish? ", first, second);
            Check(question?.Date == Date && question.Question == "Mine or fish?" && question.Branches[0] == new WhatIfBranch("Mine", "Collect ore."),
                "question and trimmed branches are for tomorrow");
            Check(WhatIfQuestion.Create("Y1-winter-28", "Choose", first, first with { Label = "mine" }) == null, "distinct labels");
            Check(WhatIfQuestion.Create("Y1-winter-28", "Choose", first, second with { Goal = " " }) == null, "goals required");
        });

        yield return ("morning pruning protects the unanswered fork even after an Other You hand-off", () =>
        {
            string root = Path.Combine(Path.GetTempPath(), $"sp-fork-{Guid.NewGuid():N}");
            try
            {
                string save = Path.Combine(root, "Farm_7");
                string memory = Path.Combine(root, "memory");
                string mornings = Path.Combine(root, "mornings");
                Directory.CreateDirectory(save);
                Directory.CreateDirectory(Path.Combine(memory, "days"));
                Directory.CreateDirectory(Path.Combine(memory, "otheryou"));
                Directory.CreateDirectory(Path.GetDirectoryName(WhatIfQuestion.PendingPath(memory))!);
                var pending = WhatIfQuestion.Create("Y1-winter-28", "Mine or fish?", new("Mine", "Gather ore"), new("Fish", "Catch fish"));
                File.WriteAllText(WhatIfQuestion.PendingPath(memory), JsonSerializer.Serialize(pending, DailyFacts.Json));
                MorningSnapshots.Copy(mornings, save, memory, Date, "42", 1000);
                File.WriteAllText(Path.Combine(memory, "days", Date + ".facts.json"), Facts().Serialize());
                File.WriteAllText(Path.Combine(memory, "otheryou", Date + ".json"), "{}");
                MorningSnapshots.Finish(mornings, "Farm_7", memory);
                Check(Directory.Exists(Path.Combine(mornings, "Farm_7", Date)), "preserve pending morning");
                File.Delete(WhatIfQuestion.PendingPath(memory));
                MorningSnapshots.Finish(mornings, "Farm_7", memory);
                Check(!Directory.Exists(Path.Combine(mornings, "Farm_7", Date)), "eligible for normal pruning after answer");
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        });

        yield return ("morning pruning removes unneeded and excess snapshots and keeps the next provisional morning", () =>
        {
            string root = Path.Combine(Path.GetTempPath(), $"sp-mornings-{Guid.NewGuid():N}");
            try
            {
                string save = Path.Combine(root, "Farm_7");
                string memory = Path.Combine(root, "memory");
                string mornings = Path.Combine(root, "mornings");
                Directory.CreateDirectory(save);
                Directory.CreateDirectory(Path.Combine(memory, "days"));
                string Day(int day) => $"Y2-spring-{day:00}";
                bool Kept(int day) => Directory.Exists(Path.Combine(mornings, "Farm_7", Day(day)));
                for (int day = 1; day <= 7; day++)
                {
                    string date = Day(day);
                    MorningSnapshots.Copy(mornings, save, memory, date, "42", 1000);
                    if (day < 7)
                        File.WriteAllText(Path.Combine(memory, "days", date + ".facts.json"),
                            (Facts() with { Date = date, PlayerDay = day is >= 2 and <= 5 }).Serialize());
                }
                MorningSnapshots.Finish(mornings, "Farm_7", memory, otherYouEnabled: true);
                Check(!Kept(1) && !Kept(2), "drop an unneeded day and the oldest of four qualifying days");
                Check(Enumerable.Range(3, 5).All(Kept), "keep the three latest, their next morning, and uncommitted mornings");
            }
            finally { Directory.Delete(root, recursive: true); }
        });

        yield return ("an answered fork morning is pruned when Other You is off", () =>
        {
            string root = Path.Combine(Path.GetTempPath(), $"sp-answered-{Guid.NewGuid():N}");
            try
            {
                string save = Path.Combine(root, "Farm_7");
                string memory = Path.Combine(root, "memory");
                string mornings = Path.Combine(root, "mornings");
                Directory.CreateDirectory(save);
                Directory.CreateDirectory(Path.Combine(memory, "days"));
                Directory.CreateDirectory(Path.Combine(memory, "whatif"));
                var pending = WhatIfQuestion.Create("Y1-winter-28", "Mine or fish?", new("Mine", "Gather ore"), new("Fish", "Catch fish"))!;
                File.WriteAllText(Path.Combine(memory, "days", Date + ".facts.json"), (Facts() with { PlayerDay = true }).Serialize());
                File.WriteAllText(Path.Combine(memory, "whatif", Date + ".json"), JsonSerializer.Serialize(new { id = pending.Id }));
                File.WriteAllText(WhatIfQuestion.PendingPath(memory), JsonSerializer.Serialize(pending with { Id = "replacement" }, DailyFacts.Json));
                MorningSnapshots.Copy(mornings, save, memory, Date, "42", 1000);
                string morning = Path.Combine(mornings, "Farm_7", Date);
                MorningSnapshots.Finish(mornings, "Farm_7", memory, otherYouEnabled: false);
                Check(Directory.Exists(morning), "a different unanswered question still needs the morning");
                File.WriteAllText(WhatIfQuestion.PendingPath(memory), JsonSerializer.Serialize(pending, DailyFacts.Json));
                MorningSnapshots.Finish(mornings, "Farm_7", memory, otherYouEnabled: true);
                Check(Directory.Exists(morning), "Other You can still replay this hand-played day");
                MorningSnapshots.Finish(mornings, "Farm_7", memory, otherYouEnabled: false);
                Check(!Directory.Exists(morning), "prune an answered question even if a stale pending file survived");
            }
            finally { Directory.Delete(root, recursive: true); }
        });

        yield return ("handoff mail skips future and read dates in order and records missing receipts", () =>
        {
            string[] dates = { "Y2-spring-07", "bad", "Y2-spring-03", "Y2-spring-06", "Y2-spring-04", "Y2-spring-02", "Y2-spring-05" };
            var receipts = new HashSet<string> { "Y2-spring-03" };
            var removed = new List<string>();
            string[] due = HandoffMailRules.DueDates(dates, date => DayRecordRules.SortKey(date) <= DayRecordRules.SortKey("Y2-spring-06"),
                date => date == "Y2-spring-02", receipts.Contains, date => receipts.Add(date), removed.Add).ToArray();
            Check(due.SequenceEqual(new[] { "Y2-spring-04", "Y2-spring-05", "Y2-spring-06" }), "deliver oldest unread due handoff first");
            Check(removed.SequenceEqual(new[] { "Y2-spring-02", "Y2-spring-03", "Y2-spring-07" })
                && receipts.Contains("Y2-spring-02"), "clear future and already read mailbox entries, preserving receipts across reloads");
        });

        yield return ("handoff mail puts the fork before Other You and removes only its own disabled keys", () =>
        {
            var mailbox = new List<string> { "GameLetter", "Fork.old" };
            HandoffMailRules.Promote(mailbox, "Other.", "Other.today");
            HandoffMailRules.Promote(mailbox, "Fork.", "Fork.today");
            Check(mailbox.SequenceEqual(new[] { "Fork.today", "Other.today", "GameLetter" }), "fork takes precedence and stale keys disappear");
            Check(HandoffMailRules.Enabled(true, false, false) && !HandoffMailRules.Enabled(false, false, false)
                && !HandoffMailRules.Enabled(true, true, false) && !HandoffMailRules.Enabled(true, false, true), "single-player only and respects the switch");
            HandoffMailRules.RemoveQueued(mailbox, "Fork.");
            Check(mailbox.SequenceEqual(new[] { "Other.today", "GameLetter" }), "disabling fork mail leaves other mail alone");
        });

        yield return ("legacy daily facts have no holdings change", () =>
        {
            var old = JsonSerializer.Deserialize<DailyFacts>("""{"version":1,"date":"Y2-spring-01"}""", DailyFacts.Json);
            Check(old is { HoldingsStart: null, HoldingsAtBed: null, HoldingsChange: null }, "unknown is not zero");
        });

        yield return ("what-if renders both branches and the sample count in all four languages", () =>
        {
            var run = new WhatIfRun(Facts() with { FarmPurchases = 500, FarmPurchaseDetails = new(500, 0, 0, 0) }, new[]
            {
                new JobEntry<JsonElement>(720, DateTime.UnixEpoch, DateTime.UnixEpoch, "fish", default, "partial", "Two fish %item money 999."),
            });
            var result = new WhatIfResult(1, Date, "Mine or fish?", 1,
                new[] { new WhatIfResultBranch("Fish", "Catch fish", new[] { run }), new WhatIfResultBranch("Mine", "Find ore", new[] { run }) }, "left");
            Check(WhatIfRules.Valid(result, Date, "42") && !WhatIfRules.Valid(result, Date, "99"), "scope by farmer");
            foreach (string locale in new[] { "default", "zh", "fr", "ru" })
            {
                var messages = I18nTests.Read(locale);
                string T(string key, object? tokens) => I18nTests.Fill(messages[key], tokens);
                string Render(WhatIfResult handoff) => WhatIfRules.LetterText(handoff, T, value => value, value => value, "Spring 1");
                string once = Render(result);
                string backpack = T("otheryou.purchase-item", new { item = messages["otheryou.purchase.backpack"], gold = "500" });
                Check(once.Contains(messages["whatif.once"]) && once.Contains(T("whatif.holdings", new { value = "300" }))
                    && once.Contains(T("whatif.shipped", new { value = "500" }))
                    && once.Contains(T("whatif.purchases", new { purchases = backpack })) && !once.Contains("Two fish")
                    && !once.Contains('%') && !once.Contains(T("whatif.winner", new { count = 1, label = "Fish" })), once);
                var three = result with
                {
                    Repeats = 3,
                    Branches = result.Branches.Select(branch => branch with
                    {
                        Runs = new[] { run, run with
                        {
                            Facts = run.Facts with { EnergyAtBed = 50, FarmPurchases = 100 },
                            Jobs = new[] { run.Jobs[0] with { Summary = "second repeat only" } },
                        }, run },
                    }).ToArray(),
                };
                string range = T("whatif.range", new { min = "25", max = "50" });
                string purchaseRange = T("otheryou.purchase-total", new { gold = T("whatif.range", new { min = "100", max = "500" }) });
                string repeated = Render(three);
                Check(repeated.Contains(T("whatif.energy", new { value = range, max = "270" }))
                    && repeated.Contains(T("whatif.purchases", new { purchases = purchaseRange }))
                    && repeated.Split(messages["whatif.first-run-jobs"].Split("{{")[0], StringSplitOptions.None).Length == 3
                    && !repeated.Contains("Two fish")
                    && !repeated.Contains("second repeat only")
                    && repeated.Contains(T("whatif.winner", new { count = 3, label = "Fish" }))
                    && Render(three with { Verdict = "no difference shown" }).Contains(T("whatif.no-winner", new { count = 3 })), locale);
                Check(!WhatIfRules.Valid(three with { Branches = result.Branches }, Date, "42"), "incomplete repeats");
            }
        });

        yield return ("morning finds count forage separately on each map and recognize unseeded cart conditions", () =>
        {
            var counts = TodaysFindsRules.CountForage(new[]
            {
                new ForageCount("Town", "Leek", 1), new ForageCount("Forest", "Leek", 2),
                new ForageCount("Forest", "Leek", 1), new ForageCount("Forest", "Dandelion", 1),
            });
            Check(counts.SelectMany(map => map.Items).SequenceEqual(new[] { new ForageCount("Forest", "Dandelion", 1),
                new ForageCount("Forest", "Leek", 3), new ForageCount("Town", "Leek", 1) }), "group by map and item");
            Check(TodaysFindsRules.HasUnseededCondition("ANY \"SEASON spring\" \"!RANDOM 0.1\"")
                && !TodaysFindsRules.HasUnseededCondition("SEASON fall winter, SYNCED_RANDOM day cart_coffee_bean 0.25")
                && !TodaysFindsRules.HasUnseededCondition(null), "seeded and unseeded conditions are distinct");
        });
        yield return ("forage uses reachable maps and stops at locked routes", () =>
        {
            var routes = new Dictionary<string, string[]>
            {
                ["Farm"] = new[] { "Town", "Forest", "BusStop" },
                ["Town"] = new[] { "Farm", "Beach" },
                ["Beach"] = new[] { "IslandSouth" },
                ["Forest"] = new[] { "Woods" },
                ["BusStop"] = new[] { "Desert" },
                ["IslandSouth"] = new[] { "IslandEast", "IslandNorth", "IslandWest", "IslandSouthEast" },
                ["IslandNorth"] = new[] { "IslandNorthCave1" },
                ["IslandWest"] = new[] { "IslandWestCave1" },
            };
            var locked = new ForageAccess(false, false, false, false, false, false, false);
            HashSet<string> Reach(ForageAccess access) =>
                TodaysFindsRules.Reachable("Farm", map => routes.GetValueOrDefault(map) ?? Array.Empty<string>(), access.Allows);
            Check(Reach(locked).SetEquals(new[] { "Farm", "Town", "Beach", "Forest", "BusStop" }), "keep locked destinations and their descendants out");
            var firstTrip = Reach(locked with { Bus = true, Boat = true });
            Check(firstTrip.Contains("Desert") && firstTrip.Contains("IslandEast") && !firstTrip.Contains("IslandWest")
                && !firstTrip.Contains("IslandNorthCave1"), "first trips do not unlock every destination");
            var unlocked = Reach(locked with { Bus = true, Boat = true, Woods = true, IslandNorth = true, IslandWest = true, IslandCove = true });
            Check(unlocked.Contains("Woods") && unlocked.Contains("IslandNorthCave1") && unlocked.Contains("IslandWestCave1")
                && !unlocked.Contains("IslandSouthEast"), "local unlocks govern which parts are accessible");
        });

        yield return ("the letter lists the six richest forage maps and counts the rest", () =>
        {
            var maps = TodaysFindsRules.CountForage(Enumerable.Range(1, 8).Select(i => new ForageCount($"Map {i}", "Leek", i)));
            var (shown, more) = TodaysFindsRules.ForLetter(maps);
            Check(shown.Select(map => map.Map).SequenceEqual(new[] { "Map 8", "Map 7", "Map 6", "Map 5", "Map 4", "Map 3" })
                && more == 2 && maps.Length == 8, "top six for the letter, full list for the briefing");
        });

    }

    private static DailyFacts Facts() => new(1, Date, "42", "Farmer", 1000, 1000, 500, Array.Empty<ShippedFact>(),
        0, 25, 270, new(0, 0, 0, 0, 0), new(0, 100, 0, 0, 0),
        new Dictionary<string, FriendshipChange> { ["Pam"] = new(0, 20) }, 5, null, false, false)
        { Committed = true, HoldingsStart = 100, HoldingsAtBed = 400 };

    private static void Check(bool ok, string message)
    {
        if (!ok)
            throw new Exception(message);
    }
}
