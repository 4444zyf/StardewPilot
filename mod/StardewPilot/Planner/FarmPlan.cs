using System;
using System.Collections.Generic;
using System.Linq;
using StardewPilot.Autopilot;

namespace StardewPilot.Planner;

internal readonly record struct PlanTile(int X, int Y)
{
    public int Distance(PlanTile other) => Math.Abs(X - other.X) + Math.Abs(Y - other.Y);
    public PlanTile Offset(int x, int y) => new(X + x, Y + y);
}

internal enum PlanState { Draft, Approved, Paused, Done }
internal enum EntryKind { Clear, Till, Place }
internal enum EntryState { Waiting, Done, Blocked }
internal enum TileKind { Walkable, Tillable, Tilled, Planted, Blocked, Water, Flooring, Debris, Grass, Tree }

internal sealed record PlanEntry(PlanTile Tile, EntryKind Kind, string Item, TileKind Ground, bool Tree = false)
{
    public EntryState State { get; set; }
    public string? Reason { get; set; }
    public uint? DoneDay { get; set; }

    public void MarkDone(uint day)
    {
        State = EntryState.Done;
        DoneDay = day;
        Reason = null;
    }
}

internal sealed record FarmPlan(Guid Id, string Title, List<PlanEntry> Entries)
{
    public PlanState State { get; set; }
    public List<CraftAllowance> CraftSources { get; init; } = new();

    public uint? FinishedDay { get; set; }
    public Guid? ApprovalId { get; set; }
    public CraftAllowanceSnapshot? CraftBeforeSpending { get; set; }

    public void SpendCraftAllowance(int index, int count, uint day)
    {
        if (CraftBeforeSpending?.Day != day)
            CraftBeforeSpending = new(day, CraftSources.ToArray());
        var allowance = CraftSources[index];
        if (allowance.Count <= count)
            CraftSources.RemoveAt(index);
        else
            CraftSources[index] = allowance with { Count = allowance.Count - count };
    }

    public bool HasNews(uint day) => State is PlanState.Approved or PlanState.Paused
        || State == PlanState.Done && FinishedDay == day;

    public static FarmPlan? StartOrExtend(FarmPlan? existing, Func<string> newTitle) => existing?.State switch
    {
        null or PlanState.Done => new(Guid.NewGuid(), newTitle(), new()),
        PlanState.Draft when existing.Entries.All(e => e.State != EntryState.Blocked) => existing,
        _ => null,
    };

    public bool RestoreOnLoad(uint day, Func<PlanEntry, bool> stillDone, Func<PlanEntry, bool> lostTreeApproval, bool approvalLost = false)
    {
        bool changed = false;
        foreach (var entry in Entries.Where(e => e.State == EntryState.Done && e.DoneDay == day))
        {
            if (stillDone(entry))
                continue;
            entry.State = EntryState.Waiting;
            entry.DoneDay = null;
            changed = true;
        }

        if (changed && State == PlanState.Done)
        {
            State = PlanState.Paused;
            FinishedDay = null;
        }
        if (CraftBeforeSpending is { } snapshot)
        {
            if (snapshot.Day == day)
            {
                CraftSources.Clear();
                CraftSources.AddRange(snapshot.Sources);
            }
            CraftBeforeSpending = null;
            changed = true;
        }
        if (State is PlanState.Approved or PlanState.Paused
            && (approvalLost || Entries.Any(e => e.Tree && e.State == EntryState.Waiting && lostTreeApproval(e))))
        {
            State = PlanState.Draft;
            ApprovalId = null;
            CraftSources.Clear();
            changed = true;
        }
        return changed;
    }

    public void FinishIfSettled(uint day)
    {
        if (State is PlanState.Approved or PlanState.Paused && Entries.All(e => e.State != EntryState.Waiting))
        {
            State = PlanState.Done;
            FinishedDay = day;
        }
    }
}

internal sealed record CraftAllowance(string Output, string ChestId, string Item, int Quality, int Count)
{
    public bool Matches(string output, string? chestId, string item, int quality) =>
        Output == output && ChestId == chestId && Item == item && Quality == quality;
}

internal sealed record CraftAllowanceSnapshot(uint Day, CraftAllowance[] Sources);

internal readonly record struct FarmCell(TileKind Ground, string? Debris = null, bool Tree = false, bool Grass = false)
{
    public const string GrassObstacle = "grass";
    public TileKind Visible => Tree ? TileKind.Tree : Grass ? TileKind.Grass : Debris != null ? TileKind.Debris : Ground;
}

internal static class FarmPlanRules
{
    public static bool CanUse(FarmCell cell, EntryKind kind, bool sprinkler = false) => kind switch
    {
        EntryKind.Clear => cell.Debris != null,
        EntryKind.Till => cell.Ground == TileKind.Tillable,
        _ => cell.Ground is TileKind.Walkable or TileKind.Tillable || sprinkler && cell.Ground == TileKind.Tilled,
    };

