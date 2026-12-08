using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Newtonsoft.Json.Linq;
using StardewModdingAPI;
using StardewPilot.Autopilot;
using StardewPilot.Guide;
using StardewPilot.Memory;
using StardewPilot.Planner;
using StardewPilot.Tools;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Menus;

namespace StardewPilot;

public sealed partial class ModEntry
{
    private const string HolidaySaveKey = "StardewPilot/HolidayCheckpoint";
    private readonly Stopwatch holidayTime = new();
    private HandoffMail<HolidayHomecoming>? holidayMail;
    private bool holidayFinishedJob;

    private void RegisterHoliday()
    {
        this.holidayMail = new(this.memory!, this.Monitor, this.morningLetter!.Invalidate, "holiday/mail",
            "StardewPilot.Holiday.", (_, date, _) => this.memory!.ReadHomecoming(date), HolidayRules.Letter);

        this.tools!.Add(new ToolDef
        {
            Name = HolidayRules.StartJob,
            Description = "When the player explicitly asks you to run the farm unattended for multiple days, propose a holiday contract. The player must approve it in game. Single-player only.",
            InputSchema = Schema.Object(
                ("last_day", Schema.String("Last day to play, inclusive, as Y1-spring-08. Up to 28 days including today."), true),
                ("goal", Schema.String("The player's holiday goal, up to 240 characters."), true),
                ("ship", Schema.Boolean("May ship surplus. Defaults to true."), false),
                ("gifts", Schema.Boolean("May give gifts. Defaults to false."), false),
                ("donate", Schema.Boolean("May donate to bundles. Defaults to false."), false),
                ("gold_cap", Schema.Integer("Maximum gold to spend over the whole holiday. Defaults to 0."), false),
                ("keep_floor", Schema.Boolean("Keep starting item counts for shipping, gifts and donations. Defaults to true."), false),
                ("protected_items", Schema.Array(Schema.String("Qualified item id."), "Items forbidden for disposal, machines and crafting."), false),
                ("token_cap", Schema.Integer("Whole-holiday token cap. Defaults to 3 million per day."), false)),
            ReadOnly = false,
            AsyncHandler = async (args, _) => (await this.runner!.Start(HolidayRules.StartJob, ctx => this.StartHoliday(ctx, args), args)).ToJson(),
        });

        this.tools.Add(new ToolDef
        {
            Name = "end_holiday",
            Description = "End the current holiday and deliver its report when the player asks.",
            ReadOnly = false,
            Handler = _ =>
            {
                if (this.config.Holiday is not { Status.State: HolidayState.Active or HolidayState.Paused })
                    throw new ToolError("There is no holiday to end.");
                this.EndHoliday(HolidayEnd.Player, includeToday: true);
                return new { ended = true, report = this.config.Holiday.Status.ReportPath };
            },
        });

        this.tools.Add(new ToolDef
        {
            Name = HolidayRules.ResumeJob,
            Description = "Call only when the player explicitly asks in chat to resume a paused holiday. The player must then confirm in game.",
            ReadOnly = false,
            AsyncHandler = async (args, _) => (await this.runner!.Start(HolidayRules.ResumeJob, this.ResumeHoliday, args)).ToJson(),
        });
    }

