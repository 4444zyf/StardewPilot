using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace StardewPilot.Memory;

/// <summary>One job that failed or only partly worked in self-play, as kept in the day record.</summary>
public sealed class TroubleEntry
{
    public string Date { get; set; } = "";
    public string Time { get; set; } = "";
    public string Job { get; set; } = "";
    public string Place { get; set; } = "";
    public string Summary { get; set; } = "";
    public List<string> BlockedBy { get; set; } = new();

    /// <summary>The failure happened on a festival day (closed maps, crowds): not evidence about ordinary days.</summary>
    public bool Festival { get; set; }
    public bool FullBackpackStop { get; set; }
    public bool EarlyBed { get; set; }
}

/// <summary>A cause that keeps coming back, for the copilot to learn from.</summary>
public sealed record TroubleCause(string Cause, int Failures, int Days, string Example);

/// <summary>
/// Turns the failed jobs of the last days into the causes that repeat: the same tree in the way, the same chickens,
/// a full backpack. Pure code, no game, so it can be tested anywhere. The copilot reads the result every morning and
/// writes its own lessons from it (write_lessons).
/// </summary>
public static class Trouble
{
    private static readonly Regex Health = new(@" \(health [0-9.]+\)", RegexOptions.Compiled);
    private static readonly Regex At = new(@" at \(-?\d+,-?\d+\)$", RegexOptions.Compiled);
    private static readonly Regex Digits = new(@"\d+", RegexOptions.Compiled);

    /// <summary>The causes seen in more than one failed job, most frequent first.</summary>
    public static List<TroubleCause> Digest(IEnumerable<TroubleEntry> entries, int max = 8)
    {
        var byCause = new Dictionary<string, (int failures, HashSet<string> days, string example)>();
        foreach (TroubleEntry e in entries)
        {
            foreach (string cause in Causes(e).Distinct())
            {
                var cur = byCause.TryGetValue(cause, out var c) ? c : (0, new HashSet<string>(), $"{e.Date} {e.Time} {e.Job}: {Short(e.Summary)}");
                cur.Item1++;
                cur.Item2.Add(e.Date);
                byCause[cause] = cur;
            }
        }
        return byCause
            .Where(kv => kv.Value.failures >= 2)
            .Select(kv => new TroubleCause(kv.Key, kv.Value.failures, kv.Value.days.Count, kv.Value.example))
            .OrderByDescending(t => t.Days).ThenByDescending(t => t.Failures).ThenBy(t => t.Cause, StringComparer.Ordinal)
            .Take(max)
            .ToList();
    }

    /// <summary>
    /// What a failure was about. Things that stay put keep their tile ("a tree at (72,16) in Farm"); animals and villagers
    /// move, so they count by name. Failures with nothing in the way count by kind.
    /// </summary>
    public static IEnumerable<string> Causes(TroubleEntry e)
    {
        if (e.EarlyBed)
        {
            yield return "went to bed early after two refusals";
            yield break;
        }
        if (e.FullBackpackStop)
        {
            yield return $"the backpack was full during {e.Job}";
            yield break;
        }
        string where = (e.Place.Length > 0 ? $" in {e.Place}" : "") + (e.Festival ? " on a festival day" : "");
        foreach (string raw in e.BlockedBy)
        {
            string thing = Health.Replace(raw.Trim(), "");
            if (thing.StartsWith("an animal", StringComparison.Ordinal) || thing.StartsWith("a villager", StringComparison.Ordinal))
                yield return At.Replace(thing, "") + where;
            else if (!thing.StartsWith("a wall", StringComparison.Ordinal) && !thing.StartsWith("part of the map", StringComparison.Ordinal))
                yield return thing + where;
        }
        if (e.BlockedBy.Count > 0)
            yield break;
        string s = e.Summary;
        if (s.Contains("No progress for", StringComparison.Ordinal))
            yield return "the farmer got stuck (no progress)" + where;
        else if (s.Contains("backpack is full", StringComparison.OrdinalIgnoreCase))
            yield return $"the backpack was full during {e.Job}";
        else if (s.Contains("cutscene or festival", StringComparison.Ordinal))
            yield return "a cutscene or festival interrupted a job";
        else if (s.Length > 0 && !s.EndsWith("finished with problems.", StringComparison.Ordinal))
            yield return $"{e.Job}: {Digits.Replace(Short(s), "#")}";
    }

    private static string Short(string s) => s.Length <= 90 ? s : s[..87] + "...";
}
