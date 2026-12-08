using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Pathfinding;

namespace StardewPilot.Autopilot;

/// <summary>A way out of a map: walk into a warp, or use a door with the action button.</summary>
internal sealed record Exit(string From, Point Tile, string To, Point Arrival, bool IsDoor);

/// <summary>
/// Walking. Within a map the game's own pathfinder (PathFindController) moves the farmer.
/// Between maps we plan a route over the map exits, because the game's pathfinder only covers one map;
/// walking into a warp triggers the game's own warp code, and doors are opened with the game's action code.
/// </summary>
internal static class Navigation
{
    private static string Key(Exit e) => $"{e.From}@{e.Tile.X},{e.Tile.Y}";

    /// <summary>
    /// An exit that failed, and the exits beside it to the same map (a map edge is a strip of warp tiles: when one is
    /// unreachable, its neighbours usually are too). Remembered only for the walk that found them, so a way cleared
    /// later in the day is tried again.
    /// </summary>
    private static IEnumerable<string> BlockWithNeighbours(Exit failed) =>
        ExitsOf(Game1.getLocationFromName(failed.From) ?? Game1.currentLocation)
            .Where(e => e.To.Equals(failed.To, StringComparison.OrdinalIgnoreCase) && e.IsDoor == failed.IsDoor
                && Math.Abs(e.Tile.X - failed.Tile.X) + Math.Abs(e.Tile.Y - failed.Tile.Y) <= 3)
            .Select(Key)
            .Append(Key(failed));

    /// <summary>Every exit the farmer can use out of a map.</summary>
    public static List<Exit> ExitsOf(GameLocation loc)
    {
        var exits = new List<Exit>();
        string from = loc.NameOrUniqueName;
        foreach (Warp w in loc.warps)
        {
            if (w.npcOnly.Value)
                continue;
            exits.Add(new Exit(from, new Point(w.X, w.Y), w.TargetName, new Point(w.TargetX, w.TargetY), IsDoor: false));
        }
        foreach (Point door in loc.doors.Keys)
        {
            Warp? w = loc.getWarpFromDoor(door, Game1.player);
            if (w != null)
                exits.Add(new Exit(from, door, w.TargetName, new Point(w.TargetX, w.TargetY), IsDoor: true));
        }
        foreach (Building b in loc.buildings)
        {
            GameLocation? indoors = b.GetIndoors();
            if (indoors == null || b.humanDoor.Value.X < 0 || b.isUnderConstruction())
                continue;
            var door = new Point(b.tileX.Value + b.humanDoor.Value.X, b.tileY.Value + b.humanDoor.Value.Y);
            Warp? first = indoors.warps.FirstOrDefault();
            exits.Add(new Exit(from, door, indoors.NameOrUniqueName, first != null ? new Point(first.X, first.Y - 1) : Point.Zero, IsDoor: true));
        }
        return exits;
    }

    /// <summary>A map's name for the player: its display name when it is loaded, else its id.</summary>
    private static string PlaceName(string id)
    {
        GameLocation? loc = Game1.getLocationFromName(id);
        if (loc?.ParentBuilding is { } building)
            return StardewPilot.Tools.AnimalTools.BuildingName(building);
        return loc?.DisplayName ?? id;
    }

    private static bool IsBuildingInterior(string id) => Game1.getLocationFromName(id)?.ParentBuilding != null;

    /// <summary>A reason for a failed route, for the job's message.</summary>
    private static string WhyNoRoute(string target, HashSet<string> blocked)
    {
        GameLocation? loc = Game1.getLocationFromName(target);
        if (loc == null)
            return I18n.Get("route.not-loaded");
        Building? b = loc.ParentBuilding;
        Utility.ForEachBuilding(x =>
        {
            if (x.GetIndoorsName()?.Equals(target, StringComparison.OrdinalIgnoreCase) == true)
                b ??= x;
            return b == null;
        });
        if (b != null)
        {
            if (b.isUnderConstruction())
                return I18n.Get("route.under-construction");
            if (b.humanDoor.Value.X < 0)
                return I18n.Get("route.no-door");
            GameLocation? outside = b.GetParentLocation();
            if (outside != null && ExitsOf(outside).FirstOrDefault(e => e.To.Equals(target, StringComparison.OrdinalIgnoreCase)) is { } door
                && blocked.Contains(Key(door)))
            {
                string? what = Blockers.Words(Blockers.Between(outside, DoorStand(outside, door.Tile), 2));
                return I18n.Get("route.door-blocked", new { tile = $"{door.Tile.X},{door.Tile.Y}" }) + (what != null ? " " + I18n.Get("route.blocked-by", new { what }) : "");
            }
        }
        return I18n.Get("route.locked");
    }

    /// <summary>
    /// Maps that stand in for another on some days: on Night Market days (Winter 15-17) the way into the beach leads to
    /// BeachNightMarket. Arriving there is arriving at the beach (it once made every route to the beach "blocked").
    /// </summary>
    private static readonly Dictionary<string, string> StandIns = new(StringComparer.OrdinalIgnoreCase) { ["BeachNightMarket"] = "Beach" };

