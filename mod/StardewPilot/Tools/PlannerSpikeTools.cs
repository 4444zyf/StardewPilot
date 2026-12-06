using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Newtonsoft.Json.Linq;
using StardewModdingAPI;
using StardewPilot.Autopilot;
using StardewPilot.Guide;
using StardewPilot.Planner;
using StardewValley;

namespace StardewPilot.Tools;

internal static class PlannerSpikeTools
{
    public static void Register(ToolRegistry registry, PlanGhosts ghosts, JobRunner runner)
    {
        registry.Add(new ToolDef
        {
            Name = "dev_plan_ghosts",
            Description = I18n.Get("planner.tool-ghosts"),
            ReadOnly = false,
            InputSchema = Schema.Object(("entries", Schema.Array(Schema.Object(
                ("item", Schema.String(I18n.Get("planner.arg-ghost-item")), true),
                ("x", Schema.Integer(I18n.Get("planner.arg-x")), true),
                ("y", Schema.Integer(I18n.Get("planner.arg-y")), true),
                ("blocked", Schema.Boolean(I18n.Get("planner.arg-blocked")), true)), I18n.Get("planner.arg-entries")), true)),
            Handler = args =>
            {
                if (args["entries"] is not JArray entries)
                    throw new ToolError(I18n.Get("planner.invalid-ghost"));
                var parsed = new List<PlanGhost>();
                foreach (JToken entry in entries)
                {
                    if (entry is not JObject row || row["item"]?.Type != JTokenType.String
                        || row["blocked"]?.Type != JTokenType.Boolean || !TryTile(row, out var tile))
                        throw new ToolError(I18n.Get("planner.invalid-ghost"));
                    parsed.Add(new(row.Value<string>("item")!.Trim(), tile.X, tile.Y, row.Value<bool>("blocked")));
                }
                GameLocation map = Game1.currentLocation;
                GhostError error = ghosts.Replace(map, parsed);
                if (error != GhostError.None)
                    throw new ToolError(I18n.Get(error switch
                    {
                        GhostError.Item => "planner.ghost-item",
                        GhostError.Tile => "planner.tile-off-map",
                        _ => "planner.ghost-duplicate",
                    }));
                return new { location = map.NameOrUniqueName, count = parsed.Count };
            },
        });

        registry.Add(new ToolDef
        {
            Name = "dev_place_item",
            Description = I18n.Get("planner.tool-place"),
            ReadOnly = false,
            InputSchema = Schema.Object(
                ("item", Schema.String(I18n.Get("planner.arg-item")), true),
                ("x", Schema.Integer(I18n.Get("planner.arg-x")), true),
                ("y", Schema.Integer(I18n.Get("planner.arg-y")), true)),
            Handler = args =>
            {
                if (Context.IsMultiplayer || Context.IsSplitScreen)
                    throw new ToolError(I18n.Get("planner.single-player"));
                if (runner.IsRunning || !Context.IsPlayerFree)
                    throw new ToolError(I18n.Get("planner.place-busy"));
                if (!TryTile(args, out var tile))
                    throw new ToolError(I18n.Get("planner.tile-off-map"));
                string query = args["item"]?.Type == JTokenType.String ? args.Value<string>("item")! : "";
                string id = StateTools.FindItemId(query)
                    ?? throw new ToolError(I18n.Get("fail.no-item", new { name = query }));
                string? failure = Actions.PlaceVerified(id, tile, verifyTile: false);
                if (failure != null)
                    throw new ToolError(failure);
                return new { item = id, tile = StateTools.Tile(tile.X, tile.Y), placed = true };
            },
        });
    }

    private static bool TryTile(JObject args, out Point tile)
    {
        tile = default;
        if (args["x"]?.Type != JTokenType.Integer || args["y"]?.Type != JTokenType.Integer
            || args.Int("x") is not int x || args.Int("y") is not int y)
            return false;
        tile = new(x, y);
        return true;
    }
}
