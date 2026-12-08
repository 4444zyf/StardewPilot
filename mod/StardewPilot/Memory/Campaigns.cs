using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using StardewPilot.Autopilot;
using StardewPilot.Guide;
using StardewPilot.Tools;
using StardewValley;
using StardewValley.Locations;

namespace StardewPilot.Memory;

internal sealed record CampaignView(int Position, bool Leads, CampaignTarget Target, string Title,
    int Current, int Required, double Progress, string Summary, CampaignPace? Pace,
    string[] NextSteps, string[] ClosesSoon, object? Facts, bool? DonationAllowed);

internal static partial class Campaigns
{
    public static int Today => DayRecordRules.DayNumber(Game1.year, Game1.seasonIndex, Game1.dayOfMonth);

    public static CampaignTarget Parse(JObject args)
    {
        string kind = args.Str("kind")?.Trim().ToLowerInvariant() ?? "";
        string subject = args.Str("subject")?.Trim() ?? "";
        int amount = args.Int("amount") ?? 0;
        string? date = args.Str("by");
        int? deadline = CampaignRules.ParseDate(date);
        if ((args["amount"] != null && args.Int("amount") == null)
            || (date != null && deadline == null) || deadline < Today
            || !CampaignRules.ValidTarget(kind, amount, deadline))
            throw JobContext.Fail(I18n.Get("campaign.invalid-target"));

        switch (kind)
        {
            case "bundles":
                if (Game1.MasterPlayer.mailReceived.Contains("JojaMember"))
                    throw JobContext.Fail(I18n.Get("campaign.joja"));
                if (subject.Equals("all", StringComparison.OrdinalIgnoreCase))
                    subject = "all";
                else if (BundleHelper.RoomNumber(subject) is int area && area is >= 0 and < 6)
                    subject = CommunityCenter.getAreaNameFromNumber(area);
                else
                    throw JobContext.Fail(I18n.Get("campaign.invalid-room"));
                break;
            case "marriage":
                NPC? partner = GiftIdeas.FindVillager(subject);
                if (partner == null || !ReadMarriage(partner).Available)
                    throw JobContext.Fail(I18n.Get("marriage.unavailable", new { npc = partner?.displayName ?? subject }));
                subject = partner.Name;
                break;
            case "friendship":
                NPC? npc = GiftIdeas.FindVillager(subject);
                if (npc == null || !npc.CanSocialize)
                    throw JobContext.Fail(I18n.Get("campaign.invalid-villager"));
                int cap = Utility.GetMaximumHeartsForCharacter(npc);
                if (!CampaignRules.ValidTarget(kind, amount, deadline, cap))
                    throw JobContext.Fail(I18n.Get("campaign.heart-cap", new { npc = npc.displayName, cap }));
                subject = npc.Name;
                break;
            case "skill":
                int skill = Enumerable.Range(0, 5).FirstOrDefault(i =>
                    subject.Equals(Farmer.getSkillNameFromIndex(i), StringComparison.OrdinalIgnoreCase)
                    || subject.Equals(Farmer.getSkillDisplayNameFromIndex(i), StringComparison.OrdinalIgnoreCase), -1);
                if (skill < 0)
                    throw JobContext.Fail(I18n.Get("campaign.invalid-skill"));
                subject = Farmer.getSkillNameFromIndex(skill);
                break;
            default:
                subject = "";
                break;
        }
        return new(kind, subject, amount, deadline);
    }

    public static bool Covers(CampaignTarget target, string room) => target.Kind == "bundles" &&
        (target.Subject == "all" || target.Subject == CommunityCenter.getAreaNameFromNumber(CommunityCenter.getAreaNumberFromName(room)));

    public static CampaignEntry? DonationCampaign(IEnumerable<CampaignEntry>? active, string room) =>
        active?.FirstOrDefault(e => Covers(e.Target, room));

    public static bool HasDonationPermission(CampaignEntry? campaign, ModConfig config) =>
        config.Holiday is { Active: true } holiday
            ? HolidayRules.Allows(holiday.Contract, Permission.Donate)
            : campaign?.DonateAllowed == true || Confirm.HasStanding(config, Permission.Gift);

