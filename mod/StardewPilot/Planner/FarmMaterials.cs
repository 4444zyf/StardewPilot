using System;
using System.Collections.Generic;
using System.Linq;
using StardewPilot.Autopilot;
using StardewPilot.Tools;
using StardewValley;

namespace StardewPilot.Planner;

internal sealed record MissingIngredient(string Id, string Item, long Count);

internal sealed record PlanMaterial(string Id, string Item, int Needed, int Owned, int Craftable, int Missing,
    MissingIngredient[] Ingredients)
{
    public object Describe() => new
    {
        id = Id, item = Item, needed = Needed, owned = Owned, craftable = Craftable, missing = Missing,
        ingredients = Ingredients.Select(i => new { id = i.Id, item = i.Item, count = i.Count }).ToArray(),
    };
}

internal sealed record PlannedCraft(string Output, Crafting.Withdrawal Source);

internal sealed record FarmMaterials(PlanMaterial[] Items, PlannedCraft[] Sources)
{
    public static bool Available(FoundItem found) => found.Place == "backpack"
        || found.Fetchable && found.Location != null && found.Tile is { } tile
            && ChestIds.At(found.Location, tile) is { } box && !box.GetMutex().IsLocked();

    public static FarmMaterials For(FarmPlan plan)
    {
        var needs = plan.Entries.Where(e => e.Kind == EntryKind.Place && e.State == EntryState.Waiting)
            .GroupBy(e => e.Item).ToArray();
        if (needs.Length == 0)
            return new(Array.Empty<PlanMaterial>(), Array.Empty<PlannedCraft>());

        var holdings = ItemFinder.Scan().Where(Available).ToArray();
        var inventory = Crafting.Inventory(Game1.player);
        var remaining = inventory.Select(s => s.Item.Stack).ToArray();
        var items = new List<PlanMaterial>();
        var sources = new List<PlannedCraft>();
        var shortages = new Dictionary<int, CraftingRecipe>();

        void Reserve(int[] used)
        {
            for (int i = 0; i < remaining.Length; i++)
                remaining[i] -= used[i];
        }

        // Set aside completed goods first, then share ingredient stacks across recipe estimates.
        foreach (var need in needs)
        {
            int reserve = need.Count();
            for (int i = 0; i < inventory.Count && reserve > 0; i++)
            {
                if (inventory[i].Item.QualifiedItemId != need.Key)
                    continue;
                int take = Math.Min(reserve, remaining[i]);
                remaining[i] -= take;
                reserve -= take;
            }
        }
        foreach (var need in needs)
        {
            string id = need.Key;
            int needed = need.Count();
            int owned = holdings.Where(s => s.Item.QualifiedItemId == id).Sum(s => s.Item.Stack);
            int shortfall = Math.Max(0, needed - owned);
            int craftable = 0;
            if (shortfall > 0 && Crafting.MatchRecipe(Game1.player, id, out _) is { } recipe
                && CraftOrder.ForQuantity(shortfall, recipe.numberProducedPerCraft) is { } order)
            {
                var stacks = Crafting.Ingredients(recipe, inventory, remaining);
                int batches = CraftMaterials.Available(order, recipe.recipeList, stacks);
                craftable = Math.Min(shortfall, batches * order.UnitsPerBatch);
                var use = CraftMaterials.Plan(new(batches, order.UnitsPerBatch), recipe.recipeList, stacks).Used;
                Reserve(use);
                if (craftable < shortfall)
                    shortages.Add(items.Count, recipe);
                sources.AddRange(Crafting.Withdrawals(inventory, use).Where(w => w.Box != null).Select(w => new PlannedCraft(id, w)));
            }
            items.Add(new(id, ItemRegistry.GetDataOrErrorItem(id).DisplayName, needed, owned, craftable,
                shortfall - craftable, Array.Empty<MissingIngredient>()));
        }

        // Price the remaining batches after reserving every batch that can actually be made.
        foreach (var (index, recipe) in shortages)
        {
            var item = items[index];
            var order = CraftOrder.ForQuantity(item.Missing, recipe.numberProducedPerCraft)!;
            var deficit = CraftMaterials.Plan(order, recipe.recipeList, Crafting.Ingredients(recipe, inventory, remaining));
            Reserve(deficit.Used);
            items[index] = item with
            {
                Ingredients = deficit.Missing.Select(p => new MissingIngredient(p.Key, recipe.getNameFromIndex(p.Key), p.Value)).ToArray(),
            };
        }
        return new(items.ToArray(), sources.ToArray());
    }

    public string MissingText()
    {
        var missing = Items.Where(item => item.Missing > 0).SelectMany(item => item.Ingredients.Length == 0
            ? new[] { new MissingIngredient(item.Id, item.Item, item.Missing) } : item.Ingredients);
        return string.Join(", ", missing.GroupBy(i => i.Id).Select(group =>
            I18n.Get("planner.quantity", new { item = group.First().Item, count = group.Sum(i => i.Count) })));
    }
}
