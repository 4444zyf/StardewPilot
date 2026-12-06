using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewPilot.Apprentice.Model;
using StardewPilot.Guide;
using StardewPilot.Memory;
using StardewPilot.Tools;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Objects;

namespace StardewPilot.Autopilot;

internal sealed partial class Macros
{
    private sealed class StorageReport
    {
        public List<string> Stored { get; } = new();
        public List<string> Stayed { get; } = new();
        public HashSet<string> StoredKinds { get; } = new();
        public List<Item> Overflow { get; } = new();
    }

    private sealed record StorageTrip(GameLocation Origin, Point ReturnTile, int StopAt)
    {
        public bool Fits(GameLocation from, Point at, GameLocation via, Point tile, int firstLeg = 0)
        {
            if (Game1.timeOfDay >= this.StopAt)
                return false;
            if (Navigation.EstimateWalkTiles(from, at, via.NameOrUniqueName, tile) is not { } outbound
                || Navigation.EstimateWalkTiles(via, tile, this.Origin.NameOrUniqueName, this.ReturnTile) is not { } inbound)
                return false;
            return this.FitsBeforeStop(firstLeg + outbound + inbound);
        }

        public bool Fits(GameLocation via, Point tile) => this.Fits(Game1.currentLocation, Game1.player.TilePoint, via, tile);

        public bool ReturnFits()
        {
            GameLocation here = Game1.currentLocation;
            Point tile = Game1.player.TilePoint;
            return (here == this.Origin && tile == this.ReturnTile)
                || (Game1.timeOfDay < this.StopAt
                    && Navigation.EstimateWalkTiles(here, tile, this.Origin.NameOrUniqueName, this.ReturnTile) is int tiles
                    && this.FitsBeforeStop(tiles));
        }

        // Allow for path bends, doors and transfer time.
        private bool FitsBeforeStop(int tiles) =>
            DayRecordRules.StorageTripFits(tiles, Game1.player.getMovementSpeed(), Game1.realMilliSecondsPerGameTenMinutes,
                Utility.CalculateMinutesBetweenTimes(Game1.timeOfDay, this.StopAt));
    }

