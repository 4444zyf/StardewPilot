using System;
using System.Collections.Generic;
using System.Linq;
using StardewPilot.Memory;
using StardewPilot.Tools;
using StardewValley;

namespace StardewPilot.Autopilot;

internal static class HolidayChecks
{
    public static HolidaySession? Active(ModConfig config) => config.Holiday is { Active: true } holiday ? holiday : null;

    public static void Require(ModConfig config, Permission kind)
    {
        if (Active(config) is { } holiday && !HolidayRules.Allows(holiday.Contract, kind))
        {
            holiday.Refused(kind.ToString());
            throw JobContext.Fail(I18n.Get("holiday.denied", new { kind = I18n.Get("holiday.permission." + kind) }));
        }
    }

    public static void Spend(ModConfig config, HolidaySpendSite site, long cost)
    {
        if (Active(config) is { } holiday && !HolidayRules.AllowsSpend(holiday.Contract, holiday.Checkpoint.Spent, cost))
        {
            holiday.Refused("Spend");
            throw JobContext.Fail(I18n.Get("holiday.spend-refused", new { cost, left = holiday.Contract.GoldCap - holiday.Checkpoint.Spent }));
        }
    }

    public static IEnumerable<Item> Inventory() => ItemFinder.Scan().Where(found => found.Place is "backpack" or "chest" or "fridge" or "Junimo chest")
        .Select(found => found.Item).Distinct<Item>(ReferenceEqualityComparer.Instance);

    public static HolidayItem[] CountFloor() => Inventory().GroupBy(item => (item.QualifiedItemId, item.Quality))
        .Select(group => new HolidayItem(group.Key.QualifiedItemId, group.Key.Quality, group.Sum(item => (long)item.Stack))).ToArray();

    public static long Available(HolidaySession holiday, Item item) => HolidayRules.Surplus(holiday.Contract, holiday.Checkpoint,
        item.QualifiedItemId, item.Quality, Inventory().Where(stack => stack.QualifiedItemId == item.QualifiedItemId
            && stack.Quality == item.Quality).Sum(stack => (long)stack.Stack));

    public static int Removal(ModConfig config, HolidayItemSite site, Item item, int count, bool allowLess = false)
    {
        if (Active(config) is not { } holiday)
            return count;
        Permission kind = HolidayRules.RemovalPermission(site);
        Require(config, kind);
        long available = Available(holiday, item);
        int? removable = HolidayRules.RemovalCount(count, available, allowLess);
        if (removable != count)
            holiday.Refused(kind.ToString());
        return removable ?? throw JobContext.Fail(ItemRefusal(item));
    }

    public static string ItemRefusal(Item item) => I18n.Get("holiday.item-refused", new { item = item.DisplayName });

    public static void RequireUnprotected(ModConfig config, string id, string kind)
    {
        if (Active(config) is { } holiday && HolidayRules.Protected(holiday.Contract, id))
        {
            holiday.Refused(kind);
            throw JobContext.Fail(I18n.Get("holiday.item-refused", new { item = ItemRegistry.GetDataOrErrorItem(id).DisplayName }));
        }
    }
}
