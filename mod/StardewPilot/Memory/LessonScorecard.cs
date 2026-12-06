using System;
using System.Collections.Generic;
using System.Linq;

namespace StardewPilot.Memory;

internal sealed record LessonWrite(string Date, string[] Causes);
internal sealed record LessonDay(string Date, bool CopilotDay, IReadOnlyList<TroubleEntry> Troubles);
internal sealed record LessonCount(string Cause, int Before, int Since);
internal sealed record LessonScore(string Date, int DaysBefore, int DaysSince, LessonCount[] Causes);

internal static class LessonScorecard
{
    public static LessonWrite Note(string date, IEnumerable<TroubleCause> due) =>
        new(date, due.Select(cause => cause.Cause).Distinct().ToArray());

    public static void Record(LessonWrite write, Func<List<LessonWrite>?> readHistory, Action<List<LessonWrite>> writeHistory)
    {
        if (write.Causes.Length == 0)
            return;
        var history = readHistory() ?? new List<LessonWrite>();
        history.Add(write);
        writeHistory(history);
    }

    public static LessonScore[] Score(IEnumerable<LessonWrite> writes, IEnumerable<LessonDay> days)
    {
        var copilotDays = days.Where(day => day.CopilotDay)
            .OrderBy(day => DayRecordRules.SortKey(day.Date)).ToArray();
        return writes.Where(write => write.Causes.Length > 0).TakeLast(2).Select(write =>
        {
            int date = DayRecordRules.SortKey(write.Date);
            var before = copilotDays.Where(day => DayRecordRules.SortKey(day.Date) < date).TakeLast(5).ToArray();
            var since = copilotDays.Where(day => DayRecordRules.SortKey(day.Date) > date).Take(5).ToArray();
            return new LessonScore(write.Date, before.Length, since.Length,
                write.Causes.Select(cause => new LessonCount(cause, Count(before, cause), Count(since, cause)))
                    .Where(count => count.Before > 0 || count.Since > 0).ToArray());
        }).Where(score => score.Causes.Length > 0).ToArray();
    }

    private static int Count(IEnumerable<LessonDay> days, string cause) =>
        days.SelectMany(day => day.Troubles).Count(entry => Trouble.Causes(entry).Contains(cause));

    public static string? Seed(IEnumerable<LessonScore> scores)
    {
        var blocks = scores.Select(score => $"Lessons written on {score.Date}:\n" + string.Join("\n", score.Causes.Select(count =>
            $"\"{count.Cause}\": {count.Before} failures in the {score.DaysBefore} copilot days before, {count.Since} in the {score.DaysSince} since."
            + (score.DaysSince > 0 && count.Since >= count.Before ? " The lesson did not stop it. Review the lesson." : "")))).ToArray();
        return blocks.Length == 0 ? null : string.Join("\n", blocks);
    }
}
