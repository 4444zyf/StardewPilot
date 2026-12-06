using StardewPilot.Autopilot;
using StardewValley;

namespace StardewPilot.Memory;

internal static class BackpackAdvice
{
    public static int? UpgradePrice(MemoryStore memory) =>
        DayRecordRules.BackpackPrice(Game1.player.MaxItems) is { } price
        && Game1.player.Money >= price * 3
        && memory.RecentBackpackStops(3) >= 2
            ? price
            : null;

    public static bool SuggestInLetter(ModConfig config) =>
        config.IsUnattended && config.Holiday is not { Active: true } && !Confirm.HasStanding(config, Permission.Spend);

    public static string? Suggest(MemoryStore memory, ModConfig config, bool beforeOpening = false) =>
        !SuggestInLetter(config) && (Macros.BackpackShopOpen() || (beforeOpening && Game1.timeOfDay < 900 && Macros.BackpackShopOpensToday()))
            && UpgradePrice(memory) is { } price && (config.Holiday is not { Active: true } || Confirm.CanSpendWithoutAsking(config, price))
            ? I18n.Get("backpack.suggestion", new { price })
            : null;
}
