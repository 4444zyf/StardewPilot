using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using StardewPilot.Autopilot;
using StardewPilot.Tools;
using StardewValley;
using StardewValley.TerrainFeatures;
using StardewValley.Tools;

namespace StardewPilot.Planner;

internal sealed partial class FarmPlanner
{
    public IEnumerable Build(JobContext ctx)
    {
        FarmMap map = Map();
        if (this.Read() is not { State: PlanState.Approved or PlanState.Paused } plan)
            throw JobContext.Fail(I18n.Get("planner.need-approved"));

        ctx.WalkWithoutClearing = true;
        if (this.unattended())
            ctx.NoQuestions = true;

        var deferred = new HashSet<PlanTile>();
        var unavailable = new Dictionary<string, string>();
        var deferredReasons = new List<object>();
        var remaining = FarmMaterials.For(plan);
        int placed = 0, tilled = 0, cleared = 0;
        var crafted = new List<Crafting.CraftedItem>();
        var consumed = new List<Crafting.Withdrawal>();
        UpdateReport();

        plan.State = PlanState.Approved;
        Recheck(map, plan);
        this.Save(plan);
        if (plan.State != PlanState.Done)
            foreach (object? step in Walk(Navigation.WalkTo(ctx, map.Farm.NameOrUniqueName, null)))
                yield return step;

        while (FarmPlanRules.Next(plan.Entries, FarmMap.Tile(Game1.player.TilePoint), deferred) is { } entry)
        {
            CheckWork();
            var tile = entry.Tile;
            if (Recheck(map, plan, tile))
                this.Save(plan);
            if (entry.State != EntryState.Waiting)
                continue;

            if (map.HasCharacter(tile)
                && (Game1.player.currentLocation != map.Farm || Game1.player.TilePoint != FarmMap.Point(tile)))
            {
                Defer(tile, Occupied(tile));
                continue;
            }

            PlanEntry? place = plan.Entries.FirstOrDefault(e => e.Tile == tile && e.Kind == EntryKind.Place && e.State == EntryState.Waiting);
            if (place != null && !Has(place.Item))
            {
                if (!unavailable.ContainsKey(place.Item))
                {
                    string? failure = null;
                    foreach (object? step in Macros.Attempt(Acquire(place.Item), why => failure = why))
                        yield return step;
                    if (!Has(place.Item))
                        unavailable.Add(place.Item, failure ?? I18n.Get("planner.place-unfunded",
                            new { item = ItemRegistry.GetDataOrErrorItem(place.Item).DisplayName }));
                }
                if (!Has(place.Item))
                {
                    Defer(tile, unavailable[place.Item]);
                    continue;
                }
            }

            if (Game1.currentLocation != map.Farm)
                foreach (object? step in Walk(Navigation.WalkTo(ctx, map.Farm.NameOrUniqueName, null)))
                    yield return step;

            string? problem = null;
            foreach (object? step in Macros.Attempt(Work(entry), why => problem = why))
                yield return step;
            if (problem != null)
                Defer(tile, problem);
            yield return null;
        }

        plan.FinishIfSettled(Game1.stats.DaysPlayed);
        if (plan.State != PlanState.Done)
            plan.State = PlanState.Paused;
        this.Save(plan);
        remaining = FarmMaterials.For(plan);
        UpdateReport();
        string outputs = I18n.List(crafted.GroupBy(i => i.Id).Select(g =>
            I18n.Get("planner.quantity", new { item = g.First().Name, count = g.Sum(i => i.Count) })));
        ctx.ReportSummary = I18n.Get("planner.built", new
        {
            placed, tilled, cleared, crafted = crafted.Count > 0 ? outputs : "0",
        });
        if (plan.State != PlanState.Done)
            ctx.Problems.Add(ctx.ReportSummary + " " + I18n.Get("planner.build-paused"));

        void UpdateReport()
        {
            ctx.Report["state"] = plan.State.ToString().ToLowerInvariant();
            ctx.Report["placed"] = placed;
            ctx.Report["tilled"] = tilled;
            ctx.Report["cleared"] = cleared;
            ctx.Report["crafted"] = Crafting.DescribeOutput(crafted);
            ctx.Report["consumed"] = consumed.GroupBy(w => w.Id).Select(g => new
            {
                id = g.Key,
                item = g.First().Name,
                count = g.Sum(w => w.Count),
                sources = Crafting.DescribeConsumption(g),
            }).ToArray();
            ctx.Report["blocked"] = plan.Entries.Where(e => e.State == EntryState.Blocked).GroupBy(e => e.Tile)
                .Select(g => new { tile = StateTools.Tile(g.Key.X, g.Key.Y), reason = Reason(g.First()) }).ToArray();
            ctx.Report["deferred"] = deferredReasons;
            ctx.Report["missing"] = remaining.Items.Where(i => i.Missing > 0).Select(i => i.Describe()).ToArray();
        }

        string Occupied(PlanTile tile) => I18n.Get("planner.tile-character", new { x = tile.X, y = tile.Y });

        void Defer(PlanTile tile, string reason)
        {
            deferred.Add(tile);
            deferredReasons.Add(new { tile = StateTools.Tile(tile.X, tile.Y), reason });
        }

        void CheckWork()
        {
            ModConfig cfg = this.config();
            if (!Available)
                throw JobContext.Fail(I18n.Get("planner.single-player"));
            float reserve = Actions.EnergyReserve(cfg);
            if (FarmPlanRules.MayBuild(Game1.timeOfDay, cfg.Autopilot.StopWorkAt, Game1.player.Stamina, reserve))
                return;
            plan.State = PlanState.Paused;
            this.Save(plan);
            remaining = FarmMaterials.For(plan);
            UpdateReport();
            throw JobContext.Partial(I18n.Get(Game1.player.Stamina <= reserve ? "planner.energy-stop" : "planner.time-stop"));
        }

        IEnumerable Walk(IEnumerable travel)
        {
            IEnumerator walking = travel.GetEnumerator();
            using var cleanup = walking as IDisposable;
            while (true)
            {
                CheckWork();
                if (!walking.MoveNext())
                    yield break;
                yield return walking.Current;
            }
        }

        IEnumerable Acquire(string item)
        {
            var sources = ItemFinder.Scan().Where(f => f.Item.QualifiedItemId == item && f.Fetchable && FarmMaterials.Available(f))
                .GroupBy(f => (f.Location, f.Tile)).OrderBy(g => g.Key.Location == map.Farm ? 0 : 1)
                .ThenBy(g => g.Key.Tile is { } p ? FarmMap.Tile(p).Distance(FarmMap.Tile(Game1.player.TilePoint)) : int.MaxValue);
            string? takeFailure = null;
            foreach (var source in sources)
            {
                if (source.Key.Location is not { } location || source.Key.Tile is not { } at)
                    continue;
                int needed = plan.Entries.Count(e => e.State == EntryState.Waiting && e.Kind == EntryKind.Place && e.Item == item);
                foreach (object? step in Macros.Attempt(Walk(this.macros.Take(ctx, item, needed, at, location.NameOrUniqueName,
                             beforeWithdraw: CheckWork)), why => takeFailure = why))
                    yield return step;
                if (Has(item))
                    break;
            }
            foreach (object? step in Walk(Navigation.WalkTo(ctx, map.Farm.NameOrUniqueName, null)))
                yield return step;
            if (Has(item))
                yield break;
            if (Crafting.MatchRecipe(Game1.player, item, out _) == null && takeFailure != null)
                throw JobContext.Fail(takeFailure);

            CheckWork();
            var material = FarmMaterials.For(plan).Items.First(i => i.Id == item);
            foreach (object? step in Crafting.Run(ctx, this.config(), this.helper, item, Math.Max(1, material.Craftable),
                         withdrawals => withdrawals.All(w => w.Box != null && Allowance(item, w.Box, w.Id, w.Quality) >= w.Count),
                         (withdrawals, outputs) =>
                         {
                             foreach (var w in withdrawals.Where(w => w.Box != null))
                             {
                                 int index = plan.CraftSources.FindIndex(a => Matches(a, item, w));
                                 if (index >= 0)
                                     plan.SpendCraftAllowance(index, w.Count, Game1.stats.DaysPlayed);
                             }
                             crafted.AddRange(outputs);
                             consumed.AddRange(withdrawals);
                             this.Save(plan);
                             UpdateReport();
                         }, beforeCraft: CheckWork,
                         chestLimit: (box, id, quality) => Allowance(item, box, id, quality)))
                yield return step;
            UpdateReport();
        }

        int Allowance(string item, StardewValley.Objects.Chest box, string id, int quality) =>
            plan.CraftSources.FirstOrDefault(a => a.Matches(item, ChestIds.Of(box), id, quality))?.Count ?? 0;

        IEnumerable Work(PlanEntry entry)
        {
            var tile = FarmMap.Point(entry.Tile);
            foreach (object? step in Walk(Navigation.WalkWithinMap(ctx, map.Farm, tile, adjacent: true)))
                yield return step;
            Navigation.RequireMap(map.Farm);
            CheckWork();
            if (Recheck(map, plan, entry.Tile))
                this.Save(plan);
            if (entry.State != EntryState.Waiting)
            {
                UpdateReport();
                yield break;
            }

            if (map.HasCharacter(entry.Tile))
                throw JobContext.Fail(Occupied(entry.Tile));

            switch (entry.Kind)
            {
                case EntryKind.Clear:
                    foreach (object? step in Navigation.ClearObstacle(ctx, map.Farm, tile, () =>
                             {
                                 FarmCell cell = map.Cell(entry.Tile);
                                 if (cell.Debris == entry.Item && cell.Tree == entry.Tree && cell.Ground == entry.Ground
                                     && (!entry.Tree || map.HasTreeApproval(entry.Tile, plan.Id.ToString("N"))))
                                 {
                                     CheckWork();
                                     return true;
                                 }
                                 return false;
                             }))
                        yield return step;
                    Recheck(map, plan, entry.Tile);
                    if (entry.State == EntryState.Done)
                        cleared++;
                    break;
                case EntryKind.Till:
                    var hoe = Actions.FindTool<Hoe>() ?? throw JobContext.Fail(I18n.Get("planner.need-hoe"));
                    foreach (object? step in Actions.UseTool(ctx, this.config(), hoe, tile, singleTile: true))
                        yield return step;
                    if (!map.Farm.terrainFeatures.TryGetValue(tile.ToVector2(), out var terrain) || terrain is not HoeDirt)
                        throw JobContext.Fail(Reason(entry));
                    entry.MarkDone(Game1.stats.DaysPlayed);
                    tilled++;
                    break;
                case EntryKind.Place:
                    if (FarmMap.SprinklerRadius(entry.Item) != null && map.Reachability(new[] { entry }, FarmMap.Tile(Game1.player.TilePoint)) is { } failure)
                        throw JobContext.Fail(failure);
                    if (Actions.PlaceVerified(entry.Item, tile) is { } problem)
                        throw JobContext.Fail(problem);
                    entry.MarkDone(Game1.stats.DaysPlayed);
                    placed++;
                    break;
            }
            plan.FinishIfSettled(Game1.stats.DaysPlayed);
            this.Save(plan);
            UpdateReport();
        }
    }

    private static bool Has(string item) => Game1.player.Items.Any(i => i?.QualifiedItemId == item);

    private static bool Matches(CraftAllowance a, string output, Crafting.Withdrawal w) =>
        w.Box != null && a.Matches(output, ChestIds.Of(w.Box), w.Id, w.Quality);
}
