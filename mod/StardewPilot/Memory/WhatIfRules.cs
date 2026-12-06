using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace StardewPilot.Memory;

internal sealed record WhatIfRun(DailyFacts Facts, JobEntry<JsonElement>[] Jobs);
internal sealed record WhatIfResultBranch(string Label, string Goal, WhatIfRun[] Runs);
internal sealed record WhatIfResult(int Version, string Date, string Question, int Repeats, WhatIfResultBranch[] Branches, string? Verdict);

internal static class WhatIfRules
{
    public const string LetterPrefix = "StardewPilot.WhatIf.";

    public static bool Valid(WhatIfResult? result, string date, string farmerId) =>
        result is { Version: 1, Repeats: 1 or 3, Branches.Length: 2 } && result.Date == date
        && !string.IsNullOrWhiteSpace(result.Question)
        && result.Branches.All(branch => branch?.Runs?.Length == result.Repeats && !string.IsNullOrWhiteSpace(branch.Label)
            && !string.IsNullOrWhiteSpace(branch.Goal)
            && branch.Runs.All(run => run?.Facts is { Version: 1, Committed: true, Multiplayer: false, SkillsStart: not null,
                    SkillsAtBed: not null, Friendship: not null, Shipped: not null } facts
                && facts.Date == date && facts.FarmerId == farmerId
                && run.Jobs != null && run.Jobs.All(job => job is { Job: not null, Outcome: not null, Summary: not null })));

    public static string LetterText(WhatIfResult result, Func<string, object?, string> translate, Func<string, string> drawable,
        Func<string, string> villager, string localDate)
    {
        string T(string key, object? tokens = null) => translate("whatif." + key, tokens);
        var lines = new List<string> { T("question", new { question = drawable(result.Question) }) };
        foreach (WhatIfResultBranch branch in result.Branches)
        {
            lines.Add("");
            lines.Add(T("branch", new { label = drawable(branch.Label), goal = drawable(branch.Goal) }));
            lines.AddRange(FactsText(branch.Runs.Select(run => run.Facts).ToArray(), translate, villager));
            // One line, not one per job: a full day's job list ran to ten letter pages. Walks and the bed are left out.
            var jobs = branch.Runs[0].Jobs.Where(job => job.Job is not ("walk_to" or "go_to_bed"))
                .GroupBy(job => OtherYouRules.JobLabel(job.Job, translate, drawable)).Select(group =>
                {
                    string name = group.Count() > 1 ? $"{group.Key} ×{group.Count()}" : group.Key;
                    string worst = group.Any(job => job.Outcome == "failed") ? "failed" : "partial";
                    int troubled = group.Count(job => job.Outcome == worst);
                    if (troubled == 0)
                        return name;
                    string trouble = translate(worst == "failed" ? "otheryou.not-done" : "otheryou.partial", null);
                    // "×3 (1× couldn't do it)": one failure among several must not read as all of them failing.
                    return T("job", new { job = name, outcome = group.Count() > 1 ? $"{troubled}× {trouble}" : trouble });
                }).ToArray();
            lines.Add(T(result.Repeats > 1 ? "first-run-jobs" : "jobs", new { items = jobs.Length == 0 ? T("none") : I18n.List(jobs, translate) }));
        }

        lines.Add("");
        int winner = result.Repeats == 3 ? result.Verdict switch { "left" => 0, "right" => 1, _ => -1 } : -1;
        lines.Add(result.Repeats == 1 ? T("once") : winner < 0
            ? T("no-winner", new { count = result.Repeats })
            : T("winner", new { label = drawable(result.Branches[winner].Label), count = result.Repeats }));
        return DayRecordRules.MailText(string.Join("\n", lines), T("title", new { date = localDate }));
    }

    private static IEnumerable<string> FactsText(DailyFacts[] days, Func<string, object?, string> translate, Func<string, string> villager)
    {
        string T(string key, object? tokens = null) => translate("whatif." + key, tokens);
        string Range(IEnumerable<long> values)
        {
            long min = values.Min(), max = values.Max();
            return min == max ? min.ToString("N0") : T("range", new { min = min.ToString("N0"), max = max.ToString("N0") });
        }
        string Metric(Func<DailyFacts, long> get) => Range(days.Select(get));
        string Named(string name, string value) => T("named", new { name, value });

        yield return T("gold", new { value = Metric(day => (long)day.MoneyAtBed - day.MoneyStart + day.ShippedValue) });
        string purchases = days.All(day => day.FarmPurchases == 0) ? T("none")
            : days.All(day => day.FarmPurchases == days[0].FarmPurchases && day.FarmPurchaseDetails == days[0].FarmPurchaseDetails)
                ? OtherYouRules.Purchases(days[0], translate)
                : translate("otheryou.purchase-total", new { gold = Metric(day => day.FarmPurchases) });
        if (days.Any(day => day.FarmPurchases != 0))
            yield return T("purchases", new { purchases });
        yield return days.All(day => day.HoldingsChange.HasValue)
            ? T("holdings", new { value = Metric(day => day.HoldingsChange!.Value) })
            : T("holdings-missing");
        if (days.Any(day => day.ShippedValue != 0))
            yield return T("shipped", new { value = Metric(day => day.ShippedValue) });
        yield return T("energy", new { value = Metric(day => day.EnergyAtBed), max = Metric(day => day.MaxEnergy) });

        var skills = days.Select(day => day.SkillsAtBed.InOrder().Zip(day.SkillsStart.InOrder(),
            (bed, start) => (bed.Skill, Xp: (long)bed.Xp - start.Xp)).ToDictionary(skill => skill.Skill, skill => skill.Xp)).ToArray();
        var xp = skills[0].Keys.Where(key => skills.Any(day => day[key] != 0))
            .Select(key => Named(translate("otheryou.skill." + key, null), Range(skills.Select(day => day[key])))).ToArray();
        yield return T("xp", new { items = xp.Length == 0 ? T("none") : I18n.List(xp, translate) });

        var friendship = days.SelectMany(day => day.Friendship.Keys).Distinct().OrderBy(name => name, StringComparer.Ordinal)
            .Select(name => Named(villager(name), Metric(day => day.Friendship.TryGetValue(name, out var change)
                ? (long)change.End - change.Start : 0))).ToArray();
        if (friendship.Length > 0)
            yield return T("friendship", new { items = I18n.List(friendship, translate) });

        var depths = days.Select(day => day.MineDepths ?? new MineDepths().Visit(day.DeepestMine)).ToArray();
        var mines = new List<string>();
        if (depths.Any(depth => depth.Mines > 0))
            mines.Add(Named(translate("otheryou.mine", null), Range(depths.Select(depth => (long)depth.Mines))));
        if (depths.Any(depth => depth.SkullCavern > 0))
            mines.Add(Named(translate("otheryou.skull-cavern", null), Range(depths.Select(depth => (long)depth.SkullCavern))));
        int quarry = depths.Count(depth => depth.Quarry);
        if (quarry > 0)
            mines.Add(T("quarry", new { count = quarry, total = days.Length }));
        if (mines.Count > 0)
            yield return T("mines", new { items = I18n.List(mines, translate) });
    }
}