    public static string Title(CampaignTarget target) => target.Kind switch
    {
        "bundles" => target.Subject == "all" ? I18n.Get("campaign.all-rooms")
            : CommunityCenter.getAreaDisplayNameFromNumber(CommunityCenter.getAreaNumberFromName(target.Subject)),
        "friendship" => I18n.Get("campaign.friendship", new { npc = Game1.getCharacterFromName(target.Subject)?.displayName ?? target.Subject, hearts = target.Amount }),
        "marriage" => I18n.Get("marriage.title", new { npc = Game1.getCharacterFromName(target.Subject)?.displayName ?? target.Subject }),
        "skill" => I18n.Get("campaign.skill", new { skill = Farmer.getSkillDisplayNameFromIndex(SkillIndex(target)), level = target.Amount }),
        "mines" => I18n.Get("campaign.mines", new { floor = target.Amount }),
        _ => I18n.Get("campaign.money", new { gold = target.Amount }),
    };

    private static int SkillIndex(CampaignTarget target) =>
        Enumerable.Range(0, 5).FirstOrDefault(i => Farmer.getSkillNameFromIndex(i) == target.Subject, -1);

    private static string Date(int day)
    {
        int index = day - 1;
        return Utility.getDateStringFor(index % 28 + 1, index / 28 % 4, index / 112 + 1);
    }

    private static (int current, int required) Measure(CampaignTarget target, List<BundleHelper.BundleStatus>? bundles) =>
        target.Kind switch
        {
            "bundles" => (bundles!.Count(b => Covers(target, b.Room) && b.Complete), bundles!.Count(b => Covers(target, b.Room))),
            "friendship" => (Game1.player.friendshipData.TryGetValue(target.Subject, out Friendship? f) ? f.Points : 0,
                target.Amount * CampaignRules.PointsPerHeart),
            "marriage" => ((int)MarriageRules.Stage(ReadMarriage(Game1.getCharacterFromName(target.Subject))), (int)MarriageStage.Married),
            "skill" => (Game1.player.GetUnmodifiedSkillLevel(SkillIndex(target)), target.Amount),
            "mines" => (Game1.player.deepestMineLevel, target.Amount),
            _ => (Game1.player.Money, target.Amount),
        };

    public static CampaignEntry Start(CampaignTarget target, bool allowed, Guid id)
    {
        var bundles = target.Kind == "bundles" ? BundleHelper.Status() : null;
        var (current, _) = Measure(target, bundles);
        return new(target, allowed, MilestoneValue(target, current),
            bundles?.Where(b => b.Complete && Covers(target, b.Room)).Select(b => b.Index).ToArray(), id);
    }

    public static CampaignProgressFact[] ProgressFacts(MemoryStore memory, int day)
    {
        CampaignState state = memory.ReadCampaigns();
        var completed = state.Milestones.TryGetValue(day, out var milestones)
            ? milestones.Where(item => item.Completed).Select(item => item.Target).ToArray()
            : Array.Empty<CampaignTarget>();
        var targets = state.Active.Select(entry => entry.Target).Concat(completed).Distinct().ToArray();
        var bundles = targets.Any(target => target.Kind == "bundles") ? BundleHelper.Status() : null;
        return targets.Select(target =>
        {
            var (current, required) = Measure(target, bundles);
            return new CampaignProgressFact(target.Kind, target.Subject, Title(target), current, required,
                completed.Contains(target), target.Amount, target.Deadline);
        }).ToArray();
    }

    private static int MilestoneValue(CampaignTarget target, int value) =>
        target.Kind == "friendship" ? value / CampaignRules.PointsPerHeart : value;

