using System;
using System.Collections.Generic;
using System.Linq;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Locations;

namespace StardewPilot.Guide;

/// <summary>Answers "is this item still needed for a Community Center bundle the farmer can see?"</summary>
internal static class BundleHelper
{
    // This constructor doesn't load the bundle UI or textures. The matcher only uses the supplied ingredient.
    private static readonly Bundle Matcher = new("", "", new List<BundleIngredientDescription>(), Array.Empty<bool>());

    /// <summary>Whether the farmer can see bundles at all (and has not chosen Joja).</summary>
    public static bool BundlesVisible()
    {
        Farmer p = Game1.player;
        return !p.mailReceived.Contains("JojaMember")
            && p.hasOrWillReceiveMail("canReadJunimoText")
            && !p.mailReceived.Contains("ccIsComplete");
    }

    /// <summary>Why the farmer has no bundles to work on, or null when bundles are visible.</summary>
    public static string? HiddenReason()
    {
        Farmer p = Game1.player;
        if (p.mailReceived.Contains("JojaMember"))
            return "The farm joined Joja; the Community Center is being converted, so there are no bundles.";
        if (p.mailReceived.Contains("ccIsComplete"))
            return "The Community Center is finished; there are no bundles left.";
        if (!p.hasOrWillReceiveMail("canReadJunimoText"))
            return "The farmer cannot read the Community Center's bundles yet.";
        return null;
    }

    /// <summary>The display name of an unfinished bundle that still needs this item, or null.</summary>
    public static string? BundleNeeding(Item item, bool includeUndiscovered = false) =>
        EmptySlots(includeUndiscovered).FirstOrDefault(need => need.Matches(item))?.Bundle;

    public static string IngredientName(string rawId, BundleIngredientDescription ingredient)
    {
        if (ingredient.category is not { } category)
            return ItemRegistry.GetDataOrErrorItem(rawId).DisplayName;

        string name = StardewValley.Object.GetCategoryDisplayName(category);
        return string.IsNullOrEmpty(name) ? $"Category {category}" : name;
    }

    /// <summary>One item slot of an unfinished visible bundle that is still empty.</summary>
    public sealed record Need(string RawId, BundleIngredientDescription Ingredient, string Bundle, string Room, int BundleIndex, int SlotsStillRequired)
    {
        public string QualifiedId => ItemRegistry.QualifyItemId(this.RawId) ?? "(O)" + this.RawId;
        public int Quantity => this.Ingredient.stack;
        public int MinQuality => this.Ingredient.quality;
        public bool Matches(Item item) => Matcher.IsValidItemForThisIngredientDescription(item, this.Ingredient);
        public string DisplayName => IngredientName(this.RawId, this.Ingredient);
    }

    /// <summary>
    /// Every empty item slot of the unfinished bundles the farmer can see. Gold slots (id -1) are left out.
    /// SlotsStillRequired is how many more slots the bundle needs, which can be fewer than its empty slots.
    /// </summary>
    public static List<Need> MissingNeeds() => EmptySlots(includeUndiscovered: false).ToList();

    public sealed record BundleStatus(int Index, string Name, string Room, int Area, bool Complete,
        int Gold, List<Need> Needs);

    public static int RoomNumber(string room)
    {
        int number = CommunityCenter.getAreaNumberFromName(room);
        if (number >= 0)
            return number;
        return Enumerable.Range(0, 6).FirstOrDefault(area =>
            string.Equals(room, CommunityCenter.getAreaNameFromNumber(area), StringComparison.OrdinalIgnoreCase)
            || string.Equals(room, CommunityCenter.getAreaDisplayNameFromNumber(area), StringComparison.OrdinalIgnoreCase), -1);
    }

    public static List<BundleStatus> Status() => ReadBundles().Where(bundle => bundle.Area is >= 0 and < 6).ToList();

    private static IEnumerable<Need> EmptySlots(bool includeUndiscovered)
    {
        if ((!includeUndiscovered && !BundlesVisible()) || Game1.MasterPlayer.mailReceived.Contains("JojaMember"))
            yield break;
        foreach (BundleStatus bundle in ReadBundles())
            if (includeUndiscovered || bundle.Area != 6)
                foreach (Need need in bundle.Needs)
                    yield return need;
    }

    private static IEnumerable<BundleStatus> ReadBundles()
    {
        var state = Game1.netWorldState.Value.Bundles;
        foreach (var pair in Game1.netWorldState.Value.BundleData)
        {
            string[] keyParts = pair.Key.Split('/');
            if (keyParts.Length < 2 || !int.TryParse(keyParts[1], out int index))
                continue;
            string[] fields = pair.Value.Split('/');
            if (fields.Length < 3)
                continue;
            string[] items = fields[2].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int slots = items.Length / 3;
            int required = fields.Length > 4 && int.TryParse(fields[4], out int r) && r > 0 ? r : slots;
            bool[] done = state.TryGetValue(index, out bool[]? arr) ? arr : Array.Empty<bool>();
            int filled = Enumerable.Range(0, slots).Count(i => i < done.Length && done[i]);
            int stillRequired = Math.Max(0, required - filled);
            string room = keyParts[0];
            string name = fields.Length > 6 && fields[6].Length > 0 ? fields[6] : fields[0];
            var needs = new List<Need>();
            int gold = 0;
            for (int slot = 0; slot < slots && stillRequired > 0; slot++)
            {
                if (slot < done.Length && done[slot])
                    continue;
                string id = items[slot * 3];
                int qty = int.TryParse(items[slot * 3 + 1], out int q) ? q : 1;
                if (id == "-1")
                {
                    gold = qty;
                    continue;
                }
                int quality = int.TryParse(items[slot * 3 + 2], out int ql) ? ql : 0;
                var ingredient = new BundleIngredientDescription(id, qty, quality, completed: false);
                needs.Add(new Need(id, ingredient, name, room, index, stillRequired));
            }
            yield return new BundleStatus(index, name, room, CommunityCenter.getAreaNumberFromName(room),
                stillRequired == 0, gold, needs);
        }
    }

    /// <summary>
    /// How many of an item are spare after the visible bundles take what they still need. Bundle slots that need the
    /// best quality are filled first, each with the lowest quality that is good enough, so nothing is held back twice.
    /// </summary>
    public static int Spare(List<Need> needs, IEnumerable<Item> owned)
    {
        Item[] stacks = owned.ToArray();
        return stacks.Sum(item => item.Stack) - Reserve(needs, stacks).Values.Sum();
    }

    public static Dictionary<Item, int> Reserve(IEnumerable<Need> needs, IEnumerable<Item> owned)
    {
        Item[] stacks = owned.OrderBy(item => item.Quality).ToArray();
        var reserved = new Dictionary<Item, int>(ReferenceEqualityComparer.Instance);
        foreach (Need need in needs.OrderByDescending(n => n.MinQuality))
        {
            int want = need.Quantity;
            foreach (Item item in stacks)
            {
                if (want == 0)
                    break;
                int kept = reserved.GetValueOrDefault(item);
                if (item.Stack <= kept || !need.Matches(item))
                    continue;
                int take = Math.Min(want, item.Stack - kept);
                reserved[item] = kept + take;
                want -= take;
            }
        }
        return reserved;
    }
}
