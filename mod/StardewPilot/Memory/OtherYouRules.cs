using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace StardewPilot.Memory;

internal sealed record OtherYouReplay(int Version, string Date, DailyFacts Player, DailyFacts Copilot,
    JobEntry<JsonElement>[]? CopilotJobs, string[]? CopilotFailed, bool AnsweredNightScreens);

internal static class OtherYouRules
{
    public const string FolderName = "otheryou";
    public const string LetterPrefix = "StardewPilot.OtherYou.";

    private static readonly Dictionary<string, string> JobLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["walk_to"] = "otheryou.job.walk",
        ["water_crops"] = "otheryou.job.water",
        ["harvest_crops"] = "otheryou.job.harvest",
        ["plant_seeds"] = "otheryou.job.plant",
        ["collect_forage"] = "otheryou.job.forage",
        ["buy_items"] = "otheryou.job.buy",
        ["buy_backpack"] = "otheryou.job.backpack",
        ["craft_items"] = "planner.job-label",
        ["build_plan"] = "planner.build-label",
        ["donate_to_bundle"] = "otheryou.job.bundle",
        ["ship_items"] = "otheryou.job.ship",
        ["store_in_chest"] = "otheryou.job.store-in-chest",
        ["put_things_away"] = "otheryou.job.put-away",
        ["take_from_chest"] = "otheryou.job.fetch",
        ["talk_to"] = "otheryou.job.talk",
        ["give_gift"] = "otheryou.job.gift",
        ["fish"] = "otheryou.job.fish",
        ["explore_mines"] = "otheryou.job.mining",
        ["start_expedition"] = "otheryou.job.mining",
        ["tend_animals"] = "otheryou.job.animals",
        ["tend_machines"] = "otheryou.job.machines",
        ["go_to_bed"] = "otheryou.job.bed",
        ["use_tool"] = "otheryou.job.tool",
        ["clear_way"] = "otheryou.job.clear",
        ["interact"] = "otheryou.job.interact",
        ["run_routine"] = "otheryou.job.routine",
        ["save_routine"] = "otheryou.job.save-routine",
        ["schedule_routine"] = "otheryou.job.schedule-routine",
        ["set_campaign"] = "otheryou.job.campaign",
    };

    public static string LetterKey(long farmerId, string date) =>
        FormattableString.Invariant($"{LetterPrefix}{farmerId}.{date}");

    /// <summary>Returns the oldest completed morning dates beyond the three most recent.</summary>
    public static IEnumerable<string> ExcessMornings(IEnumerable<string> dates) =>
        dates.Select(date => (Date: date, Day: DayRecordRules.SortKey(date)))
            .Where(entry => entry.Day > 0)
            .OrderByDescending(entry => entry.Day)
            .Skip(3)
            .Select(entry => entry.Date);

    public static bool HasShippingLesson(DailyFacts player, DailyFacts copilot) =>
        player.ShippedValue >= 500 && player.ShippedValue >= 3L * copilot.ShippedValue;

    public static string JobLabel(string job, Func<string, object?, string> translate, Func<string, string>? unknown = null) =>
        JobLabels.TryGetValue(job, out string? key) ? translate(key, null)
            : unknown?.Invoke(job) ?? translate("otheryou.job.unknown", null);

    /// <summary>Compares the recorded days using the caller's translations and names.</summary>
    public static IEnumerable<string> Compare(OtherYouReplay replay, Func<string, object?, string> translate, Func<string, string> villagerName)
    {
        DailyFacts player = replay.Player;
        DailyFacts copilot = replay.Copilot;
        JobEntry<JsonElement>[] jobs = replay.CopilotJobs ?? Array.Empty<JobEntry<JsonElement>>();

        string Pair(string key, long you, long me) => translate(key, new { player = you, copilot = me });
        string Label(string job) => JobLabel(job, translate);

        var mainJobs = jobs.Where(job => job.Outcome is "done" or "partial"
                && job.Job is not ("walk_to" or "go_to_bed") && JobLabels.ContainsKey(job.Job))
            .GroupBy(job => job.Job, StringComparer.OrdinalIgnoreCase)
            .Select(group => new
            {
                Job = group.Key,
                Count = group.Count(),
                Seconds = group.Sum(job => Math.Max(0, (job.RealEnd - job.RealTime).TotalSeconds)),
            })
            .OrderByDescending(group => group.Seconds)
            .ThenByDescending(group => group.Count)
            .Take(3)
            .Select(group => group.Count == 1 ? Label(group.Job)
                : translate("otheryou.job-count", new { job = Label(group.Job), count = group.Count }))
            .ToArray();
        if (mainJobs.Length > 0)
            yield return translate("otheryou.main-jobs", new { jobs = I18n.List(mainJobs, translate) });

        if (player.Control is { } control)
        {
            if (control is { Asked: > 0, Hand: > 0 })
                yield return translate("otheryou.control-both", new { asked = control.Asked, hand = control.Hand });
            else if (control.Asked > 0)
                yield return translate("otheryou.control-asked", new { asked = control.Asked });
            else if (control.Hand > 0)
                yield return translate("otheryou.control-hand", new { hand = control.Hand });
        }

        yield return Pair("otheryou.gold", GoldEarned(player), GoldEarned(copilot));
        if (player.HoldingsChange is long playerHoldings && copilot.HoldingsChange is long copilotHoldings)
            yield return Pair("otheryou.holdings", playerHoldings, copilotHoldings);
        yield return Pair("otheryou.shipping", player.ShippedValue, copilot.ShippedValue);
        if (player.FarmPurchases > 0)
            yield return translate("otheryou.player-bought", new { purchases = Purchases(player, translate) });
        if (copilot.FarmPurchases > 0)
            yield return translate("otheryou.copilot-bought", new { purchases = Purchases(copilot, translate) });

        bool friendshipChanged = false;
        foreach (string name in player.Friendship.Keys.Union(copilot.Friendship.Keys).OrderBy(name => name, StringComparer.Ordinal))
        {
            int you = FriendshipDelta(player.Friendship.GetValueOrDefault(name));
            int me = FriendshipDelta(copilot.Friendship.GetValueOrDefault(name));
            if (you == 0 && me == 0)
                continue;
            friendshipChanged = true;
            yield return translate("otheryou.friendship", new { name = villagerName(name), player = you, copilot = me });
        }
        if (!friendshipChanged)
            yield return translate("otheryou.friendship-none", null);

        var end = player.SkillsAtBed.InOrder().Zip(copilot.SkillsAtBed.InOrder());
        var start = player.SkillsStart.InOrder().Zip(copilot.SkillsStart.InOrder());
        foreach (var (atBed, atStart) in end.Zip(start))
        {
            int you = atBed.First.Xp - atStart.First.Xp;
            int me = atBed.Second.Xp - atStart.Second.Xp;
            if (you != 0 || me != 0)
                yield return translate("otheryou.xp", new
                {
                    skill = translate("otheryou.skill." + atBed.First.Skill, null),
                    player = you,
                    copilot = me,
                });
        }

        MineDepths playerMines = player.MineDepths ?? new MineDepths().Visit(player.DeepestMine);
        MineDepths copilotMines = copilot.MineDepths ?? new MineDepths().Visit(copilot.DeepestMine);
        foreach (var (area, you, me) in new[]
        {
            ("otheryou.mine", playerMines.Mines, copilotMines.Mines),
            ("otheryou.skull-cavern", playerMines.SkullCavern, copilotMines.SkullCavern),
        })
        {
            if (you == 0 && me == 0)
                continue;
            string key = you == 0 ? "otheryou.floor-copilot" : me == 0 ? "otheryou.floor-player" : "otheryou.floor-both";
            yield return translate(key, new { area = translate(area, null), player = you, copilot = me });
        }

        if (playerMines.Quarry || copilotMines.Quarry)
            yield return translate(playerMines.Quarry && copilotMines.Quarry ? "otheryou.quarry-both"
                : playerMines.Quarry ? "otheryou.quarry-player" : "otheryou.quarry-copilot", null);
        yield return translate("otheryou.energy", new
        {
            player = player.EnergyAtBed,
            playerMax = player.MaxEnergy,
            copilot = copilot.EnergyAtBed,
            copilotMax = copilot.MaxEnergy,
        });

        var unfinished = jobs.Where(job => job.Outcome is "failed" or "partial").ToArray();
        if (unfinished.Length > 0)
        {
            yield return translate("otheryou.failed", null);
            foreach (var job in unfinished)
            {
                string outcome = translate(job.Outcome == "partial" ? "otheryou.partial" : "otheryou.not-done", null);
                yield return translate("otheryou.failed-job", new { job = Label(job.Job), outcome });
            }
        }
        else if (replay.CopilotFailed is { Length: > 0 } legacyFailures)
            yield return translate("otheryou.legacy-failures", new { count = legacyFailures.Length });

        yield return translate("otheryou.one-try", null);
    }

    public static string LetterText(OtherYouReplay replay, Func<string, object?, string> translate,
        Func<string, string> villagerName, Func<string, string> formatDate)
    {
        var tokens = new { date = formatDate(replay.Date) };
        string body = translate("otheryou.intro", tokens) + "\n\n" + string.Join("\n", Compare(replay, translate, villagerName));
        if (replay.AnsweredNightScreens)
            body += "\n\n" + translate("otheryou.night", null);
        return DayRecordRules.MailText(body, translate("otheryou.title", tokens));
    }

    internal static string Purchases(DailyFacts facts, Func<string, object?, string> translate)
    {
        if (facts.FarmPurchaseDetails is not { } costs || costs.Total() != facts.FarmPurchases)
            return translate("otheryou.purchase-total", new { gold = facts.FarmPurchases.ToString("N0") });

        return I18n.List(new[]
        {
            (Item: "otheryou.purchase.backpack", Gold: costs.Backpack),
            (Item: "otheryou.purchase.tool", Gold: costs.Tool),
            (Item: "otheryou.purchase.building", Gold: costs.Building),
            (Item: "otheryou.purchase.house", Gold: costs.House),
        }.Where(cost => cost.Gold > 0).Select(cost => translate("otheryou.purchase-item",
            new { item = translate(cost.Item, null), gold = cost.Gold.ToString("N0") })), translate);
    }

    private static long GoldEarned(DailyFacts facts) =>
        (long)facts.MoneyAtBed - facts.MoneyStart + facts.FarmPurchases + facts.ShippedValue;

    private static int FriendshipDelta(FriendshipChange? change) => change == null ? 0 : change.End - change.Start;
}
