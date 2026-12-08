using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using StardewPilot.Autopilot;
using StardewPilot.Planner;
using StardewValley;
using StardewValley.TerrainFeatures;

namespace StardewPilot.Tools;

internal static class FarmPlannerTools
{
    private const int MaxSide = 32;

    public static void Register(ToolRegistry registry, JobRunner runner, FarmPlanner planner)
    {
        void Idle(string message = "planner.busy")
        {
            if (runner.IsRunning)
                throw new ToolError(I18n.Get(message));
        }
        void Tool(string name, string description, JObject schema, Func<JObject, object?> handle, bool readOnly = true) =>
            registry.Add(new ToolDef { Name = name, Description = I18n.Get(description), InputSchema = schema, Handler = handle, ReadOnly = readOnly });
        void Job(string name, string description, Func<JobContext, IEnumerable> work) =>
            registry.Add(new ToolDef
            {
                Name = name, Description = I18n.Get(description), InputSchema = Schema.Object(), ReadOnly = false,
                AsyncHandler = async (args, _) =>
                {
                    Idle(name == "build_plan" ? "planner.build-busy" : "planner.busy");
                    FarmPlanner.Map();
                    planner.Read();
                    return (await runner.Start(name, work, args)).ToJson();
                },
            });

        Tool("get_farm_layout", "planner.tool-layout", AreaSchema(), args => Layout(FarmPlanner.Map(), args));
        Tool("plan_sprinkler_grid", "planner.tool-grid", AreaSchema(
                ("sprinkler", Schema.Enum(I18n.Get("planner.arg-sprinkler"), "basic", "quality", "iridium"), true),
                ("title", Schema.String(I18n.Get("planner.arg-title")), false),
                ("allowTrees", Schema.Boolean(I18n.Get("planner.arg-trees")), false)),
            args =>
            {
                Idle();
                return Grid(FarmPlanner.Map(), planner, args);
            }, readOnly: false);
        Tool("plan_path", "planner.tool-path", Schema.Object(
                ("from", TileSchema(), true), ("to", TileSchema(), true),
                ("width", Schema.Integer(I18n.Get("planner.arg-path-width")), true),
                ("item", Schema.String(I18n.Get("planner.arg-item")), true),
                ("title", Schema.String(I18n.Get("planner.arg-title")), false),
                ("allowTrees", Schema.Boolean(I18n.Get("planner.arg-trees")), false)),
            args =>
            {
                Idle();
                return Path(FarmPlanner.Map(), planner, args);
            }, readOnly: false);
        Tool("get_plan", "planner.tool-get", Schema.Object(), _ =>
        {
            FarmPlanner.Map();
            return planner.Read() is { } plan ? Summary(plan) : new { summary = I18n.Get("planner.no-plan") };
        });
        Tool("discard_plan", "planner.tool-discard", Schema.Object(), _ =>
        {
            FarmPlanner.Map();
            Idle();
            planner.Discard();
            return new { summary = I18n.Get("planner.discarded") };
        }, readOnly: false);
        Job("approve_plan", "planner.tool-approve", planner.Approve);
        Job("build_plan", "planner.tool-build", planner.Build);
    }

    private static JObject AreaSchema(params (string, JObject, bool)[] extra) => Schema.Object(new[]
    {
        ("x", Schema.Integer(I18n.Get("planner.arg-x")), true),
        ("y", Schema.Integer(I18n.Get("planner.arg-y")), true),
        ("width", Schema.Integer(I18n.Get("planner.arg-width", new { limit = MaxSide })), true),
        ("height", Schema.Integer(I18n.Get("planner.arg-height", new { limit = MaxSide })), true),
    }.Concat(extra).ToArray());

    private static JObject TileSchema() => Schema.Object(
        ("x", Schema.Integer(I18n.Get("planner.arg-x")), true),
        ("y", Schema.Integer(I18n.Get("planner.arg-y")), true));

    private static PlanTile Tile(FarmMap map, JToken? value, bool requireOnMap = true)
    {
        if (value is JObject args && args["x"]?.Type == JTokenType.Integer && args["y"]?.Type == JTokenType.Integer
            && args.Int("x") is int x && args.Int("y") is int y && (!requireOnMap || map.OnMap(new(x, y))))
            return new(x, y);
        throw new ToolError(I18n.Get("planner.tile-off-map"));
    }

    private static (PlanTile Start, int Width, int Height, bool Clipped) Area(FarmMap map, JObject args)
    {
        PlanTile start = Tile(map, args);
        if (args["width"]?.Type != JTokenType.Integer || args["height"]?.Type != JTokenType.Integer
            || args.Int("width") is not > 0 || args.Int("height") is not > 0)
            throw new ToolError(I18n.Get("planner.area-size"));
        int width = args.Int("width")!.Value, height = args.Int("height")!.Value;
        int w = Math.Min(width, Math.Min(MaxSide, map.Width - start.X));
        int h = Math.Min(height, Math.Min(MaxSide, map.Height - start.Y));
        return (start, w, h, w != width || h != height);
    }

    private static object Tile(PlanTile t) => StateTools.Tile(t.X, t.Y);

