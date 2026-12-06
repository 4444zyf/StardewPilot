using System;
using System.Collections.Generic;

namespace StardewPilot.Autopilot;

internal static class TilePath
{
    private static readonly (int X, int Y)[] Directions = { (0, -1), (1, 0), (0, 1), (-1, 0) };

    public static HashSet<(int X, int Y)> Reachable((int X, int Y) start,
        Func<(int X, int Y), bool> canEnter, bool includeStart = true)
    {
        var reached = new HashSet<(int X, int Y)>();
        if (!includeStart)
            return reached;
        reached.Add(start);
        var queue = new Queue<(int X, int Y)>(reached);
        while (queue.TryDequeue(out var tile))
        {
            foreach (var (dx, dy) in Directions)
            {
                var next = (X: tile.X + dx, Y: tile.Y + dy);
                if (!reached.Contains(next) && canEnter(next))
                {
                    reached.Add(next);
                    queue.Enqueue(next);
                }
            }
        }
        return reached;
    }

    /// <summary>Find a path to the target or an adjacent tile. The path excludes the start tile.</summary>
    public static List<(int X, int Y)>? Find((int X, int Y) start, (int X, int Y) target, bool adjacent,
        Func<(int X, int Y), bool> forbidden, Func<(int X, int Y), int?> stepCost, Action<(int X, int Y)>? visited = null)
    {
        int Distance((int X, int Y) tile) => Math.Abs(tile.X - target.X) + Math.Abs(tile.Y - target.Y);
        var cost = new Dictionary<(int X, int Y), int> { [start] = 0 };
        var from = new Dictionary<(int X, int Y), (int X, int Y)>();
        var open = new PriorityQueue<(int X, int Y), int>();
        var closed = new HashSet<(int X, int Y)>();
        open.Enqueue(start, 0);
        while (open.TryDequeue(out var current, out _) && closed.Count < 40000)
        {
            if (!closed.Add(current))
                continue;
            visited?.Invoke(current);
            if (Distance(current) == (adjacent ? 1 : 0) && !forbidden(current))
            {
                var path = new List<(int X, int Y)>();
                for (var tile = current; tile != start; tile = from[tile])
                    path.Add(tile);
                path.Reverse();
                return path;
            }
            foreach (var (dx, dy) in Directions)
            {
                var next = (X: current.X + dx, Y: current.Y + dy);
                if (forbidden(next) || stepCost(next) is not int step)
                    continue;
                int nextCost = cost[current] + step;
                if (cost.TryGetValue(next, out int known) && known <= nextCost)
                    continue;
                cost[next] = nextCost;
                from[next] = current;
                open.Enqueue(next, nextCost + Distance(next));
            }
        }
        return null;
    }
}
