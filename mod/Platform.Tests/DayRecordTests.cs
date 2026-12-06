using System;
using System.Collections.Generic;
using System.Linq;
using StardewPilot.Apprentice.Model;
using StardewPilot.Memory;

internal static class DayRecordTests
{
    public static IEnumerable<(string name, Action run)> All()
    {
        yield return ("backpack stops count jobs across kinds and support old records", () =>
        {
            var entries = new[]
            {
                new TroubleEntry { Job = "fish", Summary = "The backpack is full after 7 catches.", BlockedBy = new() { "a rock" } },
                new TroubleEntry { Job = "fish", Summary = "The backpack is full after 4 catches." },
                new TroubleEntry { Job = "harvest_crops", Summary = "背包已满。", FullBackpackStop = true },
                new TroubleEntry { Job = "collect_forage", Summary = "The path was blocked." },
                new TroubleEntry { Job = "buy_items", Summary = "The backpack is full." },
            };
            Check(DayRecordRules.CountBackpackStops(entries) == 3, "each gathering stop should count once");
            Check(Trouble.Causes(entries[2]).Single() == "the backpack was full during harvest_crops", "typed stop works in the digest");
            Check(DayRecordRules.BackpackPrice(12) == 2000 && DayRecordRules.BackpackPrice(24) == 10000
                && DayRecordRules.BackpackPrice(36) == null, "backpack tier prices");
        });

        yield return ("bed guard caps refusals and uses the winter threshold", () =>
        {
            int dryWinter = DayRecordRules.EarliestBed(1800, winter: true, farmNeedsWater: false);
            Check(dryWinter == 1600, "winter cutoff");
            Check(DayRecordRules.EarliestBed(1800, winter: true, farmNeedsWater: true) == 1800, "thirsty winter crops");
            Check(DayRecordRules.EarliestBed(1500, winter: true, farmNeedsWater: false) == 1500, "earlier configured cutoff");
            Check(DayRecordRules.RefuseBed(1550, dryWinter, 25, 100, 0), "first request refused at quarter energy");
            Check(DayRecordRules.RefuseBed(1550, dryWinter, 25, 100, 1), "second request refused");
            Check(!DayRecordRules.RefuseBed(1550, dryWinter, 25, 100, 2), "third request allowed");
            Check(!DayRecordRules.RefuseBed(1550, dryWinter, 24, 100, 0), "low energy allowed");
            Check(!DayRecordRules.RefuseBed(1600, dryWinter, 100, 100, 0), "bedtime allowed");
        });

        yield return ("morning mail escapes game commands and keeps translated line breaks", () =>
        {
            string mail = DayRecordRules.MailText("你好 @^\r\n$<{male¦female}>%[item]\\=`+\t\u0000é", "Notes [#]\n@");
            string[] parts = mail.Split("[#]");
            Check(parts.Length == 2, "exactly one title marker");
            Check(parts[0].Count(c => c == '^') == 1 && parts[0].StartsWith("你好") && parts[0].EndsWith("é"), "only the real newline survives");
            Check(!parts[0].Any(c => "@$<>{}¦%[]\\=`+".Contains(c) || char.IsControl(c)), "mail commands escaped");
            Check(!parts[1].Contains('^') && !parts[1].Contains('@'), "title stays on one line");
            Check(DayRecordRules.Shorten("a👩‍🌾b", 3) == "a👩‍🌾b" && DayRecordRules.Shorten("a👩‍🌾bc", 3) == "a👩‍🌾…",
                "truncation should preserve combined characters");
        });

        yield return ("storage excursion leaves time for the full return trip", () =>
        {
            Check(DayRecordRules.StorageTripFits(40, 5, 7000, 40), "the walk and transfer fit");
            Check(!DayRecordRules.StorageTripFits(80, 5, 7000, 40), "the slower round trip cannot finish in time");
            Check(!DayRecordRules.StorageTripFits(40, 5, 7000, 30), "a trip that would end at the stop time is refused");
            Check(DayRecordRules.StorageTripFits(20, 5, 7000, 30), "return fits on arrival at the farm");
            Check(!DayRecordRules.StorageTripFits(20, 5, 7000, 20), "the same return no longer fits after storing");
        });

        yield return ("morning letters respect read receipts after reloading and are scoped to the farmer", () =>
        {
            Check(DayRecordRules.ShouldDeliverMorningLetter(true, 3, received: false, hasReceipt: false), "first delivery");
            Check(!DayRecordRules.ShouldDeliverMorningLetter(true, 3, received: false, hasReceipt: true), "reloaded save lost mailReceived but retained its receipt");
            Check(!DayRecordRules.ShouldDeliverMorningLetter(true, 3, received: true, hasReceipt: false), "the save already records this letter as read");
            Check(!DayRecordRules.ShouldDeliverMorningLetter(false, 3, received: false, hasReceipt: false), "mail is disabled");
            Check(!DayRecordRules.ShouldDeliverMorningLetter(true, 0, received: false, hasReceipt: false), "forage alone does not send a letter");
            Check(DayRecordRules.ShouldDeliverMorningLetter(true, 0, received: false, hasReceipt: false, relevantCart: true), "needed cart stock sends a letter on a hand-play day");
            Check(DayRecordRules.ShouldDeliverMorningLetter(true, 0, received: false, hasReceipt: false, campaignNews: true), "campaign news can send its own letter");
            Check(!DayRecordRules.ShouldDeliverMorningLetter(false, 0, received: false, hasReceipt: false, relevantCart: true)
                && !DayRecordRules.ShouldDeliverMorningLetter(true, 0, received: false, hasReceipt: true, relevantCart: true), "cart mail respects switch and receipts");
            Check(DayRecordRules.MorningLetterKey(123, "Y1-spring-01") != DayRecordRules.MorningLetterKey(456, "Y1-spring-01"),
                "farmers have different keys for the same in-game date");
        });

        yield return ("recent summaries only include dates before today, newest first", () =>
        {
            var dates = new[] { "Y10-spring-01", "Y2-summer-02", "Y2-summer-01", "Y2-spring-28", "Y1-winter-28", "copied-summary" };
            Check(DayRecordRules.PriorDates(dates, "Y2-summer-01").SequenceEqual(new[] { "Y2-spring-28", "Y1-winter-28" }),
                "future and invalid dates should not consume any of the recent summary slots");
            Check(DayRecordRules.IsPriorDate("Y1-winter-28", "Y2-spring-01"), "late usage can cross a year boundary");
            Check(!DayRecordRules.IsPriorDate("Y2-spring-01", "Y2-spring-01"), "today keeps its own usage");
            Check(!DayRecordRules.IsPriorDate("../bad-date", "Y2-spring-01"), "invalid dates cannot name historical records");
        });

        yield return ("letter dates cross seasons and in-game years", () =>
        {
            Check(DayRecordRules.DateKey(DayRecordRules.DayNumber(2, 0, 1) - 1) == "Y1-winter-28", "year boundary");
            Check(DayRecordRules.DateKey(DayRecordRules.DayNumber(3, 2, 1) - 1) == "Y3-summer-28", "season boundary");
        });

        yield return ("storage checks alternate matching chests in the player's sorting order", () =>
        {
            var fish = new PackItem { Slot = 12, Id = "(O)131", Category = -4 };
            var small = new Box { Index = 0, Stacks = new() { (fish.Id, -4, 5) } };
            var large = new Box { Index = 1, Stacks = new() { (fish.Id, -4, 10) } };
            var kind = new Box { Index = 2, Stacks = new() { ("(O)129", -4, 6), ("(O)132", -4, 3) } };
            var empty = new Box { Index = 3 };
            Check(PutAwayPlan.Homes(fish, new[] { small, large, kind, empty }).Select(s => s.To!.Index).SequenceEqual(new[] { 1, 0, 2 }),
                "exact matches are preferred, category matches next, then overflow is considered by the mod");
        });
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }
}