    public IEnumerable MakeRoom(JobContext ctx)
    {
        string? mode = this.Cfg.Autopilot.MakeRoom?.Trim().ToLowerInvariant();
        mode ??= this.UnattendedSelfPlay ? "store" : "off";
        if (ctx.TriedMakeRoom || mode is not ("store" or "store-and-ship"))
            yield break;
        ctx.TriedMakeRoom = true;

        Farm farm = Game1.getFarm();
        GameLocation origin = Game1.currentLocation;
        Point returnTile = Game1.player.TilePoint;
        int time = Game1.timeOfDay;
        var trip = new StorageTrip(origin, returnTile, this.Cfg.Autopilot.StopWorkAt);
        if (Navigation.EstimateArrival(origin, returnTile, farm.NameOrUniqueName) is not { } arrival)
            yield break;
        bool FitsFromFarm(GameLocation via, Point tile) => trip.Fits(farm, arrival.tile, via, tile, arrival.tiles);

        List<ShippedItem> shipped = new();
        bool canShip = mode == "store-and-ship" && (HolidayChecks.Active(this.Cfg) != null || !ctx.AlwaysAsk) && Confirm.HasStanding(this.Cfg, Permission.Ship);
        Building? bin = canShip ? farm.buildings.FirstOrDefault(b => b is ShippingBin) : null;
        var (boxes, chests) = StorageBoxes();
        var candidates = Game1.player.Items.Where(i => i is not null and not Tool && i.QualifiedItemId != AnimalTools.HayId).ToList();
        bool canStore = boxes.Any(b =>
            candidates.Any(item => CanStore(b, chests[b.Index], item))
            && Game1.getLocationFromName(b.Map) is { } location && FitsFromFarm(location, new Point(b.X, b.Y)));
        if (!canStore && (bin == null || !FitsFromFarm(farm, new Point(bin.tileX.Value, bin.tileY.Value))
            || !candidates.Any(CanShipForRoom)))
            yield break;

        string? failure = null;
        foreach (object? step in Attempt(Navigation.WalkTo(ctx, farm.NameOrUniqueName, null), why => failure = why))
            yield return step;
        string? farmFailure = failure;
        var storage = new StorageReport();
        ctx.Report["makeRoomStored"] = storage.Stored;
        void RequireReturnTime()
        {
            if (trip.ReturnFits())
                return;
            string report = I18n.Get("make-room.too-late-to-return", new
            {
                stopAt = StateTools.FormatTime(trip.StopAt),
                stored = storage.StoredKinds.Count,
                shipped = shipped.Sum(i => i.Count),
            });
            ctx.Report["makeRoom"] = report;
            throw JobContext.Partial(report);
        }

        RequireReturnTime();
        if (failure == null)
        {
            foreach (object? step in this.PutAwayItems(ctx, storage, includeToolbar: true, only: null, trip))
                yield return step;
            RequireReturnTime();

            if (bin != null && storage.Overflow.Any(CanShipForRoom) && trip.Fits(farm, new Point(bin.tileX.Value, bin.tileY.Value)))
            {
                foreach (object? step in Attempt(Navigation.WalkTo(ctx, farm.NameOrUniqueName,
                    new Point(bin.tileX.Value, bin.tileY.Value), adjacent: true), why => failure = why))
                    yield return step;
                RequireReturnTime();
                if (failure == null)
                {
                    ctx.Report["shipments"] = shipped;
                    var (availableBoxes, availableChests) = StorageBoxes();
                    foreach (Item item in storage.Overflow.Where(i => Game1.player.Items.Contains(i) && CanShipForRoom(i)
                        && !availableBoxes.Any(box => CanStore(box, availableChests[box.Index], i))))
                    {
                        // Recheck shipping eligibility after walking to the bin.
                        Confirm.RequireFarmhandPermission(this.Cfg, Permission.Ship);
                        int count = HolidayChecks.Removal(this.Cfg, HolidayItemSite.Overflow, item, item.Stack, allowLess: true);
                        if (count == 0)
                            continue;
                        shipped.Add(ShippedItem.Capture(item, count, item.sellToStorePrice(-1L) * count));
                        if (count == item.Stack)
                            farm.shipItem(item, Game1.player);
                        else
                        {
                            Item part = item.getOne();
                            part.Stack = count;
                            item.Stack -= count;
                            farm.getShippingBin(Game1.player).Add(part);
                        }
                    }
                }
            }
        }

        foreach (object? step in Attempt(Navigation.WalkTo(ctx, origin.NameOrUniqueName, returnTile), why => failure = why))
            yield return step;
        bool returned = Game1.currentLocation == origin && Game1.player.TilePoint == returnTile;
        ctx.Report["makeRoom"] = I18n.Get(returned ? "make-room.returned" : "make-room.no-return", new
        {
            time = StateTools.FormatTime(time),
            stored = storage.StoredKinds.Count,
            shipped = shipped.Sum(i => i.Count),
        });
        if (!returned)
            throw JobContext.Partial(I18n.Get("fail.make-room-return", new { why = failure ?? origin.DisplayName }));
        if (farmFailure != null)
            ctx.Report["makeRoom"] = I18n.Get("fail.make-room-farm", new { why = farmFailure });
    }

    private static bool CanShipForRoom(Item item) => item.canBeShipped() && BundleHelper.BundleNeeding(item, includeUndiscovered: true) == null;

    private static bool HasFreeSlot(Chest chest) =>
        chest.GetItemsForPlayer().Count(i => i != null) < chest.GetActualCapacity();

    private static bool CanFit(Chest chest, Item item) => HasFreeSlot(chest)
        || chest.GetItemsForPlayer().Any(i => i != null && i.canStackWith(item) && i.Stack < i.maximumStackSize());

    private static bool CanStore(Box box, Chest chest, Item item) =>
        PutAwayPlan.CanStore(box, item.QualifiedItemId, item.Category) && CanFit(chest, item);

