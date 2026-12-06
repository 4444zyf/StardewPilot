using System;
using System.Collections.Generic;
using System.Linq;

namespace StardewPilot.Memory;

internal static class HandoffMailRules
{
    public static bool Enabled(bool enabled, bool multiplayer, bool splitScreen) => enabled && !multiplayer && !splitScreen;

    public static IEnumerable<string> DueDates(IEnumerable<string> dates, Func<string, bool>? due,
        Func<string, bool> received, Func<string, bool> hasReceipt, Action<string> markReceived, Action<string> removeFromMailbox)
    {
        foreach (string date in dates.Where(date => DayRecordRules.SortKey(date) > 0).OrderBy(DayRecordRules.SortKey))
        {
            bool alreadyRead = received(date);
            if (alreadyRead)
                markReceived(date);
            if (alreadyRead || hasReceipt(date) || due?.Invoke(date) == false)
                removeFromMailbox(date);
            else
                yield return date;
        }
    }

    public static void RemoveQueued(IList<string> mailbox, string prefix)
    {
        for (int i = mailbox.Count - 1; i >= 0; i--)
            if (mailbox[i].StartsWith(prefix, StringComparison.Ordinal))
                mailbox.RemoveAt(i);
    }

    public static void Promote(IList<string> mailbox, string prefix, string key)
    {
        RemoveQueued(mailbox, prefix);
        mailbox.Insert(0, key);
    }
}
