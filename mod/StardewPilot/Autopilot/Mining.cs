using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Monsters;
using StardewValley.Tools;
using SObject = StardewValley.Object;

namespace StardewPilot.Autopilot;

/// <summary>
/// Basic mines and combat: go down a number of floors. On each floor take the ladder if one is showing;
/// otherwise break the nearest rocks with the pickaxe until a ladder appears. Monsters that come next to
/// the farmer are fought with the weapon (real button presses). Leaves when health or energy runs low.
/// </summary>
internal static partial class Mining
{
    /// <summary>The strongest sword, dagger or club carried (not the first one in the backpack), as a player would choose.</summary>
    public static MeleeWeapon? BestWeapon() => Game1.player.Items.OfType<MeleeWeapon>().Where(w => !w.isScythe())
        .MaxBy(w => w.minDamage.Value + w.maxDamage.Value);

    public static IEnumerable Descend(JobContext ctx, ModConfig cfg, int floors) => Descend(ctx, cfg, floors, null);

    private static IEnumerable Descend(JobContext ctx, ModConfig cfg, int floors, ExpeditionRun? run)
    {
        if (MarkedToday(MiningBlockedDay))
            throw JobContext.Fail(I18n.Get("expedition.already"));
        Pickaxe pick = Actions.FindTool<Pickaxe>() ?? throw JobContext.Fail(I18n.Get("fail.no-pickaxe"));
        MeleeWeapon? weapon = BestWeapon();

        if (Game1.currentLocation is not MineShaft)
        {
            IEnumerable Travel(IEnumerable walk) => run == null ? walk : GuardWalk(walk, run.ShouldLeave);
            foreach (object? s in Travel(Navigation.WalkTo(ctx, "Mine", null)))
                yield return s;
            if (run?.Stopped != null)
                yield break;
            int elevatorFloor = ExpeditionRules.ElevatorFloor(Math.Min(Game1.player.deepestMineLevel, MineShaft.lowestLevelReached),
                run?.Target ?? ExpeditionRules.MaximumFloor);
            Point? entrance = (elevatorFloor >= 5 ? FindAction(Game1.currentLocation, action => action == "MineElevator") : null)
                ?? FindAction(Game1.currentLocation, action => action is "Mine" or "NextMineLevel");
            if (entrance is not { } door)
                throw JobContext.Fail(I18n.Get("fail.no-way-down"));
            foreach (object? s in Travel(Navigation.WalkWithinMap(ctx, Game1.currentLocation, door, adjacent: true)))
                yield return s;
            if (run?.Stopped != null)
                yield break;
            ctx.ExpectingMenu = true;
            Actions.Interact(door);
            foreach (object? s in WaitForLevelChange(ctx))
                yield return s;
            if (Game1.activeClickableMenu is MineElevatorMenu elevator)
            {
                if (run?.PastDeparture == true)
                {
                    Game1.exitActiveMenu();
                    run.Stopped = ExpeditionStop.Time;
                    ctx.ExpectingMenu = false;
                    yield break;
                }
                var button = elevator.elevators.FirstOrDefault(option => int.TryParse(option.name, out int level) && level == elevatorFloor)
                    ?? throw JobContext.Fail(I18n.Get("fail.cannot-enter-mines"));
                elevator.receiveLeftClick(button.bounds.Center.X, button.bounds.Center.Y);
                foreach (object? s in WaitForLevelChange(ctx))
                    yield return s;
            }
            ctx.ExpectingMenu = false;
            if (Game1.currentLocation is not MineShaft)
                throw JobContext.Fail(I18n.Get("fail.cannot-enter-mines"));
        }

        int startLevel = ((MineShaft)Game1.currentLocation).mineLevel;
        int target = run?.Target ?? (startLevel <= ExpeditionRules.MaximumFloor ? Math.Min(ExpeditionRules.MaximumFloor, startLevel + floors) : startLevel + floors);
        IEnumerable Walk(MineShaft shaft, Point tile) => run == null
            ? Navigation.WalkWithinMap(ctx, shaft, tile, adjacent: true)
            : GuardWalk(Navigation.WalkWithinMap(ctx, shaft, tile, adjacent: true), run.PauseWork);
        int brokenRocks = 0, monstersHit = 0;
        // Monsters the sword does not hurt (a rock crab in its shell): after a few swings that change nothing, leave them
        // alone. Swinging at one for ever once held the job on one tile for three game hours.
        var swings = new Dictionary<Monster, (int count, int health)>();
        var ignored = new HashSet<Monster>();
        while (Game1.currentLocation is MineShaft shaft && (run != null || shaft.mineLevel < target))
        {
            Farmer p = Game1.player;
            if (run?.PauseWork() == true)
            {
                if (run.Stopped != null)
                    break;
                foreach (object? s in run.Eat(ctx))
                    yield return s;
                if (run.Stopped != null)
                    break;
                continue;
            }
            bool hurt = p.health < p.maxHealth * 0.3f, tired = p.Stamina <= Actions.EnergyReserve(cfg) + 4;
            if (run == null && (hurt || tired))
            {
                // Monsters keep moving while the agent thinks about the next step (only the clock is held): leave the floor
                // first, so a weak farmer is not left among them. Leaving the mines here once cost a collapse.
                int level = shaft.mineLevel;
                foreach (object? s in Navigation.LeaveMine(ctx, shaft))
                    yield return s;
                throw JobContext.Partial(hurt
                    ? $"Health is low ({p.health}/{p.maxHealth}): stopped on floor {level} and left the mines."
                    : $"Energy is low: stopped on floor {level} and left the mines.");
            }

            // Fight anything next to us first.
            Monster? close = shaft.characters.OfType<Monster>().Where(m => !m.IsInvisible && m.Health > 0 && !ignored.Contains(m))
                .OrderBy(m => Vector2.Distance(m.Tile, p.Tile)).FirstOrDefault();
            // A sword hits in front of the farmer: face the monster along the larger distance, and swing only when it is
            // within reach that way. A diagonal neighbour is never hit (793 swings at one slime once, before this).
            Vector2 gap = close == null ? Vector2.Zero : close.GetBoundingBox().Center.ToVector2() - p.GetBoundingBox().Center.ToVector2();
            bool sideways = Math.Abs(gap.X) >= Math.Abs(gap.Y);
            bool inReach = close != null && (sideways ? Math.Abs(gap.X) <= 112 && Math.Abs(gap.Y) <= 56 : Math.Abs(gap.Y) <= 112 && Math.Abs(gap.X) <= 56);
            if (close != null && weapon != null && inReach)
            {
                p.CurrentToolIndex = p.Items.IndexOf(weapon);
                Point front = sideways ? new Point(p.TilePoint.X + Math.Sign(gap.X), p.TilePoint.Y) : new Point(p.TilePoint.X, p.TilePoint.Y + Math.Sign(gap.Y));
                Actions.Face(front);
                int before = close.Health;
                foreach (object? st in Actions.UseTool(ctx, cfg, weapon, front))
                    yield return st;
                monstersHit++;
                ctx.Log($"swing at {close.Name} gap ({gap.X:0},{gap.Y:0}) facing {p.FacingDirection}: health {before} -> {close.Health}");
                var (count, health) = swings.TryGetValue(close, out var seen) ? seen : (0, before);
                count = close.Health < health ? 0 : count + 1;
                swings[close] = (count, Math.Min(health, close.Health));
                if (count >= 6)
                {
                    ignored.Add(close);
                    ctx.Log($"the sword does not hurt {close.Name} at ({close.TilePoint.X},{close.TilePoint.Y}); leaving it alone");
                    ctx.Problems.Add($"Left a {close.displayName} alone on floor {shaft.mineLevel}: the sword did not hurt it.");
                }
                ctx.Progress($"fighting on floor {shaft.mineLevel}");
                continue;
            }

            // Ladder showing? Take it.
            Point? ladder = FindLadder(shaft);
            if (ladder is { } down)
            {
                bool reached = true;
                IEnumerator walk = Walk(shaft, down).GetEnumerator();
                while (true)
                {
                    bool more;
                    try { more = walk.MoveNext(); } catch (JobStop stop) when (!stop.UnexpectedWarp) { reached = false; break; }
                    if (!more) break;
                    yield return walk.Current;
                }
                if (run?.PauseWork() == true)
                    continue;
                if (reached)
                {
                    Actions.Interact(down);
                    foreach (object? s in WaitForLevelChange(ctx))
                        yield return s;
                    if (run != null && Game1.currentLocation == shaft)
                    {
                        if (run.PauseWork())
                            continue;
                        throw JobContext.Partial(I18n.Get("fail.no-way-down"));
                    }
                    ctx.Progress($"reached floor {(Game1.currentLocation as MineShaft)?.mineLevel}");
                    continue;
                }
            }

            // Otherwise break the nearest reachable rock.
            Point me = p.TilePoint;
            var rocks = shaft.objects.Pairs.Where(kv => kv.Value.IsBreakableStone() || kv.Value.Name == "Stone")
                .Select(kv => new Point((int)kv.Key.X, (int)kv.Key.Y))
                .OrderBy(t => Math.Abs(t.X - me.X) + Math.Abs(t.Y - me.Y)).Take(6).ToList();
            if (rocks.Count == 0)
                throw JobContext.Partial($"No rocks left and no ladder on floor {shaft.mineLevel}.");
            bool broke = false;
            foreach (Point rock in rocks)
            {
                bool reached = true;
                IEnumerator walk = Walk(shaft, rock).GetEnumerator();
                while (true)
                {
                    bool more;
                    try { more = walk.MoveNext(); } catch (JobStop stop) when (!stop.UnexpectedWarp) { reached = false; break; }
                    if (!more) break;
                    yield return walk.Current;
                }
                if (run?.PauseWork() == true)
                    break;
                if (!reached) continue;
                for (int i = 0; i < 6 && shaft.objects.ContainsKey(new Vector2(rock.X, rock.Y)) && run?.PauseWork() != true; i++)
                {
                    foreach (object? s in Actions.UseTool(ctx, cfg, pick, rock))
                        yield return s;
                }
                brokenRocks++;
                broke = true;
                break;
            }
            if (!broke && run?.PauseWork() != true)
                throw JobContext.Partial($"Could not reach any rock on floor {shaft.mineLevel}.");
        }

        ctx.Report["floor"] = (Game1.currentLocation as MineShaft)?.mineLevel;
        ctx.Report["deepestFloorEver"] = Game1.player.deepestMineLevel;
        ctx.Report["rocksBroken"] = brokenRocks;
        ctx.ReportSummary = Game1.currentLocation is MineShaft finalFloor
            ? I18n.Get("job.mined-floor", new { floor = finalFloor.mineLevel, count = brokenRocks })
            : I18n.Get("job.mined", new { count = brokenRocks });
        ctx.Report["swingsAtMonsters"] = monstersHit;
        ctx.Report["health"] = $"{Game1.player.health}/{Game1.player.maxHealth}";
        ctx.Report["energy"] = (int)Game1.player.Stamina;
    }

