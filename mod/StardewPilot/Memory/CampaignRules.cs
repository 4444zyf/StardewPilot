using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace StardewPilot.Memory;

internal sealed record CampaignTarget(string Kind, string Subject, int Amount, int? Deadline = null);
internal sealed record CampaignEntry(CampaignTarget Target, bool DonateAllowed, int HighWater, int[]? CompletedBundles = null,
    Guid Id = default);
internal sealed record CampaignMilestone(CampaignTarget Target, int Value, bool Completed, string? Bundle = null, int? BundleIndex = null);
internal sealed record GoldSample(int Day, int Gold);
internal sealed record CampaignPace(int DaysLeft, long Remaining, long? GoldPerDayNeeded, decimal? GoldPerDayAverage, int SampleDays);

internal sealed class CampaignState
{
    public List<CampaignEntry> Active { get; init; } = new();
    public List<GoldSample> Gold { get; init; } = new();
    public Dictionary<int, List<CampaignMilestone>> Milestones { get; init; } = new();

    public string Serialize() => JsonSerializer.Serialize(this);

    public static CampaignState Read(string data)
    {
        if (string.IsNullOrWhiteSpace(data))
            return new();
        try
        {
            if (JsonNode.Parse(data) is not JsonObject root)
                return new();
            static void DropUnknown(JsonArray entries)
            {
                for (int i = entries.Count - 1; i >= 0; i--)
                    if (entries[i] is JsonObject entry && entry["Target"] is JsonObject target
                        && target["Kind"] is JsonValue value && value.TryGetValue(out string? kind)
                        && !CampaignRules.KnownKind(kind))
                        entries.RemoveAt(i);
            }
            if (root["Active"] is JsonArray active)
                DropUnknown(active);
            if (root["Milestones"] is JsonObject milestones)
                foreach (var (_, day) in milestones)
                    if (day is JsonArray entries)
                        DropUnknown(entries);
            CampaignState? state = root.Deserialize<CampaignState>();
            if (state?.Active == null || state.Gold == null || state.Milestones == null
                || state.Active.Count > CampaignRules.Maximum
                || state.Active.Any(e => e?.Target == null || e.Target.Subject == null ||
                    !CampaignRules.ValidTarget(e.Target.Kind, e.Target.Amount, e.Target.Deadline)))
                return new();
            for (int i = 0; i < state.Active.Count; i++)
            {
                CampaignEntry entry = state.Active[i];
                // Older approvals could have been copied from a global setting.
                if (entry.Id == Guid.Empty && entry.DonateAllowed)
                    state.Active[i] = entry with { DonateAllowed = false };
            }
            return state;
        }
        catch (JsonException) { return new(); }
    }
}

internal static class CampaignRules
{
    public static bool AddMilestone(List<CampaignMilestone> day, CampaignMilestone notice)
    {
        if (notice.Bundle != null && day.Any(previous =>
            previous.Bundle != null && (previous.BundleIndex is int index && notice.BundleIndex is int nextIndex
                ? index == nextIndex
                : previous.Bundle == notice.Bundle)))
            return false;
        day.Add(notice);
        return true;
    }

    public static int ClaimItems(int[] remaining, int required, Func<int, bool> matches)
    {
        int claimed = 0;
        for (int i = 0; i < remaining.Length && claimed < required; i++)
        {
            if (remaining[i] == 0 || !matches(i))
                continue;
            int take = Math.Min(required - claimed, remaining[i]);
            remaining[i] -= take;
            claimed += take;
        }
        return claimed;
    }

    public const int Maximum = 3;
    public const int PointsPerHeart = 250;
    public const int MaximumHearts = 14;

    public static bool KnownKind(string? kind) => kind is "bundles" or "friendship" or "money" or "skill" or "mines" or "marriage";

