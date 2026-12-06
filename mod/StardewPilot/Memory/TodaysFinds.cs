using System;
using System.Collections.Generic;
using System.Linq;
using StardewModdingAPI;
using StardewPilot.Guide;
using StardewPilot.Apprentice;
using StardewPilot.Autopilot;
using StardewValley;
using StardewValley.Internal;
using StardewValley.Locations;

namespace StardewPilot.Memory;

internal sealed class TodaysFinds(ForageMap[]? forage, bool cartPresent, TodaysFinds.CartOffer[]? cart)
{
    internal sealed record CartOffer(Item Item, int Stock, int Price, string? TradeItem, int? TradeCount, string? Bundle, bool Campaign);

    private static bool Relevant(CartOffer offer) => offer.Bundle != null || offer.Campaign;

    public bool HasRelevantCartOffer => cartPresent && cart?.Any(Relevant) == true;

    public object[] BundleOffers() => cart?.Where(offer => offer.Bundle != null && offer.TradeItem == null)
        .Select(offer => (object)new { item = offer.Item.DisplayName, price = offer.Price, forBundle = offer.Bundle })
        .ToArray() ?? Array.Empty<object>();

    public static TodaysFinds Capture(MemoryStore memory, IMonitor monitor)
    {
        bool present = (Game1.getLocationFromName("Forest") is Forest forest && forest.ShouldTravelingMerchantVisitToday())
            || Utility.IsPassiveFestivalDay("NightMarket") || Utility.IsPassiveFestivalDay("DesertFestival");
        CartOffer[]? stock = null;
        if (present)
        {
            try { stock = ReadCart(memory); }
            catch (Exception ex) { monitor.Log($"Could not read the Traveling Cart's stock: {ex.Message}", LogLevel.Warn); }
        }
        return new(Context.IsMainPlayer ? ReadForage() : null, present, stock);
    }

    private static ForageMap[] ReadForage()
    {
        var host = Game1.MasterPlayer;
        var island = Game1.getLocationFromName("IslandSouth") as IslandSouth;
        var access = new ForageAccess(
            Bus: host.mailReceived.Contains("ccVault"),
            Boat: host.mailReceived.Contains("willyBoatFixed"),
            Woods: Game1.getLocationFromName("Forest") is Forest forest &&
                (!forest.resourceClumps.Any(clump => clump.parentSheetIndex.Value == 602 && clump.Tile.X == 1 && clump.Tile.Y == 6)
                    || Game1.player.Items.Any(item => item is StardewValley.Tools.Axe { UpgradeLevel: >= 2 })),
            IslandNorth: host.hasOrWillReceiveMail("Island_FirstParrot"),
            IslandWest: island?.westernTurtleMoved.Value == true,
            IslandCove: Game1.getLocationFromName("IslandNorth") is IslandNorth north && north.caveOpened.Value,
            IslandResort: island?.resortRestored.Value == true);

        // Use the same known exits as walking, with paid routes supplied by the bus and boat.
        IEnumerable<string> Destinations(string map)
        {
            if (Game1.getLocationFromName(map) is not { } location)
                yield break;
            foreach (var exit in Navigation.ExitsOf(location))
                yield return exit.To;
            if (map == "BusStop")
                yield return "Desert";
            if (map == "BoatTunnel")
                yield return "IslandSouth";
            if (map == "Beach" && Utility.IsPassiveFestivalDay("NightMarket"))
                yield return "BeachNightMarket";
        }

        var reachable = TodaysFindsRules.Reachable(Game1.currentLocation.NameOrUniqueName, Destinations,
            map => access.Allows(map) && Game1.isLocationAccessible(map) && Game1.getLocationFromName(map) != null);
        if (Utility.IsPassiveFestivalDay("NightMarket"))
            reachable.Remove("Beach");
        var forage = new List<ForageCount>();
        foreach (string map in reachable)
        {
            if (Game1.getLocationFromName(map) is not { } location)
                continue;
            foreach (var item in location.objects.Values)
                if (item.IsSpawnedObject && item.isForage())
                    forage.Add(new(map, item.QualifiedItemId, item.Stack));
        }
        return TodaysFindsRules.CountForage(forage);
    }

