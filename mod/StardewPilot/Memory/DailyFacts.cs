using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace StardewPilot.Memory;

internal sealed record SkillExperience(int Farming, int Fishing, int Foraging, int Mining, int Combat)
{
    public IEnumerable<(string Skill, int Xp)> InOrder()
    {
        yield return ("farming", this.Farming);
        yield return ("fishing", this.Fishing);
        yield return ("foraging", this.Foraging);
        yield return ("mining", this.Mining);
        yield return ("combat", this.Combat);
    }
}

internal sealed record FriendshipChange(int Start, int End);
internal sealed record ShippedFact(string Item, int Count, int Value);
internal sealed record FarmPurchaseCosts(int Backpack, int Tool, int Building, int House)
{
    public int Total() => this.Backpack + this.Tool + this.Building + this.House;
}

internal sealed record ControlMinutes(int Hand, int Asked, int SelfPlay, int Scheduled, int Idle)
{
    public bool IsPlayerDay()
    {
        long player = (long)this.Hand + this.Asked;
        long total = player + this.SelfPlay + this.Scheduled + this.Idle;
        return total > 0 && player * 5 >= total * 3;
    }
}

internal sealed record MineDepths(int Mines = 0, int SkullCavern = 0, bool Quarry = false)
{
    public MineDepths Visit(int level) => level switch
    {
        77377 => this with { Quarry = true },
        > 120 => this with { SkullCavern = Math.Max(this.SkullCavern, level - 120) },
        > 0 => this with { Mines = Math.Max(this.Mines, level) },
        _ => this,
    };
}

internal sealed record DailyFacts(
    int Version, string Date, string FarmerId, string Farmer,
    int MoneyStart, int MoneyAtBed, int ShippedValue, IReadOnlyList<ShippedFact> Shipped,
    int FarmPurchases, int EnergyAtBed, int MaxEnergy,
    SkillExperience SkillsStart, SkillExperience SkillsAtBed,
    IReadOnlyDictionary<string, FriendshipChange> Friendship, int DeepestMine,
    ControlMinutes? Control, bool PlayerDay, bool Multiplayer)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public long? HoldingsStart { get; init; }
    public long? HoldingsAtBed { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public long? HoldingsChange => this.HoldingsAtBed - this.HoldingsStart;

    public bool Committed { get; init; }
    public int Deaths { get; init; }
    public bool PassedOut { get; init; }
    public MineDepths? MineDepths { get; init; }
    public CampaignProgressFact[]? Campaigns { get; init; }
    public FarmPurchaseCosts? FarmPurchaseDetails { get; init; }

    public string Serialize() => JsonSerializer.Serialize(this, Json);

    public DailyFacts WithShipping(IReadOnlyList<ShippedFact> shipped) =>
        this with { Shipped = shipped, ShippedValue = shipped.Sum(item => item.Value) };
}

internal sealed record CampaignProgressFact(string Kind, string Subject, string Title, int Current, int Required, bool Completed, int Amount, int? Deadline);
