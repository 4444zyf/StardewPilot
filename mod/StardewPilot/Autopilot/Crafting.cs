using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewPilot.Planner;
using StardewPilot.Tools;
using StardewValley;
using StardewValley.Inventories;
using StardewValley.Objects;

namespace StardewPilot.Autopilot;

internal static class Crafting
{
    internal sealed record Source(IInventory Items, string Name, Point? ChestTile, Chest? Box = null);
    internal sealed record Stack(Source Source, int Slot, Item Item);
    internal sealed record CraftedItem(string Id, string Name, int Count);
    internal sealed record Withdrawal(string Id, string Name, string From, Point? ChestTile, int Quality, int Count, Chest? Box);

    private static IEnumerable<Source> FarmChests()
    {
        if (Context.IsMultiplayer || Context.IsSplitScreen || Game1.getFarm() is not { } farm)
            yield break;
        foreach (var pair in farm.objects.Pairs.OrderBy(p => p.Key.Y).ThenBy(p => p.Key.X))
        {
            if (pair.Value is Chest chest && ItemFinder.IsStorageChest(chest)
                && chest.SpecialChestType != Chest.SpecialChestTypes.JunimoChest && !chest.GetMutex().IsLocked())
            {
                yield return new(chest.GetItemsForPlayer(), chest.DisplayName, pair.Key.ToPoint(), chest);
            }
        }
    }

    public static List<Item> FarmChestItems() =>
        FarmChests().SelectMany(chest => chest.Items).Where(item => item != null).ToList();

    public static IEnumerable Run(JobContext ctx, ModConfig config, IModHelper helper, string query, int count,
        Func<Withdrawal[], bool>? approved = null, Action<Withdrawal[], CraftedItem[]>? completed = null, Action? beforeCraft = null,
        Func<Chest, string, int, int>? chestLimit = null)
    {
        if (Context.IsMultiplayer || Context.IsSplitScreen)
            throw JobContext.Fail(I18n.Get("planner.single-player"));

        Farmer farmer = Game1.player;
        CraftingRecipe recipe = FindRecipe(farmer, query);
        if (CraftOrder.ForQuantity(count, recipe.numberProducedPerCraft) is not { } order)
            throw JobContext.Fail(I18n.Get("planner.craft-count"));

        var (stacks, used, withdrawals) = Plan(recipe, order, farmer, chestLimit);
        foreach (Withdrawal withdrawal in withdrawals)
            HolidayChecks.RequireUnprotected(config, withdrawal.Id, "Craft");
        List<Item> output = PrepareOutput(recipe, order, farmer, stacks, used);
        Withdrawal[] chestUse = withdrawals.Where(w => w.ChestTile != null).ToArray();
        if (chestUse.Length > 0 && approved?.Invoke(chestUse) != true)
        {
            bool yes = false;
            string question = I18n.Get("planner.ask-craft", new
            {
                item = recipe.DisplayName,
                count = order.Units,
                materials = DescribeChests(chestUse),
            });
            foreach (object? tick in Confirm.Ask(ctx, config, helper, Permission.OthersProperty, question, answer => yes = answer))
                yield return tick;
            if (!yes)
                throw JobContext.Fail(I18n.Get("planner.craft-declined"));

            (stacks, used, withdrawals) = Plan(recipe, order, farmer, chestLimit);
            if (!withdrawals.Where(w => w.ChestTile != null).SequenceEqual(chestUse))
                throw JobContext.Fail(I18n.Get("planner.materials-changed"));
            CheckRoom(output, farmer, stacks, used);
        }

        beforeCraft?.Invoke();
        // The single-player job takes no ticks between its last inventory check and the craft.
        for (int i = 0; i < stacks.Count; i++)
        {
            if (used[i] > 0)
            {
                Stack stack = stacks[i];
                stack.Source.Items[stack.Slot] = stack.Item.ConsumeStack(used[i]);
            }
        }
        foreach (Source source in stacks.Where((_, i) => used[i] > 0)
                     .Select(stack => stack.Source).Distinct().Where(source => source.ChestTile != null))
            source.Items.RemoveEmptySlots();

        var crafted = output.GroupBy(item => item.QualifiedItemId)
            .Select(group => new CraftedItem(group.Key, group.First().DisplayName, group.Sum(item => item.Stack)))
            .ToArray();
        foreach (Item item in output)
        {
            farmer.NotifyQuests(quest => quest.OnRecipeCrafted(recipe, item));
            int? previous = farmer.craftingRecipes.TryGetValue(recipe.name, out int total) ? total : null;
            if (order.CountAfter(previous, completedBatches: 1) is int updated)
                farmer.craftingRecipes[recipe.name] = updated;
            Game1.stats.checkForCraftingAchievements();
            farmer.addItemToInventory(item);
        }
        Game1.playSound("coin");
        if (completed != null)
            completed(withdrawals, crafted);
        else
        {
            ctx.Report["crafted"] = DescribeOutput(crafted);
            ctx.Report["consumed"] = DescribeConsumption(withdrawals);
            ctx.Report["recipeCraftedCount"] = farmer.craftingRecipes[recipe.name];
            ctx.ReportSummary = I18n.Get("planner.crafted", new { item = recipe.DisplayName, count = order.Units });
        }
        ctx.Progress();
    }

