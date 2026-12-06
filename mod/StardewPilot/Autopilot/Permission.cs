namespace StardewPilot.Autopilot;

internal enum Permission
{
    Ship,
    Sell,
    Spend,
    Gift,
    Trash,
    OthersProperty,
    SaveRoutine,
    ApprovePlan,
    RemovePlanTrees,
    Donate,
    StartHoliday,
    ResumeHoliday,
}

internal static class PermissionRules
{
    public static bool AlwaysAsk(Permission kind) =>
        kind is Permission.OthersProperty or Permission.SaveRoutine or Permission.ApprovePlan or Permission.RemovePlanTrees
            or Permission.StartHoliday or Permission.ResumeHoliday;
}
