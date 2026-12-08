using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using StardewModdingAPI;
using StardewPilot.Apprentice.Model;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Internal;
using StardewValley.Locations;
using StardewPilot.Tools;

namespace StardewPilot.Memory;

/// <summary>Records the primary local farmer from day start to the shipping screen.</summary>
internal sealed class DayFactsRecorder
{
    private record Start(string Date, string FarmerId, int Money, long Holdings, SkillExperience Skills, Dictionary<string, int> Friendship,
        int BackpackSlots, Tool? PendingTool, Dictionary<string, int> ToolUpgradePrices, Dictionary<Building, string> Buildings,
        int HouseLevel, int HouseUpgradeDays);
    private Start? morning;
    private DailyFacts? bedtime;
    private MineDepths mineDepths = new();
    private readonly Dictionary<string, int> minutes = new();
    private string? lastControl;
    public int Deaths { get; set; }
    public bool PassedOut { get; set; }

    public void StartDay()
    {
        this.Reset();
        Farmer farmer = Game1.player;
        this.morning = new Start(MemoryStore.DateKey(), FarmerId(farmer), farmer.Money, Holdings(), Experience(farmer), Friendships(farmer),
            farmer.MaxItems, farmer.toolBeingUpgraded.Value, ToolUpgradePrices(farmer), Buildings(),
            farmer.HouseUpgradeLevel, farmer.daysUntilHouseUpgrade.Value);
        this.Visit(farmer.currentLocation);
    }

    public void Reset()
    {
        this.morning = null;
        this.bedtime = null;
        this.mineDepths = new();
        this.minutes.Clear();
        this.lastControl = null;
        this.Deaths = 0;
        this.PassedOut = false;
    }

    public void Visit(GameLocation? location)
    {
        if (location is MineShaft mine)
            this.mineDepths = this.mineDepths.Visit(mine.mineLevel);
    }

    public void ObserveControl(string control, int elapsed = 0)
    {
        if (this.morning == null || this.bedtime != null)
            return;
        string previous = this.lastControl ?? control;
        if (elapsed > 0)
            this.minutes[previous] = this.minutes.GetValueOrDefault(previous) + elapsed;
        this.lastControl = control;
    }

    public void EndDay(IEnumerable<ShippedItem> shipping) => this.bedtime = this.Capture(shipping);

    public DailyFacts? Capture(IEnumerable<ShippedItem> shipping)
    {
        Farmer farmer = Game1.player;
        if (this.morning is not { } start || start.FarmerId != FarmerId(farmer) || start.Date != MemoryStore.DateKey())
            return null;

        Dictionary<string, int> end = Friendships(farmer);
        var changes = new Dictionary<string, FriendshipChange>(StringComparer.Ordinal);
        foreach (string villager in start.Friendship.Keys.Union(end.Keys).OrderBy(name => name, StringComparer.Ordinal))
        {
            int from = start.Friendship.GetValueOrDefault(villager);
            int to = end.GetValueOrDefault(villager);
            if (from != to)
                changes.Add(villager, new FriendshipChange(from, to));
        }

        var control = new ControlMinutes(this.minutes.GetValueOrDefault(Control.Hand), this.minutes.GetValueOrDefault(Control.Asked),
            this.minutes.GetValueOrDefault(Control.SelfPlay), this.minutes.GetValueOrDefault(Control.Scheduled), this.minutes.GetValueOrDefault(Control.Idle));

        this.Visit(farmer.currentLocation);
        FarmPurchaseCosts purchases = FarmPurchases(start, farmer);
        var facts = new DailyFacts(1, start.Date, start.FarmerId, farmer.Name, start.Money, farmer.Money, 0, Array.Empty<ShippedFact>(),
            purchases.Total(), (int)farmer.Stamina, farmer.MaxStamina, start.Skills, Experience(farmer), changes, this.mineDepths.Mines,
            control, control.IsPlayerDay(), Context.IsMultiplayer)
        {
            HoldingsStart = start.Holdings,
            HoldingsAtBed = Holdings(),
            MineDepths = this.mineDepths,
            Deaths = this.Deaths,
            PassedOut = this.PassedOut,
            FarmPurchaseDetails = purchases.Total() > 0 ? purchases : null,
        };
        return facts.WithShipping(Shipping(shipping));
    }