    internal static object[] DescribeOutput(IEnumerable<CraftedItem> items) => items.GroupBy(i => i.Id)
        .Select(g => (object)new { id = g.Key, item = g.First().Name, count = g.Sum(i => i.Count) }).ToArray();

    internal static object[] DescribeConsumption(IEnumerable<Withdrawal> withdrawals) => withdrawals
        .GroupBy(w => (w.Id, w.From, w.ChestTile, w.Quality))
        .Select(g => (object)new
        {
            id = g.Key.Id,
            item = g.First().Name,
            from = g.Key.From,
            tile = g.Key.ChestTile is { } tile ? StateTools.Tile(tile.X, tile.Y) : null,
            quality = g.Key.Quality,
            count = g.Sum(w => w.Count),
        }).ToArray();

    private static CraftingRecipe FindRecipe(Farmer farmer, string query) =>
        MatchRecipe(farmer, query, out var unknown)
        ?? throw JobContext.Fail(I18n.Get(unknown == null ? "planner.no-recipe" : "planner.unknown-recipe", new { item = unknown?.DisplayName ?? query }));

    internal static CraftingRecipe? MatchRecipe(Farmer farmer, string query, out CraftingRecipe? unknown)
    {
        query = query.Trim();
        string? id = StateTools.FindItemId(query);
        unknown = null;
        foreach (var key in CraftingRecipe.craftingRecipes.Keys.OrderByDescending(key => key.Equals(query, StringComparison.OrdinalIgnoreCase)))
        {
            CraftingRecipe recipe;
            try { recipe = new CraftingRecipe(key, isCookingRecipe: false); }
            catch { continue; } // A mod can add a malformed recipe.
            var data = recipe.GetItemData(useFirst: true);
            bool matches = key.Equals(query, StringComparison.OrdinalIgnoreCase)
                || recipe.DisplayName.Equals(query, StringComparison.OrdinalIgnoreCase)
                || recipe.itemToProduce.Count == 1 && id == data.QualifiedItemId;
            if (!matches)
                continue;
            if (farmer.craftingRecipes.ContainsKey(key))
                return recipe;
            unknown ??= recipe;
        }
        return null;
    }

    private static (List<Stack> Stacks, int[] Used, Withdrawal[] Withdrawals) Plan(CraftingRecipe recipe,
        CraftOrder order, Farmer farmer, Func<Chest, string, int, int>? chestLimit)
    {
        List<Stack> stacks = Inventory(farmer);
        int[] stock = stacks.Select(s => s.Item.Stack).ToArray();
        if (chestLimit != null)
        {
            // Try the plan's exact approved sources first, regardless of which recipe is built first.
            int[] scoped = (int[])stock.Clone();
            var remaining = new Dictionary<(Chest, string, int), int>();
            for (int i = 0; i < stacks.Count; i++)
            {
                Stack stack = stacks[i];
                if (stack.Source.Box is not { } box)
                    continue;
                var key = (box, stack.Item.QualifiedItemId, stack.Item.Quality);
                int available = remaining.TryGetValue(key, out int left) ? left : chestLimit(box, key.QualifiedItemId, key.Quality);
                scoped[i] = Math.Min(scoped[i], available);
                remaining[key] = available - scoped[i];
            }
            var approved = CraftMaterials.Plan(order, recipe.recipeList, Ingredients(recipe, stacks, scoped));
            if (approved.Missing.Count == 0)
                return (stacks, approved.Used, Withdrawals(stacks, approved.Used));
        }

        var plan = CraftMaterials.Plan(order, recipe.recipeList, Ingredients(recipe, stacks, stock));
        if (plan.Missing.Count > 0)
        {
            string materials = string.Join(", ", plan.Missing.Select(pair => I18n.Get("planner.quantity",
                new { item = recipe.getNameFromIndex(pair.Key), count = pair.Value })));
            throw JobContext.Fail(I18n.Get("planner.missing", new { materials }));
        }

        return (stacks, plan.Used, Withdrawals(stacks, plan.Used));
    }