    public static void Observe(MemoryStore memory, bool morning = false)
    {
        CampaignState state = memory.ReadCampaigns();
        bool changed = false;
        int today = Today;
        if (state.Active.Any(e => e.Target.Kind == "money") && state.Gold.All(s => s.Day != today))
        {
            state.Gold.RemoveAll(s => s.Day < today - 7 || s.Day > today);
            state.Gold.Add(new(today, Game1.player.Money));
            changed = true;
        }

        var bundles = state.Active.Any(e => e.Target.Kind == "bundles") ? BundleHelper.Status() : null;
        int letterDay = morning ? today - 1 : today;
        var notices = new List<CampaignMilestone>();
        foreach (CampaignEntry entry in state.Active.ToArray())
        {
            CampaignTarget target = entry.Target;
            var (current, required) = Measure(target, bundles);
            int value = MilestoneValue(target, current);
            bool complete = required > 0 && current >= required && (target.Deadline == null || letterDay <= target.Deadline);
            bool advanced = value > entry.HighWater;
            var done = bundles?.Where(b => b.Complete && Covers(target, b.Room)).ToArray();
            if (advanced && target.Kind == "bundles")
                notices.AddRange(done!.Where(b => entry.CompletedBundles?.Contains(b.Index) != true)
                    .Select(b => new CampaignMilestone(target, value, false, b.Name, b.Index)));
            else if (advanced && !complete && target.Kind is "friendship" or "skill" or "marriage")
                notices.Add(new(target, value, false));

            if (complete)
            {
                notices.Add(new(target, value, true));
                state.Active.Remove(entry);
                changed = true;
            }
            else if (advanced && target.Kind is "bundles" or "friendship" or "skill" or "marriage")
            {
                state.Active[state.Active.IndexOf(entry)] = entry with
                {
                    HighWater = value,
                    CompletedBundles = done?.Select(b => b.Index).ToArray(),
                };
                changed = true;
            }
        }

        if (notices.Count > 0)
        {
            if (!state.Milestones.TryGetValue(letterDay, out var day))
                state.Milestones[letterDay] = day = new();
            foreach (var notice in notices)
            {
                if (CampaignRules.AddMilestone(day, notice))
                    ChatLog.Add(ChatSender.System, MilestoneText(notice));
            }
        }
        if (morning)
        {
            foreach (int day in state.Milestones.Keys.Where(day => day < letterDay).ToArray())
                changed |= state.Milestones.Remove(day);
        }
        if (changed)
            memory.WriteCampaigns(state);
    }

    public static string MilestoneText(CampaignMilestone notice) =>
        I18n.Get(notice.Completed ? "campaign.completed" : notice.Bundle != null ? "campaign.bundle-completed"
            : notice.Target.Kind == "friendship" ? "campaign.heart-reached"
            : notice.Target.Kind == "marriage" ? "marriage.advanced" : "campaign.level-reached",
            new { title = Title(notice.Target), value = notice.Value, bundle = notice.Bundle,
                npc = Game1.getCharacterFromName(notice.Target.Subject)?.displayName ?? notice.Target.Subject });

    public static string? LeadSummary(CampaignState state)
    {
        if (state.Active.FirstOrDefault() is not { } lead)
            return null;
        if (lead.Target.Kind == "marriage")
        {
            NPC? partner = Game1.getCharacterFromName(lead.Target.Subject);
            return MarriageSummary(lead.Target, partner, ReadMarriage(partner));
        }
        var (current, required) = Measure(lead.Target, lead.Target.Kind == "bundles" ? BundleHelper.Status() : null);
        return Summary(lead.Target, current, required);
    }

    private static string Summary(CampaignTarget target, int current, int required) =>
        target.Kind switch
        {
            "friendship" => I18n.Get("campaign.friend-progress", new { title = Title(target), points = current, required }),
            "money" => I18n.Get("campaign.money-progress", new { current, required, date = Date(target.Deadline!.Value) }),
            _ => I18n.Get("campaign.progress", new { title = Title(target), current, required }),
        };

