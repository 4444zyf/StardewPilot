using System;
using System.Collections.Generic;
using StardewModdingAPI;
using StardewPilot.Guide;
using StardewPilot.Memory;
using StardewValley;
using StardewValley.Menus;

namespace StardewPilot.Autopilot;

/// <summary>
/// With <c>SelfPlay.Unattended</c> on, nobody is at the keyboard: the mod does what the player would have to,
/// so self-play does not stop at a screen that waits for a click. Closes the night screens (shipping, level-up,
/// choosing a profession by a fixed table), clicks through plain dialogue, answers event questions with the first
/// answer, skips skippable events, and closes any other menu left open for a minute. Every choice is noted for the
/// day record and the chat. It never touches the mod's own questions, a running job's menus, or the save screen.
/// </summary>
internal sealed class Unattended
{
    /// <summary>Professions chosen when nobody is there to choose: the common picks for a money-first farm.</summary>
    private static readonly HashSet<int> Preferred = new()
    {
        1, 4, 2,        // Farming: Tiller, then Artisan (or Coopmaster on the Rancher side)
        6, 8, 10,       // Fishing: Fisher, Angler (or Mariner on the Trapper side)
        13, 16, 15,     // Foraging: Gatherer, Botanist (or Tapper on the Forester side)
        18, 20, 23,     // Mining: Miner, Blacksmith (or Gemologist on the Geologist side)
        24, 26, 29,     // Combat: Fighter, Brute (or Desperado on the Scout side)
    };

    private readonly IReflectionHelper reflection;
    private readonly IMonitor monitor;
    private IClickableMenu? menu;
    private int menuSince;
    private Event? ev;
    private int eventSince;
    private bool started;
    private DialogueBox? answered;

    public Unattended(IReflectionHelper reflection, IMonitor monitor)
    {
        this.reflection = reflection;
        this.monitor = monitor;
    }

    /// <summary>Called every half second to handle unattended screens or events blocking self-play bedtime.</summary>
    public void Tick(SelfPlay selfPlay, JobRunner runner, bool unattended, bool bedtimeDue, bool othersAsleep = false)
    {
        int now = Game1.ticks;
        if (unattended && !this.started)
        {
            this.started = true;
            this.monitor.Log("Unattended: on. The mod answers the screens a player would while self-play runs.", LogLevel.Info);
        }
        IClickableMenu? m = Game1.activeClickableMenu;
        if (!ReferenceEquals(m, this.menu))
        {
            this.menu = m;
            this.menuSince = now;
        }
        if (!ReferenceEquals(Game1.CurrentEvent, this.ev))
        {
            this.ev = Game1.CurrentEvent;
            this.eventSince = now;
        }
        int menuAge = now - this.menuSince;

        try
        {
            if ((bedtimeDue || m == null) && Game1.eventUp && this.ev is { } e && now - this.eventSince >= 120
                && BedtimeRules.ShouldSkipEvent(selfPlay.Enabled, unattended, bedtimeDue, Game1.timeOfDay,
                    e.isFestival, e.skippable, e.skipped, othersAsleep))
            {
                this.Note(selfPlay, "event-skipped", $"Skipped the event {e.id}.");
                // As the game's own skip button does.
                e.skipped = true;
                e.skipEvent();
                Game1.freezeControls = false;
                return;
            }
            if (!unattended)
                return;

            switch (m)
            {
                case LevelUpMenu level when menuAge >= 120:
                    this.LevelUp(level, selfPlay);
                    return;
                case ShippingMenu shipping when menuAge >= 240:
                    // The OK button only answers once the tally has played; clicking again each tick is harmless.
                    shipping.receiveLeftClick(shipping.okButton.bounds.Center.X, shipping.okButton.bounds.Center.Y);
                    if (menuAge < 270)
                        this.Note(selfPlay, "night-screen", "Closed the shipping summary.");
                    return;
                case DialogueBox box when (!runner.IsRunning || runner.WaitingForScreen
                    || (runner.GoingToBed && Game1.eventUp && Game1.CurrentEvent is { isFestival: false, skippable: false }))
                    && menuAge >= 90:
                    this.Dialogue(box, selfPlay, menuAge);
                    return;
                case null:
                    break;
                case ChatOverlayMenu or SaveGameMenu or ReadyCheckDialog { checkName: "sleep" }:
                    return;
                default:
                    // A minute when nobody is waiting; 10 seconds when a job asked for is waiting for this screen to close.
                    if ((!runner.IsRunning || runner.WaitingForScreen) && menuAge >= (runner.WaitingForScreen ? 60 * 10 : 60 * 60) && m.readyToClose())
                    {
                        this.Note(selfPlay, "menu-closed", $"Closed a {m.GetType().Name} nobody answered.");
                        m.exitThisMenu();
                    }
                    return;
            }

            if (this.ev is { } waiting && now - this.eventSince >= 120 && (now - this.eventSince) % 1800 < 30)
                this.monitor.Log($"Unattended: event {waiting.id} is not skippable (festival={waiting.isFestival} skippable={waiting.skippable} skipped={waiting.skipped}); waiting.", LogLevel.Debug);
        }
        catch (Exception ex)
        {
            this.monitor.Log($"Unattended: could not answer {m?.GetType().Name ?? "an event"}: {ex.Message}", LogLevel.Warn);
            this.menuSince = now; // try again in a while, not every tick
        }
    }

