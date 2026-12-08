using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Newtonsoft.Json.Linq;
using StardewModdingAPI;
using StardewPilot.Apprentice.Model;
using StardewPilot.Guide;
using StardewPilot.Memory;
using StardewPilot.Tools;
using StardewValley;
using StardewValley.Network;
using StardewValley.Buildings;
using StardewValley.GameData.Crops;
using StardewValley.Internal;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using StardewValley.Tools;
using SObject = StardewValley.Object;

namespace StardewPilot.Autopilot;

/// <summary>
/// Deterministic multi-step tasks. The model chooses what to do; these do it the way a player would:
/// walking, spending energy and time, and using the game's own code for every action.
/// </summary>
internal sealed partial class Macros
{
    private readonly Func<ModConfig> config;
    private readonly IModHelper helper;

    private readonly Func<bool> selfPlay;

    public Macros(Func<ModConfig> config, IModHelper helper, Func<bool>? selfPlay = null, MemoryStore? memory = null)
    {
        this.config = config;
        this.campaignMemory = memory;
        this.helper = helper;
        this.selfPlay = selfPlay ?? (() => false);
    }

    private ModConfig Cfg => this.config();

    public ModConfig Config => this.config();
    private bool UnattendedSelfPlay => this.Cfg.IsUnattended && this.selfPlay();

    public IEnumerable StartExpedition(JobContext ctx, int target, int health, int time, JArray food) =>
        Mining.StartExpedition(ctx, this.Cfg, this.helper, target, health, time, food);

    // ---------------------------------------------------------------- walking

    public IEnumerable WalkTo(JobContext ctx, string? location, Point? tile, string? npc)
    {
        if (npc != null)
        {
            NPC who = FindNpc(npc);
            foreach (object? s in Navigation.WalkTo(ctx, who.currentLocation.NameOrUniqueName, null))
                yield return s;
            foreach (object? s in this.ApproachNpc(ctx, who))
                yield return s;
            ctx.Report["arrivedNextTo"] = who.displayName;
            ctx.ReportSummary = I18n.Get("job.arrived-next-to", new { name = who.displayName });
        }
        else
        {
            string target = location is { Length: > 0 } ? StateTools.ResolveLocation(location).NameOrUniqueName : Game1.currentLocation.NameOrUniqueName;
            foreach (object? s in Navigation.WalkTo(ctx, target, tile))
                yield return s;
            string place = Game1.currentLocation.DisplayName;
            Point at = Game1.player.TilePoint;
            ctx.ReportSummary = tile.HasValue
                ? I18n.Get("job.arrived-tile", new { place, x = at.X, y = at.Y })
                : I18n.Get("job.arrived", new { place });
        }
        ctx.Report["location"] = Game1.currentLocation.NameOrUniqueName;
        ctx.Report["tile"] = new { x = Game1.player.TilePoint.X, y = Game1.player.TilePoint.Y };
    }

    /// <summary>Walk next to an NPC who may be moving.</summary>
    private IEnumerable ApproachNpc(JobContext ctx, NPC who)
    {
        for (int i = 0; i < 6; i++)
        {
            if (who.currentLocation != Game1.currentLocation)
            {
                foreach (object? s in Navigation.WalkTo(ctx, who.currentLocation.NameOrUniqueName, null))
                    yield return s;
                if (who.currentLocation != Game1.currentLocation)
                    continue;
            }
            Point target = who.TilePoint;
            Point me = Game1.player.TilePoint;
            if (Math.Abs(me.X - target.X) + Math.Abs(me.Y - target.Y) == 1)
                yield break;
            // The villager may walk off (even to another map) while we approach: on failure, look again.
            IEnumerator walk = Navigation.WalkWithinMap(ctx, who.currentLocation, target, adjacent: true).GetEnumerator();
            while (true)
            {
                bool more;
                try { more = walk.MoveNext(); } catch (JobStop stop) when (!stop.UnexpectedWarp) { break; }
                if (!more) break;
                yield return walk.Current;
            }
        }
        if (who.currentLocation != Game1.currentLocation)
            throw JobContext.Fail(I18n.Get("fail.cannot-reach-npc", new { npc = who.displayName }));
        Point t = who.TilePoint, m = Game1.player.TilePoint;
        if (Math.Abs(m.X - t.X) + Math.Abs(m.Y - t.Y) == 1)
            yield break;

        // Shopkeepers stand behind counters: talk across the counter from two tiles away, as players do.
        foreach (Point across in new[] { new Point(t.X, t.Y + 2), new Point(t.X, t.Y - 2), new Point(t.X + 2, t.Y), new Point(t.X - 2, t.Y) })
        {
            if (!Navigation.IsWalkable(Game1.currentLocation, across))
                continue;
            bool reached = true;
            IEnumerator walk = Navigation.WalkWithinMap(ctx, who.currentLocation, across, adjacent: false).GetEnumerator();
            while (true)
            {
                bool more;
                try { more = walk.MoveNext(); } catch (JobStop stop) when (!stop.UnexpectedWarp) { reached = false; break; }
                if (!more) break;
                yield return walk.Current;
            }
            if (reached && Game1.player.TilePoint == across)
                yield break;
        }
        throw JobContext.Fail(I18n.Get("fail.cannot-reach-npc", new { npc = who.displayName }));
    }

    private static NPC FindNpc(string name)
    {
        NPC? found = Game1.getCharacterFromName(name);
        if (found == null)
        {
            Utility.ForEachVillager(n =>
            {
                if (n.displayName.Equals(name, StringComparison.OrdinalIgnoreCase)) { found = n; return false; }
                return true;
            });
        }
        if (found?.currentLocation == null)
            throw JobContext.Fail(I18n.Get("fail.no-villager", new { name }));
        return found;
    }

    // ---------------------------------------------------------------- tools on tiles

    public IEnumerable UseToolAt(JobContext ctx, string toolName, Point tile)
    {
        Tool tool = Game1.player.Items.OfType<Tool>().FirstOrDefault(t =>
                t.DisplayName.Equals(toolName, StringComparison.OrdinalIgnoreCase) || t.Name.Equals(toolName, StringComparison.OrdinalIgnoreCase) || t.GetType().Name.Equals(toolName, StringComparison.OrdinalIgnoreCase))
            ?? throw JobContext.Fail(I18n.Get("fail.no-tool-called", new { name = toolName }));
        GameLocation loc = Game1.currentLocation;
        foreach (object? s in Navigation.WalkWithinMap(ctx, loc, tile, adjacent: true))
            yield return s;
        // Say what the swing did, so the agent need not walk somewhere to find out whether a tree is down yet.
        float energy = Game1.player.Stamina;
        ctx.Report["before"] = Blockers.At(loc, tile)?.Report ?? "nothing";
        foreach (object? s in Actions.UseTool(ctx, this.Cfg, tool, tile))
            yield return s;
        ctx.Report["after"] = Blockers.At(loc, tile)?.Report ?? "nothing";
        ctx.Report["walkableNow"] = Navigation.IsWalkable(loc, tile);
        ctx.Report["energyUsed"] = (int)Math.Round(energy - Game1.player.Stamina);
        ctx.Report["energy"] = (int)Game1.player.Stamina;
    }

    /// <summary>Walk to a tile in this map, cutting down wild trees and stumps and clearing weeds, stones and twigs on the way.</summary>
    public IEnumerable ClearWay(JobContext ctx, Point tile, bool adjacent)
    {
        foreach (object? s in Navigation.WalkWithinMap(ctx, Game1.currentLocation, tile, adjacent, clearTrees: true))
            yield return s;
        ctx.Report["at"] = new { x = Game1.player.TilePoint.X, y = Game1.player.TilePoint.Y };
        ctx.Report["energy"] = (int)Game1.player.Stamina;
    }

    public IEnumerable InteractAt(JobContext ctx, Point tile)
    {
        foreach (object? s in Navigation.WalkWithinMap(ctx, Game1.currentLocation, tile, adjacent: true))
            yield return s;
        Actions.SelectSafeHand();
        ctx.ExpectingMenu = true;
        bool acted = Actions.Interact(tile);
        foreach (object? s in Actions.Settle(ctx))
            yield return s;
        var lines = new List<string>();
        foreach (object? s in Actions.ReadAndCloseDialogue(ctx, t => { if (lines.LastOrDefault() != t) lines.Add(t); }))
            yield return s;
        if (Game1.activeClickableMenu != null && Game1.activeClickableMenu is not ChatOverlayMenu)
        {
            ctx.Report["openedMenu"] = Game1.activeClickableMenu.GetType().Name;
            Game1.exitActiveMenu();
        }
        ctx.ExpectingMenu = false;
        ctx.Report["somethingHappened"] = acted;
        if (lines.Count > 0)
            ctx.Report["dialogue"] = lines;
    }

    // ---------------------------------------------------------------- watering