    public static CampaignView[] Build(MemoryStore memory, ModConfig config)
    {
        CampaignState state = memory.ReadCampaigns();
        if (state.Active.Count == 0)
            return Array.Empty<CampaignView>();

        var bundles = state.Active.Any(e => e.Target.Kind == "bundles") ? BundleHelper.Status() : null;
        List<FoundItem>? scan = null;
        List<BundlePlan.ItemPlan>? plans = null;
        Func<BundlePlan.ItemPlan, (int Backpack, int Owned)>? allocateStep = null;
        var views = new List<CampaignView>();
        foreach (CampaignEntry entry in state.Active)
        {
            CampaignTarget target = entry.Target;
            var (current, required) = Measure(target, bundles);
            string title = Title(target);
            var steps = new List<string>();
            var closing = new List<string>();
            object? facts = null;
            CampaignPace? pace = target.Deadline is int deadline
                ? CampaignRules.Pace(current, required, Today, deadline, target.Kind == "money" ? state.Gold : null) : null;
            if (pace is { DaysLeft: <= 0 })
                closing.Add(I18n.Get("campaign.overdue", new { date = Date(target.Deadline!.Value) }));
            else if (pace is { } due && CampaignRules.ClosesSoon(due.DaysLeft - 1))
                closing.Add(I18n.Get("campaign.due", new { date = Date(target.Deadline!.Value) }));

            string summary = Summary(target, current, required);
            switch (target.Kind)
            {
                case "bundles":
                    bool visible = BundleHelper.BundlesVisible() && !Game1.MasterPlayer.mailReceived.Contains("JojaMember");
                    if (!visible)
                    {
                        steps.Add(I18n.Get(Game1.MasterPlayer.mailReceived.Contains("JojaMember") ? "campaign.joja" : "campaign.read-notes"));
                        break;
                    }
                    scan ??= ItemFinder.Scan();
                    // Include the prerequisite rooms so a locked campaign can point the player at a reachable note.
                    plans ??= BundlePlan.Plan(bundles!.SelectMany(b => b.Needs).ToList(), scan);
                    allocateStep ??= BundleStepAllocation(scan);
                    facts = BundleFacts(target, state.Active, bundles!, plans, steps, closing, config, allocateStep);
                    break;
                case "friendship":
                    if (Game1.getCharacterFromName(target.Subject) is NPC npc)
                    {
                        scan ??= ItemFinder.Scan();
                        facts = FriendshipFacts(npc, scan, steps, closing, config.TellMeEverything);
                    }
                    break;
                case "marriage":
                    if (Game1.getCharacterFromName(target.Subject) is NPC partner)
                    {
                        scan ??= ItemFinder.Scan();
                        MarriageState marriage = ReadMarriage(partner, scan);
                        current = (int)MarriageRules.Stage(marriage);
                        summary = MarriageSummary(target, partner, marriage);
                        facts = MarriageFacts(target, partner, marriage, scan, steps, closing, config.TellMeEverything);
                        if (pace != null)
                            pace = CampaignRules.Pace(current, required, Today, target.Deadline!.Value);
                    }
                    break;
                case "money":
                    if (pace?.GoldPerDayNeeded is long perDay)
                        steps.Add(I18n.Get("campaign.earn-per-day", new { gold = perDay }));
                    break;
                case "skill":
                    steps.Add(I18n.Get("campaign.train", new { skill = Farmer.getSkillDisplayNameFromIndex(SkillIndex(target)) }));
                    break;
                case "mines":
                    if (current < required)
                        steps.Add(I18n.Get("campaign.mine-next", new { floor = Math.Min(required, (current / 5 + 1) * 5) }));
                    break;
            }
            views.Add(new(views.Count + 1, views.Count == 0, target, title, current, required, CampaignRules.Progress(current, required),
                summary, pace, steps.Take(3).ToArray(), closing.Distinct().ToArray(), facts, target.Kind == "bundles" ? entry.DonateAllowed : null));
        }
        return views.ToArray();
    }

    private static Func<BundlePlan.ItemPlan, (int Backpack, int Owned)> BundleStepAllocation(List<FoundItem> scan)
    {
        var stacks = scan.OrderBy(f => f.Item.Quality).ToArray();
        int[] remaining = stacks.Select(f => f.Item.Stack).ToArray();
        var allocations = new Dictionary<BundlePlan.ItemPlan, (int Backpack, int Owned)>();
        return plan =>
        {
            if (allocations.TryGetValue(plan, out var allocated))
                return allocated;
            int wants = plan.Need.Quantity;
            int backpack = CampaignRules.ClaimItems(remaining, wants,
                i => stacks[i].Place == "backpack" && plan.Need.Matches(stacks[i].Item));
            int storage = CampaignRules.ClaimItems(remaining, wants - backpack,
                i => stacks[i].Place != "backpack" && plan.Need.Matches(stacks[i].Item));
            return allocations[plan] = (backpack, backpack + storage);
        };
    }

