using System;
using System.Collections.Generic;
using System.Linq;
using StardewPilot.Autopilot;

namespace StardewPilot.Memory;

internal enum HolidayState { Active, Paused, Ended }
internal enum HolidayEnd { Date, Tokens, Stalled, Player }
internal enum HolidaySpendSite { Buy, Backpack, Confirm, VaultApproval, VaultPayment, Mariner }
internal enum HolidayItemSite { Ship, Overflow, Gift, Bundle }

internal sealed record HolidayContract(Guid Id, int FirstDay, int LastDay, string Goal, bool Ship, bool Gifts,
    bool Donate, int GoldCap, bool KeepFloor, string[] Protected, long TokenCap);

internal sealed record HolidayItem(string Id, int Quality, long Count);
internal sealed record HolidayHomecoming(int Days, long Tokens, long NetGold, HolidayEnd Reason);
internal sealed record HolidayPurchase(string Item, int Gold);
internal sealed record HolidayCheckpoint(Guid Id, HolidayItem[] Floor, int Days, int IdleDays, long Spent,
    HolidayPurchase[] Purchases, Dictionary<string, int> Refusals)
{
    public static HolidayCheckpoint Start(Guid id, HolidayItem[] floor) => new(id, floor, 0, 0, 0, Array.Empty<HolidayPurchase>(), new());
}

internal sealed record HolidayStatus(HolidayContract Contract, HolidayCheckpoint Start, string Copy,
    bool PreviousFocusPause, int GoldStart, long HoldingsStart, HolidayState State = HolidayState.Active,
    long Tokens = 0, long Seconds = 0, HolidayEnd? Reason = null, bool HoldClock = false,
    string? ReportPath = null, int EndDay = 0, long ApprovedAt = 0, int? Refusals = null);

internal static class HolidayRules
{
    public const string StartJob = "start_holiday";
    public const string ResumeJob = "resume_holiday";
    public const string PausedRefusal = "The player paused the holiday. Do not resume it unless the player asks in chat.";

    public static bool BlocksScheduledRoutines(HolidayStatus? status) =>
        status is { State: HolidayState.Active or HolidayState.Paused } or { HoldClock: true };

    public static bool BlocksJobWhilePaused(HolidayStatus? status, string job) =>
        status is { State: HolidayState.Paused } && job != ResumeJob;

    public static bool IsApprovalJob(string? job) => job is StartJob or ResumeJob;

    public static HolidayStatus? Resume(HolidayStatus status, bool playerApproved) =>
        playerApproved && status.State == HolidayState.Paused ? status with { State = HolidayState.Active } : null;

    public static bool Valid(HolidayContract contract) =>
        contract.FirstDay > 0 && contract.LastDay >= contract.FirstDay && contract.LastDay - contract.FirstDay < 28
        && !string.IsNullOrWhiteSpace(contract.Goal) && contract.Goal.Length <= 240 && !contract.Goal.Any(char.IsControl)
        && contract.GoldCap >= 0 && contract.TokenCap > 0;

    public static bool Allows(HolidayContract contract, Permission kind) => kind switch
    {
        Permission.Ship => contract.Ship,
        Permission.Gift => contract.Gifts,
        Permission.Donate => contract.Donate,
        Permission.Spend => true,
        _ => false,
    };

    public static bool AllowsSpend(HolidayContract contract, long spent, long cost) =>
        cost >= 0 && cost <= contract.GoldCap - spent;

    public static bool Protected(HolidayContract contract, string id) => contract.Protected.Contains(id, StringComparer.Ordinal);

    public static long Surplus(HolidayContract contract, HolidayCheckpoint checkpoint, string id, int quality, long holdings)
    {
        if (Protected(contract, id))
            return 0;
        if (!contract.KeepFloor)
            return holdings;
        long floor = checkpoint.Floor.FirstOrDefault(item => item.Id == id && item.Quality == quality)?.Count ?? 0;
        return Math.Max(0, holdings - floor);
    }

    public static Permission RemovalPermission(HolidayItemSite site) => site switch
    {
        HolidayItemSite.Gift => Permission.Gift,
        HolidayItemSite.Bundle => Permission.Donate,
        HolidayItemSite.Ship or HolidayItemSite.Overflow => Permission.Ship,
        _ => throw new ArgumentOutOfRangeException(nameof(site)),
    };

    public static int? RemovalCount(int requested, long available, bool allowLess) =>
        requested <= available ? requested : allowLess ? (int)available : null;

