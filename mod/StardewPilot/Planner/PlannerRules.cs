using System;
using System.Collections.Generic;
using System.Linq;

namespace StardewPilot.Planner;

internal sealed record CraftOrder(int Batches, int UnitsPerBatch)
{
    public int Units => this.Batches * this.UnitsPerBatch;

    public static CraftOrder? ForQuantity(int requested, int unitsPerBatch)
    {
        if (requested <= 0 || unitsPerBatch <= 0)
            return null;
        int batches = (requested - 1) / unitsPerBatch + 1;
        return (long)batches * unitsPerBatch <= int.MaxValue ? new(batches, unitsPerBatch) : null;
    }

    // The crafting menu records units produced, and only updates recipes the farmer already knows.
    public int? CountAfter(int? previous, int completedBatches) =>
        previous + completedBatches * this.UnitsPerBatch;
}

internal sealed record IngredientStack(int Count, IReadOnlyList<string> Matches);
internal sealed record MaterialPlan(int[] Used, IReadOnlyDictionary<string, long> Missing);

internal static class CraftMaterials
{
    public static int Available(CraftOrder order, IEnumerable<KeyValuePair<string, int>> ingredients,
        IReadOnlyList<IngredientStack> stacks)
    {
        int low = 0;
        int high = order.Batches;
        while (low < high)
        {
            int mid = low + (high - low - 1) / 2 + 1;
            if (Plan(new(mid, order.UnitsPerBatch), ingredients, stacks).Missing.Count == 0)
                low = mid;
            else
                high = mid - 1;
        }
        return low;
    }

    // Stacks are ordered backpack first, then by chest. Reserve each unit at most once, even if
    // it matches both a specific ingredient and a category in the same recipe.
    public static MaterialPlan Plan(CraftOrder order, IEnumerable<KeyValuePair<string, int>> ingredients, IReadOnlyList<IngredientStack> stacks)
    {
        int[] used = new int[stacks.Count];
        var missing = new Dictionary<string, long>();
        foreach (var ingredient in ingredients)
        {
            long needed = (long)ingredient.Value * order.Batches;
            for (int i = 0; i < stacks.Count && needed > 0; i++)
            {
                if (!stacks[i].Matches.Contains(ingredient.Key))
                    continue;
                int take = (int)Math.Min(needed, stacks[i].Count - used[i]);
                used[i] += take;
                needed -= take;
            }
            if (needed > 0)
                missing.Add(ingredient.Key, needed);
        }
        return new(used, missing);
    }
}

internal sealed record PlanGhost(string ItemId, int X, int Y, bool Blocked);

internal enum GhostError { None, Item, Tile, Duplicate }

internal static class PlanGhostRules
{
    public static GhostError Validate(IEnumerable<PlanGhost> ghosts, int width, int height, Func<string, bool> isKnown, bool allowTileMarkers = false)
    {
        var tiles = new HashSet<(int X, int Y)>();
        foreach (PlanGhost ghost in ghosts)
        {
            if (!(allowTileMarkers && ghost.ItemId.Length == 0) && (string.IsNullOrWhiteSpace(ghost.ItemId) || !isKnown(ghost.ItemId)))
                return GhostError.Item;
            if (ghost.X < 0 || ghost.X >= width || ghost.Y < 0 || ghost.Y >= height)
                return GhostError.Tile;
            if (!tiles.Add((ghost.X, ghost.Y)))
                return GhostError.Duplicate;
        }
        return GhostError.None;
    }
}
