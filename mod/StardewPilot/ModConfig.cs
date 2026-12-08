using StardewModdingAPI;
using StardewPilot.Guide;

namespace StardewPilot;

/// <summary>Settings stored in SMAPI's standard config.json.</summary>
public sealed class ModConfig
{
    /// <summary>TCP port for the bridge WebSocket. It listens on 127.0.0.1 only.</summary>
    public int Port { get; set; } = 45781;

    /// <summary>Random secret the agent must present. Generated on first run when empty.</summary>
    public string Token { get; set; } = "";

    /// <summary>Key that opens the private copilot chat.</summary>
    public SButton ChatKey { get; set; } = SButton.F8;

    /// <summary>Show or hide the current map's plan preview.</summary>
    public SButton PlanGhostsKey { get; set; } = SButton.F6;

    /// <summary>How often the copilot speaks up on its own: Off, Important, or Talkative.</summary>
    public Chattiness Chattiness { get; set; } = Chattiness.Important;

    /// <summary>
    /// A short briefing at the start of each game day (weather, luck, birthdays, what is ready, last chances).
    /// Off when Chattiness is Off. Costs one model request per game day when the copilot is connected.
    /// </summary>
    public bool MorningBriefing { get; set; } = true;

    /// <summary>Most proactive tips per game day. Warnings do not count.</summary>
    public int MaxTipsPerDay { get; set; } = 6;

    /// <summary>Instant fixed-text warnings (selling a bundle item, about to pass out).</summary>
    public bool Warnings { get; set; } = true;

    /// <summary>Allow the copilot to talk about content this save has not unlocked yet.</summary>
    public bool TellMeEverything { get; set; } = false;

    /// <summary>In single-player, stop the clock while the agent is thinking.</summary>
    public bool PauseWhileThinking { get; set; } = true;

    /// <summary>Autopilot rules.</summary>
    public AutopilotConfig Autopilot { get; set; } = new();

    /// <summary>Self-play: the agent plays by itself toward a standing goal.</summary>
    public SelfPlayConfig SelfPlay { get; set; } = new();

    /// <summary>Score the copilot’s daily gold forecast.</summary>
    public bool Forecast { get; set; } = true;

    /// <summary>Take a whole-farm screenshot on the first morning visit each day.</summary>
    public bool FarmFilm { get; set; }

    /// <summary>Keep single-player mornings for replay and deliver comparison letters. Off by default: playing the branches needs
    /// scripts/what-if from a repo checkout and a second, Steam-free copy of the game, so a release player could not use it.</summary>
    public bool WhatIf { get; set; } = false;
    public bool TodaysFinds { get; set; } = true;
    public OtherYouConfig OtherYou { get; set; } = new();

    /// <summary>Watching what the player does to learn their habits.</summary>
    public ApprenticeConfig Apprentice { get; set; } = new();

    /// <summary>Routines with a schedule: offered when due, and a morning routine can start by itself.</summary>
    public RoutinesConfig Routines { get; set; } = new();

    /// <summary>One-click start: launch the pi agent together with the game.</summary>
    public LauncherConfig Launcher { get; set; } = new();

    public FarmhandConfig Farmhand { get; set; } = new();

    internal int EarnedSpendLimit { get; set; }
    internal Memory.HolidaySession? Holiday { get; set; }
    internal bool IsUnattended => this.SelfPlay.Unattended || this.Holiday?.Active == true;

    internal Farmhands.FarmhandPermissions? InvitedFarmhandPermissions { get; set; }

    /// <summary>Developer options. Leave at defaults for normal play.</summary>
    public DevConfig Dev { get; set; } = new();
}

public sealed class FarmhandConfig
{
    public bool AutoJoin { get; set; }
    public string Host { get; set; } = "127.0.0.1";
    public string Farmer { get; set; } = "";
    public string GuestGameDir { get; set; } = "";
    public string GuestConfigDir { get; set; } = "";
    public string Display { get; set; } = "";
}

public sealed class OtherYouConfig
{
    /// <summary>Keep morning snapshots and deliver letters from finished replays.</summary>
    public bool Enabled { get; set; } = false;

    /// <summary>Add a shipping lesson when there is a large difference in what was shipped.</summary>
    public bool WriteLessons { get; set; } = false;
}

public sealed class ApprenticeConfig
{
    /// <summary>Keep a diary of what the player does and learn their habits. Files stay in the mod's data folder.</summary>
    public bool Enabled { get; set; } = true;
}

public sealed class RoutinesConfig
{
    /// <summary>
    /// Routines with a schedule are offered when due, and a 6am routine set to "by itself" starts when the player has touched nothing since waking.
    /// Off: no offers and no starts (schedules stay saved). Every schedule was approved by the player in the game.
    /// </summary>
    public bool StartThemselves { get; set; } = true;

    /// <summary>Key (or controller button) that starts the routine on offer.</summary>
    public SButton StartKey { get; set; } = SButton.F7;
}

public sealed class LauncherConfig
{
    /// <summary>Start pi automatically when the game starts.</summary>
    public bool Enabled { get; set; } = false;

