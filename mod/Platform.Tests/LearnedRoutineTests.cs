using System;
using System.Collections.Generic;
using System.Linq;
using StardewPilot;
using StardewPilot.Apprentice.Model;
using StardewPilot.Memory;

internal static class LearnedRoutineTests
{
    private static LearnedJob Job(string job, Dictionary<string, object?>? args = null, string outcome = "done") =>
        new(new RoutineStep { Job = job, Args = args ?? new() }, outcome);

    private static readonly LearnedJob[] Chores =
    {
        Job("tend_animals"), Job("tend_machines"), Job("put_things_away"),
    };

    private static LearnedDay Day(int day, params LearnedJob?[] jobs) => new($"Y1-spring-{day:00}", jobs);

    private static LearnedRoutine? Find(params LearnedDay[] days) => LearnedRoutines.Find(days, Array.Empty<Routine>());

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }

    public static IEnumerable<(string name, Action run)> All()
    {
        yield return ("learned routines count distinct dates across the last seven recorded days", () =>
        {
            var history = Enumerable.Range(8, 5).Select(day => Day(day, Job("fish"))).ToList();
            history.AddRange(new[] { Day(1, Chores), Day(5, Chores), Day(7, Chores.Concat(Chores).ToArray()) });
            Check(Find(history.ToArray()) == null, "the oldest match must fall outside the seven-record window");
            history.RemoveAt(0);
            Check(Find(history.ToArray()) is { Days: 3 }, "three matching dates should now qualify");
            Check(Find(Day(5, Chores), Day(7, Chores), Day(7, Chores)) == null, "duplicate records must not count as extra days");
        });

        yield return ("learned sequences stop at costly, unsupported, or unfinished jobs", () =>
        {
            foreach (LearnedJob blocked in new[]
            {
                Job("buy_items"), Job("ship_items"), Job("give_gift"), Job("walk_to"),
                Job("tend_machines", outcome: "partial"), Job("tend_machines", outcome: "failed"),
            })
            {
                var jobs = new[] { Chores[0], blocked, Chores[1], Chores[2] };
                Check(Find(Day(1, jobs), Day(2, jobs), Day(3, jobs)) == null, $"the finder crossed {blocked.Step.Job} ({blocked.Outcome})");
            }
        });

        yield return ("learned routines normalize nested key order and preserve argument values and array order", () =>
        {
            LearnedJob Store(bool reverse, int count = 1, bool reverseItems = false)
            {
                var item = reverse ? new Dictionary<string, object?> { ["count"] = count, ["item"] = "Egg" }
                    : new Dictionary<string, object?> { ["item"] = "Egg", ["count"] = count };
                var items = new List<object?> { item, new Dictionary<string, object?> { ["item"] = "Milk" } };
                if (reverseItems)
                    items.Reverse();
                return Job("store_in_chest", reverse ? new() { ["items"] = items, ["location"] = "Farm" }
                    : new() { ["location"] = "Farm", ["items"] = items });
            }
            LearnedDay WithStore(int date, LearnedJob store) => Day(date, Chores[0], Chores[1], store);
            LearnedDay first = WithStore(1, Store(false));
            LearnedDay second = WithStore(2, Store(true));
            Check(Find(first, second, WithStore(3, Store(true))) is { Days: 3 }, "object key order should not matter");
            Check(Find(first, second, WithStore(3, Store(true, count: 2))) == null, "different counts must not match");
            Check(Find(first, second, WithStore(3, Store(true, reverseItems: true))) == null, "array order must matter");
            var saved = new Routine { Name = "my storage", Steps = new() { Chores[0].Step, Chores[1].Step, Store(true).Step } };
            Check(LearnedRoutines.Find(new[] { first, second, WithStore(3, Store(false)) }, new[] { saved }) == null,
                "all three steps are already saved under another name and key order");
        });

        yield return ("learned routines prefer longer matches, then more matching days", () =>
        {
            var four = Chores.Append(Job("water_crops")).ToArray();
            var moreOften = new[] { Job("collect_forage"), Job("harvest_crops"), Job("water_crops"), Job("talk_to") };
            var fiveDays = Enumerable.Range(1, 5).Select(day => Day(day, (day <= 3 ? four : Chores)
                .Append(Job("fish")).Concat(moreOften).ToArray())).ToArray();
            Check(Find(fiveDays) is { Days: 5, Routine.Steps.Count: 4 } offer && offer.Routine.Steps[0].Job == "collect_forage",
                "the more frequent four-step match should beat the three-step match and the other four-step match");
            var longer = Enumerable.Range(1, 5).Select(day => Day(day, day <= 3 ? four : Chores)).ToArray();
            Check(Find(longer) is { Days: 3, Routine.Steps.Count: 4 }, "the longer match takes precedence over frequency");
            var fourteen = Enumerable.Repeat(Chores[0], 14).ToArray();
            Check(Find(Day(1, fourteen), Day(2, fourteen), Day(3, fourteen)) is { Routine.Steps.Count: 12 }, "routines stop at 12 steps");
        });

        yield return ("learned routine mail includes the localized offer and a positive savings estimate", () =>
        {
            foreach (string locale in new[] { "default", "zh", "fr", "ru" })
            {
                var strings = I18nTests.Read(locale);
                I18n.Lookup = (key, tokens) => I18nTests.Fill(strings[key], tokens);
                try
                {
                    var offer = Find(Day(1, Chores), Day(2, Chores), Day(3, Chores))!;
                    string line = LearnedRoutines.LetterLine(offer);
                    string mail = DayRecordRules.MailText(line, "Test");
                    Check(mail.Count(c => c == '^') == 0 && mail.Split("[#]").Length == 2, $"{locale}: escaped single mail line");
                    Check(mail.Contains("3") && mail.Contains("7") && mail.Contains(offer.Routine.Name)
                        && mail.Contains(strings["otheryou.job.animals"]) && !mail.Contains("{{"), $"{locale}: counts, name, and translated jobs");
                    Check(LearnedRoutines.SavingsLine(new[] { new DayRoutineRun("single step", 1) }) == null, "zero savings stay out of the letter");
                    Check(LearnedRoutines.SavingsLine(new[] { new DayRoutineRun("first", 3), new DayRoutineRun("second", 4) })?.Contains("5") == true,
                        "two runs with three and four steps save an estimated five requests");
                }
                finally { I18nTests.UseEnglish(); }
            }
        });

        yield return ("learned save refuses unattended or inactive play before asking", () =>
        {
            Check(LearnedRoutines.ApprovalProblem(unattended: true, gameActive: true)?.Contains("keyboard") == true,
                "an unattended run refuses even with focus");
            Check(LearnedRoutines.ApprovalProblem(unattended: false, gameActive: false) != null, "an inactive window refuses");
            Check(LearnedRoutines.ApprovalProblem(unattended: false, gameActive: true) == null, "attended play can open the confirmation");
        });
    }
}
