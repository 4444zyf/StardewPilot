using System;
using System.Collections.Generic;
using System.Linq;
using StardewPilot.Memory;

internal static class CampaignTests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("campaign steps share only unallocated stacks", () =>
        {
            int[] remaining = { 60, 50, 40 };
            Check(CampaignRules.ClaimItems(remaining, 99, i => i < 2) == 99);
            Check(CampaignRules.ClaimItems(remaining, 99, i => i < 2) == 11);
            Check(CampaignRules.ClaimItems(remaining, 99, i => i == 2) == 40);
        });

        yield return ("bundle milestones use bundle identity across campaigns", () =>
        {
            var room = new CampaignTarget("bundles", "Crafts Room", 0);
            var all = new CampaignTarget("bundles", "all", 0);
            var notices = new List<CampaignMilestone>();
            Check(CampaignRules.AddMilestone(notices, new(room, 1, false, "Winter Foraging", 16)));
            Check(!CampaignRules.AddMilestone(notices, new(all, 3, false, "Winter Foraging", 16)));
            Check(CampaignRules.AddMilestone(notices, new(all, 4, false, "Winter Foraging", 23)));
            Check(CampaignRules.AddMilestone(notices, new(room, 6, true)));
            Check(CampaignRules.AddMilestone(notices, new(all, 31, true)));
            Check(!CampaignRules.AddMilestone(notices, new(all, 3, false, "Winter Foraging")));
            Check(notices.Count == 4);
        });

        yield return ("campaigns: target limits follow the relationship cap and base game levels", () =>
        {
            Check(CampaignRules.ValidTarget("friendship", 8, null, 8));
            Check(!CampaignRules.ValidTarget("friendship", 9, null, 8));
            Check(CampaignRules.ValidTarget("friendship", 10, 50, 10));
            Check(!CampaignRules.ValidTarget("friendship", 11, null, 10));
            Check(CampaignRules.ValidTarget("friendship", 14, null, 14));
            Check(!CampaignRules.ValidTarget("friendship", 15, null));
            var spouse = new CampaignState { Active = { new(new("friendship", "Leah", 14), false, 10) } };
            Check(CampaignState.Read(spouse.Serialize()).Active.Single().Target.Amount == 14);
            Check(CampaignRules.ValidTarget("money", 100000, 84));
            Check(!CampaignRules.ValidTarget("money", 100000, null));
            Check(!CampaignRules.ValidTarget("money", 0, 84));
            Check(CampaignRules.ValidTarget("bundles", 0, null));
            Check(!CampaignRules.ValidTarget("bundles", 0, 84));
            Check(CampaignRules.ValidTarget("skill", 10, null) && !CampaignRules.ValidTarget("skill", 11, null));
            Check(CampaignRules.ValidTarget("mines", 120, null) && !CampaignRules.ValidTarget("mines", 121, null));
            Check(!CampaignRules.ValidTarget("other", 10, null));
        });

        yield return ("campaigns: only a player answer changes the saved approval", () =>
        {
            bool? skippedPrompt = null;
            Check(!CampaignRules.StoreDonationApproval(false, skippedPrompt));
            Check(CampaignRules.StoreDonationApproval(true, skippedPrompt));
            Check(CampaignRules.StoreDonationApproval(false, true));
            Check(!CampaignRules.StoreDonationApproval(true, false));

            var target = new CampaignTarget("bundles", "Pantry", 0);
            var oldState = new CampaignState { Active = { new(target, true, 1) } };
            Check(!CampaignState.Read(oldState.Serialize()).Active.Single().DonateAllowed);
            var current = new CampaignEntry(target, true, 1, Id: Guid.NewGuid());
            Check(CampaignRules.SameDonationCampaign(current, current with { HighWater = 2 }));
            Check(!CampaignRules.SameDonationCampaign(current, current with { Id = Guid.NewGuid() }));
            Check(!CampaignRules.SameDonationCampaign(current, null));
            Check(!CampaignRules.SameDonationCampaign(null, current));
        });

        yield return ("campaigns: planted crops can cover a slot after its planting window closes", () =>
        {
            Check(CampaignRules.SeasonalWindow(new[] { 0 }, 0, 26, 7).NextIn > 28);
            int existingHarvest = CampaignRules.ForecastHarvestCount(2, 2, 0, 2);
            Check(existingHarvest == 2);
            Check(CampaignRules.ForecastHarvestCount(3, 2, 0, 2) == 0);
            Check(CampaignRules.ForecastHarvestCount(0, 0, 4, 1) == 1);
            Check(CampaignRules.ForecastHarvestCount(2, 10, 4, 2) == 6);
            int? optionDate = CampaignRules.NextNeededSource(5, 3, existingHarvest, 113, isPlantingDate: true);
            Check(CampaignRules.EarliestRequiredOption(1, new[] { optionDate }) == null);
            Check(CampaignRules.NextNeededSource(5, 2, existingHarvest, 113, isPlantingDate: true) == null);
            Check(CampaignRules.NextNeededSource(5, 2, 0, 113, isPlantingDate: true) == 113);
            Check(CampaignRules.NextNeededSource(5, 2, 0, 113, isPlantingDate: false) == 113);
        });

        yield return ("campaigns: deadlines cross years and reject impossible dates", () =>
        {
            Check(CampaignRules.ParseDate("Y1-winter-28") == 112);
            Check(CampaignRules.ParseDate("Y2-Spring-1") == 113);
            Check(CampaignRules.ParseDate("Y2-spring-29") == null);
            Check(CampaignRules.ParseDate("Y0-spring-01") == null);
            Check(CampaignRules.ParseDate("Y2147483647-winter-28") == null);
        });

        yield return ("campaigns: gold pace uses net balance over the last seven calendar days", () =>
        {
            var samples = new[] { new GoldSample(1, 8000), new GoldSample(5, 2000), new GoldSample(12, 4100) };
            CampaignPace pace = CampaignRules.Pace(4500, 5501, 12, 14, samples);
            Check(pace is { DaysLeft: 3, Remaining: 1001, GoldPerDayNeeded: 334, GoldPerDayAverage: 300, SampleDays: 7 });
            Check(CampaignRules.Pace(4500, 5501, 12, 12, samples).GoldPerDayNeeded == 1001);
            Check(CampaignRules.Pace(4500, 5501, 12, 11, samples).GoldPerDayNeeded == null);
            Check(CampaignRules.Pace(4500, 5501, 12, 14, Array.Empty<GoldSample>()).GoldPerDayAverage == null);
            Check(CampaignRules.Progress(750, 1500) == 0.5 && CampaignRules.Progress(2000, 1500) == 1);
            Check(CampaignRules.Progress(-10, 1500) == 0 && CampaignRules.Progress(0, 0) == 0);
        });

        yield return ("campaigns: closing windows account for growth, consecutive seasons, and optional slots", () =>
        {
            var closing = CampaignRules.SeasonalWindow(new[] { 0 }, 0, 21, 7);
            Check(closing == (0, 0) && CampaignRules.ClosesSoon(closing.ClosesIn));
            Check(!CampaignRules.ClosesSoon(closing.ClosesIn, alreadyOwned: true));
            Check(!CampaignRules.ClosesSoon(4) && !CampaignRules.ClosesSoon(-1) && !CampaignRules.ClosesSoon(null));
            var missed = CampaignRules.SeasonalWindow(new[] { 0 }, 0, 22, 7);
            Check(missed == (null, 91) && CampaignRules.NeedsNextYear(22, 22 + missed.NextIn!.Value));
            Check(CampaignRules.SeasonalWindow(new[] { 1, 2 }, 1, 27, 7) == (22, 0));
            Check(CampaignRules.SeasonalWindow(new[] { 0, 1, 2, 3 }, 3, 28, 0) == (null, 0));
            Check(CampaignRules.EarliestRequiredOption(2, new int?[] { 113, null, 141 }) == 113);
            Check(CampaignRules.EarliestRequiredOption(1, new int?[] { 113, null, 141 }) == null);
        });

        yield return ("campaigns: stored order, permission, milestones and samples survive a round trip", () =>
        {
            var bundle = new CampaignTarget("bundles", "Crafts Room", 0);
            var money = new CampaignTarget("money", "", 10000, 84);
            var state = new CampaignState
            {
                Active = { new(bundle, true, 2, new[] { 13, 14 }, Guid.NewGuid()), new(money, false, 4500) },
                Gold = { new(80, 4500) },
                Milestones = { [80] = new() { new(bundle, 2, false, "Construction") } },
            };
            CampaignState loaded = CampaignState.Read(state.Serialize());
            Check(loaded.Active.Select(c => c.Target).SequenceEqual(new[] { bundle, money }));
            Check(loaded.Active[0].DonateAllowed && !loaded.Active[1].DonateAllowed);
            Check(loaded.Active[0].Id == state.Active[0].Id);
            Check(loaded.Active[0].CompletedBundles!.SequenceEqual(new[] { 13, 14 }));
            Check(loaded.Gold.Single() == new GoldSample(80, 4500));
            Check(loaded.Milestones[80].Single() == new CampaignMilestone(bundle, 2, false, "Construction"));
            Check(CampaignState.Read("").Active.Count == 0);
            Check(CampaignState.Read("{broken").Active.Count == 0);
            state.Active.AddRange(new[] { new CampaignEntry(bundle, false, 0), new CampaignEntry(bundle, false, 0) });
            Check(CampaignState.Read(state.Serialize()).Active.Count == 0);
        });
    }

    private static void Check(bool condition)
    {
        if (!condition)
            throw new InvalidOperationException("Unexpected campaign result.");
    }
}
