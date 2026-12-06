using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using StardewModdingAPI;
using StardewValley;
using static StardewPilot.Memory.MemoryStore;
using static StardewPilot.Memory.OtherYouRules;

namespace StardewPilot.Memory;

/// <summary>Delivers one unread replay comparison per morning and keeps opened letters in the collection.</summary>
internal sealed class OtherYouLetter
{
    private readonly MemoryStore memory;
    private readonly IMonitor monitor;
    public HandoffMail<OtherYouReplay> Mail { get; }

    public OtherYouLetter(MemoryStore memory, IMonitor monitor, Action invalidateMail)
    {
        this.memory = memory;
        this.monitor = monitor;
        this.Mail = new(memory, monitor, invalidateMail, OtherYouFolderName, LetterPrefix, this.Read, Render);
    }

    public void Deliver(OtherYouConfig config)
    {
        if (this.Mail.Deliver(config.Enabled) is { } replay && config.WriteLessons && HasShippingLesson(replay.Player, replay.Copilot))
            this.WriteShippingLesson(replay);
    }

    private OtherYouReplay? Read(string folder, string date, Farmer farmer)
    {
        try
        {
            var replay = JsonSerializer.Deserialize<OtherYouReplay>(File.ReadAllText(Path.Combine(folder, date + ".json")), DailyFacts.Json);
            if (replay is { Version: 1, Player: not null, Copilot: not null }
                && replay.Date == date && ValidFacts(replay.Player, date) && ValidFacts(replay.Copilot, date)
                && replay.Player.FarmerId == FormattableString.Invariant($"{farmer.UniqueMultiplayerID}")
                && replay.CopilotJobs?.All(job => job is { Job: not null, Outcome: not null }) != false)
                return replay;
            monitor.Log($"Skipped invalid replay hand-off for {date}.", LogLevel.Warn);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            monitor.Log($"Could not read the replay hand-off for {date}.", LogLevel.Warn);
        }
        return null;
    }

    private static bool ValidFacts(DailyFacts facts, string date) =>
        facts.Version == 1 && facts.Date == date && facts.SkillsStart != null && facts.SkillsAtBed != null && facts.Friendship != null;

    private static string Render(OtherYouReplay replay) => LetterText(replay, I18n.Get,
        name => MorningLetter.Drawable(Game1.getCharacterFromName(name)?.displayName ?? name),
        date => new WorldDate { TotalDays = DayRecordRules.SortKey(date) - 1 }.Localize());

    private void WriteShippingLesson(OtherYouReplay replay)
    {
        string lesson = $"When planning shipping, check for items the player allows you to ship before bedtime, because on {replay.Date} the player shipped {replay.Player.ShippedValue}g and the replay shipped {replay.Copilot.ShippedValue}g.";
        var lessons = memory.Lessons.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (!lessons.Contains(lesson, StringComparer.Ordinal))
            memory.WriteLessons(string.Join("\n", lessons.TakeLast(LessonLimit - 1).Append(lesson)));
    }
}
