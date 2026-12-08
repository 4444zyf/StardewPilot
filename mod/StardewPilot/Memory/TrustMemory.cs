using System;
using System.IO;
using StardewValley;

namespace StardewPilot.Memory;

internal sealed partial class MemoryStore
{
    private string TrustAnswersPath => Path.Combine(this.FarmFolder, "trust", "answers.json");
    private string TrustLimitPath => Path.Combine(this.FarmFolder, "trust", "limit.json");

    public SpendDecision[] ReadSpendAnswers() => this.ReadJson<SpendDecision[]>(this.TrustAnswersPath) ?? Array.Empty<SpendDecision>();
    public bool WriteSpendAnswers(SpendDecision[] answers) => this.WriteImmediate(this.TrustAnswersPath, Serialize(answers));

    public int ReadTrustLimit() => this.ReadJson<TrustLimit>(this.TrustLimitPath) is { Gold: > 0 and <= TrustRules.MaximumLimit } value
        ? value.Gold : 0;

    public bool WriteTrustLimit(int limit) => this.WriteImmediate(this.TrustLimitPath, Serialize(new TrustLimit(limit)));

    private sealed record TrustLimit(int Gold);
}

internal static class TrustDay
{
    private const string Spent = "StardewPilot/TrustSpent";
    private const string Narrowed = "StardewPilot/TrustNarrowed";

    public static int Total
    {
        get
        {
            if (!Game1.player.modData.TryGetValue(Spent, out string raw))
                return 0;
            string[] parts = raw.Split(':');
            return parts.Length == 2 && int.TryParse(parts[0], out int day) && day == Campaigns.Today
                && int.TryParse(parts[1], out int paid) ? Math.Max(paid, 0) : 0;
        }
    }

    public static void Paid(int amount)
    {
        if (amount > 0)
            Game1.player.modData[Spent] = $"{Campaigns.Today}:{Total + amount}";
    }

    public static void MarkNarrowed() => Game1.player.modData[Narrowed] = Campaigns.Today.ToString();
    public static bool NarrowedYesterday => Game1.player.modData.TryGetValue(Narrowed, out string raw)
        && int.TryParse(raw, out int day) && day == Campaigns.Today - 1;
}
