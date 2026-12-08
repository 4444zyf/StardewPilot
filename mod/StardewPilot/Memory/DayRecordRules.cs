using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace StardewPilot.Memory;

public static class DayRecordRules
{
    public static bool IsGatheringJob(string job) =>
        job is "fish" or "harvest_crops" or "collect_forage" or "tend_animals" or "explore_mines" or "start_expedition";

    public static int CountBackpackStops(IEnumerable<TroubleEntry> troubles) =>
        troubles.Count(t => IsGatheringJob(t.Job)
            && (t.FullBackpackStop || t.Summary.Contains("backpack is full", StringComparison.OrdinalIgnoreCase)));

    private const int LargeBackpackPrice = 2000;
    private const int DeluxeBackpackPrice = 10000;

    public static int? BackpackPrice(int slots) => slots switch
    {
        12 => LargeBackpackPrice,
        24 => DeluxeBackpackPrice,
        _ => null,
    };

    public static int BackpackGoldBetween(int before, int after) =>
        (before <= 12 && after >= 24 ? LargeBackpackPrice : 0)
        + (before <= 24 && after >= 36 ? DeluxeBackpackPrice : 0);

    public static bool RefuseBed(int time, int earliest, float stamina, int maxStamina, int refusals) =>
        time < earliest && stamina >= maxStamina / 4f && refusals < 2;

    public static int EarliestBed(int configured, bool winter, bool farmNeedsWater) =>
        winter && !farmNeedsWater ? Math.Min(configured, 1600) : configured;

    public static bool StorageTripFits(int tiles, float pixelsPerFrame, int millisecondsPerTenMinutes, int minutesLeft)
    {
        double milliseconds = tiles * 64 * (1000d / 60) / Math.Max(1, pixelsPerFrame);
        double minutes = 10 + Math.Ceiling(milliseconds * 1.5 / millisecondsPerTenMinutes) * 10;
        return minutes < minutesLeft;
    }

    public const string MorningLetterPrefix = "StardewPilot.Day.";

    public static string MorningLetterKey(long farmerId, string date) =>
        FormattableString.Invariant($"{MorningLetterPrefix}{farmerId}.{date}");

    public static bool ShouldDeliverMorningLetter(bool enabled, int selfPlayJobs, bool received, bool hasReceipt,
        bool campaignNews = false, bool relevantCart = false) =>
        enabled && (selfPlayJobs > 0 || campaignNews || relevantCart) && !received && !hasReceipt;

    public static string MailText(string body, string title) =>
        EscapeMail(body) + "[#]" + EscapeMail(title).Replace('^', ' ');

    private static string EscapeMail(string text) =>
        Regex.Replace(text.Replace("\r\n", "\n"), @"[\^@%\[\]{}¦<=>$\\`+\x00-\x09\x0B-\x1F\x7F]", " ")
            .Replace('\r', ' ').Replace('\n', '^');

    public static string Shorten(string text, int max)
    {
        int[] characters = StringInfo.ParseCombiningCharacters(text);
        return characters.Length <= max ? text : text[..characters[max - 1]].TrimEnd() + "…";
    }

    public static int DayNumber(int year, int season, int day) => (year - 1) * 112 + season * 28 + day;

    public static bool IsPriorDate(string date, string today)
    {
        int day = SortKey(date);
        return day > 0 && day < SortKey(today);
    }

    public static IEnumerable<string> PriorDates(IEnumerable<string> dates, string today)
    {
        int cutoff = SortKey(today);
        return dates.Select(date => (date, day: SortKey(date)))
            .Where(entry => entry.day > 0 && entry.day < cutoff)
            .OrderByDescending(entry => entry.day)
            .Select(entry => entry.date);
    }

    public static int SortKey(string date)
    {
        var match = Regex.Match(date, @"^Y(\d+)-(spring|summer|fall|winter)-(\d+)$");
        if (!match.Success || !int.TryParse(match.Groups[1].Value, out int year) || year < 1 || year > int.MaxValue / 112
            || !int.TryParse(match.Groups[3].Value, out int day) || day is < 1 or > 28)
            return 0;
        int season = Array.IndexOf(new[] { "spring", "summer", "fall", "winter" }, match.Groups[2].Value);
        return DayNumber(year, season, day);
    }

    public static string DateKey(int dayNumber)
    {
        int index = dayNumber - 1;
        string season = new[] { "spring", "summer", "fall", "winter" }[index / 28 % 4];
        return $"Y{index / 112 + 1}-{season}-{index % 28 + 1:00}";
    }
}
