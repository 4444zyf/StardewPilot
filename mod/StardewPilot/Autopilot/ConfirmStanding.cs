namespace StardewPilot.Autopilot;

internal static partial class Confirm
{
    public static bool IsFullSelfPlay(ModConfig cfg) => cfg.Holiday is { Active: true } || cfg.Autopilot.FullSelfPlay;

    public static bool CanSpendWithoutAsking(ModConfig cfg, int total, bool alwaysAsk = false) =>
        cfg.Holiday is { Active: true } holiday
            ? Memory.HolidayRules.AllowsSpend(holiday.Contract, holiday.Checkpoint.Spent, total)
            : !alwaysAsk && (HasStanding(cfg, Permission.Spend)
            || (cfg.InvitedFarmhandPermissions == null && total <= cfg.Autopilot.ConfirmSpendAbove));

    public static bool HasStanding(ModConfig cfg, Permission kind)
    {
        if (PermissionRules.AlwaysAsk(kind))
            return false;
        if (cfg.Holiday is { Active: true } holiday)
            return Memory.HolidayRules.Allows(holiday.Contract, kind);
        if (cfg.InvitedFarmhandPermissions is { } host)
        {
            switch (kind)
            {
                case Permission.Ship: return host.Ship;
                case Permission.Spend: return host.Spend;
                case Permission.Gift: return host.Gift;
            }
        }
        if (cfg.Autopilot.FullSelfPlay)
            return true;
        return kind switch
        {
            Permission.Ship => cfg.Autopilot.AlwaysAllow.Ship,
            Permission.Sell => cfg.Autopilot.AlwaysAllow.Sell,
            Permission.Spend => cfg.Autopilot.AlwaysAllow.Spend,
            Permission.Gift => cfg.Autopilot.AlwaysAllow.Gift,
            Permission.Trash => cfg.Autopilot.AlwaysAllow.Trash,
            _ => false,
        };
    }
}
