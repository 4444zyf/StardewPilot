using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using StardewModdingAPI;
using StardewPilot.Guide;
using StardewPilot.Farmhands;
using Microsoft.Xna.Framework;
using System.Linq;
using StardewPilot.Memory;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Tools;

namespace StardewPilot.Autopilot;

/// <summary>How a job ended. Matches the design: done / partly done with reason / failed with reason.</summary>
internal enum JobOutcome
{
    Done,
    Partial,
    Failed,
}

/// <summary>Why a job ended: by itself, or stopped from outside it.</summary>
internal enum StopCause
{
    /// <summary>The job ended by itself: done, or it threw (failed, partly done, internal error).</summary>
    Job,

    /// <summary>The player took control or switched the autopilot off.</summary>
    Player,

    /// <summary>A menu, cutscene or festival took the screen, or the save closed.</summary>
    Screen,

    /// <summary>A new job replaced it, or the agent stopped it.</summary>
    Replaced,

    /// <summary>The work stop time.</summary>
    EndOfDay,

    /// <summary>No progress for too long.</summary>
    Watchdog,
}

/// <summary>Thrown inside a routine to end the job early.</summary>
internal sealed class JobStop : Exception
{
    public JobStop(JobOutcome outcome, string reason) : base(reason) => this.Outcome = outcome;
    public JobOutcome Outcome { get; }

    /// <summary>No way through to a tile: the route planner tries another way instead of failing.</summary>
    public bool NoPath { get; init; }

    /// <summary>The job must stop instead of retrying a tile action on a different map.</summary>
    public bool UnexpectedWarp { get; init; }
}

/// <summary>Wait a number of game ticks (60 per second).</summary>
internal sealed record WaitTicks(int Ticks);

/// <summary>What a running job can report and ask for.</summary>
internal sealed class JobContext
{
    public JobContext(string name, JobContext? parent = null)
    {
        this.Name = name;
        this.parent = parent;
    }

    /// <summary>The routine a step runs in. Progress, menus and the always-ask flag belong to the routine, so the runner sees them.</summary>
    private readonly JobContext? parent;

    public string Name { get; }

    /// <summary>The arguments the job was called with, when it came from a tool call.</summary>
    public JObject? Args { get; init; }
    public bool Autonomous { get; init; }

    /// <summary>Facts for the agent: counts, items bought, and so on.</summary>
    public Dictionary<string, object?> Report { get; } = new();

    /// <summary>A short player-facing description of what the job accomplished.</summary>
    public string? ReportSummary { get; set; }

    /// <summary>Notes on what could not be done, for a partial result.</summary>
    public List<string> Problems { get; } = new();

    public JobResult Result(JobOutcome outcome, string? reason = null, StopCause cause = StopCause.Job)
    {
        string summary = !string.IsNullOrEmpty(reason) ? reason :
            (outcome != JobOutcome.Done && this.Problems.Count > 0 ? this.Problems[0] : this.ReportSummary)
            ?? I18n.Get(outcome == JobOutcome.Done ? "job.finished" : "job.finished-problems");
        var claims = this.skippedClaims.Values.GroupBy(claim => claim).Select(group => I18n.Get("farmhand.claim-left",
            new { count = group.Count(), targets = I18n.Get(group.Key.Kind),
                farmer = Game1.GetPlayer(group.Key.Farmer)?.Name ?? I18n.Get("farmhand.other-farmer") })).ToArray();
        if (claims.Length > 0)
            summary += " " + string.Join(" ", claims);
        return new JobResult(outcome, summary, this.Report, this.Problems) { Args = this.Args, Cause = cause };
    }

    public ClaimCoordinator? Claims { get; init; }
    private readonly Guid claimJob = Guid.NewGuid();
    private readonly Dictionary<WorkTarget, (string Kind, long Farmer)> skippedClaims = new();
    private JobContext ClaimRoot => this.parent?.ClaimRoot ?? this;

    public IEnumerable ClaimTile(GameLocation location, Vector2 tile, string kind, Action<bool> done) =>
        this.ClaimTile(location, new Point((int)tile.X, (int)tile.Y), kind, done);

    public IEnumerable ClaimTile(GameLocation location, Point tile, string kind, Action<bool> done) =>
        this.Claim(WorkTarget.Tile(location.NameOrUniqueName, tile.X, tile.Y), kind, done);