    public IEnumerable WaterCrops(JobContext ctx, string? location)
    {
        GameLocation loc = StateTools.ResolveLocation(location ?? "Farm");
        WateringCan can = Actions.FindTool<WateringCan>() ?? throw JobContext.Fail(I18n.Get("fail.no-can"));
        if (loc.IsOutdoors && Game1.IsRainingHere(loc))
        {
            ctx.Report["note"] = "It is raining here, so outdoor crops are already watered.";
            ctx.ReportSummary = I18n.Get("job.watered-by-rain");
            yield break;
        }
        foreach (object? s in Navigation.WalkTo(ctx, loc.NameOrUniqueName, null))
            yield return s;

        int watered = 0;
        var gaveUp = new HashSet<Vector2>();
        var unclaimed = new HashSet<Vector2>();
        while (true)
        {
            Vector2? next = Nearest(ThirstyTiles(loc).Where(t => !gaveUp.Contains(t) && !unclaimed.Contains(t)));
            if (next is not { } tile)
                break;
            bool claimed = false;
            foreach (object? s in ctx.ClaimTile(loc, tile, "farmhand.targets-crops", ok => claimed = ok))
                yield return s;
            if (!claimed)
            {
                unclaimed.Add(tile);
                continue;
            }
            if (can.WaterLeft <= 0)
            {
                foreach (object? s in this.Refill(ctx, can))
                    yield return s;
            }
            Point target = new((int)tile.X, (int)tile.Y);
            IEnumerable walk = Navigation.WalkWithinMap(ctx, loc, target, adjacent: true);
            foreach (object? s in walk)
                yield return s;
            if (!loc.terrainFeatures.TryGetValue(tile, out var current) || current is not HoeDirt { crop: not null } thirsty
                || thirsty.crop.dead.Value || !thirsty.needsWatering() || thirsty.isWatered())
                continue;
            foreach (object? s in Actions.UseTool(ctx, this.Cfg, can, target))
                yield return s;
            if (loc.terrainFeatures.TryGetValue(tile, out TerrainFeature f) && f is HoeDirt dirt && dirt.isWatered())
                watered++;
            else
                gaveUp.Add(tile);
            ctx.Progress($"watering crops ({watered} done)");
        }
        ctx.Report["watered"] = watered;
        ctx.ReportSummary = I18n.Get("job.watered", new { count = watered });
        ctx.Report["waterLeftInCan"] = can.WaterLeft;
        if (gaveUp.Count > 0)
            ctx.Problems.Add($"{gaveUp.Count} tiles could not be watered.");
    }

    private static IEnumerable<Vector2> ThirstyTiles(GameLocation loc) =>
        loc.terrainFeatures.Pairs
            .Where(p => p.Value is HoeDirt { crop: not null } d && !d.crop.dead.Value && d.needsWatering() && !d.isWatered())
            .Select(p => p.Key);

    private IEnumerable Refill(JobContext ctx, WateringCan can)
    {
        GameLocation loc = Game1.currentLocation;
        Point me = Game1.player.TilePoint;
        int w = loc.Map.Layers[0].LayerWidth, h = loc.Map.Layers[0].LayerHeight;
        var water = new List<Point>();
        for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
                if (loc.CanRefillWateringCanOnTile(x, y))
                    water.Add(new Point(x, y));
        if (water.Count == 0)
            throw JobContext.Partial($"The watering can is empty and there is no water in {loc.DisplayName} to refill it.");

        foreach (Point spot in water.OrderBy(p => Math.Abs(p.X - me.X) + Math.Abs(p.Y - me.Y)).Take(8))
        {
            bool reached = true;
            IEnumerator walk = Navigation.WalkWithinMap(ctx, loc, spot, adjacent: true).GetEnumerator();
            while (true)
            {
                bool more;
                try { more = walk.MoveNext(); }
                catch (JobStop stop) when (!stop.UnexpectedWarp) { reached = false; break; }
                if (!more) break;
                yield return walk.Current;
            }
            if (!reached)
                continue;
            int before = can.WaterLeft;
            foreach (object? s in Actions.UseTool(ctx, this.Cfg, can, spot))
                yield return s;
            if (can.WaterLeft > before)
            {
                ctx.Progress("refilled the watering can");
                yield break;
            }
        }
        throw JobContext.Partial("Could not reach water to refill the watering can.");
    }

    // ---------------------------------------------------------------- harvesting

    public IEnumerable HarvestCrops(JobContext ctx, string? location, string? cropFilter)
    {
        GameLocation loc = StateTools.ResolveLocation(location ?? "Farm");
        foreach (object? s in Navigation.WalkTo(ctx, loc.NameOrUniqueName, null))
            yield return s;

        int harvested = 0;
        var gaveUp = new HashSet<Vector2>();
        var unclaimed = new HashSet<Vector2>();
        var gained = new Dictionary<string, int>();
        ctx.Report["harvested"] = harvested;
        ctx.Report["itemsGained"] = gained;
        while (true)
        {
            var ready = loc.terrainFeatures.Pairs
                .Where(p => p.Value is HoeDirt { crop: not null } d && d.readyForHarvest() && !gaveUp.Contains(p.Key) && !unclaimed.Contains(p.Key)
                    && (cropFilter == null || CropMatches(d.crop, cropFilter)))
                .Select(p => p.Key);
            if (Nearest(ready) is not { } tile)
                break;
            bool claimed = false;
            foreach (object? s in ctx.ClaimTile(loc, tile, "farmhand.targets-crops", ok => claimed = ok))
                yield return s;
            if (!claimed)
            {
                unclaimed.Add(tile);
                continue;
            }
            if (Game1.player.isInventoryFull())
            {
                foreach (object? step in this.MakeRoom(ctx))
                    yield return step;
                if (!loc.terrainFeatures.TryGetValue(tile, out var current) || current is not HoeDirt { crop: not null } readyDirt || !readyDirt.readyForHarvest())
                    continue;
                if (Game1.player.isInventoryFull())
                {
                    ctx.StopForFullBackpack();
                    throw JobContext.Partial(I18n.Get("fail.harvest-full", new { count = harvested }));
                }
            }

            Point target = new((int)tile.X, (int)tile.Y);
            foreach (object? s in Navigation.WalkWithinMap(ctx, loc, target, adjacent: true))
                yield return s;

            if (!loc.terrainFeatures.TryGetValue(tile, out var feature) || feature is not HoeDirt { crop: not null } dirt
                || !dirt.readyForHarvest())
                continue;
            var before = InventoryCounts();
            if (dirt.crop.GetHarvestMethod() == HarvestMethod.Scythe)
            {
                MeleeWeapon scythe = Actions.FindScythe() ?? throw JobContext.Fail(I18n.Get("fail.no-scythe"));
                if (Context.IsMultiplayer)
                {
                    // The whole swing can hit crops and forage near the farmer, not just the aimed tile.
                    Vector2 stand = Game1.player.Tile;
                    bool InReach(Vector2 at) => Math.Abs(at.X - stand.X) <= 4 && Math.Abs(at.Y - stand.Y) <= 4;
                    var nearby = loc.terrainFeatures.Pairs.Where(p => p.Key != tile && InReach(p.Key)
                            && p.Value is HoeDirt { crop: not null } d && d.readyForHarvest())
                        .Select(p => (p.Key, Kind: "farmhand.targets-crops"))
                        .Concat(loc.objects.Pairs.Where(p => InReach(p.Key) && p.Value.IsSpawnedObject)
                            .Select(p => (p.Key, Kind: "farmhand.targets-forage")))
                        .Distinct().ToList();
                    bool canSwing = true;
                    foreach (var (at, kind) in nearby)
                    {
                        foreach (object? s in ctx.ClaimTile(loc, at, kind, ok => claimed = ok))
                            yield return s;
                        canSwing &= claimed;
                    }
                    if (!canSwing)
                    {
                        unclaimed.Add(tile);
                        continue;
                    }
                }
                foreach (object? s in Actions.UseTool(ctx, this.Cfg, scythe, target))
                    yield return s;
            }
            else
            {
                Actions.SelectSafeHand();
                Actions.Interact(target);
                foreach (object? s in Actions.Settle(ctx))
                    yield return s;
            }
            if (!(loc.terrainFeatures.TryGetValue(tile, out var f) && f is HoeDirt { crop: not null } after && after.readyForHarvest()))
            {
                ctx.Report["harvested"] = ++harvested;
                foreach (var (name, n) in Diff(before, InventoryCounts()))
                    gained[name] = gained.GetValueOrDefault(name) + n;
            }
            else
            {
                gaveUp.Add(tile);
            }
            ctx.Progress($"harvesting ({harvested} done)");
        }
        ctx.ReportSummary = I18n.Get("job.harvested", new { count = harvested });
        if (gaveUp.Count > 0)
            ctx.Problems.Add($"{gaveUp.Count} ready crops could not be harvested.");
    }

    /// <summary>A crop filter: the harvest's item id (as routines name it), else part of its name.</summary>
    private static bool CropMatches(Crop crop, string filter) =>
        filter.StartsWith("(") ? ItemRegistry.QualifyItemId(crop.indexOfHarvest.Value) == filter : CropName(crop).Contains(filter, StringComparison.OrdinalIgnoreCase);

    private static string CropName(Crop crop) =>
        crop.indexOfHarvest.Value is { Length: > 0 } id ? ItemRegistry.GetDataOrErrorItem("(O)" + id).DisplayName : "";

    // ---------------------------------------------------------------- planting

