using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using StardewModdingAPI;
using StardewPilot.Guide;
using StardewPilot.Memory;
using StardewValley;

namespace StardewPilot.Tools;

/// <summary>Tools for the agent's memory and for self-play.</summary>
internal static class MemoryTools
{
    public static void Register(ToolRegistry registry, MemoryStore memory, SelfPlay selfPlay, Func<ModConfig> config, Action<bool, string?> setSelfPlay, Func<List<string>> habits, Func<List<string>> routines)
    {
        JObject branch = Schema.Object(("label", Schema.String("Short branch label, up to 40 characters."), true),
            ("goal", Schema.String("One goal for tomorrow, up to 240 characters."), true));
        registry.Add(new ToolDef
        {
            Name = "ask_what_if",
            Listed = () => config().WhatIf,
            Description = "When the player asks to try two choices for tomorrow, save the question immediately for scripts/what-if. Replaces any pending question. Single-player only. Tell the player the cost before offering the run.",
            InputSchema = Schema.Object(("question", Schema.String("The player's question, up to 240 characters."), true),
                ("first", branch, true), ("second", (JObject)branch.DeepClone(), true)),
            ReadOnly = false,
            Handler = args =>
            {
                if (!config().WhatIf || Context.IsMultiplayer || Context.IsSplitScreen)
                    throw new ToolError("What If must be enabled and requires a single-player save.");

                static string ReadText(JObject? node, string name) =>
                    node?[name] is JValue { Type: JTokenType.String, Value: string text } ? text : "";
                static WhatIfBranch ReadBranch(JObject? node) => new(ReadText(node, "label"), ReadText(node, "goal"));

                var question = WhatIfQuestion.Create(MemoryStore.DateKey(), ReadText(args, "question"),
                    ReadBranch(args["first"] as JObject), ReadBranch(args["second"] as JObject));
                if (question == null)
                    throw new ToolError("Supply a question and two branches with distinct short labels and a goal each.");
                if (!memory.WriteWhatIf(question))
                    throw new ToolError("Could not save the question.");
                return new { saved = true, date = question.Date };
            },
        });

        registry.Add(new ToolDef
        {
            Name = "read_memory",
            Description = "What you remember about this farm: the standing goal, your notes (goals, the player's preferences, what you learned), today's plan, summaries of recent days, and the player's habits as the mod observed them. Also active campaigns, self-play state and today's model budget.",
            Handler = _ => Snapshot(memory, selfPlay, config(), habits(), routines()),
        });

        registry.Add(new ToolDef
        {
            Name = "write_notes",
            Description = "Replace your notes for this farm (plain text the player can read and edit). Keep what is still true; add what you learned. Saved when the game saves at night.",
            InputSchema = Schema.Object(("text", Schema.String("The full new notes."), true)),
            ReadOnly = false,
            Handler = a =>
            {
                memory.WriteNotes(a.Str("text") ?? "");
                return new { saved = "pending until the game saves tonight" };
            },
        });

        registry.Add(new ToolDef
        {
            Name = "write_lessons",
            Description = "Replace your lessons for this farm: what you learned from your own trouble (the 'trouble' list in read_memory), " +
                "one line each, as 'When <situation>, <what to do instead>, because <what went wrong>.' At most 12 lines: merge or drop old ones. " +
                "Keep a lesson only while it helps; if the same trouble came back despite it, change it. Saved when the game saves at night.",
            InputSchema = Schema.Object(("text", Schema.String("All your lessons, one per line."), true)),
            ReadOnly = false,
            Handler = a =>
            {
                List<string> lines = (a.Str("text") ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
                if (lines.Count > MemoryStore.LessonLimit)
                    throw new ToolError($"{lines.Count} lessons: keep at most 12. Merge similar ones or drop the ones that no longer matter.");
                memory.WriteLessons(string.Join("\n", lines), LessonScorecard.Note(MemoryStore.DateKey(), DueCauses(memory, selfPlay)));
                selfPlay.LessonsWrittenToday = true;
                return new { saved = "pending until the game saves tonight", lessons = lines.Count };
            },
        });

        registry.Add(new ToolDef
        {
            Name = "write_day_plan",
            Description = "Write today's plan: a short ordered list of what to do today and why. The player sees it in the chat and can change it by telling you.",
            InputSchema = PlanSchema(),
            ReadOnly = false,
            Handler = a =>
            {
                string plan = a.Str("plan") ?? "";
                string date = MemoryStore.DateKey();
                string? forecast = ForecastRules.WritePlan(() => memory.WritePlan(plan), () => memory.ReadForecast(date), memory.WriteForecast,
                    config().Forecast, selfPlay.Enabled, selfPlay.JobStartedToday,
                    a["forecast"] is { } input ? () => ReadForecast(input, date, Game1.timeOfDay) : null);
                ChatLog.Add(ChatSender.System, I18n.Get("chat.todays-plan") + "\n" + plan.Trim());
                // Self-play learns from its own trouble: if causes came back on two or more days and no lesson was written
                // today, say so before the work starts.
                List<TroubleCause> repeats = DueCauses(memory, selfPlay);
                if (repeats.Count > 0)
                {
                    return new
                    {
                        saved = "pending until the game saves tonight",
                        shownToPlayer = true,
                        forecast,
                        lessonsDue = "Before working: these causes came back on two or more days: " + string.Join("; ", repeats.Select(c => c.Cause))
                            + ". Write your lessons now with write_lessons (keep the ones that still help, change the ones that did not stop a trouble), then start.",
                    };
                }
                return new { saved = "pending until the game saves tonight", shownToPlayer = true, forecast };
            },
        });

        registry.Add(new ToolDef
        {
            Name = "write_day_summary",
            Description = "Write the summary of today: what got done, money, problems, and what tomorrow should start with. Call it before going to bed.",
            InputSchema = Schema.Object(
                ("summary", Schema.String("A few short lines."), true),
                ("letter", Schema.String("Optional short note to the player in their language, about one or two things that mattered today. The mod adds the greeting, overnight facts and signature."), false)),
            ReadOnly = false,
            Handler = a =>
            {
                memory.WriteSummary(a.Str("summary") ?? "");
                selfPlay.Letter = a.Str("letter") is { } letter ? DayRecordRules.Shorten(letter.Trim(), 240) : null;
                return new { saved = "pending until the game saves tonight" };
            },
        });

        registry.Add(new ToolDef
        {
            Name = "set_self_play",
            Description = "Start or stop self-play, where you play by yourself toward a standing goal. Only when the player asks. Optionally set the goal in plain language; without one, follow the default first-year checklist.",
            InputSchema = Schema.Object(
                ("enabled", Schema.Boolean("true to start, false to stop."), true),
                ("goal", Schema.String("Standing goal, for example 'earn 10,000g by summer' or 'finish the spring bundles'."), false)),
            ReadOnly = false,
            Handler = a =>
            {
                if (config().Holiday is { Status.State: HolidayState.Paused })
                    throw new ToolError(HolidayRules.PausedRefusal);
                if (config().Holiday is { Active: true })
                    throw new ToolError("A holiday is already active. Use end_holiday when the player asks to end it.");
                setSelfPlay(a.Bool("enabled") ?? false, a.Str("goal"));
                return Snapshot(memory, selfPlay, config(), habits(), routines());
            },
        });
    }

    private static List<TroubleCause> DueCauses(MemoryStore memory, SelfPlay selfPlay) =>
        selfPlay.Enabled && !selfPlay.LessonsWrittenToday
            ? Trouble.Digest(memory.RecentTroubles(3)).Where(cause => cause.Days >= 2).ToList() : new();

    private static JObject PlanSchema()
    {
        var plan = ("plan", Schema.String("Short ordered list, one task per line."), true);
        var gold = Schema.Object(("low", Schema.Integer("Lower bound in gold."), true),
            ("expected", Schema.Integer("Expected gold change."), true), ("high", Schema.Integer("Upper bound in gold."), true));
        return Schema.Object(plan, ("forecast", Schema.Object(("gold", gold, true),
            ("jobs", Schema.Array(Schema.Enum("Job tool name.", ForecastRules.JobNames), "Jobs planned today."), true),
            ("risk", Schema.String("One short sentence on the most likely risk."), true)), false));
    }

    private static DayForecast ReadForecast(JToken input, string date, int time)
    {
        if (input is not JObject obj || obj["gold"] is not JObject gold ||
            new[] { "low", "expected", "high" }.Any(key => gold[key]?.Type != JTokenType.Integer) ||
            obj["jobs"] is not JArray jobs || jobs.Any(job => job.Type != JTokenType.String) ||
            obj["risk"]?.Type != JTokenType.String)
            throw new FormatException("Supply gold bounds, planned jobs and a risk.");
        try
        {
            return new DayForecast(date, time, new(gold.Value<int>("low"), gold.Value<int>("expected"), gold.Value<int>("high")),
                jobs.Values<string>().OfType<string>().ToArray(), obj.Value<string>("risk")!);
        }
        catch (Exception ex) when (ex is OverflowException or InvalidCastException or Newtonsoft.Json.JsonException)
        {
            throw new FormatException("Gold bounds must be 32-bit integers.", ex);
        }
    }

    public static object Snapshot(MemoryStore memory, SelfPlay selfPlay, ModConfig cfg, List<string> habits, List<string> routines, CampaignView[]? campaigns = null, bool includesBriefing = false) => new
    {
        date = MemoryStore.DateKey(),
        goal = memory.EffectiveGoal(cfg) is { Length: > 0 } goal ? goal : null,
        usingDefaultChecklist = memory.EffectiveGoal(cfg).Length == 0,
        holiday = HolidayRules.Seed(cfg.Holiday),
        notes = memory.Notes.Length > 0 ? memory.Notes : null,
        lessons = memory.Lessons.Trim().Length > 0 ? memory.Lessons.Trim() : null,
        trouble = TroubleDigest(memory),
        lessonScorecard = memory.LessonScore(),
        almanac = !includesBriefing && Almanac.Lines(cfg) is { Length: > 0 } warnings ? warnings : null,
        forecast = ForecastRules.SeedLine(cfg.Forecast, () => memory.ForecastRecord()),
        campaigns = campaigns ?? Campaigns.Build(memory, cfg),
        todayPlan = memory.TodayPlan.Length > 0 ? memory.TodayPlan : null,
        recentDays = memory.RecentSummaries(3).Select(d => new { d.date, summary = d.text }),
        habits = habits.Count > 0 ? habits : null,
        routines = routines.Count > 0 ? new
        {
            names = routines,
            note = "These saved routines cost nothing. In self-play, use run_routine for one when it fits the plan. " +
                "Routines that buy, ship or give gifts are only for when the player asks, outside self-play. In ordinary play, wait for the player to ask before running any routine.",
        } : null,
        selfPlay = new
        {
            enabled = selfPlay.Enabled,
            stoppedBecause = selfPlay.Enabled || selfPlay.StopReason.Length == 0 ? null : selfPlay.StopReason,
            requestsToday = selfPlay.RequestsToday,
            requestBudget = cfg.SelfPlay.DailyRequestBudget > 0 ? cfg.SelfPlay.DailyRequestBudget : (int?)null,
            followHabits = cfg.SelfPlay.FollowMyHabits && habits.Count > 0,
            unattended = cfg.IsUnattended ? true : (bool?)null,
        },
    };

    /// <summary>The causes that repeated in the failed jobs of the last three self-played days, or null.</summary>
    private static object? TroubleDigest(MemoryStore memory)
    {
        List<TroubleCause> causes = Trouble.Digest(memory.RecentTroubles(3));
        return causes.Count == 0 ? null : causes.Select(c => new { cause = c.Cause, failedJobs = c.Failures, days = c.Days, example = c.Example });
    }
}