    public IEnumerable Claim(WorkTarget target, string kind, Action<bool> done)
    {
        var root = this.ClaimRoot;
        long? blocker = null;
        if (root.Claims != null)
            foreach (object? step in root.Claims.Acquire(root.claimJob, target, value => blocker = value))
                yield return step;
        if (blocker is long farmer)
        {
            this.skippedClaims[target] = (kind, farmer);
            root.skippedClaims[target] = (kind, farmer);
        }
        done(blocker == null);
    }

    public bool TriedMakeRoom { get; set; }

    public bool Ended => this.ended || this.parent?.Ended == true;
    private bool ended;

    private Action? releasePendingLock;

    public Action? ReleasePendingLock
    {
        get => this.parent == null ? this.releasePendingLock : this.parent.ReleasePendingLock;
        set { if (this.parent == null) this.releasePendingLock = value; else this.parent.ReleasePendingLock = value; }
    }

    private IClickableMenu? ownedMenu;

    public IClickableMenu? OwnedMenu
    {
        get => this.parent == null ? this.ownedMenu : this.parent.OwnedMenu;
        set { if (this.parent == null) this.ownedMenu = value; else this.parent.OwnedMenu = value; }
    }

    public void CloseBundleDonationMenu()
    {
        if (this.OwnedMenu is not JunimoNoteMenu menu)
            return;
        this.OwnedMenu = null;
        this.ExpectingMenu = false;
        if (Context.IsWorldReady && Game1.activeClickableMenu == menu)
        {
            ReturnBundleItems(menu);
            if (menu.specificBundlePage)
                menu.takeDownBundleSpecificPage();
            menu.exitThisMenu();
        }
    }

    public static void ReturnBundleItems(JunimoNoteMenu menu)
    {
        if (menu.partialDonationItem != null || menu.partialDonationComponents.Count > 0)
            menu.ReturnPartialDonations(to_hand: false);
        if (menu.heldItem is { } held)
        {
            Utility.CollectOrDrop(held);
            menu.heldItem = null;
        }
    }

    private Action? pendingQuestionCleanup;

    public Action? PendingQuestionCleanup
    {
        get => this.parent == null ? this.pendingQuestionCleanup : this.parent.PendingQuestionCleanup;
        set { if (this.parent == null) this.pendingQuestionCleanup = value; else this.parent.PendingQuestionCleanup = value; }
    }

    public void End(bool handBackBundleMenu)
    {
        this.ended = true;
        try
        {
            this.PendingQuestionCleanup?.Invoke();
            this.PendingQuestionCleanup = null;
            if (!handBackBundleMenu)
                this.CloseBundleDonationMenu();
        }
        finally
        {
            this.ReleasePendingLock?.Invoke();
            this.ReleasePendingLock = null;
            this.OwnedMenu = null;
            this.Claims?.Release(this.claimJob);
        }
    }

    public void StopForFullBackpack() => this.Report["fullBackpackStop"] = true;

    private bool expectingMenu;

    /// <summary>Set while the job itself has a menu or dialogue open (shop, confirmation, sleep question).</summary>
    public bool ExpectingMenu
    {
        get => this.parent?.ExpectingMenu ?? this.expectingMenu;
        set { if (this.parent != null) this.parent.ExpectingMenu = value; else this.expectingMenu = value; }
    }

    private bool alwaysAsk;

    private bool noQuestions;

    public bool WalkWithoutClearing { get; set; }

    /// <summary>Started by its schedule with nobody asking: a question would open unasked, so a step that would ask fails instead.</summary>
    public bool NoQuestions
    {
        get => this.parent?.NoQuestions ?? this.noQuestions;
        set { if (this.parent != null) this.parent.NoQuestions = value; else this.noQuestions = value; }
    }

    /// <summary>Ask before shipping, spending and gifting whatever the standing permissions say (routines run unwatched).</summary>
    public bool AlwaysAsk
    {
        get => this.parent?.AlwaysAsk ?? this.alwaysAsk;
        set { if (this.parent != null) this.parent.AlwaysAsk = value; else this.alwaysAsk = value; }
    }

    private DateTime lastProgress = DateTime.UtcNow;

    /// <summary>Last real-time moment the job made progress. The watchdog stops jobs that stall.</summary>
    public DateTime LastProgress => this.parent?.LastProgress ?? this.lastProgress;

    private string activity = "";

    public string Activity
    {
        get => this.parent?.Activity ?? this.activity;
        set { if (this.parent != null) this.parent.Activity = value; else this.activity = value; }
    }

    public void Progress(string? activity = null)
    {
        this.Touch();
        if (activity != null)
            this.Activity = activity;
    }

    /// <summary>Debug trace with a timestamp (SMAPI log, trace level).</summary>
    public static Action<string>? Trace;

