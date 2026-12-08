namespace StardewPilot.Autopilot;

internal enum BedtimeReason
{
    OtherFarmers,
    Late,
}

internal static class BedtimeRules
{
    public const int LatestBedtime = 2430;

    public static BedtimeReason? Force(bool selfPlay, bool alreadySleeping, int time, int stopWorkAt, int otherFarmers, int readyFarmers)
    {
        if (!selfPlay || alreadySleeping)
            return null;
        if (time >= LatestBedtime)
            return BedtimeReason.Late;
        if (otherFarmers > 0 && readyFarmers == otherFarmers)
            return BedtimeReason.OtherFarmers;
        return time >= stopWorkAt ? BedtimeReason.Late : null;
    }

    public static bool ShouldInterrupt(BedtimeReason reason, string job) =>
        reason == BedtimeReason.Late || job is "fish" or "explore_mines" or "start_expedition";

    /// <summary>
    /// Self-play may skip an event that keeps the farmer from bed: unattended, after midnight, or in co-op once everyone else
    /// is asleep (they are all waiting; a one-time town event caught at dusk otherwise holds the night for hours).
    /// </summary>
    public static bool CanHandleBedEvent(bool selfPlay, bool unattended, int time, bool othersAsleep = false) =>
        selfPlay && (unattended || time >= 2400 || othersAsleep);

    public static bool ShouldSkipEvent(bool selfPlay, bool unattended, bool bedtimeDue, int time, bool festival, bool skippable, bool skipped, bool othersAsleep = false) =>
        !festival && skippable && !skipped && (unattended || bedtimeDue) && CanHandleBedEvent(selfPlay, unattended, time, othersAsleep);
}