    public IEnumerable PlantSeeds(JobContext ctx, string seedQuery, int? count, string? location, bool water)
    {
        string qid = StateTools.FindItemId(seedQuery) ?? throw JobContext.Fail(I18n.Get("fail.no-item", new { name = seedQuery }));
        Item? seed = Game1.player.Items.FirstOrDefault(i => i?.QualifiedItemId == qid);
        if (seed == null)
            throw JobContext.Fail(I18n.Get("fail.not-in-backpack", new { item = ItemRegistry.GetDataOrErrorItem(qid).DisplayName }));
        if (!Crop.TryGetData(seed.ItemId, out CropData? data))
            throw JobContext.Fail(I18n.Get("fail.not-seeds", new { item = seed.DisplayName }));

        GameLocation loc = StateTools.ResolveLocation(location ?? "Farm");
        bool seasonless = !loc.IsOutdoors || loc.SeedsIgnoreSeasonsHere();
        if (!seasonless && !data.Seasons.Contains(Game1.season))
            throw JobContext.Fail(I18n.Get("fail.wrong-season", new { item = seed.DisplayName, season = Utility.getSeasonNameFromNumber((int)Game1.season), seasons = I18n.List(data.Seasons.Select(s => Utility.getSeasonNameFromNumber((int)s))) }));

        int have = Game1.player.Items.Where(i => i?.QualifiedItemId == qid).Sum(i => i.Stack);
        int want = Math.Clamp(count ?? have, 0, have);
        if (want == 0)
        {
            ctx.Report["planted"] = 0;
            ctx.Report["tiles"] = Array.Empty<Point>();
            ctx.ReportSummary = I18n.Get("job.planted", new { count = 0 });
            yield break;
        }
        foreach (object? s in Navigation.WalkTo(ctx, loc.NameOrUniqueName, null))
            yield return s;

        Hoe? hoe = Actions.FindTool<Hoe>();
        List<Point> tiles = PickPlantingTiles(loc, want, canTill: hoe != null);
        if (tiles.Count == 0)
            throw JobContext.Fail(I18n.Get("fail.no-soil", new { place = loc.DisplayName }));

        int planted = 0;
        var plantedTiles = new List<Point>();
        ctx.Report["planted"] = 0;
        ctx.Report["tiles"] = plantedTiles.Select(t => new { x = t.X, y = t.Y });
        foreach (Point tile in tiles)
        {
            IEnumerator route = Navigation.WalkWithinMap(ctx, loc, tile, adjacent: true).GetEnumerator();
            using var walk = route as IDisposable;
            bool reached = true;
            while (true)
            {
                bool more;
                try { more = route.MoveNext(); }
                catch (JobStop stop) when (stop.NoPath) { reached = false; break; }
                if (!more) break;
                yield return route.Current;
            }
            if (!reached)
                continue;

            // Clear weeds, stones and twigs, cut grass, then till.
            foreach (object? s in this.ClearTile(ctx, loc, tile))
                yield return s;
            var vec = new Vector2(tile.X, tile.Y);
            if (!loc.terrainFeatures.TryGetValue(vec, out var tf) || tf is not HoeDirt)
            {
                if (hoe == null)
                    continue;
                foreach (object? s in Actions.UseTool(ctx, this.Cfg, hoe, tile))
                    yield return s;
            }
            if (loc.terrainFeatures.TryGetValue(vec, out tf) && tf is HoeDirt { crop: null })
            {
                if (!Actions.Select(i => i.QualifiedItemId == qid))
                    break; // out of seeds
                if (Actions.PlaceHeld(tile) && loc.terrainFeatures.TryGetValue(vec, out tf) && tf is HoeDirt { crop: not null })
                {
                    planted++;
                    plantedTiles.Add(tile);
                    ctx.Report["planted"] = planted;
                    ctx.Progress($"planting ({planted}/{want})");
                    if (planted == want)
                        break;
                }
                yield return new WaitTicks(6);
            }
        }
        if (water && planted > 0 && !(loc.IsOutdoors && Game1.IsRainingHere(loc)))
        {
            foreach (object? s in this.WaterCrops(ctx, loc.NameOrUniqueName))
                yield return s;
        }
        ctx.ReportSummary = I18n.Get("job.planted", new { count = planted });
        if (planted < want)
            ctx.Problems.Add($"Planted {planted} of {want}.");
    }

    private IEnumerable ClearTile(JobContext ctx, GameLocation loc, Point tile)
    {
        var vec = new Vector2(tile.X, tile.Y);
        if (loc.objects.TryGetValue(vec, out SObject obj))
        {
            Tool? tool = obj.IsWeeds() ? Actions.FindScythe() ?? (Tool?)Actions.FindTool<Pickaxe>()
                : obj.IsBreakableStone() ? Actions.FindTool<Pickaxe>()
                : obj.IsTwig() ? Actions.FindTool<Axe>()
                : null;
            for (int i = 0; i < 6 && tool != null && loc.objects.ContainsKey(vec); i++)
            {
                foreach (object? s in Actions.UseTool(ctx, this.Cfg, tool, tile))
                    yield return s;
            }
        }
        if (loc.terrainFeatures.TryGetValue(vec, out var tf) && tf is Grass && Actions.FindScythe() is { } scythe)
        {
            foreach (object? s in Actions.UseTool(ctx, this.Cfg, scythe, tile))
                yield return s;
        }
    }

    /// <summary>Choose soil tiles near the farmhouse (or the farmer): empty tilled soil first, then clearable ground.</summary>
    private static List<Point> PickPlantingTiles(GameLocation loc, int count, bool canTill)
    {
        var chosen = new List<Point>();
        foreach (var pair in loc.terrainFeatures.Pairs)
        {
            if (pair.Value is HoeDirt { crop: null } && !loc.objects.ContainsKey(pair.Key))
                chosen.Add(new Point((int)pair.Key.X, (int)pair.Key.Y));
        }
        Point farmer = Game1.player.TilePoint;
        chosen = chosen.OrderBy(p => Math.Abs(p.X - farmer.X) + Math.Abs(p.Y - farmer.Y)).ToList();
        if (!canTill)
            return chosen;

        Point anchor = loc is Farm farm ? farm.GetMainFarmHouseEntry() + new Point(0, 4) : Game1.player.TilePoint;
        var warpTiles = new HashSet<Point>(loc.warps.Select(w => new Point(w.X, w.Y)));
        int w = loc.Map.Layers[0].LayerWidth, h = loc.Map.Layers[0].LayerHeight;
        var candidates = new List<Point>();
        for (int r = 1; r < 25 && candidates.Count < count * 3; r++)
        {
            for (int x = anchor.X - r; x <= anchor.X + r; x++)
            {
                for (int y = anchor.Y - r; y <= anchor.Y + r; y++)
                {
                    if (Math.Max(Math.Abs(x - anchor.X), Math.Abs(y - anchor.Y)) != r || x < 1 || y < 1 || x >= w - 1 || y >= h - 1)
                        continue;
                    var p = new Point(x, y);
                    if (x == anchor.X || warpTiles.Contains(p))
                        continue; // keep the path in front of the house clear
                    if (IsPlantable(loc, p))
                        candidates.Add(p);
                }
            }
        }
        chosen.AddRange(candidates.OrderBy(p => Math.Abs(p.X - anchor.X) + Math.Abs(p.Y - anchor.Y)));
        return chosen;
    }

    private static bool IsPlantable(GameLocation loc, Point p)
    {
        var vec = new Vector2(p.X, p.Y);
        if (loc.doesTileHaveProperty(p.X, p.Y, "Diggable", "Back") == null)
            return false;
        if (loc.getBuildingAt(vec) != null)
            return false;
        if (loc.terrainFeatures.TryGetValue(vec, out var tf) && tf is not Grass)
            return false;
        if (loc.objects.TryGetValue(vec, out SObject obj) && !(obj.IsWeeds() || obj.IsBreakableStone() || obj.IsTwig()))
            return false;
        if (loc.getLargeTerrainFeatureAt(p.X, p.Y) != null || loc.IsTileOccupiedBy(vec, CollisionMask.Buildings | CollisionMask.Furniture | CollisionMask.Characters | CollisionMask.LocationSpecific))
            return false;
        return true;
    }

    // ---------------------------------------------------------------- forage

    public IEnumerable CollectForage(JobContext ctx, string? location, List<string>? only = null)
    {
        GameLocation loc = StateTools.ResolveLocation(location);
        // Only some kinds: by item id (as routines name them) or by name.
        var kinds = only?.Select(q => StateTools.FindItemId(q) ?? throw JobContext.Fail(I18n.Get("fail.no-item", new { name = q }))).ToHashSet();
        foreach (object? s in Navigation.WalkTo(ctx, loc.NameOrUniqueName, null))
            yield return s;
        var got = new List<string>();
        ctx.Report["pickedUp"] = got.GroupBy(n => n).Select(g => $"{g.Key} x{g.Count()}");
        var gaveUp = new HashSet<Vector2>();
        var unclaimed = new HashSet<Vector2>();
        string? bridgeBlock = null;
        while (true)
        {
            Navigation.RequireMap(loc);
            var forage = loc.objects.Pairs.Where(p => p.Value.IsSpawnedObject && !gaveUp.Contains(p.Key) && !unclaimed.Contains(p.Key) && (kinds == null || kinds.Contains(p.Value.QualifiedItemId))).Select(p => p.Key);
            if (Nearest(forage) is not { } tile)
                break;
            bool claimed = false;
            foreach (object? s in ctx.ClaimTile(loc, tile, "farmhand.targets-forage", ok => claimed = ok))
                yield return s;
            if (!claimed)
            {
                unclaimed.Add(tile);
                continue;
            }
            Point target = new((int)tile.X, (int)tile.Y);
            if (Navigation.BeachBridgeBlock(loc, target) is { } bridge)
            {
                bridgeBlock = bridge;
                gaveUp.Add(tile);
                continue;
            }
            SObject obj = loc.objects[tile];
            if (!Game1.player.couldInventoryAcceptThisItem(obj))
            {
                foreach (object? step in this.MakeRoom(ctx))
                    yield return step;
                if (!loc.objects.TryGetValue(tile, out var remaining) || remaining != obj)
                    continue;
                if (!Game1.player.couldInventoryAcceptThisItem(obj))
                {
                    ctx.StopForFullBackpack();
                    throw JobContext.Partial(I18n.Get("fail.forage-full", new { count = got.Count }));
                }
            }
            bool reached = true;
            IEnumerator walk = Navigation.WalkWithinMap(ctx, loc, target, adjacent: true).GetEnumerator();
            while (true)
            {
                bool more;
                try { more = walk.MoveNext(); }
                catch (JobStop stop) when (!stop.UnexpectedWarp) { reached = false; break; }
                if (!more) break;
                yield return walk.Current;
            }
            if (!reached) { gaveUp.Add(tile); continue; }
            if (!loc.objects.TryGetValue(tile, out var stillThere) || stillThere != obj)
                continue;
            string name = obj.DisplayName;
            Actions.SelectSafeHand();
            Actions.Interact(target);
            foreach (object? s in Actions.Settle(ctx))
                yield return s;
            if (loc.objects.ContainsKey(tile)) gaveUp.Add(tile);
            else { got.Add(name); ctx.Progress($"foraging ({got.Count} picked up)"); }
        }
        if (bridgeBlock != null)
        {
            ctx.Problems.Add(bridgeBlock);
            var blockers = ctx.Report.GetValueOrDefault("blockedBy") as IEnumerable<string> ?? Array.Empty<string>();
            ctx.Report["blockedBy"] = blockers.Append(bridgeBlock).ToArray();
        }
        ctx.ReportSummary = I18n.Get("job.collected", new { count = got.Count });
        if (gaveUp.Count > 0)
            ctx.Problems.Add($"{gaveUp.Count} forage items could not be reached.");
    }