    private static object BundleFacts(CampaignTarget target, List<CampaignEntry> active, List<BundleHelper.BundleStatus> bundles,
        List<BundlePlan.ItemPlan> plans, List<string> steps, List<string> closing, ModConfig config,
        Func<BundlePlan.ItemPlan, (int Backpack, int Owned)> allocateStep)
    {
        var center = Game1.getLocationFromName("CommunityCenter") as CommunityCenter;
        bool Open(BundleHelper.BundleStatus b) => center?.shouldNoteAppearInArea(b.Area) == true;
        var chosen = bundles.Where(b => Covers(target, b.Room) && !b.Complete).ToList();
        bool Ready(BundlePlan.ItemPlan plan) => plan.InBackpack >= plan.Need.Quantity;
        var open = chosen.Where(Open).ToList();
        if (chosen.Count > 0 && open.Count == 0)
        {
            steps.Add(I18n.Get("campaign.unlock-room"));
            open = bundles.Where(b => !b.Complete && Open(b)).ToList();
        }

        bool CanDonate(string room) => HasDonationPermission(DonationCampaign(active, room), config);
        var actionable = plans.Where(p => open.Any(b => b.Index == p.Need.BundleIndex))
            .OrderByDescending(p => Ready(p) && CanDonate(p.Need.Room))
            .ThenByDescending(p => p.Enough)
            .ThenBy(p => p.CampaignClosesIn ?? int.MaxValue)
            .ThenBy(p => p.CampaignNextIn ?? 0);
        foreach (var plan in actionable.Where(p => p.Enough || p.CampaignNextIn == null).Take(3 - steps.Count))
        {
            var (backpack, owned) = allocateStep(plan);
            bool ready = backpack == plan.Need.Quantity;
            bool enough = owned == plan.Need.Quantity;
            string key = enough
                ? ready ? CanDonate(plan.Need.Room) ? "campaign.donate-step" : "campaign.donate-yourself" : "campaign.collect-step"
                : "campaign.find-step";
            int count = ready ? plan.Need.Quantity : plan.Need.Quantity - (enough ? backpack : owned);
            steps.Add(I18n.Get(key, new { item = plan.Name, count, bundle = plan.Need.Bundle, where = plan.Storage }));
        }

        foreach (var b in open.Where(b => b.Gold > 0).Take(3))
            steps.Add(I18n.Get("campaign.vault-step", new { bundle = b.Name, gold = b.Gold }));

        var items = plans.Where(p => chosen.Any(b => b.Index == p.Need.BundleIndex)).ToList();
        foreach (var plan in items.Where(p => CampaignRules.ClosesSoon(p.CampaignClosesIn, p.Enough))
                     .OrderBy(p => p.CampaignClosesIn))
            closing.Add(I18n.Get("campaign.item-closes", new { item = plan.Name, bundle = plan.Need.Bundle, date = Date(Today + plan.CampaignClosesIn!.Value) }));
        foreach (var plan in items.Where(p => !p.Enough && p.CampaignNextIn is int next && CampaignRules.NeedsNextYear(Today, Today + next)))
        {
            // Remixed bundles may have substitute ingredients. Report the item's window without declaring the entire bundle blocked.
            closing.Add(I18n.Get(plan.CampaignNextIsPlanting ? "campaign.next-planting" : "campaign.item-next-year",
                new { item = plan.Name, bundle = plan.Need.Bundle, date = Date(Today + plan.CampaignNextIn!.Value) }));
        }

        var blocked = new List<(string Name, int Resume)>();
        foreach (var b in chosen.Where(b => b.Needs.Count > 0))
        {
            var options = items.Where(p => p.Need.BundleIndex == b.Index)
                .Select(p => CampaignRules.NextNeededSource(p.Need.Quantity, p.Owned, p.PlantedHarvestThisYear,
                    Today + p.CampaignNextIn, p.CampaignNextIsPlanting));
            if (CampaignRules.EarliestRequiredOption(b.Needs[0].SlotsStillRequired, options) is int resume
                && CampaignRules.NeedsNextYear(Today, resume))
                blocked.Add((b.Name, resume));
        }
        if (blocked.Count > 0)
        {
            var last = blocked.MaxBy(b => b.Resume);
            closing.Insert(0, I18n.Get("campaign.blocked-year", new { bundle = last.Name, date = Date(last.Resume) }));
        }

        return chosen.Select(b => new
        {
            bundleIndex = b.Index, bundle = b.Name, room = b.Room, unlocked = Open(b),
            gold = b.Gold > 0 ? b.Gold : (int?)null,
            spendAllowed = b.Gold > 0 ? (config.Holiday?.Active != true || CanDonate(b.Room)) && Confirm.CanSpendWithoutAsking(config, b.Gold) : (bool?)null,
            donationAllowed = b.Gold == 0 ? CanDonate(b.Room) : (bool?)null,
            slotsStillNeeded = b.Needs.FirstOrDefault()?.SlotsStillRequired ?? (b.Gold > 0 ? 1 : 0),
            items = items.Where(p => p.Need.BundleIndex == b.Index).Select(p => new
            {
                item = p.Name, id = p.Need.RawId, count = p.Need.Quantity, minQuality = p.Need.MinQuality,
                owned = p.Owned, inBackpack = p.InBackpack, where = p.Where, inStorage = p.Storage,
                plantedHarvestThisYear = p.PlantedHarvestThisYear,
                closesOn = p.CampaignClosesIn is int closes ? DayRecordRules.DateKey(Today + closes) : null,
                nextDate = !p.CampaignNextIsPlanting && p.CampaignNextIn is int next ? DayRecordRules.DateKey(Today + next) : null,
                nextPlantingDate = p.CampaignNextIsPlanting && p.CampaignNextIn is int planting ? DayRecordRules.DateKey(Today + planting) : null,
            }).ToArray(),
        }).ToArray();
    }