    private void LevelUp(LevelUpMenu level, SelfPlay selfPlay)
    {
        if (!level.isActive)
            return;
        int skill = this.reflection.GetField<int>(level, "currentSkill").GetValue();
        int lvl = this.reflection.GetField<int>(level, "currentLevel").GetValue();
        string skillName = Farmer.getSkillDisplayNameFromIndex(skill);
        if (level.isProfessionChooser)
        {
            if (!level.hasUpdatedProfessions)
                return;
            List<int> options = this.reflection.GetField<List<int>>(level, "professionsToChoose").GetValue();
            if (options.Count < 2)
                return;
            int pick = Preferred.Contains(options[1]) && !Preferred.Contains(options[0]) ? options[1] : options[0];
            Game1.player.professions.Add(pick);
            level.getImmediateProfessionPerk(pick);
            level.isActive = false;
            level.informationUp = false;
            level.isProfessionChooser = false;
            level.RemoveLevelFromLevelList();
            string name = this.reflection.GetMethod(typeof(LevelUpMenu), "getProfessionName").Invoke<string>(pick);
            string shown = Game1.content.LoadString("Strings\\UI:LevelUp_ProfessionName_" + name);
            selfPlay.Choices.Add(new ProfessionChoice(skillName, lvl, shown, skill, name));
            this.Note(selfPlay, "profession", $"{skillName} level {lvl}: chose {shown}, because nobody was there to choose.");
            ChatLog.Add(ChatSender.System, I18n.Get("unattended.profession", new { skill = skillName, level = lvl, profession = shown }));
        }
        else if (level.informationUp)
        {
            level.okButtonClicked();
            this.Note(selfPlay, "night-screen", $"Closed the level-up screen ({skillName} level {lvl}).");
        }
    }

    private void Dialogue(DialogueBox box, SelfPlay selfPlay, int menuAge)
    {
        string text = box.getCurrentString() ?? "";
        if (text.StartsWith("StardewPilot:", StringComparison.Ordinal))
            return; // the mod's own question answers itself (it times out as "no")
        if (!box.isQuestion)
        {
            box.receiveLeftClick(0, 0);
            if (menuAge < 120)
                selfPlay.Count("dialogue-clicked");
            return;
        }
        if (Game1.eventUp && box.responses.Length > 0)
        {
            // An event that waits for an answer cannot go on without one. Answer each box once, after it has opened.
            if (box.transitioning || ReferenceEquals(box, this.answered))
                return;
            string? eventId = Game1.CurrentEvent?.id;
            box.selectedResponse = 0;
            box.receiveLeftClick(0, 0);
            this.answered = box;
            string answer = box.responses[0].responseText;
            selfPlay.Choices.Add(new EventAnswerChoice(answer, eventId));
            this.Note(selfPlay, "event-answer", $"Answered \"{answer}\" in an event.");
            // Some event answers last (a cave's mushrooms or bats): tell the player what was chosen for them.
            ChatLog.Add(ChatSender.System, I18n.Get("unattended.event-answer", new { answer }));
        }
        else if (menuAge >= 60 * 30)
        {
            // Anyone else's question (a shop, a villager): leaving it is "no".
            selfPlay.Choices.Add(new QuestionClosedChoice(text));
            this.Note(selfPlay, "question-closed", $"Closed a question nobody answered: \"{Short(text)}\".");
            box.closeDialogue();
        }
    }

    private void Note(SelfPlay selfPlay, string kind, string what)
    {
        this.monitor.Log($"Unattended: {what}", LogLevel.Info);
        selfPlay.Count(kind);
        if (selfPlay.ActedForPlayer.Count < 40)
            selfPlay.ActedForPlayer.Add($"{StardewPilot.Tools.StateTools.FormatTime(Game1.timeOfDay)} {what}");
    }

    private static string Short(string s) => s.Length <= 60 ? s : s[..57] + "...";
}
