using System;
using System.Collections.Generic;
using System.Linq;

namespace StardewPilot.Apprentice.Model;

/// <summary>A backpack slot, as the planner sees it.</summary>
public sealed class PackItem
{
    public int Slot;
    public string Id = "";
    public string Name = "";
    public int Category;
    public int Stack;
    public bool IsTool;
}

/// <summary>A chest or fridge the player stores things in, with what it holds.</summary>
public sealed class Box
{
    /// <summary>Index in the caller's list, so the plan can point back at the real chest.</summary>
    public int Index;
    public string Map = "";
    public int X, Y;
    public bool IsFridge;

    /// <summary>One entry per stack: item id, category and count.</summary>
    public List<(string id, int category, int count)> Stacks = new();
}

/// <summary>Where one backpack item goes, or why it stays.</summary>
public sealed class PutAwayStep
{
    public PackItem Item = null!;

    /// <summary>The chest, or null when the item stays.</summary>
    public Box? To;

    /// <summary>"same item" or "same kind" when it goes; why it stays otherwise.</summary>
    public string Why = "";
}

/// <summary>
/// "Put my things away", planned the way the player already sorts: an item goes to the chest that holds most of it,
/// else to the chest that holds most stacks of its kind. Pure, so it is tested without the game.
/// </summary>
public static class PutAwayPlan
{
    /// <summary>The toolbar row: the first twelve backpack slots.</summary>
    public const int ToolbarSlots = 12;

    /// <summary>Stacks of a kind a chest must hold before new items of that kind go there.</summary>
    public const int MinKindStacks = 2;

    public const string Stays_NoChest = "no chest holds this kind of item yet";
    public const string Stays_Toolbar = "in the toolbar row";
    public const string Stays_InHand = "in your hand";
    public const string Stays_Tool = "a tool";
    public const string Stays_NotAsked = "not asked for";

    /// <summary>Categories that say nothing about where an item belongs: none, and litter.</summary>
    private static bool CountsAsKind(int category) => category != 0 && category != -999;

    public static List<PutAwayStep> Plan(IEnumerable<PackItem> pack, List<Box> boxes, bool includeToolbar, int handSlot, Func<PackItem, bool>? only = null)
    {
        var steps = new List<PutAwayStep>();
        foreach (PackItem item in pack.OrderBy(i => i.Slot))
        {
            string? stays =
                item.IsTool ? Stays_Tool :
                item.Slot == handSlot ? Stays_InHand :
                !includeToolbar && item.Slot < ToolbarSlots ? Stays_Toolbar :
                only != null && !only(item) ? Stays_NotAsked :
                null;
            if (stays != null)
            {
                steps.Add(new PutAwayStep { Item = item, Why = stays });
                continue;
            }
            steps.Add(Home(item, boxes));
        }
        return steps;
    }

    /// <summary>The chest for one item: the most of the same item (by count), else the most stacks of its kind (at least two).</summary>
    public static PutAwayStep Home(PackItem item, List<Box> boxes)
    {
        return Homes(item, boxes).FirstOrDefault() ?? new PutAwayStep { Item = item, Why = Stays_NoChest };
    }

    public static IEnumerable<PutAwayStep> Homes(PackItem item, IEnumerable<Box> boxes) =>
        boxes.Select(box => (box, match: Match(box, item.Id, item.Category)))
            .Where(x => IsHome(x.match))
            .OrderByDescending(x => x.match.same)
            .ThenByDescending(x => x.match.same == 0 ? x.match.kind : 0)
            .ThenBy(x => x.box.Index)
            .Select(x => new PutAwayStep { Item = item, To = x.box, Why = x.match.same > 0 ? "same item" : "same kind" });

    public static IEnumerable<Box> OverflowBoxes(IEnumerable<Box> boxes) => boxes.Where(box => !box.IsFridge);

    public static bool CanStore(Box box, string id, int category) => !box.IsFridge || IsHome(Match(box, id, category));

    private static (int same, int kind) Match(Box box, string id, int category) =>
        (box.Stacks.Where(s => s.id == id).Sum(s => s.count),
            CountsAsKind(category) ? box.Stacks.Count(s => s.category == category) : 0);

    private static bool IsHome((int same, int kind) match) => match.same > 0 || match.kind >= MinKindStacks;

    /// <summary>The chests to visit, grouped by map: the current map first, then the farm, the farmhouse, then the rest by name.</summary>
    public static List<IGrouping<string, PutAwayStep>> ByMap(List<PutAwayStep> steps, string currentMap) =>
        steps.Where(s => s.To != null).GroupBy(s => s.To!.Map)
            .OrderBy(g => g.Key == currentMap ? 0 : g.Key == "Farm" ? 1 : g.Key == "FarmHouse" ? 2 : 3)
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .ToList();
}
