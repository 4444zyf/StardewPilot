using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewPilot.Apprentice;
using StardewPilot.Autopilot;
using StardewPilot.Bridge;
using StardewPilot.Guide;
using StardewPilot.Farmhands;
using StardewPilot.Memory;
using StardewPilot.Planner;
using StardewPilot.Tools;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.TerrainFeatures;
using StardewValley.Mods;

namespace StardewPilot;

/// <summary>Mod entry point: owns the bridge and wires game events to it.</summary>
public sealed partial class ModEntry : Mod
{
    private ModConfig config = new();
    private BridgeServer? bridge;
    private ToolRegistry? tools;
    private TipEngine? tips;
    private JobRunner? runner;
    private MemoryStore? memory;
    private MorningLetter? morningLetter;
    private FarmFilm? farmFilm;
    private OtherYouLetter? otherYouLetter;
    private WhatIfLetter? whatIfLetter;
    private DayFactsRecorder? dayFacts;
    private SelfPlayTimeline? timeline;
    private static readonly JsonSerializer JobEntrySerializer = JsonSerializer.Create(
        new JsonSerializerSettings { ContractResolver = new CamelCasePropertyNamesContractResolver() });
    private bool refreshLocale;
    private AgentLauncher? launcher;
    private FarmhandService? farmhand;
    private ApprenticeService? apprentice;
    private RoutineService? routines;
    private RoutineScheduler? scheduler;
    private readonly SelfPlay selfPlay = new();
    private readonly PlanGhosts planGhosts = new();
    private bool autoLoadDone;
    private int lastBusyScreenTick;

    /// <summary>The copilot moved the farmer last (a job ended) and the player has not moved since.</summary>
    private bool copilotHasFarmer;
    /// <summary>Nobody has pressed a key or clicked since the day began (or the save loaded): those minutes are idle, not hand play.</summary>
    private bool untouchedSinceWaking = true;

    /// <summary>Today's end-of-day walk to bed was started already (it is started once a day at most).</summary>
    private bool endOfDayStarted;
    private int? selfPlayBedtimeAttempt;
    private string? selfPlayBedtimeBrief;
    private readonly DeathTracker<Item> death = new();
    private readonly List<DeathLoss> deathNews = new();
    private Unattended? unattended;
    /// <summary>Unattended: self-play was on when the day was saved; turn it back on once the copilot connects.</summary>
    private bool resumeSelfPlay;
    private const string SelfPlayFlag = "StardewPilot/SelfPlayOn";

    /// <summary>Tips sent to the agent for wording, with the time their fallback text is due.</summary>
    private readonly Queue<(TipTrigger tip, double deadline)> pendingTips = new();
    private const double TipWaitSeconds = 45;

    /// <summary>Today's morning briefing is waiting for the agent's wording, until this game-time second.</summary>
    private bool briefingDue;
    private double briefingDeadline;
    private const double BriefingWaitSeconds = 90;

