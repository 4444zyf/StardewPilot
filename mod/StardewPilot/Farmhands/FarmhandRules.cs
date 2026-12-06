using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace StardewPilot.Farmhands;

internal sealed record FarmhandSlot(string Name, bool Customized, bool Locked, bool Claimed);

internal static class FarmhandSlots
{
    public static int Choose(IReadOnlyList<FarmhandSlot> slots, string? name)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            for (int i = 0; i < slots.Count; i++)
                if (!slots[i].Locked && slots[i].Customized && slots[i].Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase))
                    return i;
        }
        for (int i = 0; i < slots.Count; i++)
            if (!slots[i].Locked && !slots[i].Claimed && slots[i].Customized)
                return i;
        for (int i = 0; i < slots.Count; i++)
            if (!slots[i].Locked && !slots[i].Claimed && !slots[i].Customized)
                return i;
        return -1;
    }
}

internal sealed record FarmhandPermissions(bool Ship, bool Spend, bool Gift)
{
    public static FarmhandPermissions Deny { get; } = new(false, false, false);

    public static FarmhandPermissions FromHost(bool fullSelfPlay, bool ship, bool spend, bool gift) =>
        new(fullSelfPlay || ship, fullSelfPlay || spend, fullSelfPlay || gift);
}

internal sealed record FarmhandGoal(string Goal, FarmhandPermissions Permissions)
{
    public static string? ParseText(string? value) =>
        value?.Trim() is { Length: > 0 and <= 2000 } text ? text : null;

    public static FarmhandGoal? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Goal", out var goal)
                || goal.ValueKind != JsonValueKind.String || ParseText(goal.GetString()) is not { } text
                || !root.TryGetProperty("Permissions", out var permissions) || permissions.ValueKind != JsonValueKind.Object)
                return null;
            if (!Bool("Ship", out bool ship) || !Bool("Spend", out bool spend) || !Bool("Gift", out bool gift))
                return null;
            return new(text, new(ship, spend, gift));

            bool Bool(string key, out bool value)
            {
                value = false;
                if (!permissions.TryGetProperty(key, out var token) || token.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    return false;
                value = token.GetBoolean();
                return true;
            }
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

internal readonly record struct WorkTarget(string Map, string Kind, long X, int Y)
{
    public static WorkTarget Tile(string map, int x, int y) => new(map, "tile", x, y);
    public static WorkTarget Animal(long id) => new("", "animal", id, 0);
    public static WorkTarget Pet(string name) => new(name, "pet", 0, 0);
}

internal readonly record struct ClaimOwner(long Farmer, Guid Job);

internal sealed class ClaimTable
{
    public static readonly TimeSpan Lease = TimeSpan.FromSeconds(30);
    private readonly Dictionary<WorkTarget, (ClaimOwner Owner, DateTime Expires)> claims = new();

    // The host is the only writer. Conflicting requests therefore have one winner.
    public long? Claim(WorkTarget target, ClaimOwner owner, DateTime now)
    {
        if (this.claims.TryGetValue(target, out var other) && other.Expires > now && other.Owner != owner)
            return other.Owner.Farmer;
        this.claims[target] = (owner, now + Lease);
        return null;
    }

    public void Renew(ClaimOwner owner, DateTime now)
    {
        foreach (var pair in this.claims.ToArray())
        {
            if (pair.Value.Expires <= now)
                this.claims.Remove(pair.Key);
            else if (pair.Value.Owner == owner)
                this.claims[pair.Key] = (owner, now + Lease);
        }
    }

    public void Release(ClaimOwner owner) => this.Remove(claim => claim == owner);

    public void ReleaseFarmer(long farmer) => this.Remove(claim => claim.Farmer == farmer);

    public void Clear() => this.claims.Clear();

    public void Expire(DateTime now)
    {
        foreach (var pair in this.claims.Where(pair => pair.Value.Expires <= now).ToArray())
            this.claims.Remove(pair.Key);
    }

    private void Remove(Func<ClaimOwner, bool> matches)
    {
        foreach (var pair in this.claims.Where(pair => matches(pair.Value.Owner)).ToArray())
            this.claims.Remove(pair.Key);
    }
}
