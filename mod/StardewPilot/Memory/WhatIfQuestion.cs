using System;
using System.IO;
using System.Text.Json;

namespace StardewPilot.Memory;

internal sealed record WhatIfBranch(string Label, string Goal);

internal sealed record WhatIfQuestion(int Version, string Id, string Date, string Question, WhatIfBranch[] Branches)
{
    public const string FolderName = "whatif";

    public static string PendingPath(string memory) => Path.Combine(memory, FolderName, "pending.json");

    public static WhatIfQuestion? Create(string today, string question, WhatIfBranch first, WhatIfBranch second)
    {
        if (DayRecordRules.SortKey(today) is not (> 0 and < int.MaxValue) || !ValidText(question, 240)
            || !ValidBranch(first) || !ValidBranch(second) || first.Label.Trim().Equals(second.Label.Trim(), StringComparison.OrdinalIgnoreCase))
            return null;

        return new(1, Guid.NewGuid().ToString("N"), DayRecordRules.DateKey(DayRecordRules.SortKey(today) + 1),
            question.Trim(), new[] { new WhatIfBranch(first.Label.Trim(), first.Goal.Trim()), new WhatIfBranch(second.Label.Trim(), second.Goal.Trim()) });
    }

    private static bool ValidText(string? text, int limit) => !string.IsNullOrWhiteSpace(text) && text.Trim().Length <= limit;

    private static bool ValidBranch(WhatIfBranch? branch) => branch != null && ValidText(branch.Label, 40) && ValidText(branch.Goal, 240);

    public static string? PendingDate(string memory)
    {
        string path = PendingPath(memory);
        if (!File.Exists(path))
            return null;
        try
        {
            var pending = JsonSerializer.Deserialize<WhatIfQuestion>(File.ReadAllText(path), DailyFacts.Json);
            if (pending is not { Version: 1, Date: not null } || DayRecordRules.SortKey(pending.Date) <= 0)
                return null;
            string answer = Path.Combine(memory, FolderName, pending.Date + ".json");
            if (File.Exists(answer))
            {
                try
                {
                    using var report = JsonDocument.Parse(File.ReadAllText(answer));
                    if (report.RootElement.ValueKind == JsonValueKind.Object
                        && report.RootElement.TryGetProperty("id", out var id)
                        && id.ValueKind == JsonValueKind.String && id.GetString() == pending.Id)
                        return null;
                }
                catch (JsonException) { }
            }
            return pending.Date;
        }
        catch (JsonException) { return null; }
    }
}
