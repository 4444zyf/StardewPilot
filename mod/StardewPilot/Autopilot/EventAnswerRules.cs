using System;
using System.Collections.Generic;
using System.Linq;

namespace StardewPilot.Autopilot;

internal sealed record EventQuestion(string Id, string Text, string? Speaker, string[] Answers, DateTimeOffset Opened)
{
    public int? AnswerIndex(string id, int answer) => id == this.Id && answer >= 1 && answer <= this.Answers.Length ? answer - 1 : null;
    public bool TimedOut(DateTimeOffset now) => now - this.Opened >= TimeSpan.FromSeconds(60);
}

internal static class EventAnswerRules
{
    /// <summary>The question's own text, or the line shown just before it when the box carries none.</summary>
    public static string QuestionText(string text, string? lastLine) =>
        string.IsNullOrWhiteSpace(text) ? lastLine ?? "" : text;

    public static bool ProtectsEvent(IEnumerable<string> actors, IEnumerable<(string Kind, string Subject)> campaigns) =>
        campaigns.Any(campaign => campaign.Kind is "friendship" or "marriage" && actors.Contains(campaign.Subject, StringComparer.OrdinalIgnoreCase));
}
