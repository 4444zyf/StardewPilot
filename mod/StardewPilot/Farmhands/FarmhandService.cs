using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewPilot.Autopilot;
using StardewPilot.Guide;
using StardewPilot.Platform;
using StardewPilot.Tools;
using StardewValley;
using StardewValley.Locations;

namespace StardewPilot.Farmhands;

internal sealed class FarmhandService : IDisposable
{
    private const string Channel = "Farmhand/";
    private readonly IModHelper helper;
    private readonly IMonitor monitor;
    private readonly string modId;
    private readonly ModConfig config;
    private readonly GuestJoin join;
    private readonly GuestProcess process = new();
    private readonly Guid guestSession = Guid.TryParse(Environment.GetEnvironmentVariable(GuestCommand.SessionVariable), out Guid session) ? session : Guid.Empty;
    private readonly DateTime startupDeadline = DateTime.UtcNow.AddSeconds(150);
    private Guid launchSession;
    private long? guestId;
    private string? goal;
    private string? pendingGoal;
    private DateTime deadline;
    private DateTime nextHello;
    private bool dismissing;
    private DateTime? leaveBy;
    private bool exiting;
    private bool bedRequested;
    private bool stoppedForDismissal;
    private bool guestGoalReceived;
    private string? guestGoal;
    private FarmhandPermissions? lastPermissions;
    public bool IsInvitedGuest => this.guestSession != Guid.Empty;
    public bool Leaving => this.leaveBy != null;

    public FarmhandService(IModHelper helper, IMonitor monitor, string modId, ModConfig config)
    {
        this.helper = helper;
        this.monitor = monitor;
        this.modId = modId;
        this.config = config;
        this.join = new(helper, monitor, config.Farmhand);
        this.Claims = new(this.SendClaim, () => this.guestId, () => this.IsInvitedGuest);
        if (this.IsInvitedGuest)
            this.config.InvitedFarmhandPermissions = FarmhandPermissions.Deny;
        helper.Events.Multiplayer.ModMessageReceived += this.OnMessage;
        helper.Events.Multiplayer.PeerDisconnected += (_, e) =>
        {
            if (Context.ScreenId != 0)
                return;
            this.Claims.ReleaseFarmer(e.Peer.PlayerID);
            if (e.Peer.PlayerID == this.guestId)
            {
                this.guestId = null;
                this.deadline = DateTime.UtcNow.AddSeconds(12);
            }
            if (this.IsInvitedGuest && e.Peer.IsHost)
                this.leaveBy = DateTime.UtcNow;
        };
        helper.Events.GameLoop.DayStarted += (_, _) =>
        {
            if (Context.ScreenId == 0 && this.IsInvitedGuest && this.Leaving)
                this.leaveBy = DateTime.UtcNow;
        };
        helper.Events.GameLoop.ReturnedToTitle += (_, _) =>
        {
            if (Context.ScreenId != 0)
                return;
            this.Claims.Clear();
            if (this.launchSession != Guid.Empty)
                this.ResetProcess();
            if (this.IsInvitedGuest)
                this.leaveBy = DateTime.UtcNow;
        };
    }

    public ClaimCoordinator Claims { get; }

    public void Register(ToolRegistry tools)
    {
        tools.Add(new ToolDef
        {
            Name = "invite_farmhand", Description = I18n.Get("farmhand.tool-invite"), ReadOnly = false,
            InputSchema = Schema.Object(("goal", Schema.String(I18n.Get("farmhand.arg-goal")), false)),
            Handler = args => this.Invite(args.Str("goal")),
        });
        tools.Add(new ToolDef
        {
            Name = "farmhand_goal", Description = I18n.Get("farmhand.tool-goal"), ReadOnly = false,
            InputSchema = Schema.Object(("goal", Schema.String(I18n.Get("farmhand.arg-goal")), true)),
            Handler = args => this.SetGoal(args.Str("goal")),
        });
        tools.Add(new ToolDef
        {
            Name = "dismiss_farmhand", Description = I18n.Get("farmhand.tool-dismiss"), ReadOnly = false,
            Handler = _ => this.Dismiss(),
        });
    }

