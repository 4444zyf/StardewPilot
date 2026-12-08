using System;
using System.Collections.Generic;
using System.Linq;

namespace StardewPilot.Tools;

internal sealed record AlmanacWarning(string Key, int Priority, string Line, Action<int>? MarkSubjects = null);

internal static class AlmanacRules
{
    public static AlmanacWarning PlantingWarning(string seed, int today, int closesIn, string line) =>
        new($"seed:{seed}:{today + closesIn}:{closesIn}", closesIn, line);

    public static AlmanacWarning[] Select(IEnumerable<AlmanacWarning> candidates, IReadOnlyDictionary<string, int> shown, int today)
    {
        int slots = Math.Max(0, 3 - shown.Values.Count(day => day == today));
        var selected = new List<AlmanacWarning>(3);
        foreach (var warning in candidates.OrderBy(warning => warning.Priority).ThenBy(warning => warning.Key, StringComparer.Ordinal))
        {
            if (shown.TryGetValue(warning.Key, out int day))
            {
                if (day == today)
                    selected.Add(warning);
            }
            else if (slots > 0)
            {
                slots--;
                selected.Add(warning);
            }
        }
        return selected.ToArray();
    }

    public static int RemainingGrowth(IReadOnlyList<int> phases, int phase, int age, bool regrowing) =>
        regrowing ? Math.Max(0, age) : Math.Max(0, phases.Skip(phase).SkipLast(1).Sum() - age);

    public static bool ShopsClose(bool valley, int start) => valley && start is >= 0 and < 1900;
}
