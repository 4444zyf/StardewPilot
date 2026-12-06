using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;

namespace StardewPilot.Memory;

internal sealed class HandoffMail<T>(MemoryStore memory, IMonitor monitor, Action invalidateMail,
    string folderName, string prefix, Func<string, string, Farmer, T?> read, Func<T, string> render) where T : class
{
    private Farmer? recipient;
    private string? recipientFolder;

    public void WatchRecipient(Farmer player)
    {
        if (ReferenceEquals(this.recipient, player))
            return;
        this.ClearRecipient();
        this.recipient = player;
        this.recipientFolder = memory.FarmFolder;
        player.mailReceived.OnValueAdded += this.OnMailReceived;
    }

    public void ClearRecipient()
    {
        if (this.recipient is { } player)
            player.mailReceived.OnValueAdded -= this.OnMailReceived;
        this.recipient = null;
        this.recipientFolder = null;
    }

    public void EditMail(AssetRequestedEventArgs e)
    {
        if (!e.NameWithoutLocale.IsEquivalentTo(MorningLetter.MailAsset)
            || this.recipient is not { } player || this.recipientFolder is not { } folder)
            return;
        e.Edit(asset =>
        {
            IDictionary<string, string> mail = asset.AsDictionary<string, string>().Data;
            foreach (var (date, text) in memory.Letters(folder, folderName))
                mail[this.KeyPrefix(player) + date] = text;
        });
    }

    public T? Deliver(bool enabled, Func<string, bool>? due = null)
    {
        Farmer player = Game1.player;
        this.WatchRecipient(player);
        if (!HandoffMailRules.Enabled(enabled, Context.IsMultiplayer, Context.IsSplitScreen))
        {
            HandoffMailRules.RemoveQueued(player.mailbox, prefix);
            return null;
        }

        string folder = Path.Combine(memory.FarmFolder, folderName);
        try
        {
            if (!Directory.Exists(folder))
                return null;
            string scopedPrefix = this.KeyPrefix(player);
            var dates = Directory.EnumerateFiles(folder, "*.json").Select(Path.GetFileNameWithoutExtension).OfType<string>();
            var dueDates = HandoffMailRules.DueDates(dates, due,
                date => player.mailReceived.Contains(scopedPrefix + date),
                date => memory.HasLetterReceipt(date, folderName),
                date => this.OnMailReceived(scopedPrefix + date),
                date => player.mailbox.Remove(scopedPrefix + date));
            foreach (string date in dueDates)
            {
                string key = scopedPrefix + date;
                if (read(folder, date, player) is not { } handoff || !memory.WriteLetter(date, render(handoff), folderName))
                    continue;
                invalidateMail();
                if (!DataLoader.Mail(Game1.content).TryGetValue(key, out string? text) || string.IsNullOrEmpty(text))
                {
                    monitor.Log($"Letter {key} is missing from the active mail asset.", LogLevel.Warn);
                    return null;
                }

                // Reposition an existing key too, so the last delivery takes precedence after a reload.
                HandoffMailRules.Promote(player.mailbox, prefix, key);
                return handoff;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            monitor.Log($"Could not list {folderName} hand-offs: {ex.Message}", LogLevel.Warn);
        }
        return null;
    }

    public void OnLocaleChanged()
    {
        if (this.recipient is not { } player || this.recipientFolder is not { } folder)
            return;
        foreach (string key in player.mailbox)
        {
            if (this.DateInKey(player, key) is { } date
                && !player.mailReceived.Contains(key) && !memory.HasLetterReceipt(date, folderName)
                && read(Path.Combine(folder, folderName), date, player) is { } handoff)
                memory.WriteLetter(date, render(handoff), folderName);
        }
        invalidateMail();
    }

    private void OnMailReceived(string key)
    {
        if (this.recipient is { } player && this.recipientFolder is { } folder && this.DateInKey(player, key) is { } date)
            memory.MarkLetterRead(folder, date, folderName);
    }

    private string KeyPrefix(Farmer player) => FormattableString.Invariant($"{prefix}{player.UniqueMultiplayerID}.");

    private string? DateInKey(Farmer player, string key)
    {
        string scopedPrefix = this.KeyPrefix(player);
        if (!key.StartsWith(scopedPrefix, StringComparison.Ordinal))
            return null;
        string date = key[scopedPrefix.Length..];
        return DayRecordRules.SortKey(date) > 0 ? date : null;
    }
}