    public void Log(string message) => Trace?.Invoke($"[{this.Name}] {message}");

    /// <summary>Hold the watchdog off, for waits the job expects (confirmations, menus).</summary>
    public void Touch()
    {
        if (this.parent != null) this.parent.Touch();
        else this.lastProgress = DateTime.UtcNow;
    }

    public static JobStop Fail(string reason) => new(JobOutcome.Failed, reason);

    /// <summary>No way to a tile (see <see cref="JobStop.NoPath"/>).</summary>
    public static JobStop NoPath(string reason) => new(JobOutcome.Failed, reason) { NoPath = true };

    public static JobStop Partial(string reason) => new(JobOutcome.Partial, reason);
}

/// <summary>A snapshot of the arguments and both clocks before the job's first step.</summary>
internal sealed record JobStart(string Name, JObject Args, int GameTime, DateTime RealTime)
{
    public static JobStart Capture(string name, JObject? args) =>
        new(name, args is null ? new JObject() : (JObject)args.DeepClone(), Game1.timeOfDay, DateTime.UtcNow);

    public JobEntry<JObject> End(JobResult result) =>
        new(this.GameTime, this.RealTime, DateTime.UtcNow, this.Name, this.Args,
            result.Cause is StopCause.Player or StopCause.Replaced or StopCause.EndOfDay
                ? "stopped" : result.Outcome.ToString().ToLowerInvariant(), result.Summary)
        { Label = OtherYouRules.JobLabel(this.Name, I18n.Get) };
}

internal sealed record JobResult(JobOutcome Outcome, string Summary, Dictionary<string, object?> Report, List<string> Problems)
{
    /// <summary>The arguments the job was called with, when known.</summary>
    public JObject? Args { get; init; }

    /// <summary>Why it ended.</summary>
    public StopCause Cause { get; init; } = StopCause.Job;

    public object ToJson() => new
    {
        result = this.Outcome switch { JobOutcome.Done => "done", JobOutcome.Partial => "partly done", _ => "failed" },
        summary = this.Summary,
        details = this.Report.Count > 0 ? this.Report : null,
        problems = this.Problems.Count > 0 ? this.Problems : null,
    };
}

/// <summary>
/// Runs one autopilot job at a time on the game's main thread. A job is a coroutine:
/// it yields null to wait a tick, a <see cref="WaitTicks"/>, or a nested routine to run first.
/// </summary>
internal sealed class JobRunner
{
    private readonly IMonitor monitor;
    private readonly Func<ModConfig> config;
    private readonly Stack<IEnumerator> stack = new();
    private JobContext? ctx;
    private TaskCompletionSource<JobResult>? completion;
    private int waitTicks;
    private JobStart? jobStart;
    private JobStart? stepStart;

    public JobRunner(IMonitor monitor, Func<ModConfig> config)
    {
        this.monitor = monitor;
        this.config = config;
        JobContext.Trace = msg => monitor.Log($"{DateTime.Now:HH:mm:ss.fff} {msg}", LogLevel.Trace);
    }

    /// <summary>The player can switch the autopilot off with a hotkey.</summary>
    public bool Enabled { get; set; } = true;

    public ClaimCoordinator? Claims { get; init; }

    public bool IsRunning => this.ctx != null;

    public bool IsBundleDonationMenuOpen => this.ctx?.OwnedMenu is JunimoNoteMenu menu && Game1.activeClickableMenu == menu;

    public string? CurrentJob => this.ctx?.Name;

    public bool DayClosed { get; set; }

    public bool GoingToBed => this.CurrentJob is "go_to_bed" or "go_to_bed (end of day)";

    public string? CurrentActivity => this.ctx?.Activity;

    /// <summary>Raised on the main thread when a job ends.</summary>
    public event Action<string, JobResult>? Finished;

    /// <summary>Raised when a job starts, before its first step runs (a job can start and finish within one tick).</summary>
    public event Action<string>? Started;

    /// <summary>Raised on the main thread when one step of a routine ends, so the watcher and the self-play log see each step's own job.</summary>
    public event Action<string, JobResult>? StepFinished;

    public event Action<JobStart>? JobBegan;
    public event Action<JobEntry<JObject>>? JobRecorded;

    public void StartStep(string name, JObject args)
    {
        this.stepStart = JobStart.Capture(name, args);
        this.JobBegan?.Invoke(this.stepStart);
    }