    /// <summary>
    /// Start pi through the StardewPilot wrapper, which also serves the copilot settings page (sign-in, model choice).
    /// False starts pi directly, as during development.
    /// </summary>
    public bool UseWrapper { get; set; } = true;

    /// <summary>The Node.js executable that runs the wrapper (on PATH, or a full path). Needs Node 22.19 or newer.</summary>
    public string NodeCommand { get; set; } = "node";

    /// <summary>The pi executable (on PATH, or a full path).</summary>
    public string PiCommand { get; set; } = "pi";

    /// <summary>Path to the extension entry (agent/src/index.ts). Empty: the copy shipped in the mod folder.</summary>
    public string ExtensionPath { get; set; } = "";

    /// <summary>
    /// Optional model, for example 'openai/gpt-5'. With the wrapper this is only the first choice; the settings page decides after that.
    /// Without the wrapper, empty means pi's default.
    /// </summary>
    public string Model { get; set; } = "";
}

public sealed class SelfPlayConfig
{
    /// <summary>Key that starts or stops self-play.</summary>
    public SButton ToggleKey { get; set; } = SButton.F10;

    /// <summary>Most model requests per game day in self-play. 0 for no limit.</summary>
    public int DailyRequestBudget { get; set; } = 120;

    /// <summary>Most model tokens per game day in self-play. 0 for no limit.</summary>
    public long DailyTokenBudget { get; set; } = 0;

    /// <summary>Self-play follows the habits the copilot learned by watching the player (the goal still leads).</summary>
    public bool FollowMyHabits { get; set; } = true;

    /// <summary>
    /// Nobody is at the keyboard (for example a run of many days). The mod closes the night screens, chooses professions,
    /// clicks through dialogue and skippable events, stops waiting for the player after WaitForPlayerSeconds, rests instead
    /// of switching off when there is nothing to do, and turns self-play back on after the game is loaded again.
    /// Questions about shipping, selling, gifts and big purchases still count as "no" after two minutes: use
    /// Autopilot.FullSelfPlay or AlwaysAllow for those.
    /// </summary>
    public bool Unattended { get; set; } = false;

    /// <summary>Unattended: how long self-play waits for an answer after it got stuck twice, before it goes on by itself.</summary>
    public int WaitForPlayerSeconds { get; set; } = 90;

    /// <summary>In self-play the copilot does not go to bed before this time while it has a quarter of its energy or more.</summary>
    public int EarliestBedTime { get; set; } = 1800;

    /// <summary>Deliver a mailbox letter after a day with self-play jobs.</summary>
    public bool MorningLetter { get; set; } = true;
}

public sealed class AutopilotConfig
{
    /// <summary>Inventory-full detours: off, store, or store-and-ship. When unset, use store in unattended self-play and off otherwise.</summary>
    public string? MakeRoom { get; set; }

    /// <summary>Key that switches the autopilot on or off (and stops a running job).</summary>
    public SButton ToggleKey { get; set; } = SButton.F9;

    /// <summary>Game time when work stops and the farmer heads to bed (2am is 2600).</summary>
    public int StopWorkAt { get; set; } = 2330;

    /// <summary>Tool use stops before energy drops below this (or 5% of max, whichever is higher).</summary>
    public int MinEnergy { get; set; } = 10;

    /// <summary>A job that makes no progress for this long is stopped.</summary>
    public int WatchdogSeconds { get; set; } = 15;

    /// <summary>Purchases above this total ask the player first.</summary>
    public int ConfirmSpendAbove { get; set; } = 500;

    /// <summary>Full self-play: no confirmations at all (except other players' things in co-op).</summary>
    public bool FullSelfPlay { get; set; } = false;

    /// <summary>
    /// On your own farm, when trees close every way (wild trees spread), walking cuts the fewest trees needed to get
    /// through, as a player would. Fruit trees and tapped trees are never cut. false: only clear_way cuts trees.
    /// </summary>
    public bool CutTreesInTheWay { get; set; } = true;

    /// <summary>Standing permissions, set here or by answering "don't ask again".</summary>
    public StandingPermissions AlwaysAllow { get; set; } = new();
}

public sealed class StandingPermissions
{
    public bool Ship { get; set; }
    public bool Sell { get; set; }
    public bool Spend { get; set; }
    public bool Gift { get; set; }
    public bool Trash { get; set; }
}

public sealed class DevConfig
{
    /// <summary>Register the planner spike's manual test tools at startup.</summary>
    public bool PlannerSpike { get; set; } = false;

    /// <summary>Save folder name to load automatically at the title screen (for example Test_454395324). Empty to disable.</summary>
    public string AutoLoadSave { get; set; } = "";

    /// <summary>Freeze the game clock after a save loads, so test state does not drift.</summary>
    public bool FreezeTime { get; set; } = false;

    /// <summary>Tests only: the watcher counts autopilot jobs as if the player did them by hand, to compare its counts with the jobs' reports.</summary>
    public bool WatchJobsAsHand { get; set; } = false;
}
