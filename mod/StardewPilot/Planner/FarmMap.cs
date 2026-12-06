using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewPilot.Autopilot;
using StardewPilot.Tools;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Constants;
using StardewValley.TerrainFeatures;

namespace StardewPilot.Planner;

internal sealed class FarmMap
{
    internal const string TreeApprovalKey = "StardewPilot/FarmPlanTree";
    private readonly record struct Target(string Name, PlanTile Tile, PlanTile[] Stands);

    private readonly List<Target> targets = new();
    private readonly HashSet<PlanTile> reserved = new();
    public Farm Farm { get; }
    public PlanTile Start { get; }
    public int Width => Farm.Map.Layers[0].LayerWidth;
    public int Height => Farm.Map.Layers[0].LayerHeight;

    public FarmMap(Farm farm)
    {
        Farm = farm;
        Start = Tile(farm.GetMainFarmHouseEntry());
        reserved.Add(Start);
        Add(I18n.Get("planner.mailbox"), Tile(farm.GetMainMailboxPosition()), Sides(Tile(farm.GetMainMailboxPosition())));

        foreach (Building b in farm.buildings)
        {
            var origin = new PlanTile(b.tileX.Value, b.tileY.Value);
            if (b.humanDoor.Value.X >= 0)
            {
                PlanTile door = origin.Offset(b.humanDoor.Value.X, b.humanDoor.Value.Y);
                Add(AnimalTools.BuildingName(b), door, DoorStands(door));
            }
            if (b is ShippingBin)
            {
                var footprint = Enumerable.Range(0, b.tilesWide.Value).SelectMany(x =>
                    Enumerable.Range(0, b.tilesHigh.Value).Select(y => origin.Offset(x, y))).ToHashSet();
                Add(AnimalTools.BuildingName(b), origin, footprint.SelectMany(Sides).Where(t => !footprint.Contains(t)));
            }
        }

        List<Exit> exits = Navigation.ExitsOf(farm);
        foreach (Exit door in exits.Where(e => e.IsDoor))
        {
            PlanTile tile = Tile(door.Tile);
            if (!reserved.Contains(tile))
                Add(PlaceName(door.To), tile, DoorStands(tile));
        }

        // Adjacent warp tiles are one opening. Separate openings to the same map must each survive.
        foreach (var group in exits.Where(e => !e.IsDoor).GroupBy(e => e.To))
        {
            var remaining = group.Select(e => Tile(e.Tile)).ToHashSet();
            while (remaining.Count > 0)
            {
                PlanTile first = remaining.First();
                var opening = new List<PlanTile> { first };
                remaining.Remove(first);
                for (int i = 0; i < opening.Count; i++)
                    foreach (PlanTile next in Sides(opening[i]))
                        if (remaining.Remove(next))
                            opening.Add(next);
                reserved.UnionWith(opening);
                Add(PlaceName(group.Key), first, opening.SelectMany(Sides).Where(t => !opening.Contains(t)));
            }
        }
    }

    private void Add(string name, PlanTile tile, IEnumerable<PlanTile> stands)
    {
        reserved.Add(tile);
        targets.Add(new(name, tile, stands.Where(OnMap).Distinct().ToArray()));
    }

    private static string PlaceName(string name) => Game1.getLocationFromName(name)?.DisplayName ?? name;

    public static PlanTile Tile(Point point) => new(point.X, point.Y);
    public static Point Point(PlanTile tile) => new(tile.X, tile.Y);
    public static IEnumerable<PlanTile> Sides(PlanTile tile) => FarmShapes.Neighbors.Select(n => tile.Offset(n.X, n.Y));
    private static IEnumerable<PlanTile> DoorStands(PlanTile d) =>
        new[] { d.Offset(0, 1), d.Offset(-1, 1), d.Offset(1, 1), d.Offset(-1, 0), d.Offset(1, 0) };

    public bool OnMap(PlanTile t) => t.X >= 0 && t.Y >= 0 && t.X < Width && t.Y < Height;

    public Tree? TreeAt(PlanTile tile) =>
        Farm.terrainFeatures.TryGetValue(Point(tile).ToVector2(), out var feature) ? feature as Tree : null;

