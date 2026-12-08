using System;
using System.Collections;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Menus;
using StardewValley.TerrainFeatures;
using StardewValley.Tools;
using SObject = StardewValley.Object;

namespace StardewPilot.Autopilot;

/// <summary>Single farmer actions, each done the way the game does it for a player.</summary>
internal static class Actions
{
    /// <summary>Select the first inventory slot whose item matches.</summary>
    public static bool Select(Func<Item, bool> match)
    {
        Farmer p = Game1.player;
        for (int i = 0; i < p.Items.Count; i++)
        {
            if (p.Items[i] is { } item && match(item))
            {
                p.CurrentToolIndex = i;
                return true;
            }
        }
        return false;
    }

    /// <summary>Select a slot that is empty or holds a tool, so the action button does not gift or place anything.</summary>
    public static void SelectSafeHand()
    {
        Farmer p = Game1.player;
        if (p.CurrentItem == null || p.CurrentItem is Tool)
            return;
        for (int i = 0; i < p.Items.Count; i++)
        {
            if (p.Items[i] == null || p.Items[i] is Tool)
            {
                p.CurrentToolIndex = i;
                return;
            }
        }
    }

    public static T? FindTool<T>() where T : Tool => Game1.player.Items.OfType<T>().FirstOrDefault();

    public static MeleeWeapon? FindScythe() => Game1.player.Items.OfType<MeleeWeapon>().FirstOrDefault(w => w.isScythe());

    /// <summary>Face a neighbouring tile.</summary>
    public static void Face(Point tile)
    {
        Point p = Game1.player.TilePoint;
        int dx = tile.X - p.X, dy = tile.Y - p.Y;
        int dir = Math.Abs(dx) > Math.Abs(dy) ? (dx > 0 ? Game1.right : Game1.left) : (dy > 0 ? Game1.down : Game1.up);
        if (dx != 0 || dy != 0)
            Game1.player.faceDirection(dir);
    }

    /// <summary>Energy the farmer keeps in reserve; tool use stops before going below it.</summary>
    public static float EnergyReserve(ModConfig config) =>
        Math.Max(config.Autopilot.MinEnergy, Game1.player.MaxStamina * 0.05f);

    /// <summary>Use a tool on a neighbouring tile, with the game's normal animation, energy and time cost.</summary>
    public static IEnumerable UseTool(JobContext ctx, ModConfig config, Tool tool, Point tile, bool singleTile = false)
    {
        GameLocation loc = Game1.currentLocation;
        Navigation.RequireMap(loc);
        Farmer p = Game1.player;
        if (p.Stamina <= EnergyReserve(config) && tool is not MeleeWeapon)
            throw JobContext.Partial($"Stopped to keep energy in reserve (energy {(int)p.Stamina}/{p.MaxStamina}). Eat something or rest.");

        int slot = p.Items.IndexOf(tool);
        if (slot < 0)
            throw JobContext.Fail(I18n.Get("fail.tool-missing", new { tool = tool.DisplayName }));
        p.CurrentToolIndex = slot;
        Face(tile);
        // Same as clicking the tile: the game aims tools at lastClick when it is within reach.
        p.lastClick = new Vector2(tile.X * 64 + 32, tile.Y * 64 + 32);

        // Wait until the farmer is free to act (previous animation finished).
        ctx.Log($"tool {tool.Name} wait-ready (using={p.UsingTool} canMove={p.CanMove})");
        for (int i = 0; i < 120 && (p.UsingTool || !p.CanMove); i++)
        {
            yield return null;
            Navigation.RequireMap(loc);
        }
        if (singleTile)
        {
            if (!p.CanMove || p.UsingTool || Math.Abs(p.TilePoint.X - tile.X) + Math.Abs(p.TilePoint.Y - tile.Y) != 1)
                throw JobContext.Fail(I18n.Get("planner.tool-reach", new { x = tile.X, y = tile.Y }));
            // The normal click resets charge before swinging. A charged hoe would hit unlisted tiles.
            p.toolPower.Value = 0;
        }
        ctx.Log($"tool {tool.Name} begin");

        if (tool is MeleeWeapon weapon)
        {
            weapon.leftClick(p);
            p.BeginUsingTool();
        }
        else
        {
            p.BeginUsingTool();
        }
        yield return new WaitTicks(2);
        Navigation.RequireMap(loc);
        for (int i = 0; i < 180 && p.UsingTool; i++)
        {
            ctx.Touch();
            yield return null;
            Navigation.RequireMap(loc);
        }
        // The game frees the farmer when the player lets go of the tool button. Nobody holds it here,
        // so do the same release step it does (Game1 update: useToolButtonReleased).
        if (!p.UsingTool && !p.CanMove)
        {
            p.canReleaseTool = true;
            p.CanMove = true;
        }
        ctx.Log($"tool {tool.Name} done (using={p.UsingTool} canMove={p.CanMove})");
        ctx.Progress();
    }

    /// <summary>Press the action button on a neighbouring tile (talk, open, harvest, pick up).</summary>
    public static bool Interact(Point tile)
    {
        Face(tile);
        Game1.player.lastClick = new Vector2(tile.X * 64 + 32, tile.Y * 64 + 32);
        return WithoutRelationshipItem(() => Game1.tryToCheckAt(new Vector2(tile.X, tile.Y), Game1.player));
    }

    public static bool WithoutRelationshipItem(Func<bool> interact)
    {
        Farmer farmer = Game1.player;
        bool HoldingRelationshipItem() => farmer.ActiveObject is { } item && PermissionRules.ForGift(item.QualifiedItemId,
            item.GetContextTags().Any(tag => tag.StartsWith("propose_roommate_", StringComparison.Ordinal))) == Permission.RelationshipGift;
        void SetStowed(bool stowed)
        {
            farmer.netItemStowed.Value = stowed;
            farmer.UpdateItemStow();
        }
        return PermissionRules.WithoutRelationshipItem(HoldingRelationshipItem, farmer.netItemStowed.Value, SetStowed, interact);
    }

