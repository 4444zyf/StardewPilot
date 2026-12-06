using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using StardewPilot.Apprentice.Model;

namespace StardewPilot.Memory;

internal sealed record LearnedDay(string Date, IReadOnlyList<LearnedJob?> Jobs);
internal sealed record LearnedJob(RoutineStep Step, string Outcome);
internal sealed record LearnedRoutine(Routine Routine, int Days);
internal sealed record DayRoutineRun(string name, int steps);

internal static class LearnedRoutines
{
    public const int Lookback = 7;
    private const int MinSteps = 3;
    private const int MinDays = 3;

    // Object key order is immaterial at every depth. Array order and argument values are part of the job.
    private static object? Normalize(object? value) => value switch
    {
        Dictionary<string, object?> obj => new SortedDictionary<string, object?>(obj.ToDictionary(
            pair => pair.Key, pair => Normalize(pair.Value)), StringComparer.Ordinal),
        List<object?> array => array.Select(Normalize).ToArray(),
        _ => value,
    };

    private static string StepKey(RoutineStep step) =>
        JsonSerializer.Serialize(step.Job) + JsonSerializer.Serialize(Normalize(step.Args));

    public static bool SameSteps(Routine left, Routine right) =>
        left.Steps.Select(StepKey).SequenceEqual(right.Steps.Select(StepKey));

    public static bool IsLearnable(string? job, string? outcome) =>
        outcome == "done" && job != null && RoutineRules.Allowed.Contains(job) && !RoutineRules.Asks.Contains(job);

    public static LearnedRoutine? Find(IEnumerable<LearnedDay> days, IReadOnlyList<Routine> saved)
    {
        if (saved.Count >= RoutineRules.MaxRoutines)
            return null;

        var savedKeys = saved.Select(routine => string.Join('\n', routine.Steps.Select(StepKey))).ToHashSet();
        var matches = new Dictionary<string, (List<RoutineStep> Steps, HashSet<int> Days)>();
        foreach (var day in days.Select(day => (History: day, Number: DayRecordRules.SortKey(day.Date)))
            .Where(day => day.Number > 0).OrderByDescending(day => day.Number).DistinctBy(day => day.Number).Take(Lookback))
        {
            var jobs = day.History.Jobs;
            var keys = jobs.Select(job => job != null && IsLearnable(job.Step.Job, job.Outcome) ? StepKey(job.Step) : null).ToArray();
            for (int start = 0; start < jobs.Count; start++)
            {
                var steps = new List<RoutineStep>();
                string key = "";
                for (int i = start; i < jobs.Count && steps.Count < RoutineRules.MaxSteps; i++)
                {
                    if (keys[i] is not { } stepKey || jobs[i] is not { } job)
                        break;
                    key = steps.Count == 0 ? stepKey : key + "\n" + stepKey;
                    steps.Add(job.Step);
                    if (steps.Count < MinSteps)
                        continue;

                    if (savedKeys.Contains(key))
                        continue;
                    if (!matches.TryGetValue(key, out var match))
                        matches[key] = match = (new List<RoutineStep>(steps), new HashSet<int>());
                    match.Days.Add(day.Number);
                }
            }
        }

        var best = matches.Values.Where(match => match.Days.Count >= MinDays)
            .OrderByDescending(match => match.Steps.Count).ThenByDescending(match => match.Days.Count).FirstOrDefault();
        if (best.Steps == null)
            return null;

        var jobsInRoutine = best.Steps.Select(step => step.Job).ToHashSet();
        string nameKey = jobsInRoutine.Contains("tend_animals") && jobsInRoutine.Contains("tend_machines")
            ? "routine.learned.animals-machines"
            : jobsInRoutine.Overlaps(new[] { "water_crops", "harvest_crops", "tend_animals", "tend_machines" })
                ? "routine.learned.morning-chores" : "routine.learned.familiar-jobs";
        string baseName = RoutineRules.CleanName(I18n.Get(nameKey));
        string name = baseName;
        for (int suffix = 2; saved.Any(routine => routine.Name == name); suffix++)
            name = RoutineRules.CleanName(baseName[..Math.Min(baseName.Length, RoutineRules.MaxName - 4)] + " " + suffix);
        return new LearnedRoutine(new Routine { Name = name, Steps = best.Steps.Select(step => step.Copy()).ToList() }, best.Days.Count);
    }

    public static string? ApprovalProblem(bool unattended, bool gameActive) =>
        unattended || !gameActive ? I18n.Get("fail.learned-routine-unattended") : null;

    public static string LetterLine(LearnedRoutine offer)
    {
        string jobs = I18n.List(offer.Routine.Steps.Select(step => OtherYouRules.JobLabel(step.Job, I18n.Get)));
        return I18n.Get("letter.learned-routine", new { count = offer.Routine.Steps.Count, days = offer.Days, jobs, name = offer.Routine.Name });
    }

    public static string? SavingsLine(IEnumerable<DayRoutineRun> runs)
    {
        int saved = runs.Sum(run => Math.Max(0, run.steps - 1));
        return saved > 0 ? I18n.Get("letter.routine-savings", new { saved }) : null;
    }
}
