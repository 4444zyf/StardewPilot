using System;
using System.Collections.Generic;
using System.Linq;

namespace StardewPilot.Autopilot;

internal enum ExpeditionStop { Target, Health, Food, Time, Backpack, Route }

internal static class ExpeditionRules
{
    public const int MaximumFloor = 120;
    public const int LatestDeparture = 2000;
    public const string Job = "start_expedition";

    public static bool Valid(int floor, int health, int time) =>
        floor is >= 1 and <= MaximumFloor && health is >= 30 and <= 70
        && time is >= 600 and <= LatestDeparture && time % 100 < 60 && time % 10 == 0;

    public static int ElevatorFloor(int deepest, int target = MaximumFloor) =>
        Math.Max(1, Math.Min(Math.Min(deepest, target), MaximumFloor) / 5 * 5);

    public static int MaximumGoldLoss(int gold, int luck)
    {
        int low = gold / 40;
        int high = Math.Min(Math.Max(low, gold / 8 - 1), 15000);
        int adjusted = high - (int)(luck * 0.01 * high);
        return Math.Clamp(adjusted - adjusted % 100, 0, gold);
    }

    public static ExpeditionStop? Stop(int floor, int target, int time, int departure, int health, int maxHealth, int turnBack, bool fullBackpack)
    {
        if ((long)health * 100 <= (long)maxHealth * turnBack)
            return ExpeditionStop.Health;
        if (time >= departure)
            return ExpeditionStop.Time;
        if (floor >= target)
            return ExpeditionStop.Target;
        return fullBackpack ? ExpeditionStop.Backpack : null;
    }

    public static int HealthToRestore(int health, int maxHealth, int turnBack) =>
        Math.Max(0, (int)Math.Ceiling(maxHealth * (turnBack + 15) / 100.0) - health);

    public static T? PickFood<T>(IEnumerable<T> foods, Func<T, int> health, Func<T, int> energy, int healthNeeded, float energyNeeded)
        where T : class
    {
        var available = foods.Where(food => healthNeeded > 0 && health(food) > 0 || energyNeeded > 0 && energy(food) > 0).ToArray();
        return available.Where(food => health(food) >= healthNeeded && energy(food) >= energyNeeded)
            .OrderBy(health).ThenBy(energy).FirstOrDefault()
            ?? available.OrderByDescending(healthNeeded > 0 ? health : energy).FirstOrDefault();
    }

    public static bool BlocksMining(ExpeditionStop reason) => reason is ExpeditionStop.Health or ExpeditionStop.Food or ExpeditionStop.Time;
}