    public bool AwaitingShipping => this.bedtime != null;

    public void ObserveShipping(IReadOnlyList<ShippedItem>? shipping)
    {
        if (this.bedtime is not { } facts || shipping == null)
            return;
        var items = Shipping(shipping);
        if (!facts.Shipped.SequenceEqual(items))
            this.bedtime = facts.WithShipping(items);
    }

    public DailyFacts? Commit(CampaignProgressFact[] campaigns)
    {
        DailyFacts? facts = this.bedtime;
        this.bedtime = null;
        return facts == null ? null : facts with { Committed = true, Campaigns = campaigns };
    }

    private static Dictionary<Building, string> Buildings() => Game1.getFarm().buildings.ToDictionary(
        building => building, building => building.daysUntilUpgrade.Value > 0
            ? building.upgradeName.Value ?? building.buildingType.Value
            : building.buildingType.Value);

    private static Dictionary<string, int> ToolUpgradePrices(Farmer farmer)
    {
        var prices = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (id, tool) in DataLoader.Tools(Game1.content))
        {
            if (ShopBuilder.GetToolUpgradeData(tool, farmer) is { } offer)
                prices[id] = offer.Price >= 0 ? offer.Price : tool.SalePrice;
        }
        return prices;
    }

    private static FarmPurchaseCosts FarmPurchases(Start start, Farmer farmer)
    {
        int backpack = DayRecordRules.BackpackGoldBetween(start.BackpackSlots, farmer.MaxItems);
        int toolCost = 0;
        int buildingCost = 0;

        if (farmer.toolBeingUpgraded.Value is { } tool && !ReferenceEquals(tool, start.PendingTool))
            toolCost = start.ToolUpgradePrices.GetValueOrDefault(tool.ItemId, tool.GetToolData()?.ConventionalUpgradeFrom != null
                ? ShopBuilder.GetToolUpgradeConventionalPrice(tool.UpgradeLevel) : 0);

        foreach (var (building, type) in Buildings())
            if ((!start.Buildings.TryGetValue(building, out string? original) || original != type)
                && Building.TryGetData(type, out var data))
                buildingCost += data.BuildCost;

        int house = start.HouseUpgradeDays <= 0 && farmer.daysUntilHouseUpgrade.Value > 0
            ? start.HouseLevel switch { 0 => 10_000, 1 => 65_000, 2 => 100_000, _ => 0 }
            : 0;
        return new(backpack, toolCost, buildingCost, house);
    }

    private static ShippedFact[] Shipping(IEnumerable<ShippedItem> items) =>
        items.Select(item => new ShippedFact(item.Name, item.Count, item.Value))
            .OrderBy(item => item.Item, StringComparer.Ordinal).ThenBy(item => item.Count).ThenBy(item => item.Value).ToArray();

    public static long Holdings() => ItemFinder.Scan(includeMachineContents: true)
        .DistinctBy(found => found.Item, ReferenceEqualityComparer.Instance)
        .Sum(found => (long)Math.Max(0, Utility.getSellToStorePriceOfItem(found.Item, countStack: false)) * found.Item.Stack);

    private static string FarmerId(Farmer farmer) => farmer.UniqueMultiplayerID.ToString(CultureInfo.InvariantCulture);

    private static SkillExperience Experience(Farmer farmer) => new(
        farmer.experiencePoints[Farmer.farmingSkill], farmer.experiencePoints[Farmer.fishingSkill],
        farmer.experiencePoints[Farmer.foragingSkill], farmer.experiencePoints[Farmer.miningSkill], farmer.experiencePoints[Farmer.combatSkill]);

    private static Dictionary<string, int> Friendships(Farmer farmer) =>
        farmer.friendshipData.Pairs.ToDictionary(pair => pair.Key, pair => pair.Value.Points, StringComparer.Ordinal);
}
