using System;
using System.Collections.Generic;
using StardewPilot.Autopilot;

internal static class BedtimeTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("bedtime follows every other online farmer, even before the usual bedtime", () =>
        {
            Check(BedtimeRules.Force(true, false, 1600, 2330, 1, 1) == BedtimeReason.OtherFarmers, "host asleep in two-player co-op");
            Check(BedtimeRules.Force(true, false, 2010, 2330, 3, 3) == BedtimeReason.OtherFarmers, "all farmhands asleep when playing as host");
            Check(BedtimeRules.Force(true, false, 2010, 2330, 3, 2) == null, "one peer is still awake");
            Check(BedtimeRules.Force(true, false, 2010, 2330, 0, 0) == null, "no other farmer is online");
        });
        yield return ("self-play goes to bed by 12:30 am even with a later work cutoff", () =>
        {
            Check(BedtimeRules.Force(true, false, 2420, 2600, 0, 0) == null, "wait after the midnight warning");
            Check(BedtimeRules.Force(true, false, 2430, 2600, 0, 0) == BedtimeReason.Late, "single-player deadline");
            Check(BedtimeRules.Force(true, false, 2430, 2600, 2, 0) == BedtimeReason.Late, "deadline with other farmers awake");
            Check(BedtimeRules.Force(true, false, 2330, 2330, 0, 0) == BedtimeReason.Late, "honor an earlier work cutoff");
            Check(BedtimeRules.Force(true, true, 2430, 2600, 1, 1) == null, "already ready for sleep");
            Check(BedtimeRules.Force(false, false, 2430, 2600, 1, 1) == null, "self-play off");
        });
        yield return ("co-op bedtime waits for short jobs and stops fishing or mining", () =>
        {
            Check(BedtimeRules.ShouldInterrupt(BedtimeReason.OtherFarmers, "fish"), "fishing");
            Check(BedtimeRules.ShouldInterrupt(BedtimeReason.OtherFarmers, "explore_mines"), "mining");
            Check(!BedtimeRules.ShouldInterrupt(BedtimeReason.OtherFarmers, "store_in_chest"), "let a short job finish");
            Check(BedtimeRules.ShouldInterrupt(BedtimeReason.Late, "store_in_chest"), "stop any job at the deadline");
        });
        yield return ("skippable events are handled only in unattended self-play or on a midnight bed walk", () =>
        {
            Check(BedtimeRules.ShouldSkipEvent(true, true, false, 1600, false, true, false), "unattended event");
            Check(BedtimeRules.ShouldSkipEvent(true, false, true, 2400, false, true, false), "midnight bed walk with unattended off");
            Check(!BedtimeRules.ShouldSkipEvent(true, false, true, 2350, false, true, false), "before midnight");
            Check(!BedtimeRules.ShouldSkipEvent(true, false, false, 2430, false, true, false), "midnight during another job");
            Check(!BedtimeRules.ShouldSkipEvent(false, true, true, 2430, false, true, false), "normal play, even with unattended configured");
            Check(!BedtimeRules.ShouldSkipEvent(true, true, true, 2430, true, true, false), "festival");
            Check(!BedtimeRules.ShouldSkipEvent(true, true, true, 2430, false, false, false), "unskippable");
            Check(!BedtimeRules.ShouldSkipEvent(true, true, true, 2430, false, true, true), "already skipped");
        });
        yield return ("a cutscene already open when the host goes to bed can be skipped at midnight", () =>
        {
            bool bedtimeDue = BedtimeRules.Force(true, false, 2010, 2600, 1, 1) != null;
            Check(!BedtimeRules.ShouldSkipEvent(true, false, bedtimeDue, 2010, false, true, false), "leave the daytime event alone");
            Check(BedtimeRules.ShouldSkipEvent(true, false, bedtimeDue, 2400, false, true, false), "clear the cutscene before starting the walk home");
            Check(BedtimeRules.ShouldSkipEvent(true, false, bedtimeDue, 2010, false, true, false, othersAsleep: true), "co-op: everyone else asleep, skip the dusk event");
            Check(!BedtimeRules.ShouldSkipEvent(false, false, bedtimeDue, 2010, false, true, false, othersAsleep: true), "co-op: a farmhand playing by hand keeps the event");
        });
    }

    private static void Check(bool condition, string scenario)
    {
        if (!condition)
            throw new Exception(scenario);
    }
}