    public static bool ValidTarget(string kind, int amount, int? deadline, int friendshipCap = MaximumHearts) => kind switch
    {
        "bundles" => amount == 0 && deadline == null,
        "marriage" => amount == 0 && (deadline == null || deadline > 0),
        "friendship" => amount >= 1 && amount <= Math.Min(friendshipCap, MaximumHearts) && (deadline == null || deadline > 0),
        "money" => amount > 0 && deadline > 0,
        "skill" => amount is >= 1 and <= 10 && deadline == null,
        "mines" => amount is >= 1 and <= 120 && deadline == null,
        _ => false,
    };

    public static bool StoreDonationApproval(bool alreadyApproved, bool? playerAnswer) =>
        playerAnswer ?? alreadyApproved;

    public static bool SameDonationCampaign(CampaignEntry? expected, CampaignEntry? current) =>
        expected == null ? current == null
            : current != null && expected.Id == current.Id && expected.Target == current.Target;

    public static int? ParseDate(string? input)
    {
        string normalized = input?.Trim().ToLowerInvariant() ?? "";
        int day = normalized.StartsWith('y') ? DayRecordRules.SortKey("Y" + normalized[1..]) : 0;
        return day > 0 ? day : null;
    }

    public static double Progress(int current, int target) => target > 0 ? Math.Clamp((double)current / target, 0, 1) : 0;

    public static CampaignPace Pace(int current, int target, int today, int deadline, IReadOnlyList<GoldSample>? gold = null)
    {
        int days = deadline - today + 1;
        long remaining = Math.Max(0L, (long)target - current);
        var latest = gold?.FirstOrDefault(s => s.Day == today);
        var prior = gold?.Where(s => s.Day >= today - 7 && s.Day < today).MinBy(s => s.Day);
        int sampleDays = prior == null || latest == null ? 0 : today - prior.Day;
        return new(days, remaining,
            gold == null || days <= 0 ? null : (remaining + days - 1) / days,
            sampleDays == 0 ? null : Math.Round(((decimal)latest!.Gold - prior!.Gold) / sampleDays, 1),
            sampleDays);
    }

    public static (int? ClosesIn, int? NextIn) SeasonalWindow(IReadOnlyCollection<int> seasons, int season, int today, int growthDays)
    {
        if (seasons.Count == 4)
            return (null, 0);

        int DaysLeft(int from, int day)
        {
            int days = 28 - day;
            for (int next = (from + 1) % 4; seasons.Contains(next); next = (next + 1) % 4)
                days += 28;
            return days - growthDays;
        }

        if (seasons.Contains(season))
        {
            int closes = DaysLeft(season, today);
            if (closes >= 0)
                return (closes, 0);
        }
        for (int offset = 1; offset <= 4; offset++)
        {
            int next = (season + offset) % 4;
            if (seasons.Contains(next) && DaysLeft(next, 1) >= 0)
                return (null, offset * 28 - today + 1);
        }
        return (null, null);
    }

    public static bool ClosesSoon(int? daysLeft, bool alreadyOwned = false) =>
        !alreadyOwned && daysLeft is >= 0 and <= 3;

    public static int ForecastHarvestCount(int daysToHarvest, int daysAvailable, int regrowDays, int minimumYield)
    {
        if (daysToHarvest < 0 || daysToHarvest > daysAvailable)
            return 0;
        int harvests = 1 + (regrowDays > 0 ? (daysAvailable - daysToHarvest) / regrowDays : 0);
        return harvests * Math.Max(1, minimumYield);
    }

    public static int? NextNeededSource(int required, int owned, int plantedHarvest, int? nextSourceDay, bool isPlantingDate)
    {
        if (owned + plantedHarvest >= required)
            return null;
        // The forecast is a minimum yield. More can come from the same plants before another sowing.
        return isPlantingDate && plantedHarvest > 0 ? null : nextSourceDay;
    }

    // A null option date means it may be available now. Require only as many options as the bundle needs.
    public static int? EarliestRequiredOption(int slots, IEnumerable<int?> optionDates) =>
        optionDates.OrderBy(date => date ?? 0).ElementAtOrDefault(slots - 1);

    public static bool NeedsNextYear(int today, int nextDay) =>
        (today - 1) / 112 < (nextDay - 1) / 112;
}
