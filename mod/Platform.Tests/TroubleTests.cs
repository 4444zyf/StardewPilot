using System;
using System.Collections.Generic;
using System.Linq;
using StardewPilot.Memory;

/// <summary>The trouble digest the copilot learns from: which causes repeat. No game needed.</summary>
internal static class TroubleTests
{
    private static void Check(bool ok, string what)
    {
        if (!ok) throw new Exception(what);
    }

    private static TroubleEntry E(string date, string job, string summary, params string[] blockedBy) => new()
    {
        Date = date,
        Time = "9:00am",
        Job = job,
        Place = "Farm",
        Summary = summary,
        BlockedBy = blockedBy.ToList(),
    };

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("trouble: still things keep their tile, animals count by name", () =>
        {
            var causes = Trouble.Causes(E("Y2-summer-16", "walk_to", "No path.", "a tree (health 10) at (72,16)", "an animal (Zasko) at (56,25)", "a wall or water at (70,46)", "part of the map (a wall, water or a cliff) at (90,105)")).ToList();
            Check(causes.SequenceEqual(new[] { "a tree at (72,16) in Farm", "an animal (Zasko) in Farm" }), string.Join(" | ", causes));
        });

        yield return ("trouble: failures with nothing in the way count by kind", () =>
        {
            Check(Trouble.Causes(E("d", "walk_to", "No progress for 15 seconds. The farmer may be stuck.")).Single() == "the farmer got stuck (no progress) in Farm", "stuck");
            Check(Trouble.Causes(E("d", "fish", "The backpack is full after 9 catches.")).Single() == "the backpack was full during fish", "backpack");
            Check(!Trouble.Causes(E("d", "plant_seeds", "plant_seeds finished with problems.")).Any(), "a generic partial says nothing");
        });

        yield return ("trouble: a festival day's trouble is kept apart from ordinary days", () =>
        {
            TroubleEntry e = E("Y2-summer-28", "walk_to", "No path.", "a bush at (96,91)");
            e.Place = "Town";
            e.Festival = true;
            Check(Trouble.Causes(e).Single() == "a bush at (96,91) in Town on a festival day", Trouble.Causes(e).Single());
        });

        yield return ("trouble: the digest keeps repeats, most days first", () =>
        {
            var entries = new List<TroubleEntry>
            {
                E("Y2-summer-16", "walk_to", "No path.", "a stone at (75,19)", "an animal (Zasko) at (1,1)"),
                E("Y2-summer-17", "walk_to", "No path.", "a stone at (75,19)"),
                E("Y2-summer-18", "buy_items", "No path.", "a stone at (75,19)", "an animal (Zasko) at (2,2)"),
                E("Y2-summer-18", "fish", "The backpack is full after 3 catches."),
                E("Y2-summer-18", "fish", "The backpack is full after 9 catches."),
                E("Y2-summer-18", "walk_to", "No path.", "a tree at (1,1)"),
            };
            List<TroubleCause> digest = Trouble.Digest(entries);
            Check(digest.Count == 3, $"three repeats, got {digest.Count}");
            Check(digest[0].Cause == "a stone at (75,19) in Farm" && digest[0].Days == 3 && digest[0].Failures == 3, digest[0].ToString());
            Check(digest[1].Cause == "an animal (Zasko) in Farm" && digest[1].Days == 2, digest[1].ToString());
            Check(digest[2].Cause == "the backpack was full during fish" && digest[2].Days == 1 && digest[2].Failures == 2, digest[2].ToString());
            Check(digest[0].Example.StartsWith("Y2-summer-16 9:00am walk_to"), digest[0].Example);
        });
    }
}