    public override void Entry(IModHelper helper)
    {
        I18n.Lookup = (key, tokens) => helper.Translation.Get(key, tokens).ToString();
        this.config = helper.ReadConfig<ModConfig>();
        if (string.IsNullOrWhiteSpace(this.config.Token))
        {
            this.config.Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
            helper.WriteConfig(this.config);
        }

        this.tools = new ToolRegistry(this.Monitor);
        StateTools.Register(this.tools, () => this.ModManifest.Version.ToString());
        this.tools.Add(FishKnowledge.Tool());
        this.tools.Add(CropKnowledge.Tool());
        this.tools.Add(RecipeKnowledge.Tool());
        this.tools.Add(MachineKnowledge.Tool());
        this.tools.Add(CollectionKnowledge.Tool());
        this.tools.Add(ScheduleKnowledge.Tool());
        this.tools.Add(ItemFinder.Tool());
        this.tools.Add(GiftIdeas.Tool());
        this.tools.Add(BundlePlan.Tool());
        this.tools.Add(AnimalTools.Tool());
        this.farmhand = new FarmhandService(helper, this.Monitor, this.ModManifest.UniqueID, this.config);
        this.farmhand.Register(this.tools);
        this.runner = new JobRunner(this.Monitor, () => this.config) { Claims = this.farmhand.Claims };
        Navigation.Config = () => this.config;
        Navigation.KeepAwayFromFestivals = () => this.config.IsUnattended && this.selfPlay.Enabled;
        this.memory = new MemoryStore(helper.DirectoryPath, this.Monitor);
        this.unattended = new Unattended(helper.Reflection, this.Monitor, this.memory.ReadCampaigns,
            pending => this.bridge?.Broadcast("event/question", new { id = pending.Id, question = pending.Text, speaker = pending.Speaker, answers = pending.Answers }));
        this.tools.Add(new ToolDef
        {
            Name = "answer_event",
            Description = "Answer the current unattended event question using its pushed id and a 1-based answer number. Act before the 60-second fallback.",
            InputSchema = Schema.Object(("questionId", Schema.String("Id from the pushed question."), true),
                ("answer", Schema.Integer("Number of the answer, starting at 1."), true)),
            ReadOnly = false,
            Handler = args => this.unattended.Answer(this.selfPlay, this.config.IsUnattended, args.Str("questionId"), args.Int("answer")),
        });
        this.tools.Add(new ToolDef
        {
            Name = "remove_earned_spend_limit",
            Description = "Remove the earned shopping limit when the player asks to be consulted more often. Keeps their configured spend threshold and standing permissions.",
            ReadOnly = false,
            Handler = _ =>
            {
                if (this.config.InvitedFarmhandPermissions != null)
                    throw new ToolError(I18n.Get("farmhand.host-denied"));
                this.config.EarnedSpendLimit = 0;
                if (!this.memory.WriteTrustLimit(0))
                    throw new ToolError(I18n.Get("trust.save-failed"));
                return new { message = I18n.Get("trust.removed") };
            },
        });
        var macros = new Macros(() => this.config, helper, () => this.selfPlay.Enabled, this.memory);
        ActionTools.Register(this.tools, this.runner, macros, this.TooEarlyForBed);
        var planner = new FarmPlanner(this.memory, this.planGhosts, helper, () => this.config,
            () => this.config.IsUnattended && this.selfPlay.Enabled, macros);
        FarmPlannerTools.Register(this.tools, this.runner, planner);
        if (this.config.Dev.PlannerSpike)
            PlannerSpikeTools.Register(this.tools, this.planGhosts, this.runner);
        CampaignTools.Register(this.tools, this.memory, this.runner, helper, () => this.config,
            () => this.config.IsUnattended && this.selfPlay.Enabled);
        this.apprentice = new ApprenticeService(this.memory, () => this.config, this.Monitor, this.runner, this.selfPlay);
        this.routines = new RoutineService(this.memory, () => this.config, helper, this.Monitor, this.runner, this.selfPlay, this.apprentice.Watcher);
        this.morningLetter = new MorningLetter(helper, this.memory, this.Monitor, this.routines);
        this.RegisterHoliday();
        this.farmFilm = new FarmFilm(this.Monitor);
        this.otherYouLetter = new OtherYouLetter(this.memory, this.Monitor, this.morningLetter.Invalidate);
        this.whatIfLetter = new WhatIfLetter(this.memory, this.Monitor, this.morningLetter.Invalidate);
        this.dayFacts = new DayFactsRecorder();
        this.timeline = new SelfPlayTimeline(() => Game1.timeOfDay, message => this.Monitor.Log(message, LogLevel.Warn));
        helper.Events.Content.AssetRequested += (_, e) =>
        {
            this.morningLetter.EditMail(e);
            this.otherYouLetter.Mail.EditMail(e);
            this.whatIfLetter.Mail.EditMail(e);
            this.holidayMail!.EditMail(e);
        };
        this.scheduler = new RoutineScheduler(this.routines, this.memory, () => this.config, helper, this.Monitor, this.runner, this.selfPlay, this.apprentice.Watcher,
            ran => this.bridge?.Broadcast("routines/ran", ran));
        DayBriefing.RoutinesToday = this.scheduler.Today;
        MemoryTools.Register(this.tools, this.memory, this.selfPlay, () => this.config, (on, goal) => this.SetSelfPlay(on, goal), this.apprentice.SeedLines, this.routines.SeedNames);
        this.tools.Add(DayBriefing.Tool(this.memory, () => this.config, this.apprentice, this.Monitor));
        this.apprentice.Register(this.tools);
        this.routines.Register(this.tools);
        this.runner.Started += _ => this.apprentice.Watcher.OnJobStarted();
        this.runner.JobBegan += job =>
        {
            this.selfPlay.JobStartedToday = true;
            this.UpdateTimelineThinking(job.RealTime);
            this.timeline.Record("job-start", job: job.Name, real: job.RealTime, game: job.GameTime);
        };
        this.runner.JobRecorded += entry =>
        {
            this.selfPlay.JobEntries.Add(entry);
            this.selfPlay.LastJobDone[entry.Job] = entry.Outcome == "done";
            if (this.config.Holiday is { Active: true } && entry.Outcome == "done" &&
                !HolidayRules.IsApprovalJob(entry.Job) && !entry.Job.StartsWith("go_to_bed", StringComparison.Ordinal))
                this.holidayFinishedJob = true;
            this.timeline.Record("job-end", job: entry.Job, outcome: entry.Outcome, summary: entry.Summary, real: entry.RealEnd, label: entry.Label);
            this.UpdateTimelineThinking(entry.RealEnd);
        };
        this.apprentice.Watcher.ScheduledRunning = () => this.scheduler!.ScheduledRunning;
        this.apprentice.Watcher.CopilotHasFarmer = () => this.copilotHasFarmer || this.untouchedSinceWaking;
        // Each step of a routine counts as its own job for the self-play log and the watcher.
        this.runner.StepFinished += (name, result) =>
        {
            this.selfPlay.LogJob(name, result);
            this.apprentice.Watcher.OnJobFinished(name, result);
        };
        this.runner.Finished += (name, result) =>
        {
            if (result.Report.ContainsKey("sleeping"))
                this.CloseDay();
            if (name != HolidayRules.ResumeJob)
                this.copilotHasFarmer = true;
            this.selfPlay.LogJob(name, result);
            if (this.selfPlay.Enabled && name == "go_to_bed" && result.Report.ContainsKey("sleeping")
                && this.selfPlay.Events.GetValueOrDefault("bed-refused") >= 2)
                this.selfPlay.WentToBedAfterRefusals = true;
            this.selfPlay.Count(result.Outcome == JobOutcome.Done ? "job-done" : result.Outcome == JobOutcome.Partial ? "job-partial" : "job-failed");
            this.apprentice.Watcher.OnJobFinished(name, result);
            if (Context.IsWorldReady)
                Campaigns.Observe(this.memory);
            this.routines.OnJobFinished(name, result);
            this.scheduler.OnJobFinished(name, result);
            if (name == "go_to_bed (end of day)")
                ChatLog.Add(ChatSender.System, result.Outcome == JobOutcome.Done ? I18n.Get("bed.done") : I18n.Get("bed.failed", new { why = result.Summary }));
        };
        this.tips = new TipEngine(() => this.config, this.DeliverTip, this.ShowWarning);

        ChatLog.Added += entry =>
        {
            if (entry.Sender is ChatSender.Agent or ChatSender.Tip or ChatSender.Warning)
                Toast.Show(entry);
        };

        // The bridge, runner and self-play lifecycle belong to the primary local screen.
        helper.Events.GameLoop.UpdateTicking += (_, _) =>
        {
            if (Context.ScreenId == 0)
            {
                if (Context.IsWorldReady && this.HolidayHoldsClock())
                    Game1.gameTimeInterval = 0;
                InputSim.BeforeGameUpdate();
            }
        };
        helper.Events.GameLoop.GameLaunched += this.OnGameLaunched;
        helper.Events.GameLoop.UpdateTicked += this.OnUpdateTicked;
        helper.Events.GameLoop.SaveLoaded += (_, _) =>
        {
            if (Context.ScreenId != 0)
                return;
            this.untouchedSinceWaking = true;
            this.LoadHoliday();
            this.config.EarnedSpendLimit = this.memory!.ReadTrustLimit();
            this.holidayMail!.WatchRecipient(Game1.player);
            this.morningLetter.WatchRecipient(Game1.player);
            this.otherYouLetter.Mail.WatchRecipient(Game1.player);
            this.whatIfLetter.Mail.WatchRecipient(Game1.player);
            this.morningLetter.Invalidate();
            try { planner.RestoreOnLoad(); }
            catch (Exception ex) { this.Monitor.Log($"Could not restore the farm plan: {ex}", LogLevel.Warn); }
            this.Notify("save_loaded");
            this.resumeSelfPlay = this.config.Holiday?.Active == true ||
                (this.config.IsUnattended && this.config.Holiday?.Status.State != HolidayState.Paused && Game1.player.modData.ContainsKey(SelfPlayFlag));
            if (this.resumeSelfPlay)
                this.Monitor.Log("Unattended: self-play was on when this day was saved; it goes on once the copilot connects.", LogLevel.Info);
            if (!AgentState.Connected && WrapperStatus.Current.State is "needs_setup" or "error")
                Toast.Show(new ChatEntry(ChatSender.System, I18n.Get("copilot.hint-with-key", new { hint = WrapperStatus.NotConnectedHint(), key = this.config.ChatKey }), DateTime.Now));
        };
        helper.ConsoleCommands.Add("pilot_diagnose", "Print a self-check of StardewPilot (versions, Node, pi, wrapper, bridge) to paste into a bug report. Contains no keys, tokens or links.", (_, _) =>
            this.Monitor.Log("\n" + Platform.Diagnostics.Build(new Platform.DiagnoseInfo(
                this.ModManifest.Version.ToString(),
                Game1.version,
                Constants.ApiVersion.ToString(),
                this.config.Launcher.Enabled,
                this.config.Launcher.UseWrapper,
                this.config.Launcher.NodeCommand,
                this.config.Launcher.PiCommand,
                this.config.Launcher.ExtensionPath.Length > 0 ? this.config.Launcher.ExtensionPath : System.IO.Path.Combine(helper.DirectoryPath, "agent", "src", "index.ts"),
                this.bridge?.Url ?? "(not started)",
                this.bridge?.ClientCount ?? 0,
                new[] { this.config.Token })), LogLevel.Info));
        helper.ConsoleCommands.Add("pilot_settings", "Open the StardewPilot copilot settings page in the browser.", (_, _) =>
            this.Monitor.Log(WrapperStatus.OpenSettings(this.Monitor), LogLevel.Info));
        helper.Events.GameLoop.DayStarted += (_, _) =>
        {
            if (Context.ScreenId != 0)
                return;
            this.tips.OnDayStarted();
            this.copilotHasFarmer = false;
            this.untouchedSinceWaking = true;
            this.endOfDayStarted = false;
            this.selfPlayBedtimeAttempt = null;
            this.selfPlayBedtimeBrief = null;
            this.runner.DayClosed = false;
            AgentState.SetWaiting(false);
            Campaigns.Observe(this.memory, morning: true);
            this.ObserveNightShipping();
            try { planner.Morning(); }
            catch (Exception ex) { this.Monitor.Log($"Could not update the farm plan: {ex}", LogLevel.Warn); }
            this.morningLetter.Deliver(this.config, this.selfPlay);
            this.HolidayMorning();
            this.dayFacts.StartDay();
            this.death.Reset();
            this.deathNews.Clear();
            this.SnapshotMorning();
            this.otherYouLetter.Deliver(this.config.OtherYou);
            this.whatIfLetter.Deliver(this.config.WhatIf);
            this.selfPlay.OnDayStarted();
            this.timeline.Reset();
            if (this.selfPlay.PlayedToday)
                this.StartTimeline();
            this.scheduler!.OnDayStarted();
            this.PrepareBriefing();
            this.apprentice!.StartDay();
            this.Notify("day_started", new { season = Game1.currentSeason, day = Game1.dayOfMonth, year = Game1.year,
                date = this.selfPlay.Date, selfPlay = this.selfPlay.Enabled });
        };
        helper.Events.GameLoop.TimeChanged += (_, e) =>
        {
            if (Context.ScreenId != 0)
                return;
            this.Monitor.Log($"Time changed to {e.NewTime}.", LogLevel.Trace);
            this.dayFacts.ObserveControl(this.apprentice!.Watcher.ControlNow(),
                Apprentice.Model.Time.Between(e.OldTime, e.NewTime));
            this.tips.OnTimeChanged(e.NewTime);
            Campaigns.Observe(this.memory);
            this.scheduler!.OnTimeChanged();
        };
        helper.Events.GameLoop.DayEnding += (_, _) =>
        {
            if (Context.ScreenId != 0)
                return;
            this.CloseDay();
            this.runner.Stop(JobOutcome.Partial, I18n.Get("stop.day-over"), StopCause.EndOfDay);
            this.timeline.EndDay();
            Campaigns.Observe(this.memory);
            var activity = this.apprentice!.EndDay(out _);
            List<Item> binItems = ShippingBinItems();
            List<ShippedItem> shipping = ShippedItem.Totals(binItems.Select(
                item => ShippedItem.Capture(item, item.Stack, Utility.getSellToStorePriceOfItem(item))));
            this.dayFacts.PassedOut |= Game1.player.timeWentToBed.Value <= 0 && Game1.timeOfDay >= 2600;
            this.dayFacts.EndDay(shipping);
            this.WriteFallbackSummary(activity, shipping.Sum(item => item.Value));
            this.WriteSelfPlayRecord(shipping);
            this.SaveHolidayDay();
            // Saved with the farm, so an unattended run goes on after the game is started again.
            if (this.selfPlay.Enabled)
                Game1.player.modData[SelfPlayFlag] = "1";
            else
                Game1.player.modData.Remove(SelfPlayFlag);
        };
        helper.Events.GameLoop.Saving += (_, _) =>
        {
            if (Context.ScreenId == 0)
            {
                this.ObserveNightShipping();
                this.morningLetter.FinalizeNight(this.selfPlay);
            }
        };
        helper.Events.GameLoop.Saved += (_, _) =>
        {
            if (Context.ScreenId != 0)
                return;
            this.ObserveNightShipping();
            Campaigns.Observe(this.memory, morning: true);
            DailyFacts? facts = this.dayFacts.Commit(Campaigns.ProgressFacts(this.memory, Campaigns.Today - 1));
            if (facts != null)
            {
                this.memory.WriteDayFacts(facts);
                if (this.config.Forecast && this.memory.ReadForecast(facts.Date) is { } forecast)
                    this.memory.WriteForecast(ForecastRules.Finish(forecast, facts,
                        this.memory.ReadSelfPlayRecord(facts.Date)?.Value<bool>("selfPlayAtEnd") == true, this.selfPlay.LastJobDone));
            }
            if (this.memory.Commit() && facts != null)
                this.FinishMorning();
            this.Notify("saved");
        };
        helper.Events.GameLoop.ReturnedToTitle += (_, _) =>
        {
            if (Context.ScreenId != 0)
                return;
            planner.Reset();
            this.runner.Stop(JobOutcome.Failed, I18n.Get("stop.title-screen"), StopCause.Screen);
            this.apprentice!.Watcher.Reset();
            if (this.config.Holiday is { Active: true } holiday)
            {
                this.PersistHoliday(holiday.Status);
                Game1.options.pauseWhenOutOfFocus = holiday.Status.PreviousFocusPause;
            }
            this.config.Holiday = null;
            this.config.EarnedSpendLimit = 0;
            this.holidayTime.Reset();
            this.holidayMail!.ClearRecipient();
            this.memory.Discard();
            this.dayFacts.Reset();
            this.death.Reset();
            this.deathNews.Clear();
            this.timeline.Reset();
            this.farmFilm.Reset();
            this.otherYouLetter.Mail.ClearRecipient();
            this.whatIfLetter.Mail.ClearRecipient();
            this.morningLetter.ClearRecipient();
            this.morningLetter.Invalidate();
            this.selfPlay.Stop(I18n.Get("stop.title-screen"));
            ChatLog.Clear();
            this.pendingTips.Clear();
            this.briefingDue = false;
            this.Notify("returned_to_title");
        };
        helper.Events.Player.InventoryChanged += (_, e) =>
        {
            if (Context.ScreenId != 0)
                return;
            this.tips.OnInventoryChanged(e);
            this.apprentice!.Watcher.OnInventoryChanged(e);
        };
        helper.Events.Player.Warped += (_, e) =>
        {
            if (Context.ScreenId != 0 || !e.IsLocalPlayer)
                return;
            this.apprentice!.Watcher.OnWarped(e);
            this.dayFacts.Visit(e.NewLocation);
            this.farmFilm.OnWarp(this.config.FarmFilm, e.NewLocation);
            this.timeline.Record("warp", map: e.NewLocation.NameOrUniqueName);
        };
        helper.Events.Display.MenuChanged += (_, e) =>
        {
            if (Context.ScreenId != 0 || !this.timeline.IsRecording)
                return;
            if (e.OldMenu is { } closed)
                this.timeline.Record("menu-close", menu: closed.GetType().Name);
            if (e.NewMenu is { } opened)
                this.timeline.Record("menu-open", menu: opened.GetType().Name);
        };
        helper.Events.Input.ButtonPressed += this.OnButtonPressed;
        helper.Events.Display.RenderingStep += (_, e) =>
        {
            if (e.Step == RenderSteps.World_Sorted && Context.ScreenId == 0 && Context.IsWorldReady && !this.farmFilm.Capturing)
                this.planGhosts.Draw(e.SpriteBatch);
        };
        helper.Events.Input.MouseWheelScrolled += (_, _) =>
        {
            if (Context.ScreenId == 0 && Context.IsWorldReady && this.runner!.IsBundleDonationMenuOpen)
                this.TakeControl();
        };
        helper.Events.Display.RenderedHud += (_, e) =>
        {
            if (Context.ScreenId != 0 || this.farmFilm.Capturing)
                return;
            Toast.Draw(e.SpriteBatch);
            this.routines?.DrawLessonLine(e.SpriteBatch);
            this.scheduler?.Draw(e.SpriteBatch);
        };
        helper.Events.Content.LocaleChanged += (_, _) => this.refreshLocale = true;
    }