    public IEnumerable<string> Lines(bool forLetter = false)
    {
        if (forage == null && !cartPresent)
            yield break;
        yield return I18n.Get("finds.heading");
        if (forage != null)
        {
            var (maps, more) = forLetter ? TodaysFindsRules.ForLetter(forage) : (forage, 0);
            foreach (var map in maps)
            {
                string items = I18n.List(map.Items.Select(count => I18n.Get("finds.quantity", new { count = count.Count, item = Name(count.Item) })));
                yield return I18n.Get("finds.map", new { map = ApprenticeService.MapName(map.Map, I18n.Get("finds.unknown-map")), items });
            }
            if (more > 0)
                yield return I18n.Get("finds.more-maps", new { count = more });
            if (forage.Length == 0)
                yield return I18n.Get("finds.no-forage");
        }
        if (!cartPresent)
            yield break;
        CartOffer[] offers = TodaysFindsRules.CartStock(cart, forLetter, Relevant);
        if (offers.Length == 0)
        {
            yield return I18n.Get(forLetter ? "finds.cart-present" : "finds.cart-unavailable");
            yield break;
        }

        yield return I18n.Get("finds.cart");
        foreach (CartOffer offer in offers)
        {
            string item = offer.Item.DisplayName;
            if (offer.Stock != int.MaxValue)
                item = I18n.Get("finds.quantity", new { count = offer.Stock, item });
            string line = offer.TradeItem != null
                ? I18n.Get("finds.trade", new { item, count = offer.TradeCount, trade = Name(offer.TradeItem) })
                : I18n.Get("finds.price", new { item, price = offer.Price });
            if (offer.Bundle != null)
                line += " " + I18n.Get("finds.bundle");
            if (offer.Campaign)
                line += " " + I18n.Get("finds.campaign");
            yield return line;
        }
    }

    private static string Name(string id) => ItemRegistry.GetDataOrErrorItem(id).DisplayName;

    private static CartOffer[]? ReadCart(MemoryStore memory)
    {
        const string id = "Traveler";
        if (!DataLoader.Shops(Game1.content).TryGetValue(id, out var shop)
            || shop.Items?.Any(item => TodaysFindsRules.HasUnseededCondition(item.Condition)) == true)
            return null;

        var active = memory.ReadCampaigns().Active;
        var center = Game1.getLocationFromName("CommunityCenter") as CommunityCenter;
        var needs = center == null ? new List<BundleHelper.Need>() : BundleHelper.MissingNeeds().Where(need =>
        {
            int area = BundleHelper.RoomNumber(need.Room);
            return area is >= 0 and < 6 && center.shouldNoteAppearInArea(area);
        }).ToList();
        var friends = active.Select(entry => entry.Target).Where(target => target.Kind == "friendship")
            .Select(target => Game1.getCharacterFromName(target.Subject)).OfType<NPC>().ToArray();

        var offers = new List<CartOffer>();
        foreach ((ISalable sale, ItemStockInformation info) in ShopBuilder.GetShopStock(id, shop))
        {
            if (sale is not Item item || info.Stock <= 0 || item.IsRecipe && Game1.player.knowsRecipe(item.Name))
                continue;
            var matching = item.IsRecipe ? Array.Empty<BundleHelper.Need>() : needs.Where(need => need.Matches(item)).ToArray();
            bool campaign = matching.Any(need => active.Any(entry => Campaigns.Covers(entry.Target, need.Room)))
                || item is StardewValley.Object gift && gift.canBeGivenAsGift() && friends.Any(npc => npc.getGiftTasteForThisItem(gift) == NPC.gift_taste_love);
            offers.Add(new(item, info.Stock, info.Price, info.TradeItem, info.TradeItemCount, matching.FirstOrDefault()?.Bundle, campaign));
        }
        return offers.ToArray();
    }
}