    public bool Chat(string input)
    {
        string[] parts = input.Trim().Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return false;
        string command = parts[0].ToLowerInvariant();
        if (command is not ("/invite_farmhand" or "/farmhand_goal" or "/dismiss_farmhand"))
            return false;
        ChatLog.Add(ChatSender.Player, input);
        string? text = parts.Length == 2 ? parts[1] : null;
        string result;
        try
        {
            result = command switch
            {
                "/invite_farmhand" => this.Invite(text),
                "/farmhand_goal" => this.SetGoal(text),
                _ => this.Dismiss(),
            };
        }
        catch (ToolError ex) { result = ex.Message; }
        ChatLog.Add(ChatSender.System, result);
        return true;
    }

    private static void RequireHost()
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || !Context.IsMultiplayer || Game1.server == null
            || Game1.server.IsLocalMultiplayerInitiatedServer() || !Game1.options.enableServer)
            throw new ToolError(I18n.Get("farmhand.host-required"));
    }

    private string Invite(string? text)
    {
        RequireHost();
        string work = text == null ? I18n.Get("farmhand.default-goal")
            : FarmhandGoal.ParseText(text) ?? throw new ToolError(I18n.Get("farmhand.bad-goal"));
        if (this.process.Running)
            throw new ToolError(I18n.Get("farmhand.already-running"));
        var cfg = this.config.Farmhand;
        var slots = Game1.getAllFarmhands()
            .Where(farmer => !farmer.isActive()
                && Game1.getLocationFromName(farmer.homeLocation.Value) is Cabin cabin && !cabin.isInventoryOpen())
            .Select(farmer => new FarmhandSlot(farmer.Name, farmer.isCustomized.Value,
                !Game1.options.enableFarmhandCreation && !farmer.isCustomized.Value, !string.IsNullOrEmpty(farmer.userID.Value)))
            .ToArray();
        if (FarmhandSlots.Choose(slots, cfg.Farmer) < 0)
            throw new ToolError(I18n.Get("farmhand.no-cabin"));
        if (!OperatingSystem.IsLinux())
            throw new ToolError(I18n.Get("farmhand.linux-only"));
        if (string.IsNullOrWhiteSpace(cfg.GuestGameDir) || string.IsNullOrWhiteSpace(cfg.GuestConfigDir)
            || this.config.Port is <= 0 or >= 65535)
            throw new ToolError(I18n.Get("farmhand.config-required"));

        this.ResetProcess();
        try
        {
            string gameDir = Path.GetFullPath(cfg.GuestGameDir);
            string configDir = Path.GetFullPath(cfg.GuestConfigDir);
            string modDir = Path.Combine(gameDir, "Mods", "StardewPilot");
            string guestConfig = Path.Combine(modDir, "config.json");
            if (!File.Exists(Path.Combine(gameDir, "StardewModdingAPI")) || !File.Exists(Path.Combine(modDir, "StardewPilot.dll"))
                || Path.GetFullPath(this.helper.DirectoryPath) == modDir
                || Path.GetFullPath(Path.Combine(configDir, "StardewPilot")) == Path.GetFullPath(ConfigFolder.Path))
                throw new ToolError(I18n.Get("farmhand.config-required"));

            var settings = File.Exists(guestConfig) ? JObject.Parse(File.ReadAllText(guestConfig)) : new JObject();
            settings["Port"] = this.config.Port + 1;
            settings["Token"] = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
            settings["Farmhand"] = new JObject { ["AutoJoin"] = true, ["Host"] = "127.0.0.1", ["Farmer"] = cfg.Farmer };
            Section("Dev")["AutoLoadSave"] = "";
            Section("Dev")["FreezeTime"] = false;
            Section("Launcher")["Enabled"] = true;
            Section("SelfPlay")["Unattended"] = true;
            Section("OtherYou")["Enabled"] = false;
            Section("Routines")["StartThemselves"] = false;
            settings["MorningBriefing"] = false;
            Directory.CreateDirectory(configDir);
            string temp = guestConfig + ".farmhand-" + Guid.NewGuid().ToString("N");
            try
            {
                PrivateFile.Write(temp, settings.ToString(Formatting.Indented));
                File.Move(temp, guestConfig, overwrite: true);
            }
            finally { File.Delete(temp); }

            this.launchSession = Guid.NewGuid();
            this.goal = work;
            this.deadline = DateTime.UtcNow.AddSeconds(150);
            this.process.Start(GuestCommand.Build(gameDir, configDir, cfg.Display, this.launchSession,
                Environment.ProcessId, Environment.GetEnvironmentVariables().Cast<DictionaryEntry>()
                    .Select(entry => new KeyValuePair<string, string?>((string)entry.Key, entry.Value as string))));

            JObject Section(string name)
            {
                if (settings[name] is JObject existing)
                    return existing;
                var section = new JObject();
                settings[name] = section;
                return section;
            }
        }
        catch (Exception ex) when (ex is not ToolError)
        {
            this.ResetProcess();
            this.monitor.Log(ex.GetType().Name, LogLevel.Trace);
            throw new ToolError(I18n.Get("farmhand.launch-failed"));
        }
        return I18n.Get("farmhand.launching");
    }

    private string SetGoal(string? text)
    {
        RequireHost();
        if (!this.process.Running || this.dismissing)
            throw new ToolError(I18n.Get("farmhand.not-running"));
        this.goal = FarmhandGoal.ParseText(text) ?? throw new ToolError(I18n.Get("farmhand.bad-goal"));
        this.SendGoal();
        return I18n.Get("farmhand.goal-assigned");
    }

    private string Dismiss()
    {
        RequireHost();
        if (!this.process.Running)
            throw new ToolError(I18n.Get("farmhand.not-running"));
        if (!this.dismissing)
        {
            this.dismissing = true;
            this.deadline = DateTime.UtcNow.AddSeconds(50);
            if (this.guestId is long guest)
                this.Send("leave", this.launchSession, guest);
            else
                this.ResetProcess();
        }
        return I18n.Get("farmhand.dismissing");
    }

    public void Tick(bool oncePerSecond, Action<string> startPlaying, Action stopPlaying, Func<bool> sendToBed, Action exitGame, Func<string, bool>? stopJob = null)
    {
        var now = DateTime.UtcNow;
        this.join.Tick(now);
        if (oncePerSecond)
        {
            this.Claims.Tick(now);
            if (this.launchSession != Guid.Empty)
            {
                if (!this.process.Running)
                {
                    this.Status(this.dismissing ? "farmhand.dismissed" : "farmhand.exited");
                    this.ResetProcess();
                }
                else if ((this.dismissing || this.guestId == null) && now >= this.deadline)
                {
                    this.Status(this.dismissing ? "farmhand.dismissed" : "farmhand.join-failed");
                    this.ResetProcess();
                }
                else if (this.guestId != null && !this.dismissing && this.HostPermissions() != this.lastPermissions)
                {
                    this.SendGoal();
                }
            }
            if (this.IsInvitedGuest && (this.join.Failed || !ParentAlive()
                || (!this.guestGoalReceived && now >= this.startupDeadline)))
                this.leaveBy = now;
        }

        if (!this.IsInvitedGuest || this.exiting)
            return;
        if (this.leaveBy is { } leave)
        {
            if (now >= leave || !Context.IsWorldReady || !Context.IsMultiplayer)
            {
                this.exiting = true;
                if (Context.IsWorldReady)
                    Game1.ExitToTitle(exitGame);
                else
                    exitGame();
            }
            else if (Game1.player.timeWentToBed.Value > 0 && !Game1.newDay)
            {
                // The host can end the day after this guest disconnects, or with it still in the ready check.
                this.leaveBy = now;
            }
            else if (!this.bedRequested)
            {
                if (!this.stoppedForDismissal)
                {
                    stopPlaying();
                    this.stoppedForDismissal = true;
                }
                this.bedRequested = sendToBed();
            }
            return;
        }

        if (!Context.IsWorldReady || Context.IsMainPlayer || !Game1.player.isCustomized.Value)
            return;
        if (!this.guestGoalReceived && now >= this.nextHello)
        {
            this.nextHello = now.AddSeconds(2);
            this.Send("hello", this.guestSession, Game1.MasterPlayer.UniqueMultiplayerID);
        }
        if (this.pendingGoal is { } work && AgentState.Connected)
        {
            // A new assignment ends the job in progress (a mine trip can take most of the day) instead of waiting for it.
            // An autopilot job leaves the player "free" (it walks with a path controller), so ask the runner, not the screen.
            if (!this.goalStopRequested)
            {
                this.goalStopRequested = true;
                if (stopJob?.Invoke(I18n.Get("farmhand.goal-stops-job")) == true)
                    return;
            }
            if (!Context.IsPlayerFree)
                return;
            this.pendingGoal = null;
            this.goalStopRequested = false;
            startPlaying(work);
        }
    }

    private static bool ParentAlive()
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable(GuestCommand.ParentVariable), out int pid) || pid <= 0)
            return false;
        try
        {
            using var parent = Process.GetProcessById(pid);
            return !parent.HasExited;
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    private FarmhandPermissions HostPermissions() => FarmhandPermissions.FromHost(this.config.Autopilot.FullSelfPlay,
        this.config.Autopilot.AlwaysAllow.Ship, this.config.Autopilot.AlwaysAllow.Spend, this.config.Autopilot.AlwaysAllow.Gift);

    private void SendGoal()
    {
        if (this.guestId is not long guest || this.goal == null)
            return;
        this.lastPermissions = this.HostPermissions();
        this.Send("goal", new GoalEnvelope(this.launchSession,
            System.Text.Json.JsonSerializer.Serialize(new FarmhandGoal(this.goal, this.lastPermissions))), guest);
    }

    /// <summary>The job in progress was asked to stop for a new assignment.</summary>
    private bool goalStopRequested;

    private void OnMessage(object? sender, ModMessageReceivedEventArgs e)
    {
        if (Context.ScreenId != 0 || e.FromModID != this.modId || !e.Type.StartsWith(Channel, StringComparison.Ordinal)
            || !Context.IsMultiplayer || !Context.IsWorldReady)
            return;
        try
        {
            string type = e.Type[Channel.Length..];
            if (Context.IsMainPlayer)
            {
                if (type == "hello" && this.process.Running && !this.dismissing
                    && (this.guestId == null || this.guestId == e.FromPlayerID)
                    && e.ReadAs<Guid>() == this.launchSession)
                {
                    if (this.guestId == null)
                        this.Status("farmhand.joined", new { farmer = Game1.GetPlayer(e.FromPlayerID)?.Name ?? "" });
                    this.guestId = e.FromPlayerID;
                    this.SendGoal();
                }
                else
                    this.Claims.ReceiveFromGuest(type, e);
            }
            else if (this.IsInvitedGuest && e.FromPlayerID == Game1.MasterPlayer.UniqueMultiplayerID)
            {
                if (type == "goal" && !this.Leaving && e.ReadAs<GoalEnvelope>() is { } envelope
                    && envelope.Session == this.guestSession && FarmhandGoal.Parse(envelope.Payload) is { } work)
                {
                    this.guestGoalReceived = true;
                    this.config.InvitedFarmhandPermissions = work.Permissions;
                    string note = I18n.Get("farmhand.goal-note", new { host = Game1.MasterPlayer.Name });
                    string next = note + "\n" + work.Goal;
                    if (next != this.guestGoal)
                    {
                        bool first = this.guestGoal == null;
                        this.pendingGoal = this.guestGoal = next;
                        this.goalStopRequested = false;
                        if (!first)
                            this.Status("farmhand.goal-received", new { goal = work.Goal });
                    }
                }
                else if (type == "leave" && e.ReadAs<Guid>() == this.guestSession)
                {
                    this.leaveBy ??= DateTime.UtcNow.AddSeconds(40);
                }
                else
                    this.Claims.ReceiveFromHost(type, e);
            }
        }
        catch (Newtonsoft.Json.JsonException)
        {
            this.monitor.Log(I18n.Get("farmhand.bad-message"), LogLevel.Warn);
        }
    }

    private sealed record GoalEnvelope(Guid Session, string Payload);

    private void SendClaim(string type, object payload, long player) => this.Send(type, payload, player);

    private void Send<T>(string type, T message, long player) =>
        this.helper.Multiplayer.SendMessage(message, Channel + type, new[] { this.modId }, new[] { player });

    private void Status(string key, object? tokens = null)
    {
        string message = I18n.Get(key, tokens);
        this.monitor.Log(message, LogLevel.Info);
        ChatLog.Add(ChatSender.System, message);
    }

    private void ResetProcess()
    {
        if (this.guestId is long guest)
            this.Claims.ReleaseFarmer(guest);
        this.guestId = null;
        this.goal = null;
        this.launchSession = Guid.Empty;
        this.lastPermissions = null;
        this.dismissing = false;
        try { this.process.Dispose(); }
        catch (System.ComponentModel.Win32Exception ex) { this.monitor.Log(ex.GetType().Name, LogLevel.Warn); }
    }

    public void Dispose() => this.ResetProcess();
}