    private void OnGameLaunched(object? sender, GameLaunchedEventArgs e)
    {
        try
        {
            this.bridge = new BridgeServer(this.config.Port, this.config.Token, this.Monitor);
            this.bridge.ClientCountChanged += AgentState.SetClients;
            this.bridge.Register("initialize", (_, _) => MainThread.Run<object?>(() => new
            {
                protocolVersion = "2025-06-18",
                serverInfo = new { name = "stardewpilot-bridge", version = this.ModManifest.Version.ToString() },
                capabilities = new { tools = new { } },
                gameVersion = Game1.version,
                settings = new
                {
                    gameLanguage = LocalizedContentManager.CurrentLanguageCode.ToString(),
                    tellMeEverything = this.config.TellMeEverything,
                    chattiness = this.config.Chattiness.ToString(),
                    selfPlay = this.selfPlay.Enabled,
                    date = Context.IsWorldReady ? this.selfPlay.Date : null,
                    dayClosed = this.runner!.DayClosed,
                },
            }));
            this.bridge.Register("ping", (_, _) => Task.FromResult<object?>(new { }));
            this.bridge.Register("tools/list", (_, _) => Task.FromResult<object?>(this.tools!.List()));
            this.bridge.Register("tools/call", (p, _) => this.tools!.Call(p));
            this.bridge.Register("chat/agent_message", (p, _) => MainThread.Run<object?>(() =>
            {
                this.ReceiveAgentMessage(p?.Value<string>("text") ?? "", p?.Value<string>("kind") ?? "reply");
                return new { };
            }));
            this.bridge.Register("agent/usage", (p, _) => MainThread.Run<object?>(() =>
            {
                string? date = p?.Value<string>("date") ?? this.selfPlay.Date;
                int requests = Math.Max(0, p?.Value<int?>("requests") ?? 0);
                long tokens = Math.Max(0, p?.Value<long?>("tokens") ?? 0);
                if (Context.IsWorldReady && date != null && this.selfPlay.Date is { } today)
                {
                    if (date == today && this.selfPlay.RecordedDate == null)
                        this.selfPlay.AddUsage(requests, tokens);
                    else if (date == this.selfPlay.RecordedDate || DayRecordRules.IsPriorDate(date, today))
                        this.memory!.AddRecordedUsage(date, requests, tokens);
                    this.HolidayUsage(date, tokens, p?.Value<long?>("startedAt"));
                }
                return new { };
            }));
            this.bridge.Register("selfplay/next", (_, _) => MainThread.Run<object?>(this.SelfPlayNext));
            this.bridge.Register("memory/seed", (_, _) => MainThread.Run<object?>(() => Context.IsWorldReady ? this.DaySeed() : new { }));
            this.bridge.Register("agent/status", (p, _) => MainThread.Run<object?>(() =>
            {
                AgentState.SetBusy(p?.Value<bool?>("busy") ?? false, p?.Value<string>("activity"));
                this.UpdateTimelineThinking();
                return new { };
            }));
            this.bridge.Register("selfplay/waiting", (p, _) => MainThread.Run<object?>(() =>
            {
                bool waiting = p?.Value<bool?>("waiting") ?? false;
                AgentState.SetWaiting(waiting && this.selfPlay.Enabled);
                this.UpdateTimelineThinking();
                if (AgentState.Waiting)
                {
                    this.selfPlay.Count("waited-for-player");
                    Game1.addHUDMessage(new HUDMessage(I18n.Get("selfplay.waiting", new { key = this.config.ChatKey })) { noIcon = true });
                }
                // Unattended, nobody will answer: the agent goes on by itself after this many seconds.
                return new { waiting = AgentState.Waiting, timeoutSeconds = this.config.IsUnattended ? Math.Max(10, this.config.SelfPlay.WaitForPlayerSeconds) : 0 };
            }));
            this.bridge.Register("selfplay/event", (p, _) => MainThread.Run<object?>(() =>
            {
                string kind = p?.Value<string>("kind") ?? "";
                if (kind.Length is > 0 and < 40)
                    this.selfPlay.Count(kind);
                // Nothing useful to do: unattended, rest two game hours with the clock running instead of switching off.
                if (kind == "idle" && this.config.IsUnattended && this.selfPlay.Enabled)
                {
                    this.selfPlay.RestUntil = Math.Min(Game1.timeOfDay + 200, this.config.Autopilot.StopWorkAt);
                    this.Monitor.Log($"Unattended: nothing to do, self-play rests until {StateTools.FormatTime(this.selfPlay.RestUntil)}.", LogLevel.Info);
                    return new { rest = true, until = StateTools.FormatTime(this.selfPlay.RestUntil) };
                }
                return new { rest = false };
            }));
            this.bridge.Start();

            ConnectionFile.Write(this.bridge.Url, this.config.Port, this.config.Token, Game1.version, this.ModManifest.Version.ToString());
            this.Monitor.Log($"Bridge listening on {this.bridge.Url.Replace("ws://", "").TrimEnd('/')}. Connection details: {ConnectionFile.FilePath}", LogLevel.Info);
            if (this.config.Launcher.Enabled)
            {
                this.launcher = new AgentLauncher(this.Monitor);
                this.launcher.Start(this.config.Launcher, this.Helper.DirectoryPath);
            }
        }
        catch (Exception ex)
        {
            this.Monitor.Log($"Could not start the bridge on port {this.config.Port}: {ex.Message}. Change Port in config.json if another program uses it.", LogLevel.Error);
        }
    }

    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        if (Context.ScreenId != 0)
            return;
        if (this.refreshLocale)
        {
            this.refreshLocale = false;
            // Wait for Stardew's language handlers to finish loading fonts and resetting content.
            ItemRegistry.ResetCache();
            StateTools.ResetNameIndex();
            if (Context.IsWorldReady)
            {
                this.morningLetter!.OnLocaleChanged(this.config);
                this.otherYouLetter!.Mail.OnLocaleChanged();
                this.whatIfLetter!.Mail.OnLocaleChanged();
                this.holidayMail!.OnLocaleChanged();
            }
        }
        MainThread.Drain();
        this.farmhand!.Tick(e.IsMultipleOf(60), this.StartFarmhandWork,
            () => this.SetSelfPlay(false, null), this.SendFarmhandToBed, this.ExitFarmhand,
            reason =>
            {
                if (!this.runner!.IsRunning)
                    return false;
                this.Monitor.Log(reason, LogLevel.Info);
                this.runner.Stop(JobOutcome.Partial, reason, StopCause.Replaced);
                return true;
            });
        this.UpdateTimelineThinking();
        if (Game1.eventUp || Game1.activeClickableMenu != null)
            this.lastBusyScreenTick = Game1.ticks;

        if (Context.IsWorldReady)
        {
            this.farmFilm!.Tick();
            Farmer player = Game1.player;
            this.ObserveDeath(player);
            if (!this.death.Recovering && (player.passedOut || player.FarmerSprite.isPassingOut()))
                this.dayFacts!.PassedOut = true;
            this.ObserveNightShipping();
            bool unattended = this.config.IsUnattended;
            bool othersAsleep = this.selfPlay.Enabled && Context.IsMultiplayer
                && this.GetSelfPlayBedtime(out _) == BedtimeReason.OtherFarmers;
            bool canHandleBedEvent = BedtimeRules.CanHandleBedEvent(this.selfPlay.Enabled, unattended, Game1.timeOfDay, othersAsleep);
            if (!this.death.Recovering)
                this.runner!.Update(waitForBedtimeEvent: this.runner.CurrentJob == "go_to_bed (end of day)" && canHandleBedEvent);
            if (canHandleBedEvent && e.IsMultipleOf(30))
            {
                // A map event may already be on screen when the bed walk becomes due.
                bool bedtimeDue = this.runner!.GoingToBed || (Game1.eventUp && !this.runner.DayClosed && this.runner.Enabled
                    && this.GetSelfPlayBedtime(out _) != null);
                if (unattended || bedtimeDue)
                    this.unattended!.Tick(this.selfPlay, this.runner, unattended, bedtimeDue, othersAsleep, this.death.Recovering);
            }
            if (!this.death.Recovering)
                this.EnforceEndOfDay();
            this.apprentice!.Watcher.Tick();
            this.scheduler!.Tick();
            this.dayFacts!.ObserveControl(this.apprentice.Watcher.ControlNow());
            if (this.config.IsUnattended && e.IsMultipleOf(30))
            {
                if ((this.resumeSelfPlay || this.config.Holiday is { Active: true } && !this.selfPlay.Enabled) && !this.farmhand.IsInvitedGuest && AgentState.Connected && Context.IsPlayerFree)
                {
                    this.resumeSelfPlay = false;
                    this.Monitor.Log("Unattended: turning self-play back on after loading the save.", LogLevel.Info);
                    this.SetSelfPlay(true, null);
                }
            }

            // Single-player: hold the clock while the agent thinks (not while autopilot jobs run). Co-op cannot pause freely.
            // Also while self-play waits for the player's answer: the day should not run out while the question is unread.
            bool hold = this.config.Dev.FreezeTime || this.HolidayHoldsClock(this.HoldsClockForAgent());
            if (hold)
                Game1.gameTimeInterval = 0;

            if (e.IsMultipleOf(20))
            {
                this.tips!.OnUpdate();
                this.FlushOverdueTips();
                if (this.briefingDue && Game1.currentGameTime.TotalGameTime.TotalSeconds > this.briefingDeadline)
                    this.ShowBriefingFallback();
            }
        }

        // Dev: load a save automatically once the title screen is up.
        if (!this.config.Farmhand.AutoJoin && !this.autoLoadDone && this.config.Dev.AutoLoadSave.Length > 0 && Game1.activeClickableMenu is StardewValley.Menus.TitleMenu && e.Ticks > 120)
        {
            this.autoLoadDone = true;
            this.Monitor.Log($"Dev: auto-loading save {this.config.Dev.AutoLoadSave}.", LogLevel.Info);
            SaveGame.Load(this.config.Dev.AutoLoadSave);
            Game1.exitActiveMenu();
        }
    }