    private IEnumerable StartHoliday(JobContext ctx, JObject args)
    {
        if (Context.IsMultiplayer || Context.IsSplitScreen || Constants.CurrentSavePath is not { } save)
            throw JobContext.Fail(I18n.Get("holiday.single-player"));
        if (this.config.Holiday is { Status.State: HolidayState.Active or HolidayState.Paused })
            throw JobContext.Fail(I18n.Get("holiday.already-running"));

        int today = Campaigns.Today;
        int last = DayRecordRules.SortKey(args.Str("last_day") ?? "");
        try
        {
            static T Read<T>(JObject args, string key, T fallback, JTokenType type)
            {
                if (args[key] is not { } value)
                    return fallback;
                if (value.Type != type)
                    throw JobContext.Fail(I18n.Get("holiday.invalid"));
                return value.ToObject<T>()!;
            }
            if (args["protected_items"] is JArray protectedItems && protectedItems.Any(item => item.Type != JTokenType.String))
                throw JobContext.Fail(I18n.Get("holiday.invalid"));
            string[] items = Read(args, "protected_items", Array.Empty<string>(), JTokenType.Array);
            string[] ids = items.Select(item => !string.IsNullOrWhiteSpace(item) && ItemRegistry.GetData(item) is { } data
                ? data.QualifiedItemId : throw JobContext.Fail(I18n.Get("holiday.invalid-item", new { item })))
                .Distinct().ToArray();
            var draft = new HolidayContract(Guid.NewGuid(), today, last,
                Read(args, "goal", "", JTokenType.String).Trim(), Read(args, "ship", true, JTokenType.Boolean),
                Read(args, "gifts", false, JTokenType.Boolean), Read(args, "donate", false, JTokenType.Boolean),
                Read(args, "gold_cap", 0, JTokenType.Integer), Read(args, "keep_floor", true, JTokenType.Boolean), ids,
                Read(args, "token_cap", (long)(last - today + 1) * 3_000_000, JTokenType.Integer));
            if (!HolidayRules.Valid(draft) || !this.memory!.WriteHolidayDraft(draft))
                throw JobContext.Fail(I18n.Get("holiday.invalid"));
        }
        catch (Exception ex) when (ex is OverflowException or Newtonsoft.Json.JsonException)
        {
            throw JobContext.Fail(I18n.Get("holiday.invalid"));
        }

        HolidayContract contract = this.memory!.ReadHolidayDraft() ?? throw JobContext.Fail(I18n.Get("holiday.save-failed"));
        string lastDate = HolidayContractText.Date(contract.LastDay, Utility.getSeasonNameFromNumber);
        int? refusals = this.config.Holiday is { Status.State: HolidayState.Ended } previous
            ? previous.Status.Refusals ?? previous.Checkpoint.Refusals.Values.Sum() : null;
        string terms = HolidayContractText.Terms(contract, lastDate, id => ItemRegistry.GetDataOrErrorItem(id).DisplayName,
            ForecastRules.SeedLine(this.config.Forecast, () => this.memory.ForecastRecord()), refusals);
        ChatLog.Add(ChatSender.System, terms);
        ctx.ExpectingMenu = true;
        DialogueBox ShowTerms(int width, int height)
        {
            // The dialogue box wraps and pages the text again by its own measure. Keep a margin so it never spills a
            // last word onto a page of its own (seen in Chinese, where a line breaks at any character).
            int lineHeight = SpriteText.getHeightOfString("A");
            Game1.drawObjectDialogue(HolidayContractText.Pages(terms, Math.Min(1136, width - 80) - 64,
                height - 128 - lineHeight, text => SpriteText.getWidthOfString(text), text => SpriteText.getHeightOfString(text)));
            var box = (DialogueBox)Game1.activeClickableMenu;
            box.showTyping = false;
            ctx.OwnedMenu = box;
            return box;
        }
        var size = (Game1.uiViewport.Width, Game1.uiViewport.Height);
        DialogueBox termsBox = ShowTerms(size.Width, size.Height);
        ctx.Progress("waiting for the player to read the holiday contract");
        while (Game1.activeClickableMenu == termsBox)
        {
            var currentSize = (Game1.uiViewport.Width, Game1.uiViewport.Height);
            if (currentSize != size)
            {
                size = currentSize;
                termsBox = ShowTerms(size.Width, size.Height);
            }
            ctx.Touch();
            yield return null;
        }
        ctx.OwnedMenu = null;
        ctx.ExpectingMenu = false;

        long? approvedAt = null;
        string shortDate = HolidayContractText.Date(contract.LastDay, Utility.getSeasonNameFromNumber, shortFormat: true);
        foreach (object? tick in Confirm.AskPlayer(ctx, this.config, this.Helper, Permission.StartHoliday,
                     HolidayContractText.StartQuestion(contract, shortDate), answer => approvedAt = answer ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : null,
                     allowAlways: false, fitToViewport: true))
            yield return tick;
        if (approvedAt is not { } approvalTime || !this.memory.DraftMatches(contract) || Campaigns.Today != today)
            throw JobContext.Fail(I18n.Get("holiday.declined"));

        string morning;
        try
        {
            morning = MorningSnapshots.CopyHoliday(this.memory.MorningsFolder, save, this.memory.FarmFolder, MemoryStore.DateKey(),
                Game1.player.UniqueMultiplayerID.ToString(), Game1.player.Money, contract.Id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this.Monitor.Log(ex.Message, LogLevel.Warn);
            throw JobContext.Fail(I18n.Get("holiday.save-failed"));
        }
        var checkpoint = HolidayCheckpoint.Start(contract.Id, contract.KeepFloor ? HolidayChecks.CountFloor() : Array.Empty<HolidayItem>());
        var status = new HolidayStatus(contract, checkpoint, morning, Game1.options.pauseWhenOutOfFocus,
            Game1.player.Money, DayFactsRecorder.Holdings(), ApprovedAt: approvalTime);
        if (!this.memory.WriteHolidayStatus(status))
            throw JobContext.Fail(I18n.Get("holiday.save-failed"));

        this.config.Holiday = new(status, null);
        this.holidayFinishedJob = false;
        this.holidayTime.Restart();
        Game1.options.pauseWhenOutOfFocus = false;
        this.SetSelfPlay(true, null);
        ctx.ReportSummary = I18n.Get("holiday.started");
    }

    private void LoadHoliday()
    {
        this.config.Holiday = null;
        this.holidayTime.Reset();
        this.holidayFinishedJob = false;
        if (Context.IsMultiplayer || Context.IsSplitScreen || this.memory!.ReadHolidayStatus() is not { } status)
            return;
        HolidayCheckpoint? checkpoint = null;
        if (Game1.player.modData.TryGetValue(HolidaySaveKey, out string saved))
        {
            try { checkpoint = JsonSerializer.Deserialize<HolidayCheckpoint>(saved, DailyFacts.Json); }
            catch (JsonException ex) { this.Monitor.Log(ex.Message, LogLevel.Warn); }
        }
        this.config.Holiday = new(status, checkpoint);
        if (status.State != HolidayState.Ended || status.HoldClock || Campaigns.Today <= status.EndDay)
            Game1.player.modData.Remove(SelfPlayFlag);
        if (status.State != HolidayState.Ended || status.HoldClock || Campaigns.Today == status.EndDay)
            Game1.options.pauseWhenOutOfFocus = status.State == HolidayState.Active ? false : status.PreviousFocusPause;
        if (status.State == HolidayState.Active)
            this.holidayTime.Start();
        else if (status.HoldClock && this.memory.ReadHolidayReport(DayRecordRules.DateKey(status.Contract.FirstDay)) is { Length: > 0 } report)
            ChatLog.Add(ChatSender.System, PlainText(report));
    }

    private void HolidayMorning()
    {
        this.holidayFinishedJob = false;
        if (this.config.Holiday is not { } holiday)
            return;
        if (holiday.Status.State != HolidayState.Ended && HolidayRules.Stop(holiday.Status, holiday.Checkpoint, Campaigns.Today) is { } reason)
            this.EndHoliday(reason, includeToday: false);
        else if (holiday.Status.State == HolidayState.Ended && holiday.Status.EndDay == Campaigns.Today)
            this.DeliverHolidayMail();
    }

    private void SaveHolidayDay()
    {
        if (this.config.Holiday is not { Status.State: not HolidayState.Ended } holiday)
            return;
        holiday.Checkpoint = HolidayRules.FinishDay(holiday.Status, holiday.Checkpoint, this.holidayFinishedJob);
        Game1.player.modData[HolidaySaveKey] = JsonSerializer.Serialize(holiday.Checkpoint, DailyFacts.Json);
        this.PersistHoliday(holiday.Status);
    }

    private bool PersistHoliday(HolidayStatus next)
    {
        next = next with { Seconds = next.Seconds + (long)this.holidayTime.Elapsed.TotalSeconds };
        if (!this.memory!.WriteHolidayStatus(next))
            return false;
        this.config.Holiday!.Status = next;
        if (next.State == HolidayState.Active)
            this.holidayTime.Restart();
        else
            this.holidayTime.Reset();
        return true;
    }

    private void HolidayUsage(string date, long tokens, long? startedAt)
    {
        if (this.config.Holiday is not { } holiday)
            return;
        HolidayStatus next = HolidayRules.AddUsage(holiday.Status, date, tokens, startedAt);
        if (ReferenceEquals(next, holiday.Status))
            return;
        if (!this.PersistHoliday(next))
        {
            holiday.Status = next;
            this.PauseHoliday();
            return;
        }
        if (HolidayRules.Stop(holiday.Status, holiday.Checkpoint, Campaigns.Today) == HolidayEnd.Tokens && !this.runner!.DayClosed)
            this.EndHoliday(HolidayEnd.Tokens, includeToday: true);
    }

    private void PauseHoliday()
    {
        if (this.config.Holiday is not { Active: true } holiday)
            return;
        var paused = holiday.Status with { State = HolidayState.Paused };
        if (!this.PersistHoliday(paused))
            holiday.Status = paused;
        this.resumeSelfPlay = false;
        Game1.options.pauseWhenOutOfFocus = holiday.Status.PreviousFocusPause;
        ChatLog.Add(ChatSender.System, I18n.Get("holiday.paused"));
        this.runner!.Stop(JobOutcome.Partial, I18n.Get("stop.player"), StopCause.Player, handBackBundleMenu: true);
        this.SetSelfPlay(false, null);
    }

    private IEnumerable ResumeHoliday(JobContext ctx)
    {
        if (this.config.Holiday is not { Status.State: HolidayState.Paused } holiday)
            throw JobContext.Fail("There is no paused holiday.");
        if (HolidayRules.Stop(holiday.Status, holiday.Checkpoint, Campaigns.Today) is { } reason)
        {
            this.EndHoliday(reason, includeToday: true, stopJob: false);
            throw JobContext.Fail(I18n.Get("holiday.stopped"));
        }
        if (!AgentState.Connected)
            throw JobContext.Fail("Resume when the copilot is connected.");
        bool approved = false;
        foreach (object? tick in Confirm.AskPlayer(ctx, this.config, this.Helper, Permission.ResumeHoliday,
                     I18n.Get("holiday.confirm-resume"), answer => approved = answer, allowAlways: false, fitToViewport: true))
            yield return tick;
        if (HolidayRules.Resume(holiday.Status, approved) is not { } resumed)
            throw JobContext.Fail(I18n.Get("holiday.resume-declined"));
        if (!AgentState.Connected)
            throw JobContext.Fail("Resume when the copilot is connected.");
        if (!this.PersistHoliday(resumed))
            throw JobContext.Fail(I18n.Get("holiday.save-failed"));
        Game1.options.pauseWhenOutOfFocus = false;
        this.SetSelfPlay(true, null);
        ctx.ReportSummary = I18n.Get("holiday.resumed");
    }

    private void EndHoliday(HolidayEnd reason, bool includeToday, bool stopJob = true)
    {
        if (this.config.Holiday is not { Status.State: not HolidayState.Ended } holiday)
            return;
        if (stopJob)
            this.runner!.Stop(JobOutcome.Partial, I18n.Get("holiday.stopped"), StopCause.Job);
        this.SetSelfPlay(false, null);
        this.resumeSelfPlay = false;
        Game1.player.modData.Remove(SelfPlayFlag);
        Game1.options.pauseWhenOutOfFocus = holiday.Status.PreviousFocusPause;
        int today = Campaigns.Today;
        string date = DayRecordRules.DateKey(holiday.Contract.FirstDay);
        string reportPath = this.memory!.HolidayReportPath(date);
        bool playedPartialDay = includeToday && holiday.Active && this.selfPlay.PlayedToday;
        HolidayStatus ended = HolidayRules.Finish(holiday.Status, reason, today, reportPath) with
        { Refusals = holiday.Checkpoint.Refusals.Values.Sum() };
        if (ended.HoldClock)
            Game1.gameTimeInterval = 0;
        if (!this.PersistHoliday(ended))
            holiday.Status = ended;
        DailyFacts? partial = includeToday
            ? this.dayFacts!.Capture(ShippedItem.Totals(ShippingBinItems().Select(item =>
                ShippedItem.Capture(item, item.Stack, Utility.getSellToStorePriceOfItem(item, countStack: true))))) : null;
        var (report, mail) = HolidayReport.Build(this.memory, holiday, partial, playedPartialDay, includeToday ? this.selfPlay : null,
            Campaigns.ProgressFacts(this.memory, includeToday ? today : today - 1), FarmPlanner.SummaryLine(this.memory), this.config.Forecast);
        if (!this.memory.WriteHolidayReport(date, report, mail))
            ChatLog.Add(ChatSender.Warning, I18n.Get("holiday.save-failed"));
        ChatLog.Add(ChatSender.System, PlainText(report));
        this.DeliverHolidayMail();
    }

    private void DeliverHolidayMail()
    {
        if (this.holidayMail!.Deliver(true, date => DayRecordRules.SortKey(date) == this.config.Holiday?.Contract.FirstDay) != null)
            Game1.player.mailbox.RemoveWhere(key => key.StartsWith(DayRecordRules.MorningLetterPrefix, StringComparison.Ordinal));
    }

    private bool HolidayHoldsClock(bool agentHoldsClock = false) => HolidayRules.HoldsClock(this.config.Holiday?.Status,
        AgentState.Connected && this.selfPlay.Enabled, agentHoldsClock);

    private void HolidayInput()
    {
        if (this.config.Holiday is { Status: { State: HolidayState.Ended, HoldClock: true } } holiday)
        {
            var released = HolidayRules.ReleaseClock(holiday.Status);
            if (!this.PersistHoliday(released))
                holiday.Status = released;
        }
    }
}