    public void ReportStep(string name, JobResult result)
    {
        if (this.stepStart is { } step)
        {
            this.stepStart = null;
            this.JobRecorded?.Invoke(step.End(result));
        }
        this.StepFinished?.Invoke(name, result);
    }

    /// <summary>Start a job. Must be called on the main thread.</summary>
    public Task<JobResult> Start(string name, Func<JobContext, IEnumerable> routine, JObject? args = null, bool autonomous = false)
    {
        if (HolidayRules.BlocksJobWhilePaused(this.config().Holiday?.Status, name))
            return Task.FromResult(new JobResult(JobOutcome.Failed, HolidayRules.PausedRefusal, new(), new()));
        if (this.config().Holiday is { Status.HoldClock: true })
            return Task.FromResult(new JobResult(JobOutcome.Failed, I18n.Get("holiday.stopped"), new(), new()));
        if (this.DayClosed || this.GoingToBed)
            return Task.FromResult(new JobResult(JobOutcome.Failed, I18n.Get("stop.day-over"), new(), new()));
        if (!this.Enabled)
            return Task.FromResult(new JobResult(JobOutcome.Failed, "The player has switched the autopilot off (hotkey). Ask them to switch it on, or tell them what to do instead.", new(), new()));
        if (this.ctx != null)
            this.Stop(JobOutcome.Failed, I18n.Get("stop.replaced", new { job = name }), StopCause.Replaced);

        this.ctx = new JobContext(name) { Args = args, Autonomous = autonomous, Claims = this.Claims };
        this.completion = new TaskCompletionSource<JobResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        this.stack.Clear();
        this.stack.Push(routine(this.ctx).GetEnumerator());
        this.waitTicks = 0;
        this.jobStart = JobStart.Capture(name, args);
        // A screen already open (the shipping summary after the night, a level-up): wait for it instead of failing at once.
        this.screenAtStart = Game1.activeClickableMenu is not null and not ChatOverlayMenu ? DateTime.UtcNow : null;
        this.monitor.Log($"Autopilot: starting {name}.", LogLevel.Debug);
        Task<JobResult> task = this.completion.Task;
        this.JobBegan?.Invoke(this.jobStart);
        this.Started?.Invoke(name);
        return task;
    }

    /// <summary>When the job started under a screen that was already open (it waits for it, up to 30 seconds).</summary>
    private DateTime? screenAtStart;

    /// <summary>A job is waiting for a screen that was open when it was asked for (the unattended helper may close it).</summary>
    public bool WaitingForScreen => this.ctx != null && this.screenAtStart != null;

    /// <summary>End the running job, for example because the player took control.</summary>
    public void Stop(JobOutcome outcome, string reason, StopCause cause = StopCause.Job, bool handBackBundleMenu = false)
    {
        if (this.ctx == null)
            return;
        if (cause == StopCause.EndOfDay && this.ctx.Name == "fish" && Game1.player.CurrentTool is FishingRod rod
            && Game1.player.UsingTool)
            rod.doneFishing(Game1.player);
        Game1.player.controller = null;
        Game1.player.Halt();
        if (!Game1.eventUp && this.ctx.ExpectingMenu && Game1.activeClickableMenu is { } menu
            && menu is not (ChatOverlayMenu or CampaignBoardMenu or JunimoNoteMenu)
            && (this.ctx.OwnedMenu == null || this.ctx.OwnedMenu == menu))
        {
            if (HolidayRules.IsApprovalJob(this.ctx.Name) && menu is DialogueBox dialogue)
            {
                if (dialogue.isQuestion)
                    Game1.currentLocation.afterQuestion = null;
                dialogue.closeDialogue();
            }
            else
                Game1.exitActiveMenu();
        }
        this.Finish(outcome, reason, cause, handBackBundleMenu);
    }