    private void StartFarmhandWork(string goal)
    {
        bool changingGoal = this.selfPlay.Enabled;
        this.selfPlay.RestUntil = 0;
        this.SetSelfPlay(true, goal);
        if (changingGoal)
            this.bridge?.Broadcast("chat/user_message", new { text = I18n.Get("farmhand.goal-changed", new { goal }) });
    }

    private bool SendFarmhandToBed()
    {
        if (Game1.player.timeWentToBed.Value > 0 || this.runner!.GoingToBed)
            return true;
        if (this.runner.IsRunning)
            this.runner.Stop(JobOutcome.Partial, I18n.Get("farmhand.dismissing"), StopCause.EndOfDay);
        if (!Context.IsPlayerFree || this.runner.DayClosed || !this.runner.Enabled)
            return false;
        this.StartEndOfDayBed();
        return true;
    }

    private void ExitFarmhand()
    {
        this.launcher?.Dispose();
        this.launcher = null;
        ConnectionFile.Delete();
        GameRunner.instance.Exit();
    }

    /// <summary>Late at night, stop work and go to bed, whatever the plan says. Passing out costs gold.</summary>
    private void EnforceEndOfDay()
    {
        if (this.runner!.DayClosed || !this.runner.Enabled || this.runner.GoingToBed)
            return;
        if (HolidayRules.IsApprovalJob(this.runner.CurrentJob))
            return;
        if (this.selfPlay.Enabled)
        {
            this.EnforceSelfPlayBedtime();
            return;
        }
        if (Game1.timeOfDay < this.config.Autopilot.StopWorkAt)
            return;
        if (!this.runner.IsRunning)
        {
            // A job left the farmer and the player has not moved since. The player can always take over.
            if (this.endOfDayStarted || !this.copilotHasFarmer || !Context.IsPlayerFree || Game1.player.isInBed.Value)
                return;
            this.endOfDayStarted = true;
            this.StartEndOfDayBed();
            return;
        }
        // A routine started by its schedule only stops: nobody asked for it just then, so nobody asked to end the day.
        if (this.scheduler!.ScheduledRunning)
        {
            this.runner.Stop(JobOutcome.Partial, I18n.Get("stop.late"), StopCause.EndOfDay);
            return;
        }
        this.runner.Stop(JobOutcome.Partial, I18n.Get("stop.late-bed"), StopCause.EndOfDay);
        this.endOfDayStarted = true;
        this.StartEndOfDayBed();
    }

