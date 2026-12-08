using System;
using StardewPilot.Autopilot;

namespace StardewPilot.Memory;

internal enum MarriageStage { Meet, EightHearts, Bouquet, TenHearts, House, Pendant, Proposal, Wedding, Married }

internal sealed record MarriageState(bool Available, bool Met, int Points, bool Dating, bool Engaged, bool Married,
    bool HouseReady, bool HasPendant, int BuildingDays, int? WeddingDay);

internal static class MarriageRules
{
    public const string Pendant = "(O)460";
    public const string Bouquet = "(O)458";
    public const int PendantPrice = 5000;

    public static MarriageStage Stage(MarriageState state)
    {
        if (state.Married) return MarriageStage.Married;
        if (state.Engaged) return MarriageStage.Wedding;
        if (!state.Met) return MarriageStage.Meet;
        if (state.Points < 2000 && !state.Dating) return MarriageStage.EightHearts;
        if (!state.Dating) return MarriageStage.Bouquet;
        if (state.Points < 2500) return MarriageStage.TenHearts;
        if (!state.HouseReady) return MarriageStage.House;
        return state.HasPendant ? MarriageStage.Proposal : MarriageStage.Pendant;
    }

    public static int GiftsDays(int points) => Math.Max(0, (2500 - points + 249) / 250) * 7;

    public static int EarliestWedding(MarriageState state, int today, Func<int, bool> weddingAllowed)
    {
        if (state.WeddingDay is { } wedding)
            return wedding;
        if (state.Married)
            return today;
        int day = today + GiftsDays(state.Points) + state.BuildingDays + 3;
        while (!weddingAllowed(day))
            day++;
        return day;
    }

    public static bool HasRainWindow(int first, int last, Func<int, bool> canRain)
    {
        for (int day = first; day <= last; day++)
            if (canRain(day))
                return true;
        return false;
    }

    public static bool CanReachMariner(bool rainy, int time, bool onBeach, bool present) =>
        rainy && (onBeach ? present : time < 1900);

    public static bool TryBuyPendant(ModConfig config, bool alwaysAsk, bool playerApproved, Action purchase)
    {
        bool standing = Confirm.CanSpendWithoutAsking(config, PendantPrice, alwaysAsk);
        if (!standing && (!playerApproved || config.Holiday is { Active: true }))
            return false;
        purchase();
        return true;
    }
}
