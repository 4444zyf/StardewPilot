using System;
using System.Collections.Generic;
using System.Linq;

namespace StardewPilot.Memory;

internal sealed record ForecastGold(int Low, int Expected, int High);
internal sealed record DayForecast(string Date, int Time, ForecastGold Gold, string[] Jobs, string Risk,
    string? NotScored = null, ForecastScore? Score = null);
internal sealed record ForecastScore(long Actual, bool Inside, long Error, Dictionary<string, bool> JobsDone);
internal sealed record ForecastRecord(int Count, int Inside, double MedianError, double MedianWidth);

internal static class ForecastRules
{
    public static readonly string[] JobNames =
    {
        "walk_to", "water_crops", "harvest_crops", "plant_seeds", "collect_forage", "buy_items", "buy_backpack", "buy_mermaid_pendant",
        "craft_items", "donate_to_bundle", "ship_items", "store_in_chest", "put_things_away", "take_from_chest",
        "talk_to", "give_gift", "fish", "explore_mines", "start_expedition", "tend_animals", "tend_machines", "go_to_bed",
        "use_tool", "clear_way", "interact", "run_routine", "build_plan",
    };

    public static string? WritePlan(Action writePlan, Func<DayForecast?> readForecast, Action<DayForecast> writeForecast,
        bool enabled, bool selfPlay, bool afterFirstJob, Func<DayForecast>? readProposal)
    {
        writePlan();
        if (!enabled || readProposal == null)
            return null;
        if (readForecast() != null)
            return "Kept the first forecast for today.";
        if (!selfPlay)
            return "Forecast skipped: self-play is off.";

        DayForecast forecast;
        try { forecast = readProposal(); }
        catch (FormatException ex) { return "Forecast refused: " + ex.Message; }
        if (Validate(forecast.Gold, forecast.Jobs, forecast.Risk) is { } reason)
            return "Forecast refused: " + reason;
        if (afterFirstJob)
            forecast = forecast with { NotScored = "Submitted after the first job." };
        writeForecast(forecast);
        return forecast.NotScored == null ? "Forecast accepted." : "Forecast kept but not scored: " + forecast.NotScored;
    }

    public static string? Validate(ForecastGold gold, string[] jobs, string risk)
    {
        if (gold.Low > gold.Expected || gold.Expected > gold.High)
            return "Require low ≤ expected ≤ high.";
        if ((long)gold.High - gold.Low > Math.Max(1500L, Math.Abs((long)gold.Expected)))
            return "The range is wider than max(1500g, abs(expected)).";
        if (jobs.Any(job => !JobNames.Contains(job, StringComparer.Ordinal)))
            return "Use only the listed job tool names.";
        return string.IsNullOrWhiteSpace(risk) || risk.Length > 240 || risk.Contains('\n') || risk.Contains('\r')
            ? "Give one short sentence about the most likely risk." : null;
    }

    public static DayForecast Finish(DayForecast forecast, DailyFacts facts, bool selfPlayAtEnd, IReadOnlyDictionary<string, bool> lastJobs)
    {
        if (forecast.NotScored != null || forecast.Score != null || !facts.Committed)
            return forecast;
        if (!selfPlayAtEnd || facts.Control is not { Hand: 0, Asked: 0 })
            return forecast with { NotScored = "The copilot did not control the entire day." };

        long actual = (long)facts.MoneyAtBed - facts.MoneyStart + facts.ShippedValue;
        ForecastGold gold = forecast.Gold;
        return forecast with
        {
            Score = new ForecastScore(actual, actual >= gold.Low && actual <= gold.High, gold.Expected - actual,
                forecast.Jobs.Distinct().ToDictionary(job => job, job => lastJobs.TryGetValue(job, out bool done) && done)),
        };
    }

    public static ForecastRecord? Record(IEnumerable<DayForecast> days)
    {
        var scored = days.Where(day => day.Score != null).OrderByDescending(day => DayRecordRules.SortKey(day.Date)).Take(14).ToArray();
        return scored.Length == 0 ? null : new(scored.Length, scored.Count(day => day.Score!.Inside),
            Median(scored.Select(day => day.Score!.Error)), Median(scored.Select(day => (long)day.Gold.High - day.Gold.Low)));
    }

    private static double Median(IEnumerable<long> values)
    {
        long[] sorted = values.OrderBy(value => value).ToArray();
        return (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2d;
    }

    public static string RecordLine(ForecastRecord record) =>
        I18n.Get("forecast.record", new
        {
            count = record.Count, inside = record.Inside, width = Math.Round(record.MedianWidth, MidpointRounding.AwayFromZero).ToString("N0"),
            bias = record.MedianError == 0 ? I18n.Get("forecast.even")
                : I18n.Get(record.MedianError > 0 ? "forecast.high" : "forecast.low", new { gold = Math.Abs(record.MedianError).ToString("N0") }),
        });

    public static string? SeedLine(bool enabled, Func<ForecastRecord?> readRecord) =>
        enabled && readRecord() is { Count: >= 3 } record ? RecordLine(record) : null;

    public static string? MorningLine(bool enabled, Func<DayForecast?> readDay, Func<ForecastRecord?> readRecord) =>
        enabled && readDay() is { Score: not null } day && readRecord() is { } record ? LetterLine(day, record) : null;

    public static string LetterLine(DayForecast day, ForecastRecord record) =>
        I18n.Get("forecast.letter", new { low = day.Gold.Low.ToString("N0"), high = day.Gold.High.ToString("N0"), actual = day.Score!.Actual.ToString("N0"), record = RecordLine(record) });

    public static bool FitsLetter(string line, IEnumerable<string> existing) =>
        line.Length + 1 + existing.Sum(text => text.Length + 1) <= 640;
}