    // A removed obstacle satisfies the clear entry. A replacement needs a new draft.
    public static EntryState Recheck(PlanEntry entry, FarmCell cell, PlanEntry? clear)
    {
        if (entry.State != EntryState.Waiting)
            return entry.State;
        if (entry.Kind == EntryKind.Clear)
        {
            if (entry.Ground != cell.Ground)
                return EntryState.Blocked;
            if (cell.Debris == null)
                return EntryState.Done;
            return entry.Item == cell.Debris && entry.Tree == cell.Tree ? EntryState.Waiting : EntryState.Blocked;
        }
        return entry.Ground == cell.Ground
            && (cell.Debris == null || clear is { State: EntryState.Waiting } && clear.Item == cell.Debris && clear.Tree == cell.Tree)
            ? EntryState.Waiting : EntryState.Blocked;
    }

    public static PlanEntry? Next(IEnumerable<PlanEntry> entries, PlanTile from, ISet<PlanTile> deferred) =>
        entries.Where(e => e.State == EntryState.Waiting && !deferred.Contains(e.Tile))
            .OrderBy(e => e.Tile.Distance(from)).ThenBy(e => e.Tile.Y).ThenBy(e => e.Tile.X).ThenBy(e => e.Kind)
            .FirstOrDefault();

    public static bool MayBuild(int time, int stopWorkAt, float energy, float reserve) =>
        time < Math.Min(stopWorkAt, BedtimeRules.LatestBedtime - 30) && energy > reserve;

    public static HashSet<PlanTile> Reachable(PlanTile start, Func<PlanTile, bool> canEnter, bool includeStart = true) =>
        TilePath.Reachable((start.X, start.Y), t => canEnter(new(t.X, t.Y)), includeStart)
            .Select(t => new PlanTile(t.X, t.Y)).ToHashSet();

    public static string? FirstUnreachable(ISet<PlanTile> reached,
        IEnumerable<(string Key, IEnumerable<PlanTile> Approaches)> targets, ISet<PlanTile>? baseline = null) =>
        targets.Where(t => (baseline == null || t.Approaches.Any(baseline.Contains)) && !t.Approaches.Any(reached.Contains))
            .Select(t => t.Key).FirstOrDefault();
}

internal sealed record SprinklerLayout(PlanTile[] Positions, PlanTile[] Covered, PlanTile[] Uncovered);

internal static class FarmShapes
{
    public static readonly PlanTile[] Neighbors = { new(0, -1), new(1, 0), new(0, 1), new(-1, 0) };

    public static IEnumerable<PlanTile> Coverage(PlanTile tile, int radius)
    {
        if (radius == 0)
        {
            foreach (PlanTile n in Neighbors)
                yield return tile.Offset(n.X, n.Y);
            yield break;
        }
        for (int y = -radius; y <= radius; y++)
            for (int x = -radius; x <= radius; x++)
                if (x != 0 || y != 0)
                    yield return tile.Offset(x, y);
    }

    public static SprinklerLayout Grid(IReadOnlyList<PlanTile> ground, IEnumerable<PlanTile> candidates,
        int radius, ISet<PlanTile> existingCoverage)
    {
        var wanted = ground.ToHashSet();
        var available = candidates.ToArray();
        int side = radius * 2 + 1;
        // The basic sprinkler's cross tiles fit a five-phase diagonal lattice.
        int phases = radius == 0 ? 10 : side * side;
        bool InPhase(PlanTile t, int phase) => radius == 0
            ? (t.X + (phase < 5 ? 2 : 3) * t.Y) % 5 == phase % 5
            : t.X % side + side * (t.Y % side) == phase;
        SprinklerLayout? best = null;
        for (int phase = 0; phase < phases; phase++)
        {
            var covered = existingCoverage.Where(wanted.Contains).ToHashSet();
            var positions = available.Where(t => InPhase(t, phase))
                .Where(t => Coverage(t, radius).Any(n => wanted.Contains(n) && !covered.Contains(n)))
                .ToArray();
            foreach (var tile in positions)
                covered.UnionWith(Coverage(tile, radius).Where(wanted.Contains));
            covered.ExceptWith(positions);
            var occupied = positions.ToHashSet();
            var layout = new SprinklerLayout(positions, ground.Where(covered.Contains).ToArray(),
                ground.Where(t => !covered.Contains(t) && !occupied.Contains(t)).ToArray());
            if (best == null || layout.Covered.Length > best.Covered.Length
                || layout.Covered.Length == best.Covered.Length && layout.Positions.Length < best.Positions.Length)
                best = layout;
        }
        return best!;
    }

    public static PlanTile[]? Path(PlanTile from, PlanTile to, int width, Func<PlanTile, int?> cost, Action<PlanTile>? visited = null)
    {
        int? FootprintCost(PlanTile corner)
        {
            int total = 0;
            foreach (var tile in Footprint(corner, width))
            {
                if (cost(tile) is not int step)
                    return null;
                total += step;
            }
            return total;
        }

        if (FootprintCost(from) == null || FootprintCost(to) == null)
            return null;
        var route = TilePath.Find((from.X, from.Y), (to.X, to.Y), adjacent: false, _ => false,
            t => FootprintCost(new(t.X, t.Y)),
            visited == null ? null : t => visited(new(t.X, t.Y)));
        return route?.Select(t => new PlanTile(t.X, t.Y)).Prepend(from).SelectMany(t => Footprint(t, width)).Distinct().ToArray();
    }

    public static IEnumerable<PlanTile> Footprint(PlanTile corner, int width)
    {
        // A 2x2 footprint keeps both lanes connected at turns.
        for (int y = 0; y < width; y++)
            for (int x = 0; x < width; x++)
                yield return corner.Offset(x, y);
    }

}