    /// <summary>Whether two map names are the same place (a map and its stand-in).</summary>
    public static bool SamePlace(string a, string b) =>
        (StandIns.TryGetValue(a, out string? ca) ? ca : a).Equals(StandIns.TryGetValue(b, out string? cb) ? cb : b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Today's festival: the map it is held on, its start and end times, or null.</summary>
    public static (string place, int start, int end)? FestivalToday()
    {
        if (!Utility.isFestivalDay() || Game1.weatherIcon != 1)
            return null;
        try
        {
            var data = Game1.content.Load<Dictionary<string, string>>("Data\\Festivals\\" + Game1.currentSeason + Game1.dayOfMonth);
            string[] conditions = data["conditions"].Split('/');
            string[] times = conditions[1].Split(' ');
            return (conditions[0], Convert.ToInt32(times[0]), times.Length > 1 ? Convert.ToInt32(times[1]) : 2600);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Set by the mod entry: true while nobody is at the keyboard (unattended self-play). Walking into a festival starts it,
    /// and only a player can take part or leave, so then the festival map stays out of bounds until it ends.
    /// </summary>
    public static Func<bool> KeepAwayFromFestivals = () => false;

    /// <summary>
    /// The map is closed for today's festival: while it is set up (the game refuses to warp in until it starts), and
    /// while it is on when nobody is there to take part.
    /// </summary>
    public static bool ClosedForFestival(string location) =>
        FestivalToday() is { } f && f.place.Equals(location, StringComparison.OrdinalIgnoreCase)
        && (Game1.timeOfDay < f.start || (KeepAwayFromFestivals() && Game1.timeOfDay < f.end));

    /// <summary>Why today's festival map is closed, for a job's message.</summary>
    private static string FestivalClosedWhy((string place, int start, int end) f) =>
        Game1.timeOfDay < f.start
            ? I18n.Get("fail.festival-closed", new { place = PlaceName(f.place), time = StardewPilot.Tools.StateTools.FormatTime(f.start) })
            : I18n.Get("fail.festival-on", new { place = PlaceName(f.place), time = StardewPilot.Tools.StateTools.FormatTime(f.end) });

    /// <summary>Cheapest route (by estimated walking distance) from the farmer to a map, as a list of exits to use.</summary>
    public static List<Exit>? PlanRoute(string targetLocation, HashSet<string>? blocked = null, bool ignoreFestival = false)
        => PlanRoute(Game1.currentLocation, Game1.player.TilePoint, targetLocation, blocked, ignoreFestival);

    private static List<Exit>? PlanRoute(GameLocation start, Point at, string targetLocation,
        HashSet<string>? blocked = null, bool ignoreFestival = false)
    {
        if (SamePlace(start.NameOrUniqueName, targetLocation))
            return new List<Exit>();

        // Dijkstra over (map, arrival tile). Edge cost: Manhattan distance to the exit, plus one hop.
        var best = new Dictionary<string, int>();
        var queue = new PriorityQueue<(string loc, Point at, List<Exit> path), int>();
        queue.Enqueue((start.NameOrUniqueName, at, new List<Exit>()), 0);
        best[start.NameOrUniqueName] = 0;
        int expanded = 0;
        while (queue.TryDequeue(out var node, out int cost) && expanded++ < 2000)
        {
            if (SamePlace(node.loc, targetLocation))
                return node.path;
            GameLocation? loc = Game1.getLocationFromName(node.loc);
            if (loc == null)
                continue;
            foreach (Exit exit in ExitsOf(loc))
            {
                if (blocked?.Contains(Key(exit)) == true || Game1.getLocationFromName(exit.To) == null || (!ignoreFestival && ClosedForFestival(exit.To)))
                    continue;
                int next = cost + Math.Abs(exit.Tile.X - node.at.X) + Math.Abs(exit.Tile.Y - node.at.Y) + 5;
                if (best.TryGetValue(exit.To, out int known) && known <= next)
                    continue;
                best[exit.To] = next;
                queue.Enqueue((exit.To, exit.Arrival, new List<Exit>(node.path) { exit }), next);
            }
        }
        return null;
    }

    public static int? EstimateWalkTiles(GameLocation start, Point at, string destination, Point target) =>
        EstimateArrival(start, at, destination) is { } arrival ? arrival.tiles + Distance(arrival.tile, target) : null;

    public static (Point tile, int tiles)? EstimateArrival(GameLocation start, Point at, string destination)
    {
        List<Exit>? route = PlanRoute(start, at, destination);
        if (route == null)
            return null;
        int tiles = 0;
        foreach (Exit exit in route)
        {
            tiles += Distance(at, exit.Tile) + 5;
            at = exit.Arrival;
        }
        return (at, tiles);
    }

    private static int Distance(Point a, Point b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

    /// <summary>Walk to a map, and optionally to a tile in it (or next to it when <paramref name="adjacent"/>).</summary>
    public static IEnumerable WalkTo(JobContext ctx, string location, Point? tile, bool adjacent = false)
    {
        // Today's festival map is closed until the festival starts: say so at once instead of trying every way in.
        if (ClosedForFestival(location) && FestivalToday() is { } festival)
            throw JobContext.Fail(FestivalClosedWhy(festival));
        // A mine level is not joined to other maps by warps: its way out is the ladder up ("Leave the mines?").
        if (Game1.currentLocation is StardewValley.Locations.MineShaft shaft && !shaft.NameOrUniqueName.Equals(location, StringComparison.OrdinalIgnoreCase))
        {
            foreach (object? step in LeaveMine(ctx, shaft))
                yield return step;
        }
        var blocked = new HashSet<string>();
        int failures = 0;
        string? firstWhy = null;
        for (int hops = 0; hops < 16 && failures < 4; hops++)
        {
            string here = Game1.currentLocation.NameOrUniqueName;
            if (SamePlace(here, location))
                break;
            List<Exit> route = PlanRoute(location, blocked) ?? throw JobContext.Fail(I18n.Get("fail.no-route", new
            {
                from = Game1.currentLocation.DisplayName,
                to = PlaceName(location),
                // Every way was tried and failed here: say why the first one did, not "it may be locked".
                why = firstWhy != null && !IsBuildingInterior(location) ? I18n.Get("route.ways-blocked") + " " + firstWhy
                    // The only way there is through today's festival map, closed until the festival starts.
                    : FestivalToday() is { } fest && ClosedForFestival(fest.place) && PlanRoute(location, blocked, ignoreFestival: true) != null
                        ? FestivalClosedWhy(fest)
                    : WhyNoRoute(location, blocked),
            }));
            Exit hop = route[0];
            ctx.Progress($"walking to {location} (via {hop.To})");
            bool ok = false;
            string? why = null;
            IEnumerator exit = UseExit(ctx, hop, r => ok = r).GetEnumerator();
            while (true)
            {
                bool more;
                try { more = exit.MoveNext(); }
                catch (JobStop stop) when (stop.NoPath)
                {
                    why = stop.Message;
                    break;
                }
                if (!more) break;
                yield return exit.Current;
            }
            if (!ok)
            {
                firstWhy ??= why;
                failures++;
                foreach (string key in BlockWithNeighbours(hop))
                    blocked.Add(key); // try another way
                ctx.Log($"exit to {hop.To} blocked: {why}");
            }
        }
        if (!SamePlace(Game1.currentLocation.NameOrUniqueName, location))
            throw JobContext.Fail(I18n.Get("fail.all-routes-blocked", new { to = PlaceName(location) }));
        RequireMap(Game1.currentLocation);

        if (tile is { } target)
        {
            // A coordinate in this map means stop beside its exit. To cross it, route to the destination map.
            if (!adjacent && WarpAt(Game1.currentLocation, target) is { } warp)
            {
                adjacent = true;
                ctx.Report["walkedNextTo"] = I18n.Get("job.entrance", new { place = PlaceName(warp.TargetName) });
            }
            // Asked to stand on a chest, the shipping bin, a building or a fence: nobody can, so walk next to it.
            if (!adjacent && !IsWalkable(Game1.currentLocation, target)
                && Blockers.At(Game1.currentLocation, target) is { Key: "object" or "building" or "fence" or "gate" or "crop" or "fruit-tree" or "boulder" or "large-stump" or "log" } thing)
            {
                adjacent = true;
                ctx.Report["walkedNextTo"] = thing.Report;
            }
            foreach (object? step in WalkWithinMap(ctx, Game1.currentLocation, target, adjacent))
                yield return step;
        }
    }

    /// <summary>Walk inside the intended map. Retries with a fresh path if something blocks the way.</summary>
    /// <param name="clearTrees">Also cut down wild trees and stumps in the way (clear_way), not only weeds, stones and twigs.</param>
    public static IEnumerable WalkWithinMap(JobContext ctx, GameLocation loc, Point target, bool adjacent, bool clearTrees = false) =>
        WalkWithinMap(ctx, loc, target, adjacent, clearTrees, exitTile: null);

    internal static string? BeachBridgeBlock(GameLocation loc, Point target)
    {
        // The vanilla Beach bridge spans x=58 through x=61.
        if (loc is not Beach beach || beach.bridgeFixed.Value || (Game1.player.TilePoint.X >= 62) == (target.X >= 62))
            return null;
        return I18n.Get(target.X >= 62 ? "route.beach-east" : "route.beach-west");
    }

    private static IEnumerable WalkWithinMap(JobContext ctx, GameLocation loc, Point target, bool adjacent, bool clearTrees, Point? exitTile)
    {
        HashSet<Point> warpTiles = WarpTiles(loc);
        if (exitTile is { } exit)
            warpTiles.Remove(exit);
        Stack<Point>? FindPath(PathFindController.isAtEnd endTest)
        {
            var path = PathFindController.findPath(Game1.player.TilePoint, target, endTest, loc, Game1.player, 30000);
            return path?.Any(t => warpTiles.Contains(t) || ctx.WalkWithoutClearing && IsClearableDebris(loc, t)) == true ? null : path;
        }

        bool stalled = false;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            RequireMap(loc);
            if (BeachBridgeBlock(loc, target) is { } bridge)
            {
                ctx.Report["blockedBy"] = new[] { bridge };
                throw JobContext.NoPath(bridge);
            }
            if (!adjacent && warpTiles.Contains(target))
                throw NoPathTo(ctx, loc, target, adjacent);
            if (IsAt(target, adjacent) && !warpTiles.Contains(Game1.player.TilePoint))
                yield break;

            PathFindController.isAtEnd endTest = adjacent
                ? (node, end, _, _) => Math.Abs(node.x - end.X) + Math.Abs(node.y - end.Y) == 1
                : PathFindController.isAtEndPoint;
            Stack<Point>? path = clearTrees ? null : FindPath(endTest);

            // The game's pathfinder walks over beds, and stepping on a bed makes the game ask "Go to sleep for the night?",
            // which stops the job. Go around beds unless the bed is where the walk ends (going to bed).
            // A villager standing still on the path makes the game's walker give up after a few seconds: go around them.
            HashSet<Point> avoid = BedTiles(loc);
            avoid.Remove(target);
            if (stalled)
                foreach (Point t in OccupiedTiles(loc))
                    avoid.Add(t);
            if (path != null && avoid.Count > 0 && (stalled || path.Any(avoid.Contains)))
            {
                List<Point>? around = PathThroughDebris(loc, Game1.player.TilePoint, target, adjacent, avoid, exitTile: exitTile, allowDebris: !ctx.WalkWithoutClearing);
                if (around != null)
                {
                    ctx.Log($"path to ({target.X},{target.Y}) crossed {(stalled ? "a villager or animal" : "a bed")}; going around");
                    foreach (object? step in WalkClearing(ctx, loc, around, clearTrees, exitTile))
                        yield return step;
                    if (Game1.currentLocation != loc)
                        yield break;
                    continue;
                }
            }

            if (path == null)
            {
                // Blocked by weeds, stones or twigs (or trees, for clear_way)? Walk through them, clearing them with tools like a player would.
                List<Point>? clearing = PathThroughDebris(loc, Game1.player.TilePoint, target, adjacent, avoid, clearTrees, exitTile: exitTile, allowDebris: !ctx.WalkWithoutClearing);
                if (clearing == null && loc.animals.Length > 0
                    && PathThroughDebris(loc, Game1.player.TilePoint, target, adjacent, avoid, clearTrees, pushAnimals: true, exitTile: exitTile, allowDebris: !ctx.WalkWithoutClearing) is { } pushing)
                {
                    // A farm animal stands in a gap: walk into it, and the game moves it aside after about a second.
                    ctx.Log($"no path to ({target.X},{target.Y}) without passing a farm animal; pushing through");
                    ctx.Report["animalsPushed"] = true;
                    foreach (object? step in WalkClearing(ctx, loc, pushing, clearTrees, exitTile))
                        yield return step;
                    if (Game1.currentLocation != loc)
                        yield break;
                    continue;
                }
                if (clearing == null && !ctx.WalkWithoutClearing && !clearTrees && CanCutTreesHere(loc)
                    && PathThroughDebris(loc, Game1.player.TilePoint, target, adjacent, avoid, trees: true, pushAnimals: true, exitTile: exitTile) is { } cutting)
                {
                    // Wild trees spread and can close every way on a farm. A player would cut through: so does the walker,
                    // the fewest trees possible (a tree costs as much as 30 steps around it).
                    ctx.Log($"no path to ({target.X},{target.Y}) without cutting trees on the farm; cutting through");
                    foreach (object? step in WalkClearing(ctx, loc, cutting, trees: true, exitTile: exitTile))
                        yield return step;
                    if (Game1.currentLocation != loc)
                        yield break;
                    continue;
                }
                if (clearing == null && attempt < 2 && (loc.animals.Length > 0 || loc.characters.Count > 0))
                {
                    // An animal or villager may be standing in a gap; they move on every few seconds, so wait (up to
                    // ten seconds) and look again as soon as a way opens.
                    ctx.Log($"no path to ({target.X},{target.Y}); waiting for animals or villagers to move");
                    for (int i = 0; i < 600; i++)
                    {
                        ctx.Touch();
                        yield return null;
                        RequireMap(loc);
                        if (i % 30 == 29 && FindPath(endTest) != null)
                            break;
                    }
                    stalled = false;
                    continue;
                }
                if (clearing == null)
                    throw NoPathTo(ctx, loc, target);
                foreach (object? step in WalkClearing(ctx, loc, clearing, clearTrees, exitTile))
                    yield return step;
                if (Game1.currentLocation != loc)
                    yield break;
                continue;
            }

            Point end = path.Last();
            Point from = Game1.player.TilePoint;
            ctx.Log($"walk start: {path.Count} steps to ({target.X},{target.Y})");
            Game1.player.controller = new PathFindController(path, loc, Game1.player, end);
            Point lastTile = from;
            int lastMove = Game1.ticks;
            bool jammed = false;
            ctx.Progress($"walking to ({target.X}, {target.Y}) in {loc.DisplayName}");
            while (Game1.player.controller != null && Game1.currentLocation == loc && !WarpRequested())
            {
                if (Game1.player.TilePoint != lastTile)
                {
                    lastTile = Game1.player.TilePoint;
                    lastMove = Game1.ticks;
                    ctx.Progress();
                }
                else if (Game1.ticks - lastMove > 240)
                {
                    // Pushing against something that gives a little (a pet, a villager) keeps the game's walker from
                    // giving up, but no new tile comes: stop and treat it as a stall, before the watchdog does.
                    Game1.player.controller = null;
                    Game1.player.Halt();
                    jammed = true;
                    break;
                }
                yield return null;
            }
            ctx.Log($"walk end at ({Game1.player.TilePoint.X},{Game1.player.TilePoint.Y}){(jammed ? ", jammed" : "")}");
            foreach (object? step in FinishWalk(ctx, loc, exitTile))
                yield return step;
            if (Game1.currentLocation != loc)
                yield break; // walked through an exit; the caller decides what next
            if ((jammed || Game1.player.TilePoint == from) && !IsAt(target, adjacent))
            {
                stalled = true; // the game's walker gave up without a step: something stands in the way
                if (NextStepBlocker(loc, path) is { } who)
                    ctx.Log($"walk stalled: {who.Report} in the way");
                if (Wedged(loc))
                {
                    // Villagers on every side (a festival crowd): do what the game does when a farmer overlaps a villager,
                    // and let the farmer slip past them. The game drops this as soon as the farmer has moved away.
                    Rectangle box = Game1.player.GetBoundingBox();
                    box.Inflate(96, 96);
                    Game1.player.TemporaryPassableTiles.Add(box);
                    stalled = false;
                    ctx.Log("wedged between villagers; slipping past them");
                }
            }
        }
        if (!IsAt(target, adjacent) || warpTiles.Contains(Game1.player.TilePoint))
            throw NoPathTo(ctx, loc, target, adjacent);
    }

    /// <summary>
    /// Walk to where the farmer can use a tile: next to it, or failing that diagonally next to it (the game's reach is one
    /// tile, diagonals included). A trough behind an auto-grabber can only be reached from a corner. Returns false, without
    /// failing the job, when there is no such place.
    /// </summary>
    public static IEnumerable WalkWithinReach(JobContext ctx, GameLocation loc, Point tile, Action<bool> reached)
    {
        bool ok = true;
        IEnumerator walk = WalkWithinMap(ctx, loc, tile, adjacent: true).GetEnumerator();
        while (true)
        {
            bool more;
            try { more = walk.MoveNext(); }
            catch (JobStop stop) when (stop.NoPath) { ok = false; break; }
            if (!more) break;
            yield return walk.Current;
        }
        if (!ok)
        {
            foreach (Point corner in new[] { new Point(-1, -1), new Point(1, -1), new Point(-1, 1), new Point(1, 1) }
                .Select(d => new Point(tile.X + d.X, tile.Y + d.Y))
                .Where(c => IsWalkable(loc, c) && PathThroughDebris(loc, Game1.player.TilePoint, c, adjacent: false, pushAnimals: true) != null))
            {
                ok = true;
                IEnumerator step = WalkWithinMap(ctx, loc, corner, adjacent: false).GetEnumerator();
                while (true)
                {
                    bool more;
                    try { more = step.MoveNext(); }
                    catch (JobStop stop) when (stop.NoPath) { ok = false; break; }
                    if (!more) break;
                    yield return step.Current;
                }
                if (ok && Game1.player.TilePoint == corner)
                    break;
                ok = false;
            }
        }
        reached(ok);
    }

    /// <summary>Climb the ladder up out of a mine level and answer "Leave", as a player would; arrives at the mine entrance.</summary>
    public static IEnumerable LeaveMine(JobContext ctx, StardewValley.Locations.MineShaft shaft)
    {
        Point ladder = new((int)shaft.tileBeneathLadder.X, (int)shaft.tileBeneathLadder.Y);
        ctx.Log($"leaving mine level {shaft.mineLevel} by the ladder at ({ladder.X},{ladder.Y})");
        foreach (object? step in WalkWithinMap(ctx, shaft, ladder, adjacent: false))
            yield return step;
        ctx.ExpectingMenu = true;
        shaft.answerDialogueAction("ExitMine_Leave", null);
        for (int i = 0; i < 600 && (Game1.currentLocation == shaft || WarpInProgress()); i++)
        {
            ctx.Touch();
            yield return null;
        }
        ctx.ExpectingMenu = false;
        if (Game1.currentLocation == shaft)
            throw JobContext.Fail(I18n.Get("fail.mine-exit", new { level = shaft.mineLevel }));
        Game1.player.controller = null;
    }

    /// <summary>Whether walking may cut trees here: the player's own farm (the host's in co-op), and the setting allows it.</summary>
    private static bool CanCutTreesHere(GameLocation loc) =>
        Config().Autopilot.CutTreesInTheWay && loc is Farm && StardewModdingAPI.Context.IsMainPlayer;

    /// <summary>A villager stands within a tile of the farmer (the farmer is pressed in by people, not by the map).</summary>
    private static bool Wedged(GameLocation loc)
    {
        Rectangle near = Game1.player.GetBoundingBox();
        near.Inflate(72, 72);
        return loc.characters.Any(c => c.GetBoundingBox().Intersects(near));
    }

    /// <summary>A no-path failure that says what is in the way, and reports the blockers to the agent.</summary>
    private static JobStop NoPathTo(JobContext ctx, GameLocation loc, Point target, bool? adjacent = null)
    {
        var things = Blockers.Between(loc, target, besideTarget: adjacent == true);
        if (things.Count > 0)
            ctx.Report["blockedBy"] = Blockers.Report(things);
        string? what = Blockers.Words(things);
        string key = adjacent is null ? "fail.no-path" : adjacent.Value ? "fail.blocked-next-to" : "fail.blocked-to";
        string text = I18n.Get(key, new { tile = $"{target.X},{target.Y}", place = loc.DisplayName });
        return JobContext.NoPath(what != null ? text + " " + I18n.Get("route.blocked-by", new { what }) : text);
    }

    /// <summary>
    /// Tiles villagers, pets and farm animals take up: every tile their collision box touches, as the game tests it
    /// (a pet or villager lying down also blocks the tile above it).
    /// </summary>
    private static IEnumerable<Point> OccupiedTiles(GameLocation loc, bool animals = true)
    {
        IEnumerable<Rectangle> boxes = loc.characters.Select(c =>
        {
            Rectangle box = c.GetBoundingBox();
            if (c.layingDown)
            {
                box.Y -= 64;
                box.Height += 64;
            }
            return box;
        }).Concat(animals ? loc.animals.Values.Select(a => a.GetBoundingBox()) : Enumerable.Empty<Rectangle>());
        foreach (Rectangle box in boxes)
        {
            for (int x = box.Left / 64; x <= (box.Right - 1) / 64; x++)
                for (int y = box.Top / 64; y <= (box.Bottom - 1) / 64; y++)
                    yield return new Point(x, y);
        }
    }

    /// <summary>What stands on the first tiles of a path, if anything.</summary>
    private static Blockers.Thing? NextStepBlocker(GameLocation loc, Stack<Point> path) =>
        path.Take(3).Select(t => Blockers.At(loc, t)).FirstOrDefault(t => t != null);

    /// <summary>The game started a warp (the farmer stepped on a warp tile or used a door).</summary>
    private static bool WarpRequested() => Game1.isWarping || Game1.locationRequest != null;

    public static void RequireMap(GameLocation loc)
    {
        if (Game1.currentLocation != loc || WarpRequested())
            throw new JobStop(JobOutcome.Partial, I18n.Get("fail.unexpected-warp", new { place = loc.DisplayName })) { UnexpectedWarp = true };
    }

    /// <summary>Stop movement across a warp. Only a planned exit can hand control back to the route planner.</summary>
    private static IEnumerable FinishWalk(JobContext ctx, GameLocation loc, Point? exitTile)
    {
        if (WarpRequested() || Game1.currentLocation != loc)
            Game1.player.controller = null;
        if (exitTile == null)
            RequireMap(loc);
        for (int i = 0; i < 600 && Game1.currentLocation == loc && WarpRequested(); i++)
        {
            ctx.Touch();
            yield return null;
        }
        if (Game1.currentLocation != loc)
            Game1.player.controller = null;
        else if (WarpRequested())
            RequireMap(loc);
    }

    /// <summary>The tiles beds cover on a map: walking onto one makes the game offer to sleep.</summary>
    public static HashSet<Point> BedTiles(GameLocation loc)
    {
        var tiles = new HashSet<Point>();
        foreach (StardewValley.Objects.BedFurniture bed in loc.furniture.OfType<StardewValley.Objects.BedFurniture>())
        {
            Rectangle box = bed.GetBoundingBox();
            for (int x = box.Left / 64; x <= (box.Right - 1) / 64; x++)
                for (int y = box.Top / 64; y <= (box.Bottom - 1) / 64; y++)
                    tiles.Add(new Point(x, y));
        }
        return tiles;
    }

    /// <summary>Debris a player can clear with starting tools: weeds (scythe), stones (pickaxe), twigs (axe).</summary>
    public static bool IsClearableDebris(GameLocation loc, Point tile) =>
        loc.objects.TryGetValue(new Vector2(tile.X, tile.Y), out StardewValley.Object obj)
        && (obj.IsWeeds() || obj.IsBreakableStone() || obj.IsTwig());

    private static HashSet<Point> WarpTiles(GameLocation loc) =>
        loc.warps.Where(w => !w.npcOnly.Value).Select(w => new Point(w.X, w.Y)).ToHashSet();

    private static Warp? WarpAt(GameLocation loc, Point tile) =>
        loc.warps.FirstOrDefault(w => !w.npcOnly.Value && w.X == tile.X && w.Y == tile.Y);

    public static bool IsWalkable(GameLocation loc, Point t) =>
        WarpAt(loc, t) == null && IsPassable(loc, t);

    private static bool IsPassable(GameLocation loc, Point t) =>
        !loc.isCollidingPosition(new Rectangle(t.X * 64 + 1, t.Y * 64 + 1, 62, 62), Game1.viewport, isFarmer: true, 0, glider: false, Game1.player, pathfinding: true);

    /// <summary>Every tile the farmer can walk to from where they stand (flood fill).</summary>
    public static HashSet<Point> ReachableTiles(GameLocation loc)
    {
        Point start = Game1.player.TilePoint;
        int w = loc.Map.Layers[0].LayerWidth, h = loc.Map.Layers[0].LayerHeight;
        return TilePath.Reachable((start.X, start.Y), t =>
            t.X >= 0 && t.Y >= 0 && t.X < w && t.Y < h && IsWalkable(loc, new Point(t.X, t.Y)))
            .Select(t => new Point(t.X, t.Y)).ToHashSet();
    }

    /// <summary>A* where clearable debris is passable at extra cost. Returns the tiles to walk, start excluded.</summary>
    /// <remarks>
    /// With <paramref name="pushAnimals"/>, tiles where only a farm animal stands count as passable at a small extra cost:
    /// the game lets a farmer push an animal aside by walking into it for about a second (FarmAnimal.farmerPushing).
    /// </remarks>
    private static List<Point>? PathThroughDebris(GameLocation loc, Point start, Point target, bool adjacent,
        HashSet<Point>? avoid = null, bool trees = false, bool pushAnimals = false, Point? exitTile = null, bool allowDebris = true)
    {
        HashSet<Point> warpTiles = WarpTiles(loc);
        if (exitTile is { } exit)
            warpTiles.Remove(exit);
        if (pushAnimals && loc.animals.Length > 0 && Game1.player.TemporaryPassableTiles.IsEmpty())
        {
            // The farmer's temporary passable boxes are what the game itself uses after a push: add every animal's box while
            // planning, so the walkability test looks through animals. While the set is not empty the game also lets the
            // farmer through villagers, who cannot be pushed: keep their tiles out of the plan.
            var animalTiles = new HashSet<Point>(loc.animals.Values.Select(a => a.TilePoint));
            var keepOut = new HashSet<Point>(avoid ?? new HashSet<Point>());
            foreach (Point t in OccupiedTiles(loc, animals: false))
                keepOut.Add(t);
            foreach (FarmAnimal animal in loc.animals.Values)
                Game1.player.TemporaryPassableTiles.Add(animal.GetBoundingBox());
            try { return PathThroughDebris(loc, start, target, adjacent, keepOut, trees, animalTiles, warpTiles, allowDebris); }
            finally { Game1.player.TemporaryPassableTiles.Clear(); }
        }
        return PathThroughDebris(loc, start, target, adjacent, avoid, trees, null, warpTiles, allowDebris);
    }

    private static List<Point>? PathThroughDebris(GameLocation loc, Point start, Point target, bool adjacent,
        HashSet<Point>? avoid, bool trees, HashSet<Point>? animalTiles, HashSet<Point> warpTiles, bool allowDebris)
    {
        int w = loc.Map.Layers[0].LayerWidth, h = loc.Map.Layers[0].LayerHeight;
        const int DebrisCost = 8, TreeCost = 30, AnimalCost = 6;
        int? StepCost((int X, int Y) tile)
        {
            var next = new Point(tile.X, tile.Y);
            bool inBounds = next.X >= 0 && next.Y >= 0 && next.X < w && next.Y < h;
            if (next != target && (!inBounds || avoid?.Contains(next) == true))
                return null;
            if (!allowDebris && inBounds && IsClearableDebris(loc, next))
                return null;
            if (!inBounds || IsPassable(loc, next))
                return animalTiles?.Contains(next) == true ? AnimalCost : 1;
            if (allowDebris && IsClearableDebris(loc, next))
                return DebrisCost;
            return trees && Blockers.Clearable(loc, next) ? TreeCost : null;
        }
        return TilePath.Find((start.X, start.Y), (target.X, target.Y), adjacent,
            tile => warpTiles.Contains(new Point(tile.X, tile.Y)), StepCost)
            ?.Select(tile => new Point(tile.X, tile.Y)).ToList();
    }

    /// <summary>Walk a precomputed path, clearing debris (and, for clear_way, trees) on it with the matching tool.</summary>
    private static IEnumerable WalkClearing(JobContext ctx, GameLocation loc, List<Point> path, bool trees, Point? exitTile)
    {
        bool InTheWay(Point t) => IsClearableDebris(loc, t) || (trees && !IsPassable(loc, t) && Blockers.Clearable(loc, t));
        int i = 0;
        while (i < path.Count)
        {
            RequireMap(loc);
            // Walk the clear stretch up to the next thing to clear.
            int j = i;
            while (j < path.Count && !InTheWay(path[j]))
                j++;
            if (j > i)
            {
                var segment = new Stack<Point>(path.GetRange(i, j - i).AsEnumerable().Reverse());
                Game1.player.controller = new PathFindController(segment, loc, Game1.player, path[j - 1]);
                Point last = Game1.player.TilePoint;
                ctx.Progress("walking (clearing a way)");
                while (Game1.player.controller != null && Game1.currentLocation == loc && !WarpRequested())
                {
                    if (Game1.player.TilePoint != last) { last = Game1.player.TilePoint; ctx.Progress(); }
                    yield return null;
                }
                foreach (object? step in FinishWalk(ctx, loc, exitTile))
                    yield return step;
                if (Game1.currentLocation != loc || Game1.player.TilePoint != path[j - 1])
                    yield break; // warped, or knocked off the path: the caller re-plans
            }
            if (j >= path.Count)
                yield break;

            if (ctx.WalkWithoutClearing)
                throw NoPathTo(ctx, loc, path[j]);

            // Clear what is in front: weeds with the scythe, stones with the pickaxe, twigs, trees and stumps with the axe.
            Point spot = path[j];
            foreach (object? step in ClearObstacle(ctx, loc, spot, () => InTheWay(spot)))
                yield return step;
            i = j;
        }
    }

    internal static IEnumerable ClearObstacle(JobContext ctx, GameLocation loc, Point spot, Func<bool> stillListed)
    {
        Vector2 key = spot.ToVector2();
        if (ctx.WalkWithoutClearing && loc.terrainFeatures.TryGetValue(key, out var terrain) && terrain is StardewValley.TerrainFeatures.Grass grass)
        {
            var blade = Actions.FindScythe() ?? throw JobContext.Fail(I18n.Get("planner.need-scythe"));
            // Apply the scythe's terrain action to this tile only. A normal swing cuts adjacent tiles.
            for (int hit = 0; hit < 12 && stillListed(); hit++)
            {
                if (!loc.terrainFeatures.TryGetValue(key, out var current) || !ReferenceEquals(current, grass))
                    break;
                if (grass.performToolAction(blade, 0, key))
                    loc.terrainFeatures.Remove(key);
                ctx.Progress();
                yield return new WaitTicks(8);
            }
            if (stillListed())
                throw JobContext.Fail(I18n.Get("planner.grass-stuck", new { x = spot.X, y = spot.Y }));
            yield break;
        }

        Blockers.Thing what = Blockers.At(loc, spot) ?? new Blockers.Thing("object", "something");
        loc.objects.TryGetValue(new Vector2(spot.X, spot.Y), out StardewValley.Object? obj);
        // A scythe can cut neighboring tiles; planner work is limited to the listed tile.
        StardewValley.Tool? scythe = obj?.IsWeeds() == true && !ctx.WalkWithoutClearing ? Actions.FindScythe() : null;
        StardewValley.Tool? tool = obj?.IsWeeds() == true || obj?.IsBreakableStone() == true
            ? scythe ?? Actions.FindTool<StardewValley.Tools.Pickaxe>()
            : Actions.FindTool<StardewValley.Tools.Axe>();
        if (tool == null)
            throw JobContext.Fail(I18n.Get("fail.debris-no-tool", new { thing = what.Word }));
        int hits = what.Key is "tree" or "stump" ? 40 : 6; // a tree takes about ten swings, then its stump about five
        for (int k = 0; k < hits && stillListed(); k++)
        {
            foreach (object? s in Actions.UseTool(ctx, Config(), tool, spot, singleTile: ctx.WalkWithoutClearing))
                yield return s;
        }
        if (stillListed())
            throw JobContext.Fail(I18n.Get("fail.debris-stuck", new { thing = what.Word, tile = $"{spot.X},{spot.Y}" }));
        if (what.Key is "tree" or "stump")
            ctx.Report["treesCleared"] = (ctx.Report.TryGetValue("treesCleared", out object? n) && n is int c ? c : 0) + 1;
    }

    /// <summary>Set by the mod entry so walking can read the config (energy reserve).</summary>
    public static Func<ModConfig> Config = () => new ModConfig();

    public static bool WarpInProgress() =>
        Game1.isWarping || Game1.locationRequest != null || Game1.fadeToBlack || Game1.globalFade;

    private static bool IsAt(Point target, bool adjacent)
    {
        Point p = Game1.player.TilePoint;
        int d = Math.Abs(p.X - target.X) + Math.Abs(p.Y - target.Y);
        return adjacent ? d == 1 : d == 0;
    }

    /// <summary>Where to stand to use a door: below it if that tile is free, else a free tile beside or diagonally below it.</summary>
    private static Point DoorStand(GameLocation loc, Point door)
    {
        Point[] choices =
        {
            new(door.X, door.Y + 1), new(door.X - 1, door.Y + 1), new(door.X + 1, door.Y + 1), new(door.X - 1, door.Y), new(door.X + 1, door.Y),
        };
        foreach (Point p in choices)
            if (IsWalkable(loc, p))
                return p;
        return choices[0];
    }

    /// <summary>Use one exit: walk into a warp, or open a door.</summary>
    private static IEnumerable UseExit(JobContext ctx, Exit exit, Action<bool> result)
    {
        GameLocation from = Game1.currentLocation;
        if (exit.IsDoor)
        {
            // Stand next to the door, face it, and press the action button through the game's own code. Below the
            // door is usual; some doors (a cabin's) have their porch tile blocked, and the game also accepts a door
            // within one tile, diagonals included.
            var stand = DoorStand(from, exit.Tile);
            foreach (object? step in WalkWithinMap(ctx, from, stand, adjacent: false))
                yield return step;
            Game1.player.faceDirection(stand.Y > exit.Tile.Y ? Game1.up : stand.X < exit.Tile.X ? Game1.right : Game1.left);
            ctx.ExpectingMenu = true;
            Actions.WithoutRelationshipItem(() => Game1.tryToCheckAt(new Vector2(exit.Tile.X, exit.Tile.Y), Game1.player));
            yield return new WaitTicks(2);
            if (Game1.activeClickableMenu is DialogueBox box)
            {
                // The game refused (for example a shop that is closed) and said why.
                string why = box.getCurrentString();
                box.closeDialogue();
                Game1.exitActiveMenu();
                ctx.ExpectingMenu = false;
                throw JobContext.Fail(I18n.Get("fail.cannot-enter", new { place = PlaceName(exit.To), why }));
            }
            ctx.ExpectingMenu = false;
        }
        else
        {
            // The warp tile is usually just off the map edge; walking into it makes the game warp the farmer.
            // An edge has several warp tiles to the same map, and some can be walled in (a farm's east exit, by trees and
            // bushes): take the first one with a way to it, weeds, stones and animals included.
            Point tile = exit.Tile;
            if (PathThroughDebris(from, Game1.player.TilePoint, tile, adjacent: false, pushAnimals: true, exitTile: tile, allowDebris: !ctx.WalkWithoutClearing) == null)
            {
                Point? open = ExitsOf(from)
                    .Where(e => !e.IsDoor && e.To.Equals(exit.To, StringComparison.OrdinalIgnoreCase) && e.Tile != exit.Tile
                        && Math.Abs(e.Tile.X - exit.Tile.X) + Math.Abs(e.Tile.Y - exit.Tile.Y) <= 6)
                    .OrderBy(e => Math.Abs(e.Tile.X - exit.Tile.X) + Math.Abs(e.Tile.Y - exit.Tile.Y))
                    .Select(e => (Point?)e.Tile)
                    .FirstOrDefault(t => PathThroughDebris(from, Game1.player.TilePoint, t!.Value, adjacent: false, pushAnimals: true, exitTile: t, allowDebris: !ctx.WalkWithoutClearing) != null);
                if (open is { } other)
                {
                    ctx.Log($"warp tile ({tile.X},{tile.Y}) to {exit.To} is closed in; using ({other.X},{other.Y}) of the same exit");
                    tile = other;
                }
            }
            foreach (object? step in WalkWithinMap(ctx, from, tile, adjacent: false, clearTrees: false, exitTile: tile))
                yield return step;
        }

        // Wait for the warp and fade to finish.
        for (int i = 0; i < 600 && (Game1.currentLocation == from || WarpInProgress()); i++)
        {
            ctx.Touch();
            yield return null;
        }
        if (Game1.currentLocation != from)
            Game1.player.controller = null;
        bool arrived = Game1.currentLocation != from;
        if (arrived)
            ctx.Progress($"arrived in {Game1.currentLocation.DisplayName}");
        result(arrived);
    }
}
