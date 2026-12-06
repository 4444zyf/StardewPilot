using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StardewPilot.Planner;

internal static class FarmPlanJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
        WriteIndented = true,
    };

    public static string Write(FarmPlan plan) => JsonSerializer.Serialize(plan, Options);

    public static FarmPlan Read(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("entries", out var entries)
            || entries.ValueKind != JsonValueKind.Array || !entries.EnumerateArray().All(HasEntryFields))
            throw new JsonException("Invalid farm plan entries.");

        var plan = root.Deserialize<FarmPlan>(Options);
        if (plan == null || plan.Id == Guid.Empty || string.IsNullOrWhiteSpace(plan.Title)
            || plan.Entries is not { Count: > 0 }
            || plan.Entries.Any(e => e == null || string.IsNullOrWhiteSpace(e.Item)
                || e.Tile.X < 0 || e.Tile.Y < 0 || e.Tree && e.Kind != EntryKind.Clear)
            || plan.Entries.GroupBy(e => (e.Tile, e.Kind)).Any(g => g.Count() > 1)
            || !ValidSources(plan.CraftSources)
            || plan.CraftBeforeSpending is { } snapshot && !ValidSources(snapshot.Sources))
            throw new JsonException("Invalid farm plan.");
        return plan;
    }

    private static bool HasEntryFields(JsonElement entry) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("kind", out _) && entry.TryGetProperty("ground", out _)
        && entry.TryGetProperty("tile", out var tile) && tile.ValueKind == JsonValueKind.Object
        && tile.TryGetProperty("x", out _) && tile.TryGetProperty("y", out _);

    private static bool ValidSources(IEnumerable<CraftAllowance>? sources) =>
        sources != null && sources.All(a => a != null && a.Count > 0 && !string.IsNullOrWhiteSpace(a.Output)
            && !string.IsNullOrWhiteSpace(a.ChestId) && !string.IsNullOrWhiteSpace(a.Item));
}