    private BedtimeReason? GetSelfPlayBedtime(out bool followingHost)
    {
        Farmer player = Game1.player;
        bool alreadySleeping = player.timeWentToBed.Value > 0 || player.passedOut || player.FarmerSprite.isPassingOut();
        int peers = 0, ready = 0;
        bool hostOnly = false;
        if (Context.IsMultiplayer && !alreadySleeping)
        {
            foreach (Farmer farmer in Game1.getOnlineFarmers())
            {
                if (farmer.UniqueMultiplayerID == player.UniqueMultiplayerID || farmer.IsDedicatedPlayer)
                    continue;
                peers++;
                hostOnly = farmer.UniqueMultiplayerID == Game1.MasterPlayer.UniqueMultiplayerID;
                // Set when sleep is confirmed and reset on cancellation. A farmer may stand on a bed without agreeing to sleep.
                if (farmer.timeWentToBed.Value > 0)
                    ready++;
            }
            // The ready check also includes players who passed out without answering the sleep question.
            if (Game1.netReady.GetNumberRequired("sleep") == peers + 1 && Game1.netReady.GetNumberReady("sleep") == peers)
                ready = peers;
        }
        followingHost = peers == 1 && hostOnly;
        return BedtimeRules.Force(this.selfPlay.Enabled, alreadySleeping, Game1.timeOfDay, this.config.Autopilot.StopWorkAt, peers, ready);
    }

    private void EnforceSelfPlayBedtime()
    {
        int time = Game1.timeOfDay;
        // If the first route failed early, give it another try at the late deadline.
        if (this.selfPlayBedtimeAttempt is { } attempt && (attempt >= BedtimeRules.LatestBedtime || time < BedtimeRules.LatestBedtime))
            return;
        if (Game1.eventUp || Game1.isWarping || Game1.locationRequest != null)
            return;
        if (this.GetSelfPlayBedtime(out bool followingHost) is not { } reason)
            return;

        string message = I18n.Get(reason == BedtimeReason.Late ? "bed.force-late"
            : followingHost ? "bed.force-host" : "bed.force-other-farmers");
        if (this.runner!.CurrentJob is { } job)
        {
            if (!BedtimeRules.ShouldInterrupt(reason, job))
                return;
            string stopped = I18n.Get("bed.stopped-job", new { job, reason = message });
            this.runner.Stop(JobOutcome.Partial, stopped, StopCause.EndOfDay);
            ChatLog.Add(ChatSender.System, stopped);
        }
        if (!Context.IsPlayerFree)
            return;

        this.selfPlayBedtimeAttempt = time;
        this.selfPlayBedtimeBrief = message;
        string kind = reason == BedtimeReason.Late ? "forced-bedtime-late" : "forced-bedtime-coop";
        this.selfPlay.Count(kind);
        this.selfPlay.ActedForPlayer.Add($"{StateTools.FormatTime(time)} {message}");
        this.Monitor.Log(message, LogLevel.Info);
        ChatLog.Add(ChatSender.System, message);
        this.bridge?.Broadcast("tips/warning", new { kind, text = message });
        this.StartEndOfDayBed();
    }