    /// <summary>Called every update tick.</summary>
    public void Update(bool waitForBedtimeEvent = false)
    {
        if (this.ctx == null)
            return;
        if (!Context.IsWorldReady)
        {
            this.Finish(JobOutcome.Failed, I18n.Get("stop.save-closed"), StopCause.Screen);
            return;
        }

        // Hand control back if something the job did not start takes over the screen.
        if (Game1.eventUp || Game1.isFestival())
        {
            if (waitForBedtimeEvent && Game1.CurrentEvent is { isFestival: false })
            {
                this.ctx.Touch();
                return;
            }
            this.Stop(JobOutcome.Partial, I18n.Get("stop.cutscene"), StopCause.Screen);
            return;
        }
        IClickableMenu? menu = Game1.activeClickableMenu;
        if (menu is ChatOverlayMenu or CampaignBoardMenu)
        {
            this.ctx.Touch(); // the player is chatting with the copilot; wait without counting it as a stall
            return;
        }
        if (this.screenAtStart is { } since)
        {
            if (menu is not null and not ChatOverlayMenu)
            {
                if ((DateTime.UtcNow - since).TotalSeconds < 30)
                {
                    this.ctx.Touch();
                    return; // not started yet: the screen that was open when the job was asked for is still up
                }
                this.monitor.Log($"Autopilot: {this.ctx.Name} waited 30 seconds for a {menu.GetType().Name} to close.", LogLevel.Debug);
                this.Stop(JobOutcome.Failed, I18n.Get("stop.screen-open", new { screen = menu.GetType().Name }), StopCause.Screen);
                return;
            }
            this.screenAtStart = null;
        }
        if (menu != null && (!this.ctx.ExpectingMenu || (this.ctx.OwnedMenu != null && this.ctx.OwnedMenu != menu)))
        {
            this.monitor.Log($"Autopilot: a {menu.GetType().Name} opened during {this.ctx.Name}.", LogLevel.Debug);
            this.Stop(JobOutcome.Partial, I18n.Get("stop.menu"), StopCause.Screen);
            return;
        }

        // Watchdog: a job that makes no progress for a while is stuck.
        if ((DateTime.UtcNow - this.ctx.LastProgress).TotalSeconds > this.config().Autopilot.WatchdogSeconds)
        {
            this.monitor.Log($"Autopilot: no progress while {this.ctx.Activity}.", LogLevel.Debug);
            this.Stop(JobOutcome.Failed, I18n.Get("stop.stuck", new { seconds = this.config().Autopilot.WatchdogSeconds }), StopCause.Watchdog);
            return;
        }

        if (this.waitTicks > 0)
        {
            this.waitTicks--;
            return;
        }

        try
        {
            // Run until the routine waits. Bounded so a busy loop cannot freeze the game.
            for (int steps = 0; steps < 200 && this.ctx != null && this.stack.Count > 0; steps++)
            {
                IEnumerator top = this.stack.Peek();
                if (!top.MoveNext())
                {
                    this.stack.Pop();
                    if (this.stack.Count == 0)
                    {
                        this.Finish(this.ctx.Problems.Count > 0 ? JobOutcome.Partial : JobOutcome.Done, "");
                        return;
                    }
                    continue;
                }
                switch (top.Current)
                {
                    case null:
                        return; // wait one tick
                    case WaitTicks w:
                        this.waitTicks = Math.Max(0, w.Ticks - 1);
                        return;
                    case IEnumerable nested:
                        this.stack.Push(nested.GetEnumerator());
                        continue;
                    default:
                        return;
                }
            }
        }
        catch (JobStop stop)
        {
            this.Stop(stop.Outcome, stop.Message);
        }
        catch (Exception ex)
        {
            this.monitor.Log($"Autopilot job {this.ctx?.Name} crashed: {ex}", LogLevel.Error);
            this.Stop(JobOutcome.Failed, I18n.Get("stop.internal-error", new { error = ex.Message }));
        }
    }

    private void Finish(JobOutcome outcome, string reason, StopCause cause = StopCause.Job, bool handBackBundleMenu = false)
    {
        JobContext? done = this.ctx;
        JobStart? started = this.jobStart;
        JobStart? step = this.stepStart;
        this.jobStart = null;
        this.stepStart = null;
        TaskCompletionSource<JobResult>? tcs = this.completion;
        InputSim.ReleaseAll(); // never leave a simulated button held
        Actions.ReleaseFarmer(); // never leave the farmer frozen after a job
        this.ctx = null;
        this.completion = null;
        this.stack.Clear();
        if (done == null)
            return;
        try { done.End(handBackBundleMenu); }
        catch (Exception ex) { this.monitor.Log($"Autopilot menu or lock cleanup failed: {ex}", LogLevel.Error); }

        int minutes = Utility.CalculateMinutesBetweenTimes(started?.GameTime ?? Game1.timeOfDay, Game1.timeOfDay);
        done.Report["gameMinutesUsed"] = minutes;
        JobResult result = done.Result(outcome, reason, cause);
        this.monitor.Log($"Autopilot: {done.Name} -> {outcome}: {result.Summary}", LogLevel.Debug);
        if (step != null)
            this.JobRecorded?.Invoke(step.End(result));
        if (started != null)
            this.JobRecorded?.Invoke(started.End(result));
        this.Finished?.Invoke(done.Name, result);
        tcs?.TrySetResult(result);
    }
}
