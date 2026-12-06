using System;
using System.Collections.Generic;
using System.Linq;
using StardewPilot;
using StardewPilot.Memory;
using StardewPilot.Planner;
using StardewPilot.Autopilot;

internal static class PlannerTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("crafting combines the backpack and multiple chests for a batch order", () =>
        {
            var order = CraftOrder.ForQuantity(3, 1)!;
            var materials = CraftMaterials.Plan(order, new Dictionary<string, int> { ["copper"] = 1, ["iron"] = 1 },
                new IngredientStack[] { new(2, new[] { "copper" }), new(4, new[] { "iron" }), new(4, new[] { "copper" }) });
            Check(materials.Missing.Count == 0, "all three sprinklers are funded");
            Check(materials.Used.SequenceEqual(new[] { 2, 3, 1 }), "use copper from the backpack before the chest");
        });

        yield return ("crafting reports every exact deficit without double-counting overlapping ingredients", () =>
        {
            var order = CraftOrder.ForQuantity(2, 1)!;
            var materials = CraftMaterials.Plan(order, new Dictionary<string, int> { ["stone"] = 2, ["category"] = 2, ["coal"] = 1 },
                new IngredientStack[] { new(3, new[] { "stone", "category" }), new(2, new[] { "stone", "category" }) });
            Check(materials.Missing.Count == 2 && materials.Missing["category"] == 3 && materials.Missing["coal"] == 2,
                "stone is covered, three category ingredients and two coal are missing");
        });

        yield return ("crafting deficit remains accurate for very large requests", () =>
        {
            var materials = CraftMaterials.Plan(CraftOrder.ForQuantity(int.MaxValue, 1)!,
                new Dictionary<string, int> { ["stone"] = 5 }, Array.Empty<IngredientStack>());
            Check(materials.Missing["stone"] == 10_737_418_235L, "deficit should not wrap around");
        });

        yield return ("crafting increments a learned recipe by completed output units", () =>
        {
            var order = CraftOrder.ForQuantity(6, 5)!;
            Check(order.Batches == 2 && order.Units == 10, "round up to full batches");
            Check(order.CountAfter(9, 0) == 9 && order.CountAfter(9, 1) == 14 && order.CountAfter(9, 2) == 19,
                "count only completed batches, including all five units from each");
            Check(order.CountAfter(null, 1) == null, "crafting bookkeeping never teaches a recipe");
        });

        yield return ("crafting rejects invalid quantities and batches that overflow the requested unit count", () =>
        {
            Check(CraftOrder.ForQuantity(0, 1) == null, "zero request rejected");
            Check(CraftOrder.ForQuantity(1, 0) == null, "zero batch size rejected");
            Check(CraftOrder.ForQuantity(int.MaxValue, 2) == null, "rounding up would overflow");
        });

        yield return ("ghost entries support an object and flooring, plus an empty list to clear", () =>
        {
            Check(Validate(new("(O)599", 0, 0, false), new("floor:5", 19, 9, true)) == GhostError.None,
                "known IDs, map edges and blocked ghosts are allowed");
            Check(Validate() == GhostError.None, "the empty preview is valid");
        });

        yield return ("ghost entries reject unknown items, off-map coordinates and duplicate tiles", () =>
        {
            Check(Validate(new PlanGhost("(O)invalid", 0, 0, false)) == GhostError.Item, "unknown item");
            Check(Validate(new PlanGhost(" ", 0, 0, false)) == GhostError.Item, "blank item");
            Check(Validate(new PlanGhost("(O)599", -1, 0, false)) == GhostError.Tile, "negative column");
            Check(Validate(new PlanGhost("floor:5", 0, 10, false)) == GhostError.Tile, "row past the map edge");
            Check(Validate(new("(O)599", 0, 0, false), new("floor:5", 0, 0, true)) == GhostError.Duplicate,
                "only one entry can occupy a tile");
        });
        foreach ((int radius, int count) in new[] { (0, 4), (1, 8), (2, 24) })
        {
            yield return ($"sprinkler radius {radius} covers the best grid phase on irregular soil", () =>
            {
                var center = new PlanTile(5, 5);
                var other = new PlanTile(6, 5);
                var coverage = FarmShapes.Coverage(center, radius).ToHashSet();
                Check(coverage.Count == count && !coverage.Contains(center), "watering footprint excludes the sprinkler");
                Check(coverage.Contains(center.Offset(0, 1)) && coverage.Contains(center.Offset(-1, 0)), "cardinal neighbors are watered");
                Check(coverage.Contains(center.Offset(1, 1)) == (radius > 0)
                    && coverage.Contains(center.Offset(2, 2)) == (radius == 2), "check diagonals and corners");
                coverage.Remove(center.Offset(0, 1));
                var existing = center.Offset(-1, 0);
                var isolated = new PlanTile(22, 24);
                var layout = FarmShapes.Grid(coverage.Append(isolated).ToArray(), new[] { other, center }, radius,
                    new HashSet<PlanTile> { existing });
                Check(layout.Positions.SequenceEqual(new[] { center }), "select the viable center with the most coverage");
                Check(layout.Covered.ToHashSet().SetEquals(coverage), "count a tile watered by both sprinklers once");
                Check(layout.Uncovered.SequenceEqual(new[] { isolated }), "report the one isolated tile as uncovered");
            });
        }

        yield return ("path routing detours around a blocker", () =>
        {
            var blocked = new PlanTile(4, 4);
            var path = FarmShapes.Path(new(2, 4), new(6, 4), 1,
                tile => tile == blocked || tile.X < 0 || tile.X >= 10 || tile.Y < 0 || tile.Y >= 10 ? null : 1);
            Check(path is { Length: 7 } && !path.Contains(blocked), "use a shortest open detour");
        });

        yield return ("width-two path cannot squeeze through a one-tile gap", () =>
        {
            int? Cost(PlanTile t) => t.X < 0 || t.X >= 8 || t.Y < 0 || t.Y >= 7 || t.X == 4 && t.Y is not (1 or 4 or 5) ? null : 1;
            var path = FarmShapes.Path(new(1, 1), new(6, 1), 2, Cost);
            Check(path != null && path.Where(t => t.X == 4).Select(t => t.Y).OrderBy(y => y).SequenceEqual(new[] { 4, 5 }),
                "both lanes must cross the same two-tile opening");
            Check(FarmShapes.Path(new(1, 1), new(6, 1), 2, t => t == new PlanTile(4, 5) ? null : Cost(t)) == null,
                "no width-two route when both openings are a tile wide");
        });

        yield return ("plan validation protects planted, occupied and water tiles", () =>
        {
            foreach (var kind in new[] { TileKind.Planted, TileKind.Blocked, TileKind.Water })
                Check(!FarmPlanRules.CanUse(new(kind), EntryKind.Place, sprinkler: true)
                    && !FarmPlanRules.CanUse(new(kind), EntryKind.Till), $"protect {kind}");
            Check(!FarmPlanRules.CanUse(new(TileKind.Tilled), EntryKind.Place), "flooring cannot replace hoe dirt");
            Check(FarmPlanRules.CanUse(new(TileKind.Tilled), EntryKind.Place, sprinkler: true), "sprinklers may use empty hoe dirt");
            Check(FarmPlanRules.CanUse(new(TileKind.Tillable, "weed"), EntryKind.Clear), "debris may be listed for clearing");
            Check(!FarmPlanRules.CanUse(new(TileKind.Tillable), EntryKind.Clear), "only a listed obstacle may be cleared");
        });

        yield return ("a sprinkler blocking the sole approach to a door makes the plan invalid", () =>
        {
            var door = ("barn", (IEnumerable<PlanTile>)new[] { new PlanTile(4, 1) });
            ISet<PlanTile> Reach(PlanTile? blocked) =>
                TilePath.Reachable((0, 1), t => t.Y == 1 && t.X is >= 0 and <= 4 && new PlanTile(t.X, t.Y) != blocked)
                    .Select(t => new PlanTile(t.X, t.Y)).ToHashSet();
            Check(FarmPlanRules.FirstUnreachable(Reach(null), new[] { door }) == null, "door starts reachable");
            Check(FarmPlanRules.FirstUnreachable(Reach(new(2, 1)), new[] { door }) == "barn", "identify the lost door");
        });

        yield return ("morning recheck skips a player's change and never reopens verified work", () =>
        {
            var tile = new PlanTile(4, 5);
            var clear = new PlanEntry(tile, EntryKind.Clear, "twig", TileKind.Tillable);
            var place = new PlanEntry(tile, EntryKind.Place, "(O)599", TileKind.Tillable);
            Check(FarmPlanRules.Recheck(place, new(TileKind.Planted), clear) == EntryState.Blocked, "new crops win");
            Check(FarmPlanRules.Recheck(place, new(TileKind.Tillable, "twig"), clear) == EntryState.Waiting, "planned twig is allowed");
            Check(FarmPlanRules.Recheck(place, new(TileKind.Tillable, "stone"), clear) == EntryState.Blocked, "new debris needs a new plan");
            Check(FarmPlanRules.Recheck(clear, new(TileKind.Tillable), clear) == EntryState.Done, "hand-cleared debris is done");
            place.State = EntryState.Done;
            Check(FarmPlanRules.Recheck(place, new(TileKind.Tillable), clear) == EntryState.Done, "a removed sprinkler stays done");
        });

        yield return ("a replaced tree cannot pass the morning recheck", () =>
        {
            var tree = new PlanEntry(new(3, 8), EntryKind.Clear, "oak", TileKind.Tillable, Tree: true);
            Check(FarmPlanRules.Recheck(tree, new(TileKind.Tillable, "oak", Tree: true), tree) == EntryState.Waiting,
                "the map adapter supplies the opted-in tree");
            Check(FarmPlanRules.Recheck(tree, new(TileKind.Blocked), tree) == EntryState.Blocked,
                "the map adapter treats an untagged, tapped or replacement tree as occupied");
        });

        yield return ("scoped plan approval and pause can only finish after waiting work settles", () =>
        {
            var entry = new PlanEntry(new(1, 1), EntryKind.Place, "(O)599", TileKind.Tillable);
            var plan = new FarmPlan(Guid.NewGuid(), "Field", new() { entry });
            plan.FinishIfSettled(12);
            Check(plan.State == PlanState.Draft, "a draft cannot finish itself");
            plan.State = PlanState.Approved;
            plan.FinishIfSettled(12);
            Check(plan.State == PlanState.Approved, "approved work waits");
            plan.State = PlanState.Paused;
            plan.FinishIfSettled(12);
            Check(plan.State == PlanState.Paused, "paused work waits");
            entry.State = EntryState.Blocked;
            plan.FinishIfSettled(12);
            Check(plan.State == PlanState.Done, "all entries are settled even with skips");
        });

        yield return ("material counts account for batches and competing recipes", () =>
        {
            var stacks = new[] { new IngredientStack(5, new[] { "stone" }), new IngredientStack(3, new[] { "wood" }) };
            var ingredients = new Dictionary<string, int> { ["stone"] = 2, ["wood"] = 1 };
            CraftOrder order = CraftOrder.ForQuantity(11, 5)!;
            int possible = CraftMaterials.Available(order, ingredients, stacks);
            Check(possible == 2, "ten output units can be made in two batches");
            var allocation = CraftMaterials.Plan(new(possible, order.UnitsPerBatch), ingredients, stacks);
            var remaining = stacks.Select((stack, i) => stack with { Count = stack.Count - allocation.Used[i] }).ToArray();
            Check(CraftMaterials.Available(new(1, 1), new Dictionary<string, int> { ["stone"] = 2 }, remaining) == 0,
                "the second recipe cannot reuse reserved stone");
            Check(CraftMaterials.Plan(order, ingredients, stacks).Missing["stone"] == 1, "the missing material funds the final batch");
        });

        yield return ("both planner confirmations require consent under FullSelfPlay and AlwaysAllow", () =>
        {
            var config = new ModConfig();
            config.Autopilot.AlwaysAllow = new() { Ship = true, Sell = true, Spend = true, Gift = true, Trash = true };
            foreach (bool fullSelfPlay in new[] { false, true })
            {
                config.Autopilot.FullSelfPlay = fullSelfPlay;
                Check(Confirm.HasStanding(config, Permission.Ship), "ordinary permissions are enabled");
                Check(!Confirm.HasStanding(config, Permission.ApprovePlan), "layout approval requires consent");
                Check(!Confirm.HasStanding(config, Permission.RemovePlanTrees), "tree removal requires separate consent");
            }
        });

        yield return ("farm plan files round-trip existing entries and save day stamps", () =>
        {
            var entry = new PlanEntry(new(64, 17), EntryKind.Place, "(O)390", TileKind.Walkable);
            entry.MarkDone(28);
            var plan = new FarmPlan(Guid.NewGuid(), "Дорожка", new() { entry }) { State = PlanState.Approved };
            plan.CraftSources.Add(new("(O)390", "chest-1", "(O)388", 0, 4));
            plan.FinishIfSettled(28);
            string json = FarmPlanJson.Write(plan);
            var copy = FarmPlanJson.Read(json);
            Check(copy.Id == plan.Id && copy.Title == plan.Title && copy.State == PlanState.Done && copy.FinishedDay == 28, "plan metadata round-trips");
            Check(copy.Entries.SequenceEqual(plan.Entries) && copy.CraftSources.SequenceEqual(plan.CraftSources), "entries and allowances round-trip");
            var legacy = FarmPlanJson.Read("""{"id":"c9341ef9-cd66-4673-b065-ae9f0f4b3f91","title":"Old","entries":[{"tile":{"x":3,"y":2},"kind":"place","item":"(O)599","ground":"tilled","state":"done"}],"state":"done","craftSources":[]}""");
            Check(legacy.Entries[0].State == EntryState.Done && legacy.Entries[0].DoneDay == null, "old files remain readable");
        });

        yield return ("farm plan files reject malformed and structurally invalid JSON", () =>
        {
            var plan = new FarmPlan(Guid.NewGuid(), "Field", new() { new(new(1, 2), EntryKind.Place, "(O)599", TileKind.Tillable) });
            string valid = FarmPlanJson.Write(plan);
            foreach (string malformed in new[] { "{", "null", "{}", valid.Replace("\"place\"", "\"unknown\""),
                         valid.Replace("\"item\": \"(O)599\"", "\"item\": null"),
                         valid.Replace("\"x\": 1,", "") })
            {
                bool rejected = false;
                try { FarmPlanJson.Read(malformed); }
                catch (System.Text.Json.JsonException) { rejected = true; }
                Check(rejected, $"invalid plan was accepted: {malformed}");
            }
        });

        yield return ("chest allowances are scoped by output, chest, ingredient and quality and shrink with each batch", () =>
        {
            var allowance = new CraftAllowance("path", "chest", "stone", 0, 9);
            var plan = new FarmPlan(Guid.NewGuid(), "Path", new()) { State = PlanState.Approved };
            plan.CraftSources.Add(allowance);
            Check(allowance.Matches("path", "chest", "stone", 0), "exact source matches");
            Check(!allowance.Matches("sprinkler", "chest", "stone", 0)
                && !allowance.Matches("path", "other", "stone", 0)
                && !allowance.Matches("path", "chest", "wood", 0)
                && !allowance.Matches("path", "chest", "stone", 1), "different withdrawals need approval");
            plan.SpendCraftAllowance(0, 5, 12);
            Check(plan.CraftSources.Single().Count == 4, "only unspent allowance remains");
            plan.SpendCraftAllowance(0, 4, 12);
            Check(plan.CraftSources.Count == 0, "spent allowance is removed");
            plan.RestoreOnLoad(12, _ => true, _ => false);
            Check(plan.CraftSources.Single().Count == 9, "same-day reload restores unspent consent");
            plan.SpendCraftAllowance(0, 9, 12);
            plan.RestoreOnLoad(13, _ => true, _ => false);
            Check(plan.CraftSources.Count == 0, "a saved withdrawal stays spent");
        });

        yield return ("reachability compares the cleared plan with the original reachable targets", () =>
        {
            var start = new PlanTile(0, 0);
            var gate = new PlanTile(2, 0);
            var debris = new PlanTile(2, 1);
            var farmer = new PlanTile(4, 0);
            bool OnMap(PlanTile t) => t.X is >= 0 and <= 4 && t.Y is >= 0 and <= 1;
            var baseline = FarmPlanRules.Reachable(start, t => OnMap(t) && t != debris);
            var blocked = FarmPlanRules.Reachable(start, t => OnMap(t) && t != debris && t != gate);
            var cleared = FarmPlanRules.Reachable(start, t => OnMap(t) && t != gate);
            var targets = new[] { ("cave", (IEnumerable<PlanTile>)new[] { new PlanTile(0, 5) }),
                ("farmer", (IEnumerable<PlanTile>)new[] { farmer }) };
            Check(FarmPlanRules.FirstUnreachable(blocked, targets, baseline) == "farmer", "reject a newly cut-off target");
            Check(FarmPlanRules.FirstUnreachable(cleared, targets, baseline) == null, "a planned clear opens a bypass, and an already cut-off cave is ignored");
        });

        yield return ("save reload reopens only missing same-day work and requires renewed tree approval", () =>
        {
            var place = new PlanEntry(new(4, 5), EntryKind.Place, "(O)599", TileKind.Tillable);
            var prior = new PlanEntry(new(5, 5), EntryKind.Place, "(O)599", TileKind.Tillable);
            var stillPlaced = new PlanEntry(new(6, 5), EntryKind.Place, "(O)599", TileKind.Tillable);
            var tree = new PlanEntry(new(8, 5), EntryKind.Clear, "oak", TileKind.Tillable, Tree: true);
            place.MarkDone(12);
            prior.MarkDone(11);
            stillPlaced.MarkDone(12);
            tree.MarkDone(12);
            var plan = new FarmPlan(Guid.NewGuid(), "Field", new() { place, prior, stillPlaced, tree }) { State = PlanState.Approved };
            plan.CraftSources.Add(new("(O)599", "chest", "(O)388", 0, 2));
            plan.FinishIfSettled(12);
            Check(plan.RestoreOnLoad(12, e => e == stillPlaced, _ => true), "the saved world differs");
            Check(place.State == EntryState.Waiting && place.DoneDay == null && tree.State == EntryState.Waiting, "rolled-back tiles wait again");
            Check(prior.State == EntryState.Done && stillPlaced.State == EntryState.Done, "preserve earlier or present items");
            Check(plan.State == PlanState.Draft && plan.FinishedDay == null && plan.CraftSources.Count == 0, "lost stamps undo approval");
            plan.State = PlanState.Approved;
            Check(plan.RestoreOnLoad(12, _ => true, _ => false, approvalLost: true) && plan.State == PlanState.Draft,
                "approval from the discarded session must also be renewed for a treeless plan");
        });

        yield return ("debris, grass, trees, and flooring have distinct layout classes", () =>
        {
            var debris = new FarmCell(TileKind.Tillable, "twig");
            var grass = new FarmCell(TileKind.Tillable, FarmCell.GrassObstacle, Grass: true);
            var tree = new FarmCell(TileKind.Tillable, "oak", Tree: true);
            var floor = new FarmCell(TileKind.Flooring);
            Check(debris.Visible == TileKind.Debris && grass.Visible == TileKind.Grass && tree.Visible == TileKind.Tree
                && floor.Visible == TileKind.Flooring, "distinct symbols for the map adapter");
            foreach (var cell in new[] { grass, debris })
                Check(FarmPlanRules.CanUse(cell, EntryKind.Clear) && FarmPlanRules.CanUse(cell, EntryKind.Till)
                    && FarmPlanRules.CanUse(cell, EntryKind.Place), "these obstacles can be cleared before work");
        });

        yield return ("a completed plan is only news for its finish day and can be replaced", () =>
        {
            var entry = new PlanEntry(new(1, 2), EntryKind.Place, "(O)599", TileKind.Tillable);
            var plan = new FarmPlan(Guid.NewGuid(), "Old", new() { entry });
            Check(FarmPlan.StartOrExtend(plan, () => "New") == plan && !plan.HasNews(12), "extend the draft without morning news");
            plan.State = PlanState.Approved;
            Check(FarmPlan.StartOrExtend(plan, () => "New") == null && plan.HasNews(12), "keep reporting the active plan");
            entry.MarkDone(12);
            plan.FinishIfSettled(12);
            var next = FarmPlan.StartOrExtend(plan, () => "New");
            Check(next is { Title: "New", State: PlanState.Draft } && next.Id != plan.Id && next.Entries.Count == 0, "start with a fresh draft and approval identity");
            Check(plan.HasNews(12) && !plan.HasNews(13), "report today's completion once");
        });

        yield return ("cart stock in the letter includes only bundle and campaign offers", () =>
        {
            var stock = new[] { (Item: "Coffee", Bundle: (string?)null, Campaign: false),
                (Item: "Red Cabbage", Bundle: (string?)"Dye", Campaign: false),
                (Item: "Apple", Bundle: (string?)null, Campaign: true) };
            bool Relevant((string Item, string? Bundle, bool Campaign) offer) => offer.Bundle != null || offer.Campaign;
            Check(TodaysFindsRules.CartStock(stock, true, Relevant).SequenceEqual(stock.Skip(1)), "the letter filters stock");
            Check(TodaysFindsRules.CartStock(stock, false, Relevant).SequenceEqual(stock), "the briefing keeps all stock");
            Check(TodaysFindsRules.CartStock(stock.Take(1).ToArray(), true, Relevant).Length == 0, "no relevant offers leave only the arrival line");
        });

        yield return ("build chooses the nearest work and clears it before placement", () =>
        {
            var nearest = new PlanTile(2, 2);
            var place = new PlanEntry(nearest, EntryKind.Place, "(O)599", TileKind.Tillable);
            var clear = new PlanEntry(nearest, EntryKind.Clear, "twig", TileKind.Tillable);
            var far = new PlanEntry(new(6, 5), EntryKind.Till, "(T)Hoe", TileKind.Tillable);
            PlanEntry[] work = { far, place, clear };
            var deferred = new HashSet<PlanTile>();
            Check(FarmPlanRules.Next(work, new(1, 2), deferred) == clear, "take the nearest clear before place");
            clear.State = EntryState.Done;
            Check(FarmPlanRules.Next(work, new(1, 2), deferred) == place, "then place on the cleared tile");
            deferred.Add(nearest);
            Check(FarmPlanRules.Next(work, new(1, 2), deferred) == far, "continue past unavailable work");
        });

        yield return ("build respects the energy reserve and leaves time before forced bedtime", () =>
        {
            Check(FarmPlanRules.MayBuild(2200, 2330, 21, 20), "work when energy and time remain");
            Check(!FarmPlanRules.MayBuild(2200, 2330, 20, 20), "preserve the energy reserve");
            Check(!FarmPlanRules.MayBuild(2330, 2330, 30, 20), "respect the work cutoff");
            Check(!FarmPlanRules.MayBuild(2400, 2550, 30, 20), "reserve the last half-hour before forced bedtime");
        });
    }

    private static GhostError Validate(params PlanGhost[] ghosts) =>
        PlanGhostRules.Validate(ghosts, 20, 10, id => id is "(O)599" or "floor:5");

    private static void Check(bool ok, string message)
    {
        if (!ok)
            throw new Exception(message);
    }
}