    public FarmCell Cell(PlanTile tile)
    {
        Vector2 key = Point(tile).ToVector2();
        if (!OnMap(tile))
            return new(TileKind.Blocked);
        if (Farm.isWaterTile(tile.X, tile.Y))
            return new(TileKind.Water);
        Farm.terrainFeatures.TryGetValue(key, out var terrain);
        if (terrain is HoeDirt { crop: not null })
            return new(TileKind.Planted);

        if (!Farm.isTilePassable(key) || Farm.getBuildingAt(key) != null || Farm.IsLocationSpecificOccupantOnTile(key)
            || Farm.resourceClumps.Any(c => c.occupiesTile(tile.X, tile.Y))
            || Farm.largeTerrainFeatures.Any(f => f.getBoundingBox().Intersects(new Rectangle(tile.X * 64, tile.Y * 64, 64, 64)))
            || Farm.furniture.Any(f => f.GetBoundingBox().Intersects(new Rectangle(tile.X * 64, tile.Y * 64, 64, 64))))
            return new(TileKind.Blocked);

        bool diggable = Farm.doesTileHaveProperty(tile.X, tile.Y, "Diggable", "Back") != null;
        TileKind ground = terrain is HoeDirt ? TileKind.Tilled : diggable ? TileKind.Tillable : TileKind.Walkable;
        Farm.objects.TryGetValue(key, out var obj);
        if (obj != null)
        {
            return (terrain == null || terrain is HoeDirt) && !obj.IsSpawnedObject && Navigation.IsClearableDebris(Farm, Point(tile))
                ? new(ground, obj.QualifiedItemId) : new(TileKind.Blocked);
        }
        return terrain switch
        {
            null or HoeDirt => new(ground),
            Flooring => new(TileKind.Flooring),
            Grass => new(ground, FarmCell.GrassObstacle, Grass: true),
            Tree tree when !tree.tapped.Value => new(ground, tree.treeType.Value, Tree: true),
            _ => new(TileKind.Blocked),
        };
    }

    public bool HasObstacle(PlanEntry entry)
    {
        Vector2 key = Point(entry.Tile).ToVector2();
        if (entry.Tree)
            return TreeAt(entry.Tile)?.treeType.Value == entry.Item;
        if (entry.Item == FarmCell.GrassObstacle)
            return Farm.terrainFeatures.TryGetValue(key, out var terrain) && terrain is Grass;
        return Farm.objects.TryGetValue(key, out var obj) && obj.QualifiedItemId == entry.Item;
    }

    public bool HasTreeApproval(PlanTile tile, string approval) =>
        TreeAt(tile) is { } tree && tree.modData.TryGetValue(TreeApprovalKey, out string? stamp) && stamp == approval;

    public bool CanUse(PlanTile tile, FarmCell cell, EntryKind kind, bool sprinkler = false, bool allowTrees = false)
    {
        if (cell.Tree && !allowTrees || !FarmPlanRules.CanUse(cell, kind, sprinkler))
            return false;
        // The house's arrival tile may have a path, and any prep for it must use the same exception.
        if (reserved.Contains(tile) && (tile != Start || kind == EntryKind.Till || sprinkler))
            return false;
        if (kind != EntryKind.Place)
            return true;

        // The game's isTilePlaceable checks Game1.currentLocation.IsOutdoors for NoFurniture.
        // A draft and its morning recheck must use the farm, even when the farmer is inside.
        string? noFurniture = Farm.doesTileHaveProperty(tile.X, tile.Y, "NoFurniture", "Back");
        return Farm.hasTileAt(tile.X, tile.Y, "Back") && !Farm.IsLocationSpecificPlacementRestriction(Point(tile).ToVector2())
            && (noFurniture == null || noFurniture != "total" && !sprinkler && Farm.IsOutdoors)
            && (!sprinkler || Farm.doesTileHaveProperty(tile.X, tile.Y, "NoSprinklers", "Back") != "T");
    }

    private const CollisionMask Characters = CollisionMask.Characters | CollisionMask.Farmers;