    internal static List<Stack> Inventory(Farmer farmer)
    {
        var backpack = new Source(farmer.Items, I18n.Get("planner.backpack"), null);
        var stacks = new List<Stack>();
        foreach (Source source in FarmChests().Prepend(backpack))
        {
            // The game's menu consumes from the end of each inventory first.
            for (int i = source.Items.Count - 1; i >= 0; i--)
            {
                if (source.Items[i] is { Stack: > 0 } item)
                    stacks.Add(new(source, i, item));
            }
        }

        return stacks;
    }

    internal static IngredientStack[] Ingredients(CraftingRecipe recipe, IReadOnlyList<Stack> stacks, int[] remaining) =>
        stacks.Select((s, i) => new IngredientStack(remaining[i],
            recipe.recipeList.Keys.Where(id => CraftingRecipe.ItemMatchesForCrafting(s.Item, id)).ToArray())).ToArray();

    internal static Withdrawal[] Withdrawals(IReadOnlyList<Stack> stacks, int[] used) =>
        stacks.Select((stack, i) => new { Stack = stack, Count = used[i] })
            .Where(take => take.Count > 0)
            .GroupBy(take => (take.Stack.Source, take.Stack.Item.QualifiedItemId, take.Stack.Item.Quality))
            .Select(group => new Withdrawal(group.Key.QualifiedItemId, group.First().Stack.Item.DisplayName,
                group.Key.Source.Name, group.Key.Source.ChestTile, group.Key.Quality, group.Sum(take => take.Count), group.Key.Source.Box))
            .ToArray();

    internal static string Describe(Withdrawal w) => I18n.Get("planner.chest-material", new
    {
        item = w.Name,
        count = w.Count,
        chest = w.From,
        x = w.ChestTile!.Value.X,
        y = w.ChestTile.Value.Y,
        quality = I18n.Get("quality." + ItemFinder.QualityName(w.Quality)),
    });

    internal static string DescribeChests(IEnumerable<Withdrawal> withdrawals)
    {
        var sources = withdrawals.ToArray();
        if (sources.Length <= 8)
            return I18n.List(sources.Select(Describe));
        return I18n.List(sources.GroupBy(w => (w.From, w.ChestTile)).Select(g =>
        {
            Point tile = g.Key.ChestTile!.Value;
            return I18n.Get("planner.chest-summary", new { chest = g.Key.From, x = tile.X, y = tile.Y, count = g.Sum(w => w.Count) });
        }));
    }

    private static List<Item> PrepareOutput(CraftingRecipe recipe, CraftOrder order, Farmer farmer, List<Stack> stacks, int[] used)
    {
        var output = new List<Item>();
        CheckRoom(CreateOutput(), farmer, stacks, used);
        return output;

        IEnumerable<Item> CreateOutput()
        {
            for (int batch = 0; batch < order.Batches; batch++)
            {
                Item item = recipe.createItem();
                output.Add(item);
                yield return item;
            }
        }
    }

    private static void CheckRoom(IEnumerable<Item> output, Farmer farmer, List<Stack> stacks, int[] used)
    {
        // Simulate the game's stack-then-empty-slot insertion after the ingredients are consumed.
        var slots = new (Item? Item, int Count)[farmer.Items.Count];
        for (int i = 0; i < stacks.Count; i++)
        {
            Stack stack = stacks[i];
            if (stack.Source.ChestTile == null && stack.Item.Stack > used[i])
                slots[stack.Slot] = (stack.Item, stack.Item.Stack - used[i]);
        }
        foreach (Item item in output)
        {
            farmer.GetItemReceiveBehavior(item, out bool needsSpace, out _);
            if (!needsSpace)
                continue;
            int remaining = item.Stack;
            for (int i = 0; i < slots.Length && remaining > 0; i++)
            {
                var (existing, count) = slots[i];
                if (existing == null || !item.canStackWith(existing))
                    continue;
                int added = Math.Min(remaining, Math.Max(0, existing.maximumStackSize() - count));
                remaining -= added;
                slots[i].Count += added;
            }
            if (remaining <= 0)
                continue;
            int slot = Array.FindIndex(slots, 0, Math.Min(farmer.MaxItems, slots.Length), s => s.Item == null);
            if (slot < 0)
                throw JobContext.Fail(I18n.Get("planner.craft-full"));
            slots[slot] = (item, remaining);
        }
    }
}