    private static object FriendshipFacts(NPC npc, List<FoundItem> scan, List<string> steps, List<string> closing, bool everything)
    {
        Game1.player.friendshipData.TryGetValue(npc.Name, out Friendship? friendship);
        var gifts = GiftIdeas.GiftLimit(npc);
        var ideas = GiftIdeas.IdeasFor(npc, scan, BundleHelper.MissingNeeds(), max: 6, onlyDiscovered: !everything)
            .Where(i => i.taste == 0 && i.owned > 0)
            .Select(i => new { item = i.item.DisplayName, id = i.item.QualifiedItemId, owned = i.owned, where = i.where }).ToArray();
        int birthday = GiftIdeas.DaysToBirthday(npc);
        if (friendship == null)
            steps.Add(I18n.Get("campaign.meet", new { npc = npc.displayName }));
        else
        {
            if (!friendship.TalkedToToday)
                steps.Add(I18n.Get("campaign.talk", new { npc = npc.displayName }));
            if (gifts.today > 0 && ideas.FirstOrDefault() is { } best)
                steps.Add(I18n.Get("campaign.gift", new { npc = npc.displayName, item = best.item }));
        }
        if (CampaignRules.ClosesSoon(birthday))
            closing.Add(I18n.Get("campaign.birthday", new { npc = npc.displayName, date = Date(Today + birthday) }));
        return new
        {
            npc = npc.Name, points = friendship?.Points ?? 0, hearts = (friendship?.Points ?? 0) / CampaignRules.PointsPerHeart,
            heartCap = Utility.GetMaximumHeartsForCharacter(npc),
            giftsThisWeek = friendship?.GiftsThisWeek ?? 0, giftsLeftToday = gifts.today, giftsLeftThisWeek = gifts.week,
            birthday = birthday < 999 ? DayRecordRules.DateKey(Today + birthday) : null, lovedGiftsOnHand = ideas,
        };
    }
}
