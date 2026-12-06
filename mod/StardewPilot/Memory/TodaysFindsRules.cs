using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace StardewPilot.Memory;

internal sealed record ForageCount(string Map, string Item, int Count);
internal sealed record ForageMap(string Map, ForageCount[] Items);

internal sealed record ForageAccess(bool Bus, bool Boat, bool Woods, bool IslandNorth, bool IslandWest, bool IslandCove, bool IslandResort)
{
    public bool Allows(string map) => map switch
    {
        "Desert" => Bus,
        "Woods" => Woods,
        "IslandNorth" => Boat && IslandNorth,
        "IslandWest" => Boat && IslandWest,
        "IslandNorthCave1" => Boat && IslandNorth && IslandCove,
        "IslandSouthEast" or "IslandSouthEastCave" => Boat && IslandResort,
        _ => !map.StartsWith("Island", StringComparison.Ordinal) || Boat,
    };
}

internal static class TodaysFindsRules
{
    public const int LetterMapLimit = 6;

    public static T[] CartStock<T>(T[]? stock, bool forLetter, Func<T, bool> relevant) =>
        stock == null ? Array.Empty<T>() : forLetter ? stock.Where(relevant).ToArray() : stock;

    public static ForageMap[] CountForage(IEnumerable<ForageCount> stacks) => stacks
        .GroupBy(stack => stack.Map, StringComparer.Ordinal)
        .Select(map => new ForageMap(map.Key, map.GroupBy(stack => stack.Item, StringComparer.Ordinal)
            .Select(item => new ForageCount(map.Key, item.Key, item.Sum(stack => stack.Count)))
            .OrderBy(item => item.Item, StringComparer.Ordinal).ToArray()))
        .OrderByDescending(map => map.Items.Sum(item => item.Count))
        .ThenBy(map => map.Map, StringComparer.Ordinal).ToArray();

    public static (ForageMap[] Maps, int More) ForLetter(ForageMap[] maps) =>
        (maps.Take(LetterMapLimit).ToArray(), Math.Max(0, maps.Length - LetterMapLimit));

    public static HashSet<string> Reachable(string start, Func<string, IEnumerable<string>> exits, Func<string, bool> allowed)
    {
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { start };
        var pending = new Queue<string>();
        pending.Enqueue(start);
        while (pending.TryDequeue(out string? map))
            foreach (string next in exits(map))
                if (allowed(next) && visited.Add(next))
                    pending.Enqueue(next);
        return visited;
    }

    // Top-level shop item conditions have no scoped RNG, even inside ANY or ALL.
    public static bool HasUnseededCondition(string? condition) =>
        condition != null && Regex.IsMatch(condition, @"\bRANDOM\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}
