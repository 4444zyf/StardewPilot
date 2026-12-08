using System;
using System.Collections.Generic;
using System.Linq;
using StardewPilot.Autopilot;
using StardewPilot.Tools;
using StardewValley;
using StardewValley.Locations;

namespace StardewPilot.Memory;

internal static partial class Campaigns
{
    public static MarriageState ReadMarriage(NPC? npc, List<FoundItem>? scan = null)
    {
        Farmer farmer = Game1.player;
        Friendship? friendship = npc == null ? null : farmer.friendshipData.GetValueOrDefault(npc.Name);
        bool ourPartner = npc != null && farmer.spouse == npc.Name && friendship?.RoommateMarriage == false;
        bool available = npc is { CanSocialize: true } && npc.datable.Value && friendship?.IsDivorced() != true
            && !farmer.isMarriedOrRoommates() && !farmer.isEngaged() && !npc.isMarriedOrEngaged();
        bool house = farmer.HouseUpgradeLevel > 0;
        int buildingDays = house ? 0 : farmer.daysUntilHouseUpgrade.Value > 0 ? farmer.daysUntilHouseUpgrade.Value : 3;
        int? wedding = ourPartner && friendship?.WeddingDate is { } date && friendship.IsEngaged()
            ? DayRecordRules.DayNumber(date.Year, (int)date.Season, date.DayOfMonth) : null;
        bool pendant = farmer.Items.OfType<Item>().Any(item => item.QualifiedItemId == MarriageRules.Pendant)
            || (scan?.Any(found => found.Fetchable && found.Item.QualifiedItemId == MarriageRules.Pendant)
                ?? (farmer.specialItems.Contains("460") && Utility.doesItemExistAnywhere(MarriageRules.Pendant)));
        return new(available, friendship != null, friendship?.Points ?? 0, friendship?.IsDating() == true,
            ourPartner && friendship?.IsEngaged() == true, ourPartner && friendship?.IsMarried() == true,
            house, pendant, buildingDays, wedding);
    }

    private static string MarriageSummary(CampaignTarget target, NPC? npc, MarriageState state)
    {
        string name = npc?.displayName ?? target.Subject;
        MarriageStage stage = MarriageRules.Stage(state);
        if (!state.Available && stage is not (MarriageStage.Wedding or MarriageStage.Married))
            return I18n.Get("marriage.unavailable", new { npc = name });
        string key = stage switch
        {
            MarriageStage.Meet => "marriage.stage-meet",
            MarriageStage.EightHearts or MarriageStage.TenHearts => "marriage.stage-hearts",
            MarriageStage.Bouquet => "marriage.stage-bouquet",
            MarriageStage.House => Game1.player.daysUntilHouseUpgrade.Value > 0 ? "marriage.stage-building" : "marriage.stage-house",
            MarriageStage.Pendant => Game1.getLocationFromName("Beach")?.IsRainingHere() == true ? "marriage.stage-pendant" : "marriage.stage-rain",
            MarriageStage.Proposal => "marriage.stage-proposal",
            MarriageStage.Wedding => "marriage.stage-wedding",
            _ => "marriage.stage-married",
        };
        return I18n.Get(key, new
        {
            npc = name,
            hearts = state.Points / CampaignRules.PointsPerHeart,
            target = stage == MarriageStage.EightHearts ? 8 : 10,
            days = state.BuildingDays,
            date = state.WeddingDay is int wedding ? Date(wedding) : I18n.Get("marriage.wedding-scheduled"),
        });
    }

    private static bool WeddingAllowed(int day)
    {
        int index = day - 1;
        return Game1.canHaveWeddingOnDay(index % 28 + 1, (Season)(index / 28 % 4));
    }

    private static bool CanRainInValley(int day)
    {
        if (day == Today)
            return Game1.getLocationFromName("Beach")?.IsRainingHere() == true && Game1.timeOfDay < 1900;
        if (day == Today + 1)
            return Game1.weatherForTomorrow is "Rain" or "Storm" or "GreenRain";
        int index = day - 1;
        Season season = (Season)(index / 28 % 4);
        int date = index % 28 + 1;
        return season != Season.Winter && date > 1 && !Utility.isFestivalDay(date, season);
    }

    private static object MarriageFacts(CampaignTarget target, NPC npc, MarriageState state, List<FoundItem> scan,
        List<string> steps, List<string> closing, bool everything)
    {
        MarriageStage stage = MarriageRules.Stage(state);
        object? friendship = null;
        if (state.Available)
        {
            switch (stage)
            {
                case MarriageStage.Meet:
                case MarriageStage.EightHearts:
                case MarriageStage.TenHearts:
                    friendship = FriendshipFacts(npc, scan, steps, closing, everything);
                    break;
                case MarriageStage.Bouquet:
                    steps.Add(I18n.Get(scan.Any(found => found.Fetchable && found.Item.QualifiedItemId == MarriageRules.Bouquet)
                        ? "marriage.give-bouquet" : "marriage.get-bouquet", new { npc = npc.displayName }));
                    break;
                case MarriageStage.House when Game1.player.daysUntilHouseUpgrade.Value <= 0:
                    steps.Add(I18n.Get("marriage.upgrade"));
                    break;
                case MarriageStage.Pendant:
                    if (Game1.getLocationFromName("Beach") is Beach beach)
                    {
                        if (!beach.bridgeFixed.Value)
                            steps.Add(I18n.Get("marriage.bridge"));
                        if (beach.IsRainingHere())
                            steps.Add(I18n.Get("marriage.buy-pendant"));
                    }
                    break;
                case MarriageStage.Proposal:
                    steps.Add(I18n.Get("marriage.give-pendant", new { npc = npc.displayName }));
                    break;
            }
        }

        int? estimated = state.Available || state.Engaged || state.Married
            ? MarriageRules.EarliestWedding(state, Today, WeddingAllowed) : null;
        if (estimated is int earliest && stage < MarriageStage.Wedding)
            closing.Add(I18n.Get("marriage.pace", new { date = Date(earliest) }));
        if (target.Deadline is int deadline && estimated is int ready)
        {
            if (ready > deadline)
                closing.Add(I18n.Get("marriage.deadline", new { date = Date(deadline) }));
            else if (stage < MarriageStage.Proposal && !state.HasPendant
                && !MarriageRules.HasRainWindow(Today + MarriageRules.GiftsDays(state.Points) + state.BuildingDays, deadline - 3,
                    day => CanRainInValley(day) && MarriageRules.EarliestWedding(state with { Points = 2500, BuildingDays = 0 }, day, WeddingAllowed) <= deadline))
                closing.Add(I18n.Get("marriage.rain-deadline", new { date = Date(deadline) }));
        }
        return new
        {
            npc = npc.Name, stage = stage.ToString(), state.Available, state.Points, state.Dating, state.HouseReady, state.HasPendant, friendship,
            state.BuildingDays, wedding = state.WeddingDay is int day ? DayRecordRules.DateKey(day) : null,
            estimatedWedding = estimated is int estimate ? DayRecordRules.DateKey(estimate) : null,
        };
    }
}
