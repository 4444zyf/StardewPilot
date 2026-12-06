using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Newtonsoft.Json.Linq;
using StardewPilot.Autopilot;
using StardewValley;

namespace StardewPilot.Memory;

/// <summary>Self-play state for the current game day. Lives in the mod because the agent's session is replaced every day.</summary>
internal sealed class SelfPlay
{
    public bool Enabled { get; private set; }

    /// <summary>Why self-play last stopped, for the agent and the player.</summary>
    public string StopReason { get; private set; } = "";

    public int RequestsToday { get; private set; }
    public long TokensToday { get; private set; }
    public string? Date { get; private set; }

    /// <summary>Jobs finished today, for the fallback day summary.</summary>
    public List<string> JobLog { get; } = new();

    public bool JobStartedToday { get; set; }
    public Dictionary<string, bool> LastJobDone { get; } = new();

    public JobEntries<JObject> JobEntries { get; } = new();
    public List<DayRoutineRun> RoutineRuns { get; } = new();

    public int MoneyAtDayStart { get; private set; }

    /// <summary>Today's model budget ran out: self-play stays on but rests until tomorrow.</summary>
    public bool BudgetRest { get; set; }

    /// <summary>Unattended: nothing useful to do, so self-play rests (the clock runs) until this game time.</summary>
    public int RestUntil { get; set; }

    /// <summary>Self-play was on at some point today (for the day record).</summary>
    public bool PlayedToday { get; private set; }

    /// <summary>What happened today, for the day record (unattended runs are judged by it).</summary>
    public Dictionary<string, int> Events { get; } = new();

    /// <summary>write_lessons was called today (the plan reminds the copilot otherwise).</summary>
    public bool LessonsWrittenToday { get; set; }

    /// <summary>Jobs that failed or partly worked today, with what was in the way (the day record's "troubles").</summary>
    public List<TroubleEntry> Troubles { get; } = new();

    /// <summary>Things the mod did for an absent player today (screens closed, professions chosen, events skipped).</summary>
    public List<string> ActedForPlayer { get; } = new();

    public List<PlayerChoice> Choices { get; } = new();
    public List<BoughtItem> Purchases { get; } = new();
    public List<ShippedItem> Shipments { get; } = new();
    public int JobsToday { get; private set; }
    public int GatheringJobs { get; private set; }
    public int FullBackpackStops { get; private set; }
    public bool Collapsed { get; set; }
    public bool WentToBedAfterRefusals { get; set; }
    public string? Letter { get; set; }

    private readonly Stopwatch realTime = new();

    public int RealMinutesToday => (int)this.realTime.Elapsed.TotalMinutes;

    private (string date, int acted, int choices, Dictionary<string, int> events)? recorded;

    /// <summary>Remember where the overnight choices begin in the day's activity.</summary>
    public void MarkRecorded(string date) => this.recorded = (date, this.ActedForPlayer.Count, this.Choices.Count, new Dictionary<string, int>(this.Events));

    public string? RecordedDate => this.recorded?.date;

    public IEnumerable<PlayerChoice> NightChoices =>
        this.recorded is { } r ? this.Choices.Skip(r.choices) : Enumerable.Empty<PlayerChoice>();

    public void Count(string kind) => this.Events[kind] = this.Events.TryGetValue(kind, out int n) ? n + 1 : 1;

    public void Start() { this.Enabled = true; this.StopReason = ""; this.PlayedToday = true; }

    public void Stop(string reason) { this.Enabled = false; this.StopReason = reason; }

    public void OnDayStarted()
    {
        this.Date = MemoryStore.DateKey();
        this.RequestsToday = 0;
        this.TokensToday = 0;
        this.JobLog.Clear();
        this.JobStartedToday = false;
        this.LastJobDone.Clear();
        this.JobEntries.Clear();
        this.RoutineRuns.Clear();
        this.MoneyAtDayStart = Game1.player.Money;
        this.BudgetRest = false;
        this.RestUntil = 0;
        this.PlayedToday = this.Enabled;
        // The night screens come after the day's record was written: they open the new day's record.
        // Their time is dropped: the clock already says 6am.
        var night = this.recorded is { } r ? this.ActedForPlayer.Skip(r.acted).Select(a => "last night: " + a[(a.IndexOf(' ') + 1)..]).ToList() : new List<string>();
        var nightEvents = this.recorded is { } r2
            ? this.Events.Select(kv => (kv.Key, n: kv.Value - (r2.events.TryGetValue(kv.Key, out int was) ? was : 0))).Where(x => x.n > 0).ToList()
            : new List<(string Key, int n)>();
        this.recorded = null;
        this.JobsToday = 0;
        this.GatheringJobs = 0;
        this.FullBackpackStops = 0;
        this.Collapsed = false;
        this.WentToBedAfterRefusals = false;
        this.Letter = null;
        this.Purchases.Clear();
        this.Shipments.Clear();
        this.Choices.Clear();
        this.Events.Clear();
        this.Troubles.Clear();
        this.LessonsWrittenToday = false;
        this.ActedForPlayer.Clear();
        this.ActedForPlayer.AddRange(night);
        foreach (var (key, n) in nightEvents)
            this.Events[key] = n;
        this.realTime.Restart();
    }

    public void AddUsage(int requests, long tokens)
    {
        this.RequestsToday += requests;
        this.TokensToday += tokens;
    }

    /// <summary>True when today's model budget is used up. A limit of 0 means no limit.</summary>
    public bool BudgetExhausted(ModConfig cfg) =>
        (cfg.SelfPlay.DailyRequestBudget > 0 && this.RequestsToday >= cfg.SelfPlay.DailyRequestBudget)
        || (cfg.SelfPlay.DailyTokenBudget > 0 && this.TokensToday >= cfg.SelfPlay.DailyTokenBudget);

    public void LogJob(string name, JobResult result)
    {
        if (this.Enabled)
            this.JobsToday++;
        if (DayRecordRules.IsGatheringJob(name))
        {
            this.GatheringJobs++;
            if (result.Report.ContainsKey("fullBackpackStop"))
                this.FullBackpackStops++;
        }
        if (result.Report.TryGetValue("purchase", out object? purchase) && purchase is BoughtItem bought)
        {
            this.Purchases.Add(bought);
            if (this.Enabled && result.Report.ContainsKey("unattendedPurchase"))
                this.Choices.Add(new PurchaseChoice(bought.Name, bought.Count, bought.Price));
        }
        if (result.Report.TryGetValue("shipments", out object? shipments) && shipments is List<ShippedItem> shipped)
            this.Shipments.AddRange(shipped);
        if (this.Enabled && result.Outcome != JobOutcome.Done && this.Troubles.Count < 40)
        {
            this.Troubles.Add(new TroubleEntry
            {
                Date = MemoryStore.DateKey(),
                Time = StardewPilot.Tools.StateTools.FormatTime(Game1.timeOfDay),
                Job = name,
                Place = Game1.currentLocation?.Name ?? "",
                Summary = result.Summary,
                BlockedBy = result.Report.TryGetValue("blockedBy", out object? b) && b is IEnumerable<string> list ? list.ToList() : new List<string>(),
                Festival = Utility.isFestivalDay(),
                FullBackpackStop = result.Report.ContainsKey("fullBackpackStop"),
            });
        }
        if (this.JobLog.Count < 60)
            this.JobLog.Add($"{StardewPilot.Tools.StateTools.FormatTime(Game1.timeOfDay)} {name}: {result.Outcome.ToString().ToLowerInvariant()}{(result.Outcome == JobOutcome.Done ? "" : " - " + result.Summary)}");
    }
}