    /// <summary>Place the held object (seed, fertilizer) on a neighbouring tile.</summary>
    public static bool PlaceHeld(Point tile)
    {
        if (Game1.player.ActiveObject is not SObject obj)
            return false;
        Face(tile);
        return Utility.tryToPlaceItem(Game1.currentLocation, obj, tile.X * 64 + 32, tile.Y * 64 + 32);
    }

    /// <summary>Try placing an object or flooring from the backpack. Returns a failure reason, or null if verified.</summary>
    public static string? PlaceVerified(string itemId, Point tile, bool verifyTile = true)
    {
        Farmer farmer = Game1.player;
        GameLocation location = Game1.currentLocation;
        Vector2 key = tile.ToVector2();
        if (!location.isTileOnMap(tile))
            return I18n.Get("planner.tile-off-map");

        var details = new { item = ItemRegistry.GetDataOrErrorItem(itemId).DisplayName, x = tile.X, y = tile.Y };
        if (verifyTile && location.objects.ContainsKey(key))
            return I18n.Get("planner.place-occupied", details);

        int previous = farmer.CurrentToolIndex;
        if (!Select(item => item is SObject && item.QualifiedItemId == itemId))
            return I18n.Get("planner.place-missing", details);
        try
        {
            if (farmer.ActiveObject is not { } obj || obj != farmer.Items[farmer.CurrentToolIndex])
                return I18n.Get("planner.place-busy");
            bool isFlooring = obj.IsFloorPathItem();
            if (verifyTile && !isFlooring && !obj.IsSprinkler())
                return I18n.Get("planner.place-failed", details);
            if (verifyTile && location.terrainFeatures.TryGetValue(key, out var existing)
                && (isFlooring || existing is not HoeDirt { crop: null }))
                return I18n.Get("planner.place-occupied", details);

            int count = obj.Stack;
            int slot = farmer.CurrentToolIndex;
            PlaceHeld(tile);
            // The game consumes the held item when placement succeeds. Some placeables produce terrain, not objects.
            bool placed = verifyTile ? HasPlacedItem(location, itemId, tile)
                : farmer.Items[slot] != obj || obj.Stack < count;
            return placed ? null : I18n.Get("planner.place-failed", details);
        }
        finally
        {
            farmer.CurrentToolIndex = previous;
        }
    }

    public static bool HasPlacedItem(GameLocation location, string itemId, Point tile)
    {
        Vector2 key = tile.ToVector2();
        if (ItemRegistry.GetData(itemId) is { ItemType.Identifier: "(O)", ItemId: var id } && Flooring.GetFloorPathItemLookup().TryGetValue(id, out string? floorId))
            return location.terrainFeatures.TryGetValue(key, out var terrain) && terrain is Flooring floor && floor.whichFloor.Value == floorId;
        return location.objects.TryGetValue(key, out var placed) && placed.QualifiedItemId == itemId;
    }

    /// <summary>Whether the farmer is in the middle of an animation (using a tool, holding up an item, frozen).</summary>
    public static bool FarmerBusy()
    {
        Farmer p = Game1.player;
        return !p.CanMove || p.UsingTool || p.freezePause > 0 || p.FarmerSprite.PauseForSingleAnimation || Navigation.WarpInProgress();
    }

    /// <summary>
    /// Wait for the result of an action to settle: until a menu opens, or the farmer has been idle for half a second.
    /// Some messages only appear after an animation (a gift box shows its message about three seconds later).
    /// </summary>
    public static IEnumerable Settle(JobContext ctx, int maxTicks = 600)
    {
        int idle = 0;
        for (int i = 0; i < maxTicks && Game1.activeClickableMenu == null; i++)
        {
            idle = FarmerBusy() ? 0 : idle + 1;
            if (i > 10 && idle > 30)
                yield break;
            ctx.Touch();
            yield return null;
        }
    }

    /// <summary>
    /// After closing a dialogue from code, give the farmer back the movement a normal close would restore.
    /// Without this the farmer can stay frozen with nothing on screen.
    /// </summary>
    public static void ReleaseFarmer()
    {
        if (Game1.activeClickableMenu == null && !Game1.eventUp && !Game1.player.UsingTool)
        {
            Game1.dialogueUp = false;
            Game1.player.CanMove = true;
        }
    }

    /// <summary>Close any dialogue box the last action opened, returning its text.</summary>
    public static string? CloseDialogue()
    {
        if (Game1.activeClickableMenu is DialogueBox box)
        {
            string text = box.getCurrentString();
            box.closeDialogue();
            if (Game1.activeClickableMenu is DialogueBox)
                Game1.exitActiveMenu();
            ReleaseFarmer();
            return text;
        }
        return null;
    }

    /// <summary>Read out every page of an NPC dialogue, then close it.</summary>
    public static IEnumerable ReadAndCloseDialogue(JobContext ctx, Action<string> collect)
    {
        for (int pages = 0; pages < 12 && Game1.activeClickableMenu is DialogueBox box; pages++)
        {
            collect(box.getCurrentString());
            box.receiveLeftClick(0, 0); // advances like a click; finishes the typing animation first
            yield return new WaitTicks(2);
            if (Game1.activeClickableMenu is DialogueBox again && again == box && again.getCurrentString() == null)
                break;
            ctx.Touch();
        }
        if (Game1.activeClickableMenu is DialogueBox)
            Game1.exitActiveMenu();
        ReleaseFarmer();
    }
}