    // ---------------------------------------------------------------- shopping

    /// <summary>Shop id to the map its counter is in.</summary>
    public static readonly Dictionary<string, string> ShopLocations = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SeedShop"] = "SeedShop",
        ["Joja"] = "JojaMart",
        ["FishShop"] = "FishShop",
        ["Blacksmith"] = "Blacksmith",
        ["AnimalShop"] = "AnimalShop",
        ["Saloon"] = "Saloon",
        ["Carpenter"] = "ScienceHouse",
        ["Hospital"] = "Hospital",
        ["Traveler"] = "Forest", // the Traveling Cart: Fridays and Sundays until 8pm, no counter tile (see TravelingCart)
    };

    /// <summary>The Traveling Cart's counter and where to stand, while it is in the forest and open; else null.</summary>
    private static (Point counter, Point stand)? TravelingCart()
    {
        // travelingMerchantDay is only set once someone enters the forest that day: ask the game's own rule instead.
        if (Game1.getLocationFromName("Forest") is not StardewValley.Locations.Forest forest || !forest.ShouldTravelingMerchantVisitToday() || Game1.timeOfDay >= 2000)
            return null;
        Point cart = forest.GetTravelingMerchantCartTile();
        return (new Point(cart.X + 4, cart.Y + 1), new Point(cart.X + 4, cart.Y + 2));
    }

    /// <summary>Find which shop sells an item and at what price. Joja is only used if asked for or nothing else sells it.</summary>
    public static (string shop, ISalable salable, int price, int stock)? FindInShops(string qid, string? onlyShop)
    {
        if (onlyShop != null && !ShopLocations.ContainsKey(onlyShop))
            throw JobContext.Fail(I18n.Get("fail.unknown-shop", new { shop = onlyShop, shops = string.Join(", ", ShopLocations.Keys) }));
        // The Traveling Cart only when it is open today; Joja last.
        IEnumerable<string> shops = onlyShop != null ? new[] { onlyShop }
            : ShopLocations.Keys.Where(s => s != "Traveler" || TravelingCart() != null).OrderBy(s => s == "Joja" ? 1 : 0);
        foreach (string shop in shops)
        {
            Dictionary<ISalable, ItemStockInformation> stock;
            try { stock = ShopBuilder.GetShopStock(shop); }
            catch { continue; }
            foreach (var pair in stock)
            {
                if (pair.Key is Item item && item.QualifiedItemId == qid && pair.Value.TradeItem == null)
                    return (shop, pair.Key, pair.Value.Price, pair.Value.Stock);
            }
        }
        return null;
    }

    internal static bool BackpackShopOpen() =>
        Game1.timeOfDay is >= 900 and < 1700 && BackpackShopOpensToday();

    internal static bool BackpackShopOpensToday() =>
        Game1.getLocationFromName("Town") is { } town && !GameLocation.AreStoresClosedForFestival()
        && !(town.IsGreenRainingHere() && Game1.year == 1)
        && (Game1.shortDayNameFromDayOfSeason(Game1.dayOfMonth) != "Wed"
            || Utility.HasAnyPlayerSeenEvent("191393") || Game1.player.HasTownKey);

    private static int CheckBackpackPurchase()
    {
        int price = DayRecordRules.BackpackPrice(Game1.player.MaxItems)
            ?? throw JobContext.Fail(I18n.Get("fail.backpack-largest"));
        if (Game1.player.Money < price)
            throw JobContext.Fail(I18n.Get("fail.backpack-afford", new { price }));
        if (!BackpackShopOpen())
            throw JobContext.Fail(I18n.Get("fail.backpack-shop-closed"));
        return price;
    }

    public IEnumerable BuyBackpack(JobContext ctx)
    {
        int price = CheckBackpackPurchase();
        int slots = Game1.player.MaxItems + 12;
        HolidayChecks.Spend(this.Cfg, HolidaySpendSite.Backpack, price);
        bool standing = Confirm.CanSpendWithoutAsking(this.Cfg, price, ctx.AlwaysAsk);
        if (!standing && this.UnattendedSelfPlay && !ctx.AlwaysAsk && this.Cfg.InvitedFarmhandPermissions == null)
            throw JobContext.Fail(I18n.Get("fail.backpack-spend-permission"));
        foreach (object? tick in this.ConfirmSpend(ctx, price,
            I18n.Get("ask.buy-backpack", new { slots, price }), I18n.Get("fail.said-no-buy")))
            yield return tick;

        foreach (object? step in Navigation.WalkTo(ctx, "SeedShop", null))
            yield return step;
        GameLocation shop = Game1.currentLocation;
        Point? display = null;
        foreach (Point tile in FindTileActions(shop, "BuyBackpack"))
        {
            bool reached = true;
            foreach (object? step in Attempt(Navigation.WalkWithinMap(ctx, shop, tile, adjacent: true), _ => reached = false))
                yield return step;
            if (reached)
            {
                display = tile;
                break;
            }
        }
        if (display is not { } target)
            throw JobContext.Fail(I18n.Get("fail.backpack-display"));

        if (CheckBackpackPurchase() != price)
            throw JobContext.Fail(I18n.Get("fail.backpack-changed"));

        ctx.ExpectingMenu = true;
        Actions.SelectSafeHand();
        Actions.Interact(target);
        yield return new WaitTicks(4);
        if (Game1.activeClickableMenu is not DialogueBox { isQuestion: true } box
            || shop.lastQuestionKey != "Backpack"
            || box.responses.FirstOrDefault(r => r.responseKey == "Purchase") is not { } purchase)
        {
            Actions.CloseDialogue();
            throw JobContext.Fail(I18n.Get("fail.backpack-display"));
        }

        Confirm.RequireFarmhandPermission(this.Cfg, Permission.Spend);
        HolidayChecks.Spend(this.Cfg, HolidaySpendSite.Backpack, price);
        box.closeDialogue();
        int moneyBefore = Game1.player.Money;
        shop.answerDialogue(purchase);
        HolidayChecks.Active(this.Cfg)?.Paid(I18n.Get("backpack.name", new { slots }), moneyBefore - Game1.player.Money);
        if (Game1.player.MaxItems == slots)
        {
            string name = I18n.Get("backpack.name", new { slots });
            ctx.Report["purchase"] = new BoughtItem(name, 1, moneyBefore - Game1.player.Money, BackpackSlots: slots);
            if (this.UnattendedSelfPlay && standing)
                ctx.Report["unattendedPurchase"] = true;
            ctx.Report["backpackSlots"] = slots;
        }
        foreach (object? step in Actions.Settle(ctx))
            yield return step;
        Actions.CloseDialogue();
        foreach (object? step in Actions.Settle(ctx))
            yield return step;
        ctx.ExpectingMenu = false;
        if (Game1.player.MaxItems != slots)
            throw JobContext.Fail(I18n.Get("fail.backpack-changed"));
        ctx.ReportSummary = I18n.Get("job.backpack-slots", new { count = slots });
    }

    private static IEnumerable<Point> FindTileActions(GameLocation location, string action)
    {
        if (location.Map.GetLayer("Buildings") is not { } layer)
            yield break;
        for (int y = 0; y < layer.LayerHeight; y++)
            for (int x = 0; x < layer.LayerWidth; x++)
                if (location.GetTilePropertySplitBySpaces("Action", "Buildings", x, y).FirstOrDefault() == action)
                    yield return new Point(x, y);
    }

    private IEnumerable ConfirmSpend(JobContext ctx, int total, string question, string denied, Action? onPlayerApproval = null,
        PurchasePurpose purpose = PurchasePurpose.General)
    {
        HolidayChecks.Spend(this.Cfg, HolidaySpendSite.Confirm, total);
        if (Confirm.CanSpendWithoutAsking(this.Cfg, total, ctx.AlwaysAsk))
            yield break;
        bool yes = false;
        var decision = new SpendDecision(Campaigns.Today, total, ctx.Name, this.selfPlay(), ctx.Autonomous, SpendAnswer.NoAnswer, purpose);
        MemoryStore? memory = this.campaignMemory;
        var history = memory?.ReadSpendAnswers() ?? Array.Empty<SpendDecision>();
        int? offer = decision.Counted && !this.Cfg.IsUnattended && !ctx.AlwaysAsk
            ? TrustRules.Offer(history, Math.Max(this.Cfg.Autopilot.ConfirmSpendAbove, this.Cfg.EarnedSpendLimit)) : null;
        void Record(SpendAnswer answer)
        {
            if (memory == null)
                return;
            var recorded = decision with { Answer = answer };
            var updated = TrustRules.Append(history, recorded);
            bool saved = memory.WriteSpendAnswers(updated);
            if (saved && answer == SpendAnswer.EarnedLimit && offer is { } limit && memory.WriteTrustLimit(limit))
                this.Cfg.EarnedSpendLimit = limit;
            if (this.Cfg.EarnedSpendLimit > 0 && TrustRules.ShouldNarrow(updated, recorded))
            {
                memory.WriteTrustLimit(this.Cfg.EarnedSpendLimit = 0);
                TrustDay.MarkNarrowed();
            }
        }
        foreach (object? tick in Confirm.AskPlayer(ctx, this.Cfg, this.helper, Permission.Spend, question, answer => yes = answer,
            earnedOffer: offer, recordSpend: Record))
            yield return tick;
        if (!yes)
            throw JobContext.Fail(denied);
        onPlayerApproval?.Invoke();
    }

    public IEnumerable Buy(JobContext ctx, string itemQuery, int count, string? shopId, PurchasePurpose purpose)
    {
        string qid = StateTools.FindItemId(itemQuery) ?? throw JobContext.Fail(I18n.Get("fail.no-item", new { name = itemQuery }));
        string name = ItemRegistry.GetDataOrErrorItem(qid).DisplayName;
        var found = FindInShops(qid, shopId) ?? throw JobContext.Fail(shopId != null ? I18n.Get("fail.not-sold-at", new { item = name, shop = StardewPilot.Apprentice.ApprenticeService.GameNames().Shop(shopId) }) : I18n.Get("fail.not-sold", new { item = name }));
        if (found.stock != int.MaxValue && found.stock < count)
            count = found.stock;
        long requested = (long)found.price * count;
        HolidayChecks.Spend(this.Cfg, HolidaySpendSite.Buy, requested);
        if (requested > int.MaxValue)
            throw JobContext.Fail("The order costs more gold than the farmer can carry.");
        int total = (int)requested;
        bool couldSpendWithoutAsking = Confirm.CanSpendWithoutAsking(this.Cfg, total, ctx.AlwaysAsk);
        if (Game1.player.Money < total)
            throw JobContext.Fail(I18n.Get("fail.too-dear", new { count, item = name, total, money = Game1.player.Money }));
        bool CanUseEarnedLimit(int cost) => TrustRules.CanUseLimit(this.Cfg.EarnedSpendLimit,
            this.Cfg.Autopilot.ConfirmSpendAbove, TrustDay.Total, cost, ctx.Autonomous, purpose, this.Cfg.IsUnattended,
            HolidayChecks.Active(this.Cfg) != null, this.Cfg.InvitedFarmhandPermissions != null, ctx.AlwaysAsk);
        bool earned = !couldSpendWithoutAsking && CanUseEarnedLimit(total);
        if (!earned)
        {
            foreach (object? tick in this.ConfirmSpend(ctx, total, I18n.Get("ask.buy", new { count, item = name, total }),
                         I18n.Get("fail.said-no-buy"), purpose: purpose))
                yield return tick;
        }

        string shopMap = ShopLocations[found.shop];
        if (found.shop == "Traveler" && TravelingCart() == null)
            throw JobContext.Fail(I18n.Get("fail.cart-closed"));
        foreach (object? s in Navigation.WalkTo(ctx, shopMap, null))
            yield return s;
        (Point counter, Point stand) = (found.shop == "Traveler" ? TravelingCart() : FindCounter(Game1.currentLocation, found.shop))
            ?? throw JobContext.Fail(I18n.Get("fail.no-counter", new { shop = StardewPilot.Apprentice.ApprenticeService.GameNames().Shop(found.shop), place = Game1.currentLocation.DisplayName }));
        foreach (object? s in Navigation.WalkWithinMap(ctx, Game1.currentLocation, stand, adjacent: false))
            yield return s;

        ctx.ExpectingMenu = true;
        Actions.SelectSafeHand();
        Actions.Interact(counter);
        yield return new WaitTicks(4);
        // Marnie, Robin and Clint ask what you want before their shop opens: answer "Supplies" or "Shop".
        if (Game1.activeClickableMenu is DialogueBox { isQuestion: true } question
            && Array.FindIndex(question.responses, r => r.responseKey is "Supplies" or "Shop") is int pick and >= 0)
        {
            // Answer the way the box does when the player picks a line: close it, then let the location act on the answer
            // (for Marnie: "Marnie_Supplies", which opens her shop).
            Response answer = question.responses[pick];
            question.closeDialogue();
            Game1.currentLocation.answerDialogue(answer);
            for (int i = 0; i < 60 && Game1.activeClickableMenu is not ShopMenu; i++)
                yield return new WaitTicks(1);
        }
        if (Game1.activeClickableMenu is DialogueBox)
        {
            string? why = Actions.CloseDialogue();
            throw JobContext.Fail(I18n.Get("fail.shop-closed-why", new { why }));
        }
        if (Game1.activeClickableMenu is not ShopMenu shopMenu)
            throw JobContext.Fail(I18n.Get("fail.shop-closed"));

        ISalable? salable = shopMenu.forSale.FirstOrDefault(s => s is Item i && i.QualifiedItemId == qid);
        if (salable == null)
        {
            shopMenu.exitThisMenu();
            throw JobContext.Fail(I18n.Get("fail.not-on-sale", new { item = name }));
        }

        var tryPurchase = this.helper.Reflection.GetMethod(shopMenu, "tryToPurchaseItem");
        int bought = 0, pricePaid = 0;
        bool unattendedPurchase = this.UnattendedSelfPlay && couldSpendWithoutAsking;
        while (bought < count)
        {
            Item probe = ItemRegistry.Create(qid);
            if (!Game1.player.couldInventoryAcceptThisItem(probe))
            {
                ctx.Problems.Add($"The backpack is full; bought {bought} of {count}.");
                break;
            }
            var stock = shopMenu.itemPriceAndStock[salable];
            int batch = Math.Min(Math.Min(count - bought, stock.Stock), Math.Max(1, probe.maximumStackSize()));
            if (batch <= 0 || stock.TradeItem != null || stock.Price > found.price)
            {
                ctx.Problems.Add(I18n.Get("fail.shop-stock-changed", new { item = name }));
                break;
            }

            int moneyBefore = Game1.player.Money;
            int received = 0;
            Confirm.RequireFarmhandPermission(this.Cfg, Permission.Spend);
            int batchCost = stock.Price * batch;
            HolidayChecks.Spend(this.Cfg, HolidaySpendSite.Buy, batchCost);
            if (earned && !Confirm.CanSpendWithoutAsking(this.Cfg, batchCost, ctx.AlwaysAsk) && !CanUseEarnedLimit(batchCost))
            {
                ctx.Problems.Add(I18n.Get("fail.would-ask", new { question = I18n.Get("ask.buy", new { item = name, count = batch, total = batchCost }) }));
                break;
            }
            tryPurchase.Invoke<bool>(salable, null, batch, 0, 0);
            if (shopMenu.heldItem is Item held)
            {
                shopMenu.heldItem = null;
                received = held.Stack;
                Item? leftover = Game1.player.addItemToInventory(held);
                if (leftover != null)
                    Game1.createItemDebris(leftover, Game1.player.getStandingPosition(), Game1.player.FacingDirection);
            }
            int paid = moneyBefore - Game1.player.Money;
            HolidayChecks.Active(this.Cfg)?.Paid(name, paid);
            if (earned)
                TrustDay.Paid(paid);
            if (received == 0 && paid <= 0)
            {
                ctx.Problems.Add($"The shop refused the purchase after {bought} {name}.");
                break;
            }
            bought += batch;
            pricePaid += paid;
            ctx.Report["purchase"] = new BoughtItem(name, bought, pricePaid, ItemId: qid);
            if (unattendedPurchase)
                ctx.Report["unattendedPurchase"] = true;
            ctx.Progress($"buying {name} ({bought}/{count})");
            yield return new WaitTicks(5);
        }
        shopMenu.exitThisMenu();
        ctx.ExpectingMenu = false;
        ctx.Report["bought"] = $"{name} x{bought}";
        ctx.ReportSummary = I18n.Get("job.bought", new { item = name, count = bought, value = pricePaid.ToString("N0") });
        ctx.Report["pricePaidEach"] = bought > 0 ? pricePaid / bought : found.price;
        ctx.Report["moneyLeft"] = Game1.player.Money;
    }

    /// <summary>The counter tile that opens this shop, and where the customer stands.</summary>
    private static (Point counter, Point stand)? FindCounter(GameLocation loc, string shopId)
    {
        var layer = loc.Map.Layers[0];
        return ShopCounter.Find(shopId, layer.LayerWidth, layer.LayerHeight,
            (x, y) => loc.GetTilePropertySplitBySpaces("Action", "Buildings", x, y)) is { } counter
            ? (new Point(counter.X, counter.Y), new Point(counter.StandX, counter.StandY)) : null;
    }

    // ---------------------------------------------------------------- shipping

    private Dictionary<Item, int> CampaignReserves(bool includeBundleItems)
    {
        if (includeBundleItems || this.campaignMemory == null)
            return new();
        var campaigns = this.campaignMemory.ReadCampaigns().Active.Where(e => e.Target.Kind == "bundles").ToArray();
        if (campaigns.Length == 0 || Game1.MasterPlayer.mailReceived.Contains("JojaMember"))
            return new();
        var needs = BundleHelper.Status().Where(b => campaigns.Any(e => Campaigns.Covers(e.Target, b.Room)))
            .SelectMany(b => b.Needs);
        return BundleHelper.Reserve(needs, Game1.player.Items.Where(item => item != null));
    }

    public IEnumerable Ship(JobContext ctx, List<(string item, int? count)> wanted, bool includeBundleItems)
    {
        var reserves = this.CampaignReserves(includeBundleItems);
        var toShip = new Dictionary<Item, int>(ReferenceEqualityComparer.Instance);
        var considered = new HashSet<Item>(ReferenceEqualityComparer.Instance);
        var skipped = new List<string>();
        int Keep(Item stack) => includeBundleItems || BundleHelper.BundleNeeding(stack, includeUndiscovered: true) == null
            ? 0 : Math.Max(1, reserves.GetValueOrDefault(stack));
        IEnumerable<string> Kept()
        {
            if (includeBundleItems)
                yield break;
            foreach (Item stack in considered.Where(Game1.player.Items.Contains))
            {
                if (BundleHelper.BundleNeeding(stack, includeUndiscovered: true) is not { } bundle)
                    continue;
                int reserved = reserves.GetValueOrDefault(stack);
                yield return I18n.Get(reserved > 0 ? "ship.kept-for-campaigns" : "ship.kept-for-bundle",
                    new { item = stack.DisplayName, count = Math.Min(stack.Stack, Math.Max(1, reserved)), bundle });
            }
        }
        foreach (var (query, count) in wanted)
        {
            string qid = StateTools.FindItemId(query) ?? throw JobContext.Fail(I18n.Get("fail.no-item", new { name = query }));
            var stacks = Game1.player.Items.Where(i => StateTools.SameItem(i, qid, query) && i.canBeShipped()).ToList();
            if (stacks.Count == 0)
            {
                skipped.Add(I18n.Get("ship.none", new { item = ItemRegistry.GetDataOrErrorItem(qid).DisplayName }));
                continue;
            }
            int remaining = count ?? stacks.Sum(s => s.Stack);
            foreach (Item stack in stacks)
            {
                if (remaining <= 0) break;
                considered.Add(stack);
                int planned = toShip.GetValueOrDefault(stack);
                int n = Math.Min(remaining, stack.Stack - Keep(stack) - planned);
                if (n <= 0) continue;
                toShip[stack] = planned + n;
                remaining -= n;
            }
        }
        if (toShip.Count == 0)
            throw JobContext.Fail(I18n.Get("fail.nothing-to-ship", new { why = string.Join("; ", skipped.Concat(Kept())) }));

        HolidayChecks.Require(this.Cfg, Permission.Ship);
        if (HolidayChecks.Active(this.Cfg) is { } holiday && !toShip.Any(entry => HolidayChecks.Available(holiday, entry.Key) > 0))
            HolidayChecks.Removal(this.Cfg, HolidayItemSite.Ship, toShip.Keys.First(), 1);
        int value = toShip.Sum(t => Utility.getSellToStorePriceOfItem(t.Key, countStack: false) * t.Value);
        string list = I18n.List(toShip.Select(t => $"{t.Key.DisplayName} x{t.Value}"));
        bool yes = false;
        foreach (object? s in Confirm.Ask(ctx, this.Cfg, this.helper, Permission.Ship, I18n.Get("ask.ship", new { items = list, value }), a => yes = a))
            yield return s;
        if (!yes)
            throw JobContext.Fail(I18n.Get("fail.said-no-ship"));

        Farm farm = Game1.getFarm();
        Building bin = farm.buildings.FirstOrDefault(b => b is ShippingBin) ?? throw JobContext.Fail(I18n.Get("fail.no-bin"));
        foreach (object? s in Navigation.WalkTo(ctx, "Farm", null))
            yield return s;
        foreach (object? s in Navigation.WalkWithinMap(ctx, farm, new Point(bin.tileX.Value, bin.tileY.Value), adjacent: true))
            yield return s;
        Actions.Face(new Point(bin.tileX.Value, bin.tileY.Value));

        var shipped = new List<string>();
        var shipments = new List<ShippedItem>();
        ctx.Report["shipments"] = shipments;
        reserves = this.CampaignReserves(includeBundleItems);
        skipped.AddRange(Kept());
        foreach (var (item, planned) in toShip)
        {
            Confirm.RequireFarmhandPermission(this.Cfg, Permission.Ship);
            if (!Game1.player.Items.Contains(item))
                continue;
            int n = Math.Min(planned, item.Stack - Keep(item));
            if (n > 0)
                n = HolidayChecks.Removal(this.Cfg, HolidayItemSite.Ship, item, n, allowLess: true);
            if (n <= 0)
                continue;
            if (n >= item.Stack)
            {
                farm.shipItem(item, Game1.player);
            }
            else
            {
                Item part = item.getOne();
                part.Stack = n;
                item.Stack -= n;
                farm.getShippingBin(Game1.player).Add(part);
                farm.showShipment(part, playThrowSound: false);
                farm.lastItemShipped = part;
            }
            shipped.Add($"{item.DisplayName} x{n}");
            shipments.Add(ShippedItem.Capture(item, n, item.sellToStorePrice(-1L) * n));
            ctx.Progress("shipping");
            yield return new WaitTicks(10);
        }
        ctx.Report["shipped"] = shipped;
        int shippedValue = shipments.Sum(item => item.Value);
        ctx.Report["estimatedValue"] = shippedValue;
        ctx.ReportSummary = I18n.Get("job.shipped", new { count = shipments.Sum(item => item.Count), value = shippedValue.ToString("N0") });
        if (skipped.Count > 0)
            ctx.Report["skipped"] = skipped;
    }

    // ---------------------------------------------------------------- chests

    public IEnumerable Store(JobContext ctx, List<string>? items, bool allButTools, Point? chestTile, string? location, string? chestId = null)
    {
        foreach (object? s in this.GoToChest(ctx, chestTile, location, c => chest = c, chestId: chestId))
            yield return s;
        Chest box = chest!;
        var toStore = Game1.player.Items.Where(i => i != null && !(i is Tool) &&
            (allButTools || (items?.Any(q => StateTools.SameItem(i, StateTools.FindItemId(q) ?? "", q)) ?? false))).ToList();
        // Nothing to store is a failure that says so, not "done, stored []". Inside a routine (which runs the same steps
        // every day) an empty backpack is normal: the step stays done there.
        if (toStore.Count == 0 && !ctx.AlwaysAsk)
            throw JobContext.Fail(I18n.Get("fail.nothing-to-store", new { items = allButTools ? "-" : string.Join(", ", items ?? new List<string>()) }));
        var stored = new List<string>();
        bool locked = false;
        foreach (object? s in LockChest(ctx, box, ok => locked = ok))
            yield return s;
        if (!locked)
            throw JobContext.Fail(I18n.Get("fail.chest-in-use"));
        try
        {
            stored = PutInto(box, toStore, out bool full);
            if (full)
                ctx.Problems.Add("The chest is full.");
        }
        finally
        {
            box.GetMutex().ReleaseLock();
        }
        ctx.Report["stored"] = stored;
        ctx.ReportSummary = I18n.Get("job.stored", new { count = stored.Count });
        ctx.Progress();
    }

    /// <summary>Move items from the backpack into a chest (existing stacks first). Stops at the first item that does not fit.</summary>
    public static List<string> PutInto(Chest box, IEnumerable<Item> items, out bool full)
    {
        var stored = new List<string>();
        full = false;
        foreach (Item item in items)
        {
            int before = item.Stack;
            // Take the item out of the backpack before the chest takes it, as the game's chest menu does: an item in two
            // net lists at once changes its net parent, which co-op logs as a warning and can desync between players.
            int slot = Game1.player.Items.IndexOf(item);
            if (slot >= 0)
                Game1.player.Items[slot] = null;
            Item? left = box.addItem(item);
            if (left == null)
            {
                stored.Add($"{item.DisplayName} x{before}");
            }
            else
            {
                // Part of the stack may have gone onto existing stacks; the rest goes back where it was.
                if (slot >= 0)
                    Game1.player.Items[slot] = left;
                if (left.Stack < before)
                    stored.Add($"{item.DisplayName} x{before - left.Stack}");
                full = true;
                break;
            }
        }
        return stored;
    }

    /// <summary>Take a chest's lock, as the game does when a player opens it, so two players never change it at once. Waits up to two seconds.</summary>
    private static IEnumerable LockChest(JobContext ctx, Chest box, Action<bool> done)
    {
        bool? got = null;
        bool waiting = true;
        NetMutex mutex = box.GetMutex();
        mutex.RequestLock(() =>
        {
            if (waiting && !ctx.Ended)
            {
                got = true;
                ctx.ReleasePendingLock = mutex.ReleaseLock;
            }
            else
                mutex.ReleaseLock(); // The host can grant the lock after the job stopped waiting.
        }, () => got = false);
        for (int t = 0; t < 120 && got == null; t++)
            yield return null;
        waiting = false;
        ctx.ReleasePendingLock = null;
        done(got == true && mutex.IsLockHeld());
    }

    public IEnumerable CraftItems(JobContext ctx, string item, int count) =>
        Crafting.Run(ctx, this.Cfg, this.helper, item, count);

    public IEnumerable Take(JobContext ctx, string itemQuery, int? count, Point? chestTile, string? location, int minQuality = 0, string? chestId = null, Action? beforeWithdraw = null)
    {
        string qid = StateTools.FindItemId(itemQuery) ?? throw JobContext.Fail(I18n.Get("fail.no-item", new { name = itemQuery }));
        string name = ItemRegistry.GetDataOrErrorItem(qid).DisplayName;
        // Several items can share a shown name (there are many "Stone"s): match the name as well as the id.
        bool Matches(Item? i) => i != null && (i.QualifiedItemId == qid || i.DisplayName.Equals(itemQuery.Trim(), StringComparison.OrdinalIgnoreCase)) && i.Quality >= minQuality;
        // Without a tile, go to the nearest chest (or fridge) that has the item.
        foreach (object? s in this.GoToChest(ctx, chestTile, location, c => chest = c, prefer: c => c.GetItemsForPlayer().Any(Matches), allowFridge: true, chestId: chestId))
            yield return s;
        Chest box = chest!;
        bool locked = false;
        foreach (object? step in LockChest(ctx, box, ok => locked = ok))
            yield return step;
        if (!locked)
            throw JobContext.Fail(I18n.Get("fail.chest-in-use"));
        int got = 0;
        try
        {
            beforeWithdraw?.Invoke();
            StardewValley.Inventories.IInventory items = box.GetItemsForPlayer();
            int want = count ?? int.MaxValue;
            // Lowest quality that is good enough first, so better items stay for later.
            foreach (Item item in items.Where(Matches).OrderBy(i => i.Quality).ToList())
            {
                if (got >= want) break;
                int n = Math.Min(want - got, item.Stack);
                Item part = n == item.Stack ? item : item.getOne();
                part.Stack = n;
                if (!Game1.player.couldInventoryAcceptThisItem(part)) { ctx.Problems.Add("The backpack is full."); break; }
                if (part == item) items.Remove(item); else item.Stack -= n;
                Game1.player.addItemToInventory(part);
                got += n;
            }
            items.RemoveEmptySlots();
        }
        finally
        {
            box.GetMutex().ReleaseLock();
        }
        if (got == 0 && ctx.Problems.Contains("The backpack is full."))
            throw JobContext.Fail(I18n.Get("fail.backpack-full-take", new { item = name }));
        if (got == 0)
            throw JobContext.Fail(minQuality > 0
                ? I18n.Get("fail.chest-lacks-quality", new { item = name, quality = I18n.Get("quality." + ItemFinder.QualityName(minQuality)) })
                : I18n.Get("fail.chest-lacks", new { item = name }));
        ctx.Report["took"] = $"{name} x{got}";
        ctx.ReportSummary = I18n.Get("job.took", new { item = name, count = got });
        ctx.Progress();
    }

    // ---------------------------------------------------------------- put things away

    public IEnumerable PutAway(JobContext ctx, bool includeToolbar, List<string>? only)
    {
        var storage = new StorageReport();
        foreach (object? step in this.PutAwayItems(ctx, storage, includeToolbar, only, null))
            yield return step;
        ctx.Report["stored"] = storage.Stored;
        ctx.Report["stayed"] = storage.Stayed;
        ctx.ReportSummary = I18n.Get("job.stored", new { count = storage.Stored.Count });
        if (storage.Stored.Count == 0 && !includeToolbar && Game1.player.MaxItems <= PutAwayPlan.ToolbarSlots)
            ctx.Report["note"] = "The backpack is only the toolbar row, which is kept by default. Say so (includeToolbar) to put those items away too.";
    }

    /// <summary>
    /// The chests and fridges the player stores things in, on every map but other farmers' homes, as the planner sees
    /// them, with the real chests at the same index. Junimo chests are left out: they are a shared transfer box.
    /// </summary>
    private static (List<Box> boxes, List<Chest> chests) StorageBoxes()
    {
        var boxes = new List<Box>();
        var chests = new List<Chest>();
        FarmHouse myHome = Utility.getHomeOfFarmer(Game1.player);
        void Add(GameLocation loc, Point tile, Chest c, bool isFridge)
        {
            var box = new Box { Index = boxes.Count, Map = loc.NameOrUniqueName, X = tile.X, Y = tile.Y, IsFridge = isFridge };
            foreach (Item? i in c.GetItemsForPlayer())
            {
                if (i != null)
                    box.Stacks.Add((i.QualifiedItemId, i.Category, i.Stack));
            }
            boxes.Add(box);
            chests.Add(c);
        }
        Utility.ForEachLocation(loc =>
        {
            if (loc is FarmHouse home && home != myHome)
                return true;
            if ((!Context.IsMultiplayer || loc == myHome)
                && loc.GetFridge(onlyUnlocked: true) is { } fridge && loc.GetFridgePosition() is { } fridgeTile)
                Add(loc, fridgeTile, fridge, isFridge: true);
            foreach (var pair in loc.objects.Pairs)
            {
                // In co-op a matching stack doesn't establish ownership. Use the player's home or a chest
                // explicitly owned by them. Unowned shared chests are skipped even for the host.
                if (pair.Value is Chest c && ItemFinder.IsStorageChest(c) && c.SpecialChestType != Chest.SpecialChestTypes.JunimoChest
                    && (!Context.IsMultiplayer || c.owner.Value == Game1.player.UniqueMultiplayerID
                        || (c.owner.Value == 0 && loc == myHome)))
                    Add(loc, new Point((int)pair.Key.X, (int)pair.Key.Y), c, isFridge: c.fridge.Value);
            }
            return true;
        });
        return (boxes, chests);
    }

    private static string ChestWords(Box box, Chest c)
    {
        GameLocation? location = Game1.getLocationFromName(box.Map);
        string chest = location?.GetFridge(onlyUnlocked: false) == c ? I18n.Get("store.fridge") : c.DisplayName;
        return I18n.Get("store.chest-position", new { chest, x = box.X, y = box.Y, map = location?.DisplayName ?? box.Map });
    }

    /// <summary>Run a step; a failure (not a stop or cancel) is passed to <paramref name="failed"/> instead of ending the job.</summary>
    internal static IEnumerable Attempt(IEnumerable step, Action<string> failed)
    {
        IEnumerator e = step.GetEnumerator();
        while (true)
        {
            bool more;
            try { more = e.MoveNext(); }
            catch (JobStop stop) when (stop.Outcome == JobOutcome.Failed)
            {
                failed(stop.Message);
                yield break;
            }
            if (!more) yield break;
            yield return e.Current;
        }
    }

    private Chest? chest;

    /// <summary>
    /// Walk next to a chest: the one at the tile, else the nearest one <paramref name="prefer"/> accepts, else the nearest.
    /// Player chests (Junimo chests and mini-fridges included) always count; the house fridge only when allowed or named by its tile.
    /// </summary>
    private IEnumerable GoToChest(JobContext ctx, Point? chestTile, string? location, Action<Chest> found, Func<Chest, bool>? prefer = null, bool allowFridge = false, string? chestId = null)
    {
        // A chest a routine names by its id: wherever it stands now (a kick moves a chest).
        if (chestId != null)
        {
            // Routines keep the chest's place next to its id ("id@Map:x,y"), for wording only.
            if (ChestIds.Find(chestId.Split('@')[0]) is not { } hit)
                throw JobContext.Fail(I18n.Get("fail.chest-gone"));
            if (hit.box.SpecialChestType == Chest.SpecialChestTypes.JunimoChest)
                throw JobContext.Fail(I18n.Get("fail.junimo-chest"));
            foreach (object? s in this.AskForOthersHome(ctx, hit.loc))
                yield return s;
            foreach (object? s in Navigation.WalkTo(ctx, hit.loc.NameOrUniqueName, null))
                yield return s;
            foreach (object? s in ClaimChest(ctx, hit.loc, hit.tile))
                yield return s;
            foreach (object? s in WalkToChest(ctx, hit.loc, (hit.tile, hit.box), found))
                yield return s;
            yield break;
        }

        GameLocation loc = StateTools.ResolveLocation(location);
        foreach (object? s in this.AskForOthersHome(ctx, loc))
            yield return s;
        foreach (object? s in Navigation.WalkTo(ctx, loc.NameOrUniqueName, null))
            yield return s;
        Point me = Game1.player.TilePoint;
        var chests = loc.objects.Pairs
            .Where(p => p.Value is Chest c && ItemFinder.IsStorageChest(c))
            .Select(p => (tile: new Point((int)p.Key.X, (int)p.Key.Y), box: (Chest)p.Value))
            .ToList();
        if (loc.GetFridge(onlyUnlocked: true) is { } fridge && loc.GetFridgePosition() is { } fridgeTile && (allowFridge || chestTile == fridgeTile))
            chests.Add((fridgeTile, fridge));
        if (chests.Count == 0)
            throw JobContext.Fail(I18n.Get("fail.no-chest", new { place = loc.DisplayName }));
        if (chestTile is { } tile)
        {
            var pick = chests.FirstOrDefault(c => c.tile == tile);
            if (pick.box == null)
                throw JobContext.Fail(I18n.Get("fail.no-chest-at-tile"));
            foreach (object? step in ClaimChest(ctx, loc, tile))
                yield return step;
            foreach (object? step in WalkToChest(ctx, loc, pick, found))
                yield return step;
            yield break;
        }

        var candidates = prefer == null ? chests : chests.Where(c => prefer(c.box)).ToList();
        if (candidates.Count == 0)
            candidates = chests;
        foreach (var pick in candidates.OrderBy(c => Math.Abs(c.tile.X - me.X) + Math.Abs(c.tile.Y - me.Y)))
        {
            bool claimed = false;
            foreach (object? step in ctx.ClaimTile(loc, pick.tile, "farmhand.targets-chests", ok => claimed = ok))
                yield return step;
            if (!claimed)
                continue;
            foreach (object? step in WalkToChest(ctx, loc, pick, found))
                yield return step;
            yield break;
        }
        throw JobContext.Fail(I18n.Get("farmhand.chests-claimed"));
    }

    private static IEnumerable ClaimChest(JobContext ctx, GameLocation loc, Point tile)
    {
        bool claimed = false;
        foreach (object? step in ctx.ClaimTile(loc, tile, "farmhand.targets-chests", ok => claimed = ok))
            yield return step;
        if (!claimed)
            throw JobContext.Fail(I18n.Get("farmhand.chests-claimed"));
    }

    private static IEnumerable WalkToChest(JobContext ctx, GameLocation loc, (Point Tile, Chest Box) pick, Action<Chest> found)
    {
        foreach (object? step in Navigation.WalkWithinMap(ctx, loc, pick.Tile, adjacent: true))
            yield return step;
        if ((!loc.objects.TryGetValue(pick.Tile.ToVector2(), out var current) || current != pick.Box)
            && (loc.GetFridge(onlyUnlocked: true) != pick.Box || loc.GetFridgePosition() != pick.Tile))
            throw JobContext.Fail(I18n.Get("fail.chest-gone"));
        Actions.Face(pick.Tile);
        found(pick.Box);
    }

    /// <summary>Another farmer's house: their chests are theirs, so ask first (never a standing yes, not even in full self-play).</summary>
    private IEnumerable AskForOthersHome(JobContext ctx, GameLocation loc)
    {
        if (!ChestIds.IsOthersHome(loc))
            yield break;
        bool yes = false;
        string whose = (loc as FarmHouse)?.owner?.Name is { Length: > 0 } n ? I18n.Get("house.of", new { name = n }) : I18n.Get("house.other");
        if (ctx.NoQuestions)
            throw JobContext.Fail(I18n.Get("fail.others-home-no-ask", new { whose }));
        foreach (object? s in Confirm.Ask(ctx, this.Cfg, this.helper, Permission.OthersProperty, I18n.Get("ask.others-chest", new { whose }), a => yes = a))
            yield return s;
        if (!yes)
            throw JobContext.Fail(I18n.Get("fail.said-no-others-chest", new { whose }));
    }

    // ---------------------------------------------------------------- people

    public IEnumerable TalkTo(JobContext ctx, string npcName)
    {
        NPC who = FindNpc(npcName);
        foreach (object? s in this.ApproachNpc(ctx, who))
            yield return s;
        Actions.SelectSafeHand();
        ctx.ExpectingMenu = true;
        // The villager may have stepped since we arrived: face them and use the game's own NPC interaction,
        // which is what the action button calls when it hits a villager.
        Actions.Face(who.TilePoint);
        if (!Actions.WithoutRelationshipItem(() => who.checkAction(Game1.player, Game1.currentLocation)))
            Actions.Interact(who.TilePoint);
        foreach (object? s in Actions.Settle(ctx))
            yield return s;
        var lines = new List<string>();
        foreach (object? s in Actions.ReadAndCloseDialogue(ctx, t => { if (lines.LastOrDefault() != t) lines.Add(t); }))
            yield return s;
        ctx.ExpectingMenu = false;
        ctx.Report["said"] = lines;
        ctx.Report["talkedToday"] = Game1.player.friendshipData.TryGetValue(who.Name, out Friendship f) && f.TalkedToToday;
    }

    public IEnumerable Gift(JobContext ctx, string npcName, string itemQuery)
    {
        NPC who = FindNpc(npcName);
        string qid = StateTools.FindItemId(itemQuery) ?? throw JobContext.Fail(I18n.Get("fail.no-item", new { name = itemQuery }));
        Item item = Game1.player.Items.FirstOrDefault(i => StateTools.SameItem(i, qid, itemQuery)) ?? throw JobContext.Fail(I18n.Get("fail.not-in-backpack", new { item = ItemRegistry.GetDataOrErrorItem(qid).DisplayName }));
        Permission permission = PermissionRules.ForGift(item.QualifiedItemId,
            item.HasContextTag(ItemContextTagManager.SanitizeContextTag("propose_roommate_" + who.Name)));
        Confirm.RequireFarmhandPermission(this.Cfg, permission);
        if (HolidayChecks.Active(this.Cfg) is { } holiday)
        {
            item = Game1.player.Items.FirstOrDefault(i => StateTools.SameItem(i, qid, itemQuery) && HolidayChecks.Available(holiday, i) > 0) ?? item;
            HolidayChecks.Removal(this.Cfg, HolidayItemSite.Gift, item, 1);
        }
        bool yes = false;
        foreach (object? s in Confirm.Ask(ctx, this.Cfg, this.helper, permission, I18n.Get("ask.gift", new { item = item.DisplayName, npc = who.displayName }), a => yes = a))
            yield return s;
        if (!yes)
            throw JobContext.Fail(I18n.Get("fail.said-no-gift"));
        foreach (object? s in this.ApproachNpc(ctx, who))
            yield return s;
        Confirm.RequireFarmhandPermission(this.Cfg, permission);
        HolidayChecks.Removal(this.Cfg, HolidayItemSite.Gift, item, 1);
        int giftsBefore = Game1.player.friendshipData.TryGetValue(who.Name, out Friendship f0) ? f0.GiftsToday : 0;
        var statusBefore = f0?.Status ?? FriendshipStatus.Friendly;
        if (!Actions.Select(i => i == item))
            throw JobContext.Fail(I18n.Get("fail.not-in-backpack", new { item = item.DisplayName }));
        Game1.player.UpdateItemStow();
        ctx.ExpectingMenu = true;
        // The villager may have stepped since we arrived: face them and use the game's own NPC interaction,
        // which is what the action button calls when it hits a villager.
        Actions.Face(who.TilePoint);
        // The game ignores a villager while the farmer cannot move (just after a question box or a walk). A bouquet or
        // pendant has no button-press fallback, because that path puts the item away, so wait until the farmer is free.
        for (int i = 0; i < 120 && !Game1.player.CanMove; i++)
        {
            ctx.Touch();
            yield return null;
        }
        bool handed = who.checkAction(Game1.player, Game1.currentLocation);
        if (permission == Permission.RelationshipGift)
            ctx.Log($"relationship gift to {who.Name}: checkAction={handed} canMove={Game1.player.CanMove} held={Game1.player.ActiveObject?.QualifiedItemId}");
        if (!handed && permission == Permission.Gift)
            Actions.Interact(who.TilePoint);
        foreach (object? s in Actions.Settle(ctx))
            yield return s;
        var lines = new List<string>();
        foreach (object? s in Actions.ReadAndCloseDialogue(ctx, t => { if (lines.LastOrDefault() != t) lines.Add(t); }))
            yield return s;
        ctx.ExpectingMenu = false;
        int giftsAfter = Game1.player.friendshipData.TryGetValue(who.Name, out Friendship f1) ? f1.GiftsToday : 0;
        bool accepted = permission == Permission.RelationshipGift
            ? f1 != null && f1.Status != statusBefore
            : giftsAfter > giftsBefore;
        if (!accepted)
            throw JobContext.Fail(I18n.Get("fail.gift-refused", new { npc = who.displayName, said = string.Join(" ", lines) }));
        ctx.Report["reaction"] = lines;
    }

    // ---------------------------------------------------------------- bed

    public IEnumerable GoToBed(JobContext ctx)
    {
        FarmHouse home = Utility.getHomeOfFarmer(Game1.player);
        foreach (object? s in Navigation.WalkTo(ctx, home.NameOrUniqueName, null))
            yield return s;
        Point bed = home.GetPlayerBedSpot();

        // Already on the bed (for example after answering "No"): the game asks again only when the farmer steps onto it anew.
        HashSet<Point> beds = Navigation.BedTiles(home);
        if (Game1.currentLocation == home && beds.Contains(Game1.player.TilePoint))
        {
            Point me = Game1.player.TilePoint;
            Point? off = Navigation.ReachableTiles(home).Where(t => !beds.Contains(t))
                .OrderBy(t => Math.Abs(t.X - me.X) + Math.Abs(t.Y - me.Y)).Cast<Point?>().FirstOrDefault();
            if (off is { } step)
            {
                foreach (object? s in Navigation.WalkWithinMap(ctx, home, step, adjacent: false))
                    yield return s;
            }
        }

        // Stepping onto the bed makes the game ask "Go to sleep for the night?", usually before the walk ends.
        ctx.ExpectingMenu = true;
        IEnumerator walk = Navigation.WalkWithinMap(ctx, home, bed, adjacent: false).GetEnumerator();
        while (Game1.activeClickableMenu is not DialogueBox)
        {
            bool more;
            try { more = walk.MoveNext(); }
            catch (JobStop stop) when (!stop.UnexpectedWarp && Game1.activeClickableMenu is DialogueBox) { break; }
            if (!more) break;
            yield return walk.Current;
        }
        Game1.player.controller = null;
        for (int i = 0; i < 180 && Game1.activeClickableMenu is not DialogueBox; i++)
        {
            ctx.Touch();
            yield return null;
        }
        if (Game1.activeClickableMenu is DialogueBox box && home.lastQuestionKey == "Sleep")
        {
            Response yes = box.responses.FirstOrDefault(r => r.responseKey == "Yes") ?? box.responses.First();
            home.answerDialogue(yes);
            if (Game1.activeClickableMenu == box)
                box.closeDialogue();
            ctx.Report["sleeping"] = true;
            ctx.Progress("going to sleep");
        }
        else
        {
            Actions.CloseDialogue();
            ctx.ExpectingMenu = false;
            throw JobContext.Fail(I18n.Get("fail.no-sleep"));
        }
        ctx.ExpectingMenu = false;
    }

    // ---------------------------------------------------------------- helpers

    private static Vector2? Nearest(IEnumerable<Vector2> tiles)
    {
        Point me = Game1.player.TilePoint;
        Vector2? best = null;
        int bestD = int.MaxValue;
        foreach (Vector2 t in tiles)
        {
            int d = Math.Abs((int)t.X - me.X) + Math.Abs((int)t.Y - me.Y);
            if (d < bestD) { bestD = d; best = t; }
        }
        return best;
    }

    private static List<Point> OrderNearest(List<Point> tiles)
    {
        var left = new List<Point>(tiles);
        var order = new List<Point>();
        Point cur = Game1.player.TilePoint;
        while (left.Count > 0)
        {
            Point next = left.OrderBy(p => Math.Abs(p.X - cur.X) + Math.Abs(p.Y - cur.Y)).First();
            left.Remove(next);
            order.Add(next);
            cur = next;
        }
        return order;
    }

    private static Dictionary<string, int> InventoryCounts() =>
        Game1.player.Items.Where(i => i != null).GroupBy(i => i.DisplayName).ToDictionary(g => g.Key, g => g.Sum(i => i.Stack));

    private static IEnumerable<(string, int)> Diff(Dictionary<string, int> before, Dictionary<string, int> after) =>
        after.Where(kv => kv.Value > before.GetValueOrDefault(kv.Key)).Select(kv => (kv.Key, kv.Value - before.GetValueOrDefault(kv.Key)));
}