    private IEnumerable PutAwayItems(JobContext ctx, StorageReport report, bool includeToolbar, List<string>? only, StorageTrip? trip)
    {
        var (boxes, chests) = StorageBoxes();
        var pack = Game1.player.Items.Select((item, slot) => (item, slot)).Where(x => x.item != null
                && (trip == null || x.item.QualifiedItemId != AnimalTools.HayId))
            .Select(x => new PackItem
            {
                Slot = x.slot,
                Id = x.item!.QualifiedItemId,
                Name = x.item.DisplayName,
                Category = x.item.Category,
                Stack = x.item.Stack,
                IsTool = x.item is Tool,
            }).ToList();
        Func<PackItem, bool>? asked = only is { Count: > 0 }
            ? i => only.Any(q => StateTools.FindItemId(q) == i.Id || i.Name.Equals(q.Trim(), StringComparison.OrdinalIgnoreCase))
            : null;
        int hand = trip == null ? Game1.player.CurrentToolIndex : -1;
        var plan = PutAwayPlan.Plan(pack, boxes, includeToolbar, hand, asked);
        // Visit the player's preferred chests in batches before looking for room elsewhere.
        var primary = PutAwayPlan.ByMap(plan, Game1.currentLocation.NameOrUniqueName).SelectMany(g => g.GroupBy(s => s.To!.Index)).SelectMany(g => g);
        foreach (PutAwayStep step in primary)
        {
            if (Game1.player.Items[step.Item.Slot] is { } item && step.To is { } target && CanFit(chests[target.Index], item))
            {
                foreach (object? wait in this.StoreOne(ctx, report, item, target, chests[target.Index], trip, null))
                    yield return wait;
            }
        }

        foreach (PutAwayStep step in plan)
        {
            if (Game1.player.Items[step.Item.Slot] is not { } item || step.Why is PutAwayPlan.Stays_Tool or PutAwayPlan.Stays_NotAsked)
                continue;
            if (step.Why is PutAwayPlan.Stays_Toolbar or PutAwayPlan.Stays_InHand)
            {
                report.Stayed.Add($"{item.DisplayName} x{item.Stack} ({step.Why})");
                continue;
            }

            var homes = PutAwayPlan.Homes(step.Item, boxes).Select(h => h.To!).ToList();
            foreach (Box home in homes.Where(b => b != step.To))
            {
                if (!Game1.player.Items.Contains(item))
                    break;
                if (CanFit(chests[home.Index], item))
                    foreach (object? wait in this.StoreOne(ctx, report, item, home, chests[home.Index], trip, null))
                        yield return wait;
            }
            if (!Game1.player.Items.Contains(item))
                continue;

            string reason = step.To is { } preferred
                ? I18n.Get("store.preferred-unavailable", new { chest = ChestWords(preferred, chests[preferred.Index]) })
                : I18n.Get("store.no-preferred");
            var nearby = PutAwayPlan.OverflowBoxes(boxes.Except(homes)).Where(b => HasFreeSlot(chests[b.Index]))
                .Select(b => (box: b, distance: Navigation.EstimateWalkTiles(Game1.currentLocation, Game1.player.TilePoint, b.Map, new Point(b.X, b.Y))))
                .Where(b => b.distance.HasValue).OrderBy(b => b.distance).ThenBy(b => b.box.Index).ToList();
            foreach (var (box, _) in nearby)
            {
                if (!Game1.player.Items.Contains(item))
                    break;
                if (HasFreeSlot(chests[box.Index]))
                    foreach (object? wait in this.StoreOne(ctx, report, item, box, chests[box.Index], trip, reason))
                        yield return wait;
            }
            if (Game1.player.Items.Contains(item))
            {
                string problem = I18n.Get("store.left-over", new { item = item.DisplayName, count = item.Stack });
                report.Stayed.Add(problem);
                if (trip == null && step.To != null)
                    ctx.Problems.Add(problem);
                // A chest skipped for distance, access or a lock is not evidence that the item couldn't fit.
                if (!boxes.Any(box => CanStore(box, chests[box.Index], item)))
                    report.Overflow.Add(item);
            }
        }
    }

    private IEnumerable StoreOne(JobContext ctx, StorageReport report, Item item, Box box, Chest target, StorageTrip? trip, string? overflowReason)
    {
        Point tile = new(box.X, box.Y);
        if (trip != null && (Game1.getLocationFromName(box.Map) is not { } location || !trip.Fits(location, tile)))
            yield break;
        Chest? reached = null;
        foreach (object? wait in Attempt(this.GoToChest(ctx, tile, box.Map, c => reached = c, allowFridge: true), _ => { }))
            yield return wait;
        if (reached != target || (trip != null && !trip.ReturnFits()))
            yield break;

        bool locked = false;
        foreach (object? wait in LockChest(ctx, target, ok => locked = ok))
            yield return wait;
        if (!locked)
            yield break;
        try
        {
            if (!Game1.player.Items.Contains(item) || (trip != null && !trip.ReturnFits()))
                yield break;
            string destination = ChestWords(box, target);
            foreach (string entry in PutInto(target, new[] { item }, out _))
            {
                report.StoredKinds.Add(item.QualifiedItemId);
                report.Stored.Add(overflowReason == null
                    ? $"{entry} → {destination}"
                    : I18n.Get("store.overflow", new { why = overflowReason, item = entry, chest = destination }));
            }
            box.Stacks = target.GetItemsForPlayer().OfType<Item>().Select(i => (i.QualifiedItemId, i.Category, i.Stack)).ToList();
        }
        finally
        {
            target.GetMutex().ReleaseLock();
        }
        ctx.Progress();
    }
}