    public bool HasCharacter(PlanTile tile) => Farm.IsTileOccupiedBy(Point(tile).ToVector2(), Characters);

    public string DescribeObstacle(PlanTile tile, FarmCell cell)
    {
        if (!OnMap(tile))
            return I18n.Get("planner.tile-off-map");
        if (reserved.Contains(tile) && tile != Start)
            return I18n.Get("planner.tile-reserved");
        if (cell.Visible == TileKind.Tree)
            return I18n.Get("planner.obstacle-tree");
        if (cell.Ground == TileKind.Water)
            return I18n.Get("planner.obstacle-water");
        if (TreeAt(tile) is { tapped.Value: true })
            return I18n.Get("planner.obstacle-tapped-tree");
        if (Blockers.At(Farm, Point(tile), includeCharacters: false) is { Key: not "map" } obstacle)
            return obstacle.Word;
        return I18n.Get(cell.Ground == TileKind.Tilled ? "planner.obstacle-tilled" : "planner.obstacle-blocked");
    }

    public TileKind LayoutKind(PlanTile tile)
    {
        FarmCell cell = Cell(tile);
        return cell.Visible is TileKind.Flooring or TileKind.Water or TileKind.Planted
            || CanUse(tile, cell, EntryKind.Place, allowTrees: true)
            || CanUse(tile, cell, EntryKind.Place, sprinkler: true, allowTrees: true)
            || CanUse(tile, cell, EntryKind.Till, allowTrees: true)
            ? cell.Visible : TileKind.Blocked;
    }

    public IEnumerable<(PlanTile Tile, string Item, int Radius, PlanTile[] Coverage)> Sprinklers() =>
        Farm.objects.Pairs.Where(p => p.Value.IsSprinkler()).Select(p =>
            (Tile(p.Key.ToPoint()), p.Value.QualifiedItemId, p.Value.GetModifiedRadiusForSprinkler(), p.Value.GetSprinklerTiles()
                .Select(v => Tile(v.ToPoint())).Where(OnMap).Where(t => t != Tile(p.Key.ToPoint())).ToArray()));

    public string? Reachability(IEnumerable<PlanEntry> entries, PlanTile? farmer = null)
    {
        var blocked = entries.Where(e => e.Kind == EntryKind.Place && SprinklerRadius(e.Item) != null)
            .Select(e => e.Tile).ToHashSet();
        var cleared = entries.Where(e => e.Kind == EntryKind.Clear).Select(e => e.Tile).ToHashSet();
        var warps = Farm.warps.Where(w => !w.npcOnly.Value).Select(w => new PlanTile(w.X, w.Y)).ToHashSet();

        bool Walkable(PlanTile tile)
        {
            Vector2 key = Point(tile).ToVector2();
            var mask = CollisionMask.All & ~Characters;
            if (Farm.objects.TryGetValue(key, out var obj) && obj is Fence { isGate.Value: true })
                mask &= ~CollisionMask.Objects;
            return !Farm.IsTileBlockedBy(key, mask, ignorePassables: mask);
        }

        bool OnWalkableMap(PlanTile tile) => OnMap(tile) && !warps.Contains(tile);
        var today = FarmPlanRules.Reachable(Start, tile => OnWalkableMap(tile) && Walkable(tile));
        var reached = FarmPlanRules.Reachable(Start,
            tile => OnWalkableMap(tile) && !blocked.Contains(tile) && (cleared.Contains(tile) || Walkable(tile)),
            includeStart: !blocked.Contains(Start));
        var labels = targets.Select(t => (I18n.Get("planner.cut-off", new { target = t.Name, x = t.Tile.X, y = t.Tile.Y }),
            (IEnumerable<PlanTile>)t.Stands));
        if (farmer is { } standing)
            labels = labels.Append((I18n.Get("planner.cut-off-farmer"), new[] { standing }));
        return FarmPlanRules.FirstUnreachable(reached, labels, today);
    }

    public static int? SprinklerRadius(string item) => item switch
    {
        "(O)599" => 0,
        "(O)621" => 1,
        "(O)645" => 2,
        _ => null,
    };
}