    private static IEnumerable<PlanTile> Tiles(PlanTile start, int width, int height) =>
        Enumerable.Range(0, height).SelectMany(y => Enumerable.Range(0, width).Select(x => start.Offset(x, y)));

    private static object Layout(FarmMap map, JObject args)
    {
        var (start, width, height, clipped) = Area(map, args);
        bool InArea(PlanTile tile) => tile.X >= start.X && tile.Y >= start.Y && tile.X < start.X + width && tile.Y < start.Y + height;
        var rows = Enumerable.Range(0, height).Select(y => new string(Tiles(start.Offset(0, y), width, 1)
            .Select(tile => map.LayoutKind(tile) switch
            {
                TileKind.Tillable => '.',
                TileKind.Tilled => ':',
                TileKind.Planted => 'p',
                TileKind.Blocked => '#',
                TileKind.Water => '~',
                TileKind.Debris => 'd',
                TileKind.Grass => 'g',
                TileKind.Tree => 't',
                TileKind.Flooring => '=',
                _ => '_',
            }).ToArray())).ToArray();
        var sprinklers = map.Sprinklers().Where(s => InArea(s.Tile) || s.Coverage.Any(InArea)).Select(s => new
        {
            tile = Tile(s.Tile), id = s.Item, item = ItemRegistry.GetDataOrErrorItem(s.Item).DisplayName,
            radius = s.Radius,
        }).ToArray();
        return new { start = Tile(start), width, height, clipped, note = clipped ? I18n.Get("planner.clipped") : null,
            rows, legend = I18n.Get("planner.legend"), sprinklers };
    }

    private static object Grid(FarmMap map, FarmPlanner planner, JObject args)
    {
        string id = args.Str("sprinkler") switch
        {
            "basic" => "(O)599",
            "quality" => "(O)621",
            "iridium" => "(O)645",
            _ => throw new ToolError(I18n.Get("planner.sprinkler-kind")),
        };
        var (start, width, height, clipped) = Area(map, args);
        FarmPlan plan = planner.Draft(args.Str("title"));
        bool trees = args.Bool("allowTrees") == true;
        var placed = plan.Entries.Where(e => e.Kind == EntryKind.Place).ToDictionary(e => e.Tile);
        var cells = Tiles(start, width, height).ToDictionary(tile => tile, tile => map.Cell(tile));
        var existing = map.Sprinklers().SelectMany(s => s.Coverage).ToHashSet();
        foreach (var place in placed.Values)
            if (FarmMap.SprinklerRadius(place.Item) is int radius)
                existing.UnionWith(FarmShapes.Coverage(place.Tile, radius));

        PlanTile[] ground = cells.Where(p => !placed.ContainsKey(p.Key)
            && (p.Value.Ground == TileKind.Tilled || map.CanUse(p.Key, p.Value, EntryKind.Till, allowTrees: trees))).Select(p => p.Key).ToArray();
        var candidates = cells.Where(p => !placed.ContainsKey(p.Key) && map.CanUse(p.Key, p.Value, EntryKind.Place, sprinkler: true, allowTrees: trees))
            .Select(p => p.Key);
        var shape = FarmShapes.Grid(ground, candidates, FarmMap.SprinklerRadius(id)!.Value, existing);
        foreach (PlanTile tile in shape.Positions)
        {
            plan.Entries.RemoveAll(e => e.Tile == tile && e.Kind == EntryKind.Till);
            AddEntry(plan, tile, cells[tile], EntryKind.Place, id);
        }
        foreach (PlanTile tile in shape.Covered.Where(t => cells[t].Ground == TileKind.Tillable))
            AddEntry(plan, tile, cells[tile], EntryKind.Till, "(T)Hoe");
        planner.Accept(map, plan);
        return new { plan = Summary(plan), start = Tile(start), width, height, clipped, note = clipped ? I18n.Get("planner.clipped") : null,
            sprinklers = shape.Positions.Select(Tile).ToArray(), covered = shape.Covered.Length, uncovered = shape.Uncovered.Select(Tile).ToArray() };
    }

    private static object Path(FarmMap map, FarmPlanner planner, JObject args)
    {
        var start = Tile(map, args["from"], requireOnMap: false);
        var end = Tile(map, args["to"], requireOnMap: false);
        foreach (var endpoint in new[] { start, end })
            if (!map.OnMap(endpoint))
                throw EndpointError(endpoint, endpoint, I18n.Get("planner.tile-off-map"));
        if (start == end || args["width"]?.Type != JTokenType.Integer || args.Int("width") is not (1 or 2))
            throw new ToolError(I18n.Get("planner.path-size"));
        int width = args.Int("width")!.Value;
        string? id = StateTools.FindItemId(args.Str("item") ?? "");
        if (id == null || ItemRegistry.GetData(id) is not { } item || item.ItemType.Identifier != "(O)"
            || !Flooring.GetFloorPathItemLookup().ContainsKey(item.ItemId))
            throw new ToolError(I18n.Get("planner.path-kind"));
        FarmPlan plan = planner.Draft(args.Str("title"));
        var placed = plan.Entries.Where(e => e.Kind == EntryKind.Place).ToDictionary(e => e.Tile);
        var cells = new Dictionary<PlanTile, FarmCell>();
        bool trees = args.Bool("allowTrees") == true;
        int? Cost(PlanTile tile)
        {
            if (!map.OnMap(tile))
                return null;
            if (placed.TryGetValue(tile, out var entry))
                return entry.Item == id ? 1 : null;
            if (!cells.TryGetValue(tile, out var cell))
                cells[tile] = cell = map.Cell(tile);
            if (cell.Ground == TileKind.Flooring)
                return 1;
            return map.CanUse(tile, cell, EntryKind.Place, allowTrees: trees) ? cell.Tree ? 30 : cell.Debris != null ? 5 : 1 : null;
        }