    private static IEnumerable WaitForLevelChange(JobContext ctx)
    {
        GameLocation start = Game1.currentLocation;
        for (int i = 0; i < 600; i++)
        {
            bool moved = Game1.currentLocation != start && !Navigation.WarpInProgress();
            if (moved || Game1.activeClickableMenu is MineElevatorMenu)
                yield break;
            ctx.Touch();
            yield return null;
        }
    }

    private static Point? FindLadder(MineShaft shaft)
    {
        var layer = shaft.Map.GetLayer("Buildings");
        Point me = Game1.player.TilePoint;
        Point? best = null;
        int bestD = int.MaxValue;
        for (int x = 0; x < layer.LayerWidth; x++)
            for (int y = 0; y < layer.LayerHeight; y++)
                if (layer.Tiles[x, y]?.TileIndex == 173)
                {
                    int d = Math.Abs(x - me.X) + Math.Abs(y - me.Y);
                    if (d < bestD) { bestD = d; best = new Point(x, y); }
                }
        return best;
    }

    private static Point? FindAction(GameLocation loc, Func<string, bool> match)
    {
        int w = loc.Map.Layers[0].LayerWidth, h = loc.Map.Layers[0].LayerHeight;
        for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
            {
                string[] a = loc.GetTilePropertySplitBySpaces("Action", "Buildings", x, y);
                if (a.Length > 0 && match(a[0]))
                    return new Point(x, y);
            }
        return null;
    }
}