    /// <summary>Walk to bed; if no way home is found, tell the player at once while there is still time before 2am.</summary>
    private void StartEndOfDayBed()
    {
        var macros = new Macros(() => this.config, this.Helper);
        this.runner!.Start("go_to_bed (end of day)", ctx => macros.GoToBed(ctx)).ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully && t.Result.Outcome != JobOutcome.Done)
                _ = MainThread.Run<object?>(() =>
                {
                    string text = I18n.Get("warn.no-way-home", new { why = t.Result.Summary });
                    Game1.addHUDMessage(new HUDMessage(text, HUDMessage.error_type));
                    ChatLog.Add(ChatSender.System, text);
                    return null;
                });
        });
    }

    /// <summary>Movement or tool input from the player cancels the autopilot at once.</summary>
    private bool IsTakeControlInput(SButton button)
    {
        if (Game1.activeClickableMenu != null || Game1.eventUp)
            return false; // typing in the chat, answering a confirmation, or clicking through a cutscene does not count
        if (this.config.Holiday?.Active != true && Game1.ticks - this.lastBusyScreenTick < 90 && button is SButton.MouseLeft or SButton.MouseRight)
            return false; // the last click of a cutscene or dialogue often lands just after it closes
        var o = Game1.options;
        return button is SButton.MouseLeft or SButton.MouseRight
            || o.moveUpButton.Any(k => k.ToSButton() == button) || o.moveDownButton.Any(k => k.ToSButton() == button)
            || o.moveLeftButton.Any(k => k.ToSButton() == button) || o.moveRightButton.Any(k => k.ToSButton() == button)
            || o.useToolButton.Any(k => k.ToSButton() == button) || o.actionButton.Any(k => k.ToSButton() == button)
            || button.IsUseToolButton() || button.IsActionButton()
            || button is SButton.LeftThumbstickUp or SButton.LeftThumbstickDown or SButton.LeftThumbstickLeft or SButton.LeftThumbstickRight
                or SButton.DPadUp or SButton.DPadDown or SButton.DPadLeft or SButton.DPadRight;
    }

    private void OnButtonPressed(object? sender, ButtonPressedEventArgs e)
    {
        if (Context.ScreenId != 0 || !Context.IsWorldReady)
            return;
        this.HolidayInput();
        this.apprentice!.Watcher.OnButtonPressed(e);
        this.scheduler!.OnButtonPressed(e.Button);

        if (e.Button == this.config.PlanGhostsKey && this.planGhosts.Toggle(Game1.currentLocation))
        {
            this.Helper.Input.Suppress(e.Button);
            return;
        }

        if (e.Button == this.config.Routines.StartKey && Game1.activeClickableMenu == null && this.scheduler.OnStartKey())
        {
            this.Helper.Input.Suppress(e.Button);
            return;
        }

        if (e.Button == this.config.SelfPlay.ToggleKey)
        {
            if (this.config.Holiday is { Active: true })
                this.PauseHoliday();
            else if (this.config.Holiday is { Status.State: HolidayState.Paused })
                ChatLog.Add(ChatSender.System, I18n.Get("holiday.paused"));
            else
                this.SetSelfPlay(!this.selfPlay.Enabled, null);
            this.Helper.Input.Suppress(e.Button);
            return;
        }
        if (e.Button == this.config.Autopilot.ToggleKey)
        {
            this.runner!.Enabled = !this.runner.Enabled;
            if (!this.runner.Enabled)
            {
                this.runner.Stop(JobOutcome.Partial, I18n.Get("stop.autopilot-off"), StopCause.Player);
                if (this.config.Holiday?.Active == true)
                    this.PauseHoliday();
                else if (this.selfPlay.Enabled)
                    this.SetSelfPlay(false, null, I18n.Get("stop.autopilot-off"));
            }
            Game1.addHUDMessage(new HUDMessage(I18n.Get(this.runner.Enabled ? "hud.autopilot-on" : "hud.autopilot-off")));
            this.Helper.Input.Suppress(e.Button);
            return;
        }
        if (this.runner!.IsBundleDonationMenuOpen || IsTakeControlInput(e.Button))
        {
            bool wasDriving = this.runner.IsRunning || this.selfPlay.Enabled;
            this.TakeControl();
            if (wasDriving)
                return;
        }

        if (e.Button != this.config.ChatKey)
            return;
        if (Game1.activeClickableMenu is ChatOverlayMenu open)
        {
            open.exitThisMenu();
            this.Helper.Input.Suppress(e.Button);
        }
        else if (Game1.activeClickableMenu == null && Context.IsPlayerFree)
        {
            Game1.activeClickableMenu = new ChatOverlayMenu(this.SendPlayerMessage, () => Campaigns.Build(this.memory!, this.config));
            this.Helper.Input.Suppress(e.Button);
        }
    }

    private void TakeControl()
    {
        this.copilotHasFarmer = false;
        this.untouchedSinceWaking = false;
        AgentState.SetWaiting(false);
        this.runner!.Stop(JobOutcome.Partial, I18n.Get("stop.player"), StopCause.Player, handBackBundleMenu: true);
        if (this.config.Holiday?.Active == true)
            this.PauseHoliday();
        else if (this.selfPlay.Enabled)
            this.SetSelfPlay(false, null, I18n.Get("selfplay.player-took-over", new { key = this.config.SelfPlay.ToggleKey }));
    }

    /// <summary>The player typed in the overlay.</summary>
    private void SendPlayerMessage(string text)
    {
        if (this.farmhand!.Chat(text))
            return;
        if (text.Trim().Equals("/settings", StringComparison.OrdinalIgnoreCase))
        {
            ChatLog.Add(ChatSender.System, WrapperStatus.OpenSettings(this.Monitor));
            return;
        }
        if (System.Text.RegularExpressions.Regex.IsMatch(text.Trim(), @"^/forget\s+habits$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            int removed = this.apprentice!.Forget();
            ChatLog.Add(ChatSender.System, I18n.Get(this.config.Apprentice.Enabled ? "apprentice.forgot" : "apprentice.forgot-off", new { days = removed }));
            return;
        }
        ChatLog.Add(ChatSender.Player, text);
        if (!AgentState.Connected)
        {
            ChatLog.Add(ChatSender.System, WrapperStatus.NotConnectedHint());
            return;
        }
        this.bridge?.Broadcast("chat/user_message", new { text, learnedRoutineOffer = this.morningLetter?.ReadLearnedOfferName() });
    }

    private void ReceiveAgentMessage(string text, string kind)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;
        text = PlainText(text);
        if (kind == "briefing")
        {
            this.Monitor.Log($"Morning briefing from the agent: {text}", LogLevel.Debug);
            if (this.briefingDue)
            {
                this.briefingDue = false;
                this.memory?.MarkBriefingShown();
                this.apprentice?.BriefingShown(this.selfPlay.Enabled);
            }
            ChatLog.Add(ChatSender.Tip, text);
        }
        else if (kind == "tip")
        {
            if (this.pendingTips.Count > 0)
                this.pendingTips.Dequeue();
            ChatLog.Add(ChatSender.Tip, text);
        }
        else
        {
            ChatLog.Add(ChatSender.Agent, text);
        }
    }

    /// <summary>The game's fonts have no bold or headings: drop markdown markers the model may use.</summary>
    private static string PlainText(string text)
    {
        text = System.Text.RegularExpressions.Regex.Replace(text, @"(\*\*|__|`)", "");
        // The game's fonts lack typographic dashes and quotes; they would show as other glyphs.
        text = text.Replace('\u2013', '-').Replace('\u2014', '-').Replace('\u2018', '\'').Replace('\u2019', '\'').Replace('\u201C', '"').Replace('\u201D', '"').Replace('\u2026', '.');
        text = System.Text.RegularExpressions.Regex.Replace(text, @"^#{1,6}\s*", "", System.Text.RegularExpressions.RegexOptions.Multiline);
        return text;
    }

    private void DeliverTip(TipTrigger tip)
    {
        this.Monitor.Log($"Tip '{tip.Kind}' (agent connected: {AgentState.Connected}).", LogLevel.Debug);
        if (AgentState.Connected && this.bridge != null)
        {
            this.pendingTips.Enqueue((tip, Game1.currentGameTime.TotalGameTime.TotalSeconds + TipWaitSeconds));
            this.bridge.Broadcast("tips/trigger", new
            {
                kind = tip.Kind,
                important = tip.Important,
                facts = tip.Facts,
                fallback = tip.Fallback,
                gameLanguage = LocalizedContentManager.CurrentLanguageCode.ToString(),
            });
        }
        else
        {
            ChatLog.Add(ChatSender.Tip, tip.Fallback);
        }
    }

    /// <summary>If the agent did not word a tip in time, show the fixed text.</summary>
    private void FlushOverdueTips()
    {
        double now = Game1.currentGameTime.TotalGameTime.TotalSeconds;
        while (this.pendingTips.Count > 0 && this.pendingTips.Peek().deadline < now)
            ChatLog.Add(ChatSender.Tip, this.pendingTips.Dequeue().tip.Fallback);
    }

    private void ShowWarning(string kind, string text)
    {
        this.Monitor.Log($"Warning '{kind}': {text}", LogLevel.Debug);
        ChatLog.Add(ChatSender.Warning, text);
        Game1.playSound("cancel");
        this.bridge?.Broadcast("tips/warning", new { kind, text });
    }

    /// <summary>At day start: decide whether today's briefing is due, and show the fixed text at once if no agent can word it.</summary>
    private void PrepareBriefing()
    {
        this.briefingDue = false;
        if (this.memory == null || !TipEngine.BriefingOn(this.config) || this.memory.BriefingShownToday())
            return;
        if (!AgentState.Connected)
        {
            this.ShowBriefingFallback();
            return;
        }
        // The agent starts a fresh session for the new day and asks for the day's seed; the briefing travels with it.
        this.briefingDue = true;
        this.briefingDeadline = Game1.currentGameTime.TotalGameTime.TotalSeconds + BriefingWaitSeconds;
    }

    /// <summary>The briefing as the mod's own fixed text, when no agent words it in time.</summary>
    private void ShowBriefingFallback()
    {
        this.briefingDue = false;
        if (this.memory == null || !Context.IsWorldReady)
            return;
        var (_, lines) = DayBriefing.Build(this.memory, this.config, this.apprentice!, this.Monitor, morning: true, selfPlay: this.selfPlay.Enabled);
        this.memory.MarkBriefingShown();
        this.apprentice?.BriefingShown(this.selfPlay.Enabled);
        this.Monitor.Log($"Morning briefing shown as fixed text: {string.Join(" | ", lines)}", LogLevel.Debug);
        ChatLog.Add(ChatSender.Tip, I18n.Get("briefing.good-morning") + " " + string.Join("\n", lines));
    }

    /// <summary>The first message of the agent's day session: memory, and today's briefing when it is due.</summary>
    private object DaySeed()
    {
        CampaignView[] campaigns = Campaigns.Build(this.memory!, this.config);
        JObject seed = JObject.FromObject(MemoryTools.Snapshot(this.memory!, this.selfPlay, this.config, this.apprentice!.SeedLines(),
            this.routines!.SeedNames(), campaigns, includesBriefing: this.briefingDue));
        if (seed["forecast"]?.Type == JTokenType.Null)
            seed.Remove("forecast");
        if (seed["lessonScorecard"]?.Type == JTokenType.Null)
            seed.Remove("lessonScorecard");
        if (Campaigns.Today > 1 && this.memory!.ReadSelfPlayRecord(DayRecordRules.DateKey(Campaigns.Today - 1))?["pendingDeathNews"]
            ?.ToObject<DeathLoss[]>() is { Length: > 0 } losses)
            seed["deathLosses"] = JArray.FromObject(losses.Select(loss => loss.Line()));
        if (this.briefingDue)
        {
            var (facts, lines) = DayBriefing.Build(this.memory!, this.config, this.apprentice!, this.Monitor, morning: true, selfPlay: this.selfPlay.Enabled, campaignFacts: campaigns);
            seed["briefing"] = JObject.FromObject(new
            {
                facts,
                fallback = string.Join("\n", lines),
                gameLanguage = LocalizedContentManager.CurrentLanguageCode.ToString(),
            });
            // In self-play the agent plans the day from these facts instead of writing a chat message.
            if (this.selfPlay.Enabled)
            {
                this.briefingDue = false;
                this.memory!.MarkBriefingShown();
            }
            else
            {
                this.briefingDeadline = Game1.currentGameTime.TotalGameTime.TotalSeconds + BriefingWaitSeconds;
            }
        }
        return seed;
    }

    /// <summary>Start or stop self-play, from the hotkey or the agent.</summary>
    private void SetSelfPlay(bool enabled, string? goal, string? reason = null)
    {
        if (enabled && this.farmhand!.Leaving)
            return;
        if (goal is { Length: > 0 } && this.config.Holiday?.Active != true)
            this.memory!.WriteGoal(goal);
        if (enabled)
        {
            if (!this.runner!.Enabled)
            {
                ChatLog.Add(ChatSender.System, I18n.Get("selfplay.needs-autopilot", new { key = this.config.Autopilot.ToggleKey }));
                return;
            }
            if (!AgentState.Connected)
            {
                ChatLog.Add(ChatSender.System, I18n.Get("selfplay.needs-copilot", new { hint = WrapperStatus.NotConnectedHint() }));
                return;
            }
            this.selfPlay.Start();
            this.StartTimeline();
            string g = this.memory!.EffectiveGoal(this.config);
            ChatLog.Add(ChatSender.System, I18n.Get("selfplay.on", new { goal = g.Length > 0 ? g : I18n.Get("selfplay.default-goal"), key = this.config.SelfPlay.ToggleKey }));
        }
        else if (this.selfPlay.Enabled)
        {
            this.selfPlay.Stop(reason ?? I18n.Get("selfplay.stopped"));
            ChatLog.Add(ChatSender.System, (I18n.Get("selfplay.off") + " " + reason).Trim());
        }
        this.bridge?.Broadcast("selfplay/changed", new { enabled = this.selfPlay.Enabled, goal = this.memory!.EffectiveGoal(this.config), reason });
    }

    private void ObserveDeath(Farmer player)
    {
        if (Game1.killScreen)
        {
            int? floor = (Game1.currentLocation as MineShaft)?.mineLevel;
            if (this.death.Start(player.Money, floor, player.itemsLostLastDeath))
            {
                this.dayFacts!.Deaths++;
                if (this.runner!.CurrentJob == ExpeditionRules.Job)
                    Mining.BlockMiningToday();
                this.runner.Stop(JobOutcome.Partial, I18n.Get("death.interrupted"), StopCause.Screen);
            }
            return;
        }
        if (!this.death.Recovering)
            return;
        if (Game1.activeClickableMenu is ItemListMenu && Game1.eventUp
            || Game1.dialogueUp && Game1.CurrentEvent?.GetCurrentCommand()?.Split(' ')[0] is "mineDeath" or "hospitalDeath")
            this.death.SawPenalty();
        if (Game1.eventUp || Game1.activeClickableMenu != null || Game1.fadeToBlack || Navigation.WarpInProgress())
            return;
        if (this.death.Finish(player.Money, player.itemsLostLastDeath, item => new LostItem(item.DisplayName, item.Stack)) is { } loss)
        {
            this.selfPlay.Choices.Add(new DeathChoice(loss));
            this.deathNews.Add(loss);
            this.selfPlay.Count("death");
        }
    }

    /// <summary>Asked by the agent before each self-play step: may it continue now?</summary>
    private object SelfPlayNext()
    {
        if (!Context.IsWorldReady)
            return new { go = false, reason = "No save is loaded." };
        if (!this.selfPlay.Enabled)
            return new { go = false, reason = this.selfPlay.StopReason };
        if (this.runner!.DayClosed || this.runner.GoingToBed)
            return new { go = false, dayOver = true, reason = this.selfPlayBedtimeBrief ?? I18n.Get("stop.day-over") };
        if (this.selfPlay.BudgetExhausted(this.config))
        {
            // Self-play stays on and rests for the rest of the day: the farmer still goes to bed at the stop time,
            // and tomorrow (a new budget) it goes on by itself.
            if (!this.selfPlay.BudgetRest)
            {
                this.selfPlay.BudgetRest = true;
                this.selfPlay.Count("budget-rest");
                ChatLog.Add(ChatSender.System, I18n.Get("selfplay.budget", new { count = this.selfPlay.RequestsToday }) + " " + I18n.Get("selfplay.budget-rest", new { key = this.config.SelfPlay.ToggleKey }));
            }
            return new { go = false, wait = true, waitSeconds = 30 };
        }
        if (this.death.Recovering || this.runner!.IsRunning || !Context.IsPlayerFree || Game1.activeClickableMenu != null || Game1.timeOfDay >= this.config.Autopilot.StopWorkAt)
            return new { go = false, wait = true, waitSeconds = 3 };
        if (Game1.timeOfDay < this.selfPlay.RestUntil)
            return new { go = false, wait = true, waitSeconds = 10 };
        Farmer p = Game1.player;
        string festival = Navigation.FestivalToday() is { } fest
            ? Navigation.ClosedForFestival(fest.place)
                ? $" Today is a festival day: {Game1.getLocationFromName(fest.place)?.DisplayName ?? fest.place} is closed for the festival until {StateTools.FormatTime(Game1.timeOfDay < fest.start ? fest.start : fest.end)}; do not walk there or through it before then (that is not a blocked path, and not a lesson about the map)."
                : $" Today's festival is on in {Game1.getLocationFromName(fest.place)?.DisplayName ?? fest.place} until {StateTools.FormatTime(fest.end)}."
            : "";
        string? upgrade = BackpackAdvice.Suggest(this.memory!, this.config);
        string losses = this.deathNews.Count > 0 ? " " + string.Join(" ", this.deathNews.Select(loss => loss.Line())) : "";
        this.deathNews.Clear();
        return new
        {
            go = true,
            brief = $"{StateTools.FormatTime(Game1.timeOfDay)}, {Game1.currentSeason} {Game1.dayOfMonth}, energy {(int)p.Stamina}/{p.MaxStamina}, {p.Money}g, {I18n.Get("selfplay.free-slots", new { count = p.Items.Take(p.MaxItems).Count(i => i == null) })}, at {p.currentLocation.DisplayName}.{festival}"
                + (upgrade == null ? "" : " " + upgrade) + losses,
            requestsLeft = this.config.SelfPlay.DailyRequestBudget > 0 ? this.config.SelfPlay.DailyRequestBudget - this.selfPlay.RequestsToday : (int?)null,
        };
    }

    private void CloseDay()
    {
        if (this.runner!.DayClosed)
            return;
        this.runner.DayClosed = true;
        this.Notify("day_ending");
    }

    private int EarliestBedTime()
    {
        bool winter = Game1.season == Season.Winter;
        bool farmNeedsWater = winter && Game1.getFarm().terrainFeatures.Values.Any(feature =>
            feature is HoeDirt { crop: { } crop } dirt && !crop.dead.Value && dirt.needsWatering() && !dirt.isWatered());
        return DayRecordRules.EarliestBed(this.config.SelfPlay.EarliestBedTime, winter, farmNeedsWater);
    }

    private string? TooEarlyForBed()
    {
        if (!this.selfPlay.Enabled)
            return null;
        Farmer player = Game1.player;
        int earliest = this.EarliestBedTime();
        if (!DayRecordRules.RefuseBed(Game1.timeOfDay, earliest, player.Stamina, player.MaxStamina, this.selfPlay.Events.GetValueOrDefault("bed-refused")))
            return null;
        this.selfPlay.Count("bed-refused");
        return I18n.Get("fail.bed-too-early", new
        {
            now = StateTools.FormatTime(Game1.timeOfDay),
            earliest = StateTools.FormatTime(earliest),
            energy = (int)player.Stamina,
            max = player.MaxStamina,
        });
    }

    private void ObserveNightShipping()
    {
        if (this.dayFacts!.AwaitingShipping || this.selfPlay.RecordedDate != null)
            this.dayFacts.ObserveShipping(this.morningLetter!.ObserveShipping());
    }

    private void SnapshotMorning()
    {
        if (Context.IsMultiplayer || Context.IsSplitScreen || Constants.CurrentSavePath is not { } save)
            return;
        try
        {
            string date = MemoryStore.DateKey();
            if (!this.config.OtherYou.Enabled && (!this.config.WhatIf || WhatIfQuestion.PendingDate(this.memory!.FarmFolder) != date))
                return;
            MorningSnapshots.Copy(this.memory!.MorningsFolder, save, this.memory.FarmFolder, date,
                FormattableString.Invariant($"{Game1.player.UniqueMultiplayerID}"), Game1.player.Money);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this.Monitor.Log($"Could not keep the morning snapshot: {ex.Message}", LogLevel.Warn);
        }
    }

    private void FinishMorning()
    {
        if (Context.IsMultiplayer || Context.IsSplitScreen || Constants.SaveFolderName is not { } folder)
            return;
        try
        {
            MorningSnapshots.Finish(this.memory!.MorningsFolder, folder, this.memory.FarmFolder, this.config.OtherYou.Enabled);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this.Monitor.Log($"Could not finish the morning snapshot: {ex.Message}", LogLevel.Warn);
        }
    }

    private void StartTimeline()
    {
        if (this.runner!.DayClosed || this.timeline!.IsRecording || this.selfPlay.Date is not { } date)
            return;
        this.timeline.Start(this.memory!.TimelinePath(date));
        this.UpdateTimelineThinking();
        if (Game1.activeClickableMenu is { } menu)
            this.timeline.Record("menu-open", menu: menu.GetType().Name);
    }

    private bool HoldsClockForAgent() =>
        SelfPlayTimeline.HoldsClock(this.config.PauseWhileThinking, Context.IsMultiplayer,
            AgentState.Busy, AgentState.Waiting, this.selfPlay.Enabled, this.runner!.IsRunning);

    private void UpdateTimelineThinking(DateTime? real = null) =>
        this.timeline!.Think(this.HoldsClockForAgent(), real);

    /// <summary>One file per self-played day (memory folder, selfplay/DATE.json), saved with the game: how the day went.</summary>
    private void WriteSelfPlayRecord(List<ShippedItem> shipping)
    {
        if (this.memory == null || (!this.selfPlay.PlayedToday && this.dayFacts!.Deaths == 0))
            return;
        Farmer player = Game1.player;
        int? bedTime = player.timeWentToBed.Value > 0 ? player.timeWentToBed.Value : null;
        var earlyBed = bedTime is { } time && time < this.EarliestBedTime()
            && this.selfPlay.WentToBedAfterRefusals
            ? new { time, energyLeft = (int)player.Stamina }
            : null;
        if (earlyBed != null)
        {
            this.selfPlay.Count("early-bed");
            this.selfPlay.Troubles.Add(new TroubleEntry
            {
                Date = MemoryStore.DateKey(),
                Time = StateTools.FormatTime(earlyBed.time),
                Job = "go_to_bed",
                Summary = $"Went to bed with {earlyBed.energyLeft} energy remaining.",
                EarlyBed = true,
            });
        }
        var record = new
        {
            date = MemoryStore.DateKey(),
            collapsed = this.dayFacts!.PassedOut,
            deaths = this.dayFacts.Deaths,
            pendingDeathNews = this.deathNews.Count > 0 ? this.deathNews : null,
            bedTime,
            earlyBed,
            earlyBeds = earlyBed == null ? 0 : 1,
            selfPlayJobs = this.selfPlay.JobsToday,
            gatheringJobs = this.selfPlay.GatheringJobs,
            fullBackpackStops = this.selfPlay.FullBackpackStops,
            choices = this.selfPlay.Choices,
            bought = BoughtItem.Totals(this.selfPlay.Purchases),
            shipped = ShippedItem.Totals(this.selfPlay.Shipments),
            letter = this.selfPlay.Letter,
            shippingTally = shipping,
            unattended = this.config.IsUnattended,
            selfPlayAtEnd = this.selfPlay.Enabled,
            stopReason = this.selfPlay.Enabled ? null : this.selfPlay.StopReason,
            money = Game1.player.Money,
            earnedBeforeShipping = Game1.player.Money - this.selfPlay.MoneyAtDayStart,
            inShippingBin = shipping.Sum(item => item.Value),
            requests = this.selfPlay.RequestsToday,
            tokens = this.selfPlay.TokensToday,
            realMinutes = this.selfPlay.RealMinutesToday,
            energyLeft = (int)Game1.player.Stamina,
            events = this.selfPlay.Events,
            troubles = this.selfPlay.Troubles,
            actedForPlayer = this.selfPlay.ActedForPlayer,
            jobs = this.selfPlay.JobLog,
            routineRuns = this.selfPlay.RoutineRuns,
            jobEntries = JArray.FromObject(this.selfPlay.JobEntries.Entries, JobEntrySerializer),
            jobEntriesDropped = this.selfPlay.JobEntries.Dropped,
        };
        this.memory.WriteSelfPlayRecord(record.date, Newtonsoft.Json.JsonConvert.SerializeObject(record, Newtonsoft.Json.Formatting.Indented));
        this.selfPlay.MarkRecorded(record.date);
    }

    /// <summary>
    /// If the agent did not summarise the day, keep a plain record so tomorrow (and the morning briefing) still has one.
    /// Written on every day, also when the player played the whole day by hand.
    /// </summary>
    private void WriteFallbackSummary(List<string> activity, int shipped)
    {
        if (this.memory == null)
            return;
        if (this.memory.TodaySummary.Length > 0)
        {
            // The agent wrote the summary: add what the watcher saw.
            if (activity.Count > 0)
                this.memory.AppendToSummary(string.Join("\n", activity));
            return;
        }
        int earned = Game1.player.Money - this.selfPlay.MoneyAtDayStart;
        string text = "(Written automatically: the agent did not write a summary.)\n"
            + $"Money: {Game1.player.Money}g ({(earned >= 0 ? "+" : "")}{earned}g today, before shipping).\n"
            + $"In the shipping bin tonight: {shipped}g.\n"
            + (this.selfPlay.JobLog.Count > 0
                ? $"Autopilot jobs:\n- {string.Join("\n- ", this.selfPlay.JobLog)}"
                : "No autopilot jobs: the player played the day by hand.")
            + (activity.Count > 0 ? "\n" + string.Join("\n", activity) : "");
        this.memory.WriteSummary(text);
    }

    private static List<Item> ShippingBinItems()
    {
        var items = Game1.getFarm().getShippingBin(Game1.player).Where(i => i != null).ToList();
        Utility.ForEachLocation(loc =>
        {
            foreach (StardewValley.Object obj in loc.objects.Values)
            {
                if (obj is StardewValley.Objects.Chest { SpecialChestType: StardewValley.Objects.Chest.SpecialChestTypes.MiniShippingBin } bin)
                    items.AddRange(bin.GetItemsForPlayer(Game1.player.UniqueMultiplayerID).Where(i => i != null));
            }
            return true;
        });
        return items;
    }

    /// <summary>Tell connected agents that something happened in the game.</summary>
    private void Notify(string type, object? data = null) =>
        this.bridge?.Broadcast("notifications/game_event", new { type, data });

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this.farmhand?.Dispose();
            this.launcher?.Dispose();
            this.bridge?.Dispose();
            ConnectionFile.Delete();
        }
        base.Dispose(disposing);
    }
}
