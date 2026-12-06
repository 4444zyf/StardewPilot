using System;
using System.IO;
using System.Text.Json;
using StardewModdingAPI;
using StardewValley;
using static StardewPilot.Memory.WhatIfRules;

namespace StardewPilot.Memory;

internal sealed class WhatIfLetter
{
    public HandoffMail<WhatIfResult> Mail { get; }

    public WhatIfLetter(MemoryStore memory, IMonitor monitor, Action invalidateMail)
    {
        this.Mail = new(memory, monitor, invalidateMail, WhatIfQuestion.FolderName, LetterPrefix, Read, Render);

        WhatIfResult? Read(string folder, string date, Farmer farmer)
        {
            try
            {
                var report = JsonSerializer.Deserialize<WhatIfResult>(File.ReadAllText(Path.Combine(folder, date + ".json")), DailyFacts.Json);
                if (Valid(report, date, FormattableString.Invariant($"{farmer.UniqueMultiplayerID}")))
                    return report;
                monitor.Log($"Skipped invalid what-if hand-off for {date}.", LogLevel.Warn);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                monitor.Log($"Could not read the what-if hand-off for {date}: {ex.Message}", LogLevel.Warn);
            }
            return null;
        }
    }

    public void Deliver(bool enabled) => this.Mail.Deliver(enabled, date => DayRecordRules.SortKey(date) <= Campaigns.Today);

    private static string Render(WhatIfResult report)
    {
        var date = new WorldDate { TotalDays = DayRecordRules.SortKey(report.Date) - 1 };
        return LetterText(report, I18n.Get, MorningLetter.Drawable,
            name => MorningLetter.Drawable(Game1.getCharacterFromName(name)?.displayName ?? name), date.Localize());
    }
}
