using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using StardewValley;
using SObject = StardewValley.Object;

namespace StardewPilot.Memory;

[JsonObject(NamingStrategyType = typeof(CamelCaseNamingStrategy))]
internal abstract record PlayerChoice(string Kind);
[JsonObject(NamingStrategyType = typeof(CamelCaseNamingStrategy))]
internal sealed record ProfessionChoice(string Skill, int Level, string Profession, int SkillId, string ProfessionKey) : PlayerChoice("profession");
[JsonObject(NamingStrategyType = typeof(CamelCaseNamingStrategy))]
internal sealed record EventAnswerChoice(string Answer, string? Event, string ChosenBy, string? Speaker, string Question) : PlayerChoice("event-answer");
[JsonObject(NamingStrategyType = typeof(CamelCaseNamingStrategy))]
internal sealed record DeathChoice(DeathLoss Loss) : PlayerChoice("death");
[JsonObject(NamingStrategyType = typeof(CamelCaseNamingStrategy))]
internal sealed record QuestionClosedChoice(string Question) : PlayerChoice("question-closed");
[JsonObject(NamingStrategyType = typeof(CamelCaseNamingStrategy))]
internal sealed record PurchaseChoice(string Name, int Count, int Price) : PlayerChoice("purchase");

// Price and value are totals for the given count.
[JsonObject(NamingStrategyType = typeof(CamelCaseNamingStrategy))]
internal sealed record BoughtItem(string Name, int Count, int Price, string? ItemId = null, int? BackpackSlots = null)
{
    public static IEnumerable<BoughtItem> Totals(IEnumerable<BoughtItem> items) =>
        items.GroupBy(i => (i.ItemId, i.BackpackSlots, FallbackName: i.ItemId == null && i.BackpackSlots == null ? i.Name : null))
            .Select(g => g.First() with { Count = g.Sum(i => i.Count), Price = g.Sum(i => i.Price) });
}

[JsonObject(NamingStrategyType = typeof(CamelCaseNamingStrategy))]
internal sealed record ShippedItem(string Name, int Count, int Value, string? ItemId = null,
    SObject.PreserveType? Preserve = null, string? PreservedId = null, string? DisplayNameFormat = null)
{
    public static ShippedItem Capture(Item item, int count, int value)
    {
        SObject? obj = item as SObject;
        return new ShippedItem(item.DisplayName, count, value, item.QualifiedItemId,
            obj?.preserve.Value, obj?.preservedParentSheetIndex.Value, obj?.displayNameFormat);
    }

    public string LocalizedName()
    {
        if (this.ItemId == null || ItemRegistry.GetData(this.ItemId) is not { } data)
            return this.Name;
        return this.Preserve != null || this.DisplayNameFormat != null
            ? SObject.GetObjectDisplayName(this.ItemId, this.Preserve, this.PreservedId, this.DisplayNameFormat)
            : data.DisplayName;
    }

    public static List<ShippedItem> Totals(IEnumerable<ShippedItem> items) =>
        items.GroupBy(i => (i.ItemId, i.Name))
            .Select(g => g.First() with { Count = g.Sum(i => i.Count), Value = g.Sum(i => i.Value) }).ToList();
}
