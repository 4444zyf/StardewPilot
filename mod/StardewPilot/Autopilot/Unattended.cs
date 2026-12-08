using System;
using System.Collections.Generic;
using System.Linq;
using StardewPilot.Tools;
using StardewModdingAPI;
using StardewPilot.Guide;
using StardewPilot.Memory;
using StardewValley;
using StardewValley.Menus;

namespace StardewPilot.Autopilot;

/// <summary>
/// With <c>SelfPlay.Unattended</c> on, nobody is at the keyboard: the mod does what the player would have to,
/// so self-play does not stop at a screen that waits for a click. Closes the night screens (shipping, level-up,
/// choosing a profession by a fixed table), clicks through plain dialogue, asks the copilot to answer event questions, skips skippable events, and closes any other menu left open for a minute. Every choice is noted for the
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
    private Response[]? answered;
    private EventQuestion? question;
    private Response[]? pendingResponses;
    private string? lastSpeaker;
    /// <summary>The last plain line before a question: heart-event questions often show their question there and none in the box.</summary>
    private string? lastLine;
    private readonly Action<EventQuestion> pushQuestion;
    private readonly Func<CampaignState> campaigns;

    public Unattended(IReflectionHelper reflection, IMonitor monitor, Func<CampaignState> campaigns, Action<EventQuestion> pushQuestion)
    {
        this.reflection = reflection;
        this.monitor = monitor;
        this.campaigns = campaigns;
        this.pushQuestion = pushQuestion;
    }

    /// <summary>Called every half second to handle unattended screens or events blocking self-play bedtime.</summary>
    public void Tick(SelfPlay selfPlay, JobRunner runner, bool unattended, bool bedtimeDue, bool othersAsleep = false, bool recoveringFromDeath = false)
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
            this.question = null;
            this.answered = null;
        }
        if (!ReferenceEquals(Game1.CurrentEvent, this.ev))
        {
            this.ev = Game1.CurrentEvent;
            this.eventSince = now;
            this.lastSpeaker = null;
            this.lastLine = null;
            this.question = null;
        }
        int menuAge = now - this.menuSince;

        try
        {
            if (!recoveringFromDeath && (bedtimeDue || m is null or DialogueBox) && Game1.eventUp && this.ev is { } e && now - this.eventSince >= 120
                && BedtimeRules.ShouldSkipEvent(selfPlay.Enabled, unattended, bedtimeDue, Game1.timeOfDay,
                    e.isFestival, e.skippable, e.skipped, othersAsleep)
                && !(unattended && EventAnswerRules.ProtectsEvent(e.actors.Select(actor => actor.Name),
                    this.campaigns().Active.Select(entry => (entry.Target.Kind, entry.Target.Subject)))))
            {
                this.Note(selfPlay, "event-skipped", $"Skipped the event {e.id}.");
                // As the game's own skip button does.
                e.skipped = true;
                e.skipEvent();
                Game1.freezeControls = false;
                return;
            }
            if (!unattended)
            {
                this.question = null;
                return;
            }

            switch (m)
            {
                case ItemListMenu items when recoveringFromDeath && menuAge >= 120:
                    items.exitThisMenu();
                    return;
                case LevelUpMenu level when menuAge >= 120:
                    this.LevelUp(level, selfPlay);
                    return;
                case ShippingMenu shipping when menuAge >= 240:
                    // The OK button only answers once the tally has played; clicking again each tick is harmless.
                    shipping.receiveLeftClick(shipping.okButton.bounds.Center.X, shipping.okButton.bounds.Center.Y);
                    if (menuAge < 270)
                        this.Note(selfPlay, "night-screen", "Closed the shipping summary.");
                    return;
                case DialogueBox box when Game1.eventUp && this.ev is { isFestival: false } && now - this.eventSince >= 120 && menuAge >= 90:
                    this.Dialogue(box, selfPlay, menuAge);
                    return;
                case DialogueBox box when !Game1.eventUp && (!runner.IsRunning || runner.WaitingForScreen) && menuAge >= 90:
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
        if (box.characterDialogue?.speaker?.displayName is { Length: > 0 } speaker)
            this.lastSpeaker = speaker;
        if (!box.isQuestion)
        {
            this.question = null;
            this.answered = null;
            if (!string.IsNullOrWhiteSpace(text))
                this.lastLine = text;
            box.receiveLeftClick(0, 0);
            if (menuAge < 120)
                selfPlay.Count("dialogue-clicked");
            return;
        }
        if (Game1.eventUp && box.responses.Length > 0)
        {
            if (box.transitioning || ReferenceEquals(box.responses, this.answered))
                return;
            if (this.question == null || !ReferenceEquals(this.pendingResponses, box.responses))
            {
                this.pendingResponses = box.responses;
                this.question = new EventQuestion(Guid.NewGuid().ToString("N"), EventAnswerRules.QuestionText(text, this.lastLine), this.lastSpeaker,
                    box.responses.Select(response => response.responseText).ToArray(), DateTimeOffset.UtcNow);
                this.pushQuestion(this.question);
            }
            if (this.question.TimedOut(DateTimeOffset.UtcNow))
                this.Choose(box, selfPlay, this.question, 0, "fallback");
        }
        else if (menuAge >= 60 * 30)
        {
            // Anyone else's question (a shop, a villager): leaving it is "no".
            selfPlay.Choices.Add(new QuestionClosedChoice(text));
            this.Note(selfPlay, "question-closed", $"Closed a question nobody answered: \"{Short(text)}\".");
            box.closeDialogue();
        }
    }

    public object Answer(SelfPlay selfPlay, bool unattended, string? id, int? number)
    {
        if (!unattended || !selfPlay.Enabled || !Game1.eventUp || this.ev != Game1.CurrentEvent
            || this.question is not { } pending || pending.TimedOut(DateTimeOffset.UtcNow) || this.menu is not DialogueBox box
            || Game1.activeClickableMenu != box || !box.isQuestion || !ReferenceEquals(this.pendingResponses, box.responses)
            || box.transitioning)
            throw new ToolError(I18n.Get("event.question-gone"));
        if (id == null || number == null || pending.AnswerIndex(id, number.Value) is not int index)
            throw new ToolError(I18n.Get("event.invalid-answer"));
        if (!this.Choose(box, selfPlay, pending, index, "copilot"))
            throw new ToolError(I18n.Get("event.question-opening"));
        return new { answer = pending.Answers[index], selectedBy = "copilot" };
    }

    private bool Choose(DialogueBox box, SelfPlay selfPlay, EventQuestion pending, int index, string chosenBy)
    {
        Response[] responses = box.responses;
        box.selectedResponse = index;
        box.receiveLeftClick(0, 0);
        if (Game1.activeClickableMenu == box && !box.transitioning)
        {
            box.selectedResponse = index;
            box.receiveLeftClick(0, 0);
        }
        if (Game1.activeClickableMenu == box && !box.transitioning)
            return false;
        this.question = null;
        this.answered = responses;
        string answer = pending.Answers[index];
        selfPlay.Choices.Add(new EventAnswerChoice(answer, this.ev?.id, chosenBy, pending.Speaker, pending.Text));
        this.Note(selfPlay, "event-answer", $"{chosenBy} answered \"{answer}\" in an event.");
        ChatLog.Add(ChatSender.System, I18n.Get(chosenBy == "copilot" ? "event.copilot-answer" : "unattended.event-answer", new { answer }));
        return true;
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