    public static HolidayCheckpoint FinishDay(HolidayStatus status, HolidayCheckpoint checkpoint, bool finishedJob) =>
        status.State == HolidayState.Active
        ? checkpoint with { Days = checkpoint.Days + 1, IdleDays = finishedJob ? 0 : checkpoint.IdleDays + 1 }
        : checkpoint;

    public static HolidayEnd? Stop(HolidayStatus status, HolidayCheckpoint checkpoint, int today) =>
        status.State == HolidayState.Ended ? null
        : status.Tokens >= status.Contract.TokenCap ? HolidayEnd.Tokens
        : status.State == HolidayState.Active && checkpoint.IdleDays >= 2 ? HolidayEnd.Stalled
        : today > status.Contract.LastDay ? HolidayEnd.Date : null;

    public static HolidayStatus AddUsage(HolidayStatus status, string date, long tokens, long? startedAt)
    {
        if (tokens <= 0 || status.State == HolidayState.Ended || DayRecordRules.SortKey(date) < status.Contract.FirstDay
            || (startedAt ?? 0) < status.ApprovedAt)
            return status;
        return status with { Tokens = status.Tokens + Math.Min(tokens, long.MaxValue - status.Tokens) };
    }

    public static HolidayCheckpoint Restore(HolidayStatus status, HolidayCheckpoint? saved) =>
        saved?.Id == status.Contract.Id ? saved : status.Start;

    public static HolidayStatus Finish(HolidayStatus status, HolidayEnd reason, int today, string reportPath) =>
        status with { State = HolidayState.Ended, Reason = reason, EndDay = today, ReportPath = reportPath,
            HoldClock = status.State == HolidayState.Active && reason != HolidayEnd.Player };

    public static bool HoldsClock(HolidayStatus? status, bool selfPlayAvailable, bool agentHoldsClock = false) => status?.State switch
    {
        HolidayState.Paused => false,
        HolidayState.Active => !selfPlayAvailable || agentHoldsClock,
        HolidayState.Ended => status.HoldClock || agentHoldsClock,
        _ => agentHoldsClock,
    };

    public static HolidayStatus ReleaseClock(HolidayStatus status) => status with { HoldClock = false };

    public static object? Seed(HolidaySession? holiday) => holiday is { Status.State: HolidayState.Active or HolidayState.Paused }
        ? new
        {
            state = holiday.Status.State.ToString().ToLowerInvariant(),
            lastDay = DayRecordRules.DateKey(holiday.Contract.LastDay),
            tokensLeft = Math.Max(0, holiday.Contract.TokenCap - holiday.Status.Tokens),
            goldLeft = holiday.Contract.GoldCap - holiday.Checkpoint.Spent,
            ship = holiday.Contract.Ship,
            gifts = holiday.Contract.Gifts,
            donate = holiday.Contract.Donate,
            keepFloor = holiday.Contract.KeepFloor,
            @protected = holiday.Contract.Protected,
        }
        : null;

    public static string Reason(HolidayEnd reason) => I18n.Get("holiday.end." + reason);

    public static string Letter(HolidayHomecoming mail) =>
        DayRecordRules.MailText(I18n.Get("holiday.homecoming", new
        {
            days = mail.Days, gold = mail.NetGold, tokens = mail.Tokens, reason = Reason(mail.Reason),
        }), I18n.Get("holiday.title"));

}

internal sealed class HolidaySession
{
    public HolidayStatus Status { get; set; }
    public HolidayCheckpoint Checkpoint { get; set; }
    public bool Active => this.Status.State == HolidayState.Active;
    public HolidayContract Contract => this.Status.Contract;

    public HolidaySession(HolidayStatus status, HolidayCheckpoint? checkpoint)
    {
        this.Status = status;
        var restored = HolidayRules.Restore(status, checkpoint);
        this.Checkpoint = restored with { Refusals = new Dictionary<string, int>(restored.Refusals) };
    }

    public void Refused(string kind) =>
        this.Checkpoint.Refusals[kind] = this.Checkpoint.Refusals.GetValueOrDefault(kind) + 1;

    public void Paid(string item, int gold)
    {
        if (gold > 0)
            this.Checkpoint = this.Checkpoint with
            {
                Spent = this.Checkpoint.Spent + gold,
                Purchases = this.Checkpoint.Purchases.Append(new HolidayPurchase(item, gold)).ToArray(),
            };
    }
}
