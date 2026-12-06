using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewPilot.Planner;
using StardewValley;
using StardewValley.ItemTypeDefinitions;
using StardewValley.TerrainFeatures;

namespace StardewPilot.Guide;

internal sealed class PlanGhosts
{
    private GameLocation? location;
    private PlanGhost[] entries = Array.Empty<PlanGhost>();
    private bool visible = true;
    private bool forceVisible;

    public GhostError Replace(GameLocation map, IEnumerable<PlanGhost> ghosts, bool forceVisible = false, bool resetVisibility = true, bool allowTileMarkers = false)
    {
        PlanGhost[] next = ghosts.ToArray();
        var layer = map.Map.Layers[0];
        var error = PlanGhostRules.Validate(next, layer.LayerWidth, layer.LayerHeight,
            id => GetSprite(id) is { IsErrorItem: false }, allowTileMarkers);
        if (error == GhostError.None)
        {
            this.location = map;
            this.entries = next;
            this.forceVisible = forceVisible;
            if (resetVisibility || forceVisible)
                this.visible = true;
        }
        return error;
    }

    public bool Toggle(GameLocation map)
    {
        if (this.forceVisible || this.location != map || this.entries.Length == 0)
            return false;
        this.visible = !this.visible;
        return true;
    }

    public void Clear()
    {
        this.location = null;
        this.entries = Array.Empty<PlanGhost>();
    }

    public void Draw(SpriteBatch batch)
    {
        if (!this.visible || this.location != Game1.currentLocation)
            return;

        foreach (var ghost in this.entries)
        {
            // Flooring and HoeDirt draw near zero. Debris draws below the row boundary and actors in front sort by their feet.
            float depth = ((ghost.Y + 1) * 64f - 1.5f) / 10000f;
            if (ghost.ItemId.Length == 0)
            {
                var mark = new Rectangle(ghost.X * 64 + 9, ghost.Y * 64 + 9, 46, 46);
                mark.Offset(-Game1.viewport.X, -Game1.viewport.Y);
                batch.Draw(Game1.staminaRect, mark, null, (ghost.Blocked ? Color.Red : Color.SandyBrown) * 0.45f,
                    0f, Vector2.Zero, SpriteEffects.None, depth);
                continue;
            }
            if (GetSprite(ghost.ItemId) is not { IsErrorItem: false } sprite)
                continue;
            Rectangle source = sprite.GetSourceRect();
            Vector2 origin = new(ghost.X * 64 + (64 - source.Width * 4) / 2, (ghost.Y + 1) * 64 - source.Height * 4);
            batch.Draw(sprite.GetTexture(), Game1.GlobalToLocal(Game1.viewport, origin), source,
                (ghost.Blocked ? Color.Red : Color.White) * 0.5f, 0f, Vector2.Zero, 4f, SpriteEffects.None, depth);
        }
    }

    // Flooring.draw reads live neighbors and has no tint parameter. Use the path item's sprite
    // for a preview that doesn't add a terrain feature to the map.
    private static ParsedItemData? GetSprite(string id)
    {
        if (id.StartsWith("(", StringComparison.Ordinal))
            return ItemRegistry.GetData(id);
        string floorId = id.StartsWith("floor:", StringComparison.Ordinal) ? id["floor:".Length..] : id;
        return Flooring.TryGetData(floorId, out var floor) && !string.IsNullOrWhiteSpace(floor.ItemId)
            ? ItemRegistry.GetData(ItemRegistry.ManuallyQualifyItemId(floor.ItemId, "(O)"))
            : null;
    }
}