        string Describe(PlanTile t) => placed.ContainsKey(t)
            ? ItemRegistry.GetDataOrErrorItem(placed[t].Item).DisplayName
            : map.DescribeObstacle(t, map.Cell(t));

        foreach (var endpoint in new[] { start, end })
            foreach (var t in FarmShapes.Footprint(endpoint, width))
                if (Cost(t) == null)
                    throw EndpointError(endpoint, t, Describe(t));

        var nearest = start;
        var route = FarmShapes.Path(start, end, width, Cost, t =>
        {
            if (t.Distance(end) < nearest.Distance(end))
                nearest = t;
        });
        if (route == null)
        {
            var blockers = FarmMap.Sides(nearest).OrderBy(t => t.Distance(end)).SelectMany(t => FarmShapes.Footprint(t, width))
                .Distinct().Where(t => Cost(t) == null).Take(4)
                .Select(t => $"({t.X}, {t.Y}) {Describe(t)}").ToArray();
            throw new ToolError(I18n.Get(blockers.Length > 0 ? "planner.path-frontier" : "planner.path-nearest",
                new { x = nearest.X, y = nearest.Y, obstacles = I18n.List(blockers) }));
        }
        var newTiles = route.Where(t => !placed.ContainsKey(t) && cells[t].Ground != TileKind.Flooring).ToArray();
        foreach (PlanTile tile in newTiles)
        {
            plan.Entries.RemoveAll(e => e.Tile == tile && e.Kind == EntryKind.Till);
            AddEntry(plan, tile, cells[tile], EntryKind.Place, id);
        }
        if (newTiles.Length > 0)
            planner.Accept(map, plan);
        return new { plan = plan.Entries.Count > 0 ? Summary(plan) : null, tiles = route.Length, width, newTiles = newTiles.Length };
    }

    private static ToolError EndpointError(PlanTile endpoint, PlanTile tile, string obstacle) =>
        new(I18n.Get("planner.path-endpoint", new
        { x = endpoint.X, y = endpoint.Y, tileX = tile.X, tileY = tile.Y, obstacle }));

    private static void AddEntry(FarmPlan plan, PlanTile tile, FarmCell cell, EntryKind kind, string id)
    {
        if (cell.Debris is { } obstacle && !plan.Entries.Any(e => e.Tile == tile && e.Kind == EntryKind.Clear))
            plan.Entries.Add(new(tile, EntryKind.Clear, obstacle, cell.Ground, cell.Tree));
        if (!plan.Entries.Any(e => e.Tile == tile && e.Kind == kind))
            plan.Entries.Add(new(tile, kind, id, cell.Ground));
    }

    private static object Summary(FarmPlan plan)
    {
        var materials = FarmMaterials.For(plan);
        return new
        {
            id = plan.Id, title = plan.Title, state = plan.State.ToString().ToLowerInvariant(),
            waiting = plan.Entries.Count(e => e.State == EntryState.Waiting),
            done = plan.Entries.Count(e => e.State == EntryState.Done),
            blocked = plan.Entries.Count(e => e.State == EntryState.Blocked),
            placed = plan.Entries.Count(e => e.Kind == EntryKind.Place && e.State == EntryState.Done),
            toPlace = plan.Entries.Count(e => e.Kind == EntryKind.Place),
            toTill = plan.Entries.Count(e => e.Kind == EntryKind.Till),
            toClear = plan.Entries.Count(e => e.Kind == EntryKind.Clear && !e.Tree),
            trees = plan.Entries.Where(e => e.Tree && e.State == EntryState.Waiting).Select(e => Tile(e.Tile)).ToArray(),
            skipped = plan.Entries.Where(e => e.State == EntryState.Blocked).GroupBy(e => e.Tile)
                .Select(g => new { tile = Tile(g.Key), reason = FarmPlanner.Reason(g.First()) }).ToArray(),
            materials = materials.Items.Select(i => i.Describe()).ToArray(),
            chestMaterials = materials.Sources.Select(s => Crafting.Describe(s.Source)).ToArray(),
            next = I18n.Get(plan.State switch
            {
                PlanState.Draft => "planner.next-draft",
                PlanState.Done => "planner.next-done",
                _ => "planner.next-build",
            }) + (materials.Items.Any(i => i.Missing > 0) ? " " + I18n.Get("planner.next-campaign") : ""),
        };
    }
}
