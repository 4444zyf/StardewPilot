using System;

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
    RelationshipGift,
    StartExpedition,
    MarriageCampaign,
}

internal static class PermissionRules
{
    public static bool AlwaysAsk(Permission kind) =>
        kind is Permission.OthersProperty or Permission.SaveRoutine or Permission.ApprovePlan or Permission.RemovePlanTrees
            or Permission.StartHoliday or Permission.ResumeHoliday or Permission.RelationshipGift or Permission.StartExpedition or Permission.MarriageCampaign;

    public static Permission ForGift(string itemId, bool proposesRoommate = false) =>
        proposesRoommate || itemId is "(O)458" or "(O)277" or "(O)460" or "(O)808" ? Permission.RelationshipGift : Permission.Gift;

    public static bool WithoutRelationshipItem(Func<bool> holdingRelationshipItem, bool stowed, Action<bool> setStowed,
        Func<bool> interact)
    {
        if (!holdingRelationshipItem())
            return interact();
        try
        {
            setStowed(true);
            return !holdingRelationshipItem() && interact();
        }
        finally
        {
            setStowed(stowed);
        }
    }
}
