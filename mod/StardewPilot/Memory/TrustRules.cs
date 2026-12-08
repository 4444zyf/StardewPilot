using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace StardewPilot.Memory;

[JsonConverter(typeof(JsonStringEnumConverter))]
internal enum SpendAnswer { NoAnswer, No, Yes, Always, EarnedLimit }
[JsonConverter(typeof(JsonStringEnumConverter))]
internal enum PurchasePurpose { General, Campaign, PlayerOrder }

internal sealed record SpendDecision(int Day, int Amount, string Job, bool SelfPlay, bool Autonomous, SpendAnswer Answer,
    PurchasePurpose Purpose = PurchasePurpose.General)
{
    public string Date => DayRecordRules.DateKey(this.Day);

    [JsonIgnore]
    public bool Counted => this.Job == "buy_items" && this.SelfPlay && TrustRules.IsOwnPurchase(this.Autonomous, this.Purpose);
}

internal static class TrustRules
{
    public const int MaximumLimit = 5000;

    public static SpendDecision[] Append(IEnumerable<SpendDecision> previous, SpendDecision decision) =>
        previous.Append(decision).TakeLast(60).ToArray();

    public static int? Offer(IEnumerable<SpendDecision> history, int current)
    {
        var last = history.Where(answer => answer.Counted).TakeLast(10).ToArray();
        if (last.Any(answer => answer.Answer == SpendAnswer.No))
            return null;
        int fifth = last.Where(answer => answer.Answer is SpendAnswer.Yes or SpendAnswer.Always or SpendAnswer.EarnedLimit)
            .Select(answer => answer.Amount).Where(amount => amount > current)
            .OrderByDescending(amount => amount).Skip(4).FirstOrDefault();
        int limit = Math.Min(MaximumLimit, fifth / 100 * 100);
        return limit > current ? limit : null;
    }

    public static bool ShouldNarrow(IEnumerable<SpendDecision> history, SpendDecision latest) =>
        latest.Counted && latest.Answer == SpendAnswer.No
        && history.Count(answer => answer.Counted && answer.Answer == SpendAnswer.No
            && answer.Day <= latest.Day && answer.Day >= latest.Day - 6) >= 2;

    public static bool IsOwnPurchase(bool autonomous, PurchasePurpose purpose) => autonomous && purpose == PurchasePurpose.General;

    public static bool CanUseLimit(int limit, int configured, int paid, int cost, bool autonomous, PurchasePurpose purpose, bool unattended, bool holiday,
        bool farmhand, bool alwaysAsk) =>
        IsOwnPurchase(autonomous, purpose) && !unattended && !holiday && !farmhand && !alwaysAsk && limit > configured && limit <= MaximumLimit
        && cost > configured && cost <= limit && (long)paid + cost <= 3L * limit;
}
