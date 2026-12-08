using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using StardewPilot;
using StardewPilot.Autopilot;
using StardewPilot.Memory;
using StardewPilot.Tools;

internal static class TrustExpeditionTests
{
    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }

    private static SpendDecision Buy(int gold, SpendAnswer answer = SpendAnswer.Yes, int day = 10) =>
        new(day, gold, "buy_items", true, true, answer);

    private static HolidayContract Holiday() => new(Guid.NewGuid(), 10, 11, "Care for the farm", true, true, true, 6000, true, Array.Empty<string>(), 1000);

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("relationship gifts: standing gifts and holidays with gifts allowed still require a relationship decision", () =>
        {
            var config = new ModConfig();
            config.Autopilot.FullSelfPlay = true;
            config.Autopilot.AlwaysAllow.Gift = true;
            var holiday = Holiday();
            foreach (string id in new[] { "(O)458", "(O)277", "(O)460", "(O)808" })
            {
                Permission permission = PermissionRules.ForGift(id);
                Check(permission == Permission.RelationshipGift && PermissionRules.AlwaysAsk(permission), id);
                Check(!Confirm.HasStanding(config, permission) && !HolidayRules.Allows(holiday, permission), id);
            }
            Check(PermissionRules.ForGift("(O)mod-token", proposesRoommate: true) == Permission.RelationshipGift, "roommate context tag");
            Check(Confirm.HasStanding(config, PermissionRules.ForGift("(O)24"))
                && HolidayRules.Allows(holiday, Permission.Gift), "normal gifts still go through gift permission");
        });

        yield return ("relationship gifts: opening a door stows the item and skips the action if stowing fails", () =>
        {
            string navigation = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "../../../../StardewPilot/Autopilot/Navigation.cs"));
            Check(navigation.Contains("Actions.WithoutRelationshipItem(() => Game1.tryToCheckAt("), "door action uses the relationship guard");
            bool stowed = false;
            int doorActions = 0;
            bool OpenDoor()
            {
                Check(stowed, "the villager in the doorway cannot receive the held item");
                doorActions++;
                return true;
            }
            Check(PermissionRules.WithoutRelationshipItem(() => !stowed, stowed, value => stowed = value, OpenDoor), "door action runs");
            Check(doorActions == 1 && !stowed, "the farmer holds the item again after the action");
            Check(!PermissionRules.WithoutRelationshipItem(() => true, stowed, _ => { }, OpenDoor)
                && doorActions == 1, "the door action is blocked if the item is still held");
        });

        yield return ("almanac: today first, tomorrow second, three lines total, repeated day reads share selection", () =>
        {
            var candidates = new[] { new AlmanacWarning("fish", 4, "fish"), new("tomorrow", 1, "tomorrow"),
                new("today", 0, "today"), new("crop", 2, "crop"), new("shops", 3, "shops") };
            var shown = new Dictionary<string, int>();
            var first = AlmanacRules.Select(candidates, shown, 27);
            Check(first.Select(w => w.Key).SequenceEqual(new[] { "today", "tomorrow", "crop" }), "priority and count");
            foreach (var warning in first)
                shown[warning.Key] = 27;
            Check(AlmanacRules.Select(candidates, shown, 27).SequenceEqual(first), "letter and seed share state");
            Check(AlmanacRules.Select(candidates, shown, 28).Select(w => w.Key).SequenceEqual(new[] { "shops", "fish" }), "previous warnings stay hidden");
            Check(AlmanacRules.Select(candidates, new Dictionary<string, int>(), 27).SequenceEqual(first), "replayed save shows warnings again");
        });

        yield return ("almanac: growth uses the crop's adjusted phases and excludes the harvest sentinel", () =>
        {
            Check(AlmanacRules.RemainingGrowth(new[] { 1, 3, 4, 99999 }, 1, 2, false) == 5, "remaining growth");
            Check(AlmanacRules.RemainingGrowth(new[] { 1, 3, 4, 99999 }, 3, 0, false) == 0, "ripe");
            Check(AlmanacRules.RemainingGrowth(new[] { 1, 3, 4, 99999 }, 3, 2, true) == 2, "regrowth");
            Check(CampaignRules.SeasonalWindow(new[] { 1, 2 }, 1, 27, 12).ClosesIn == 17, "continues into fall");
            Check(CampaignRules.SeasonalWindow(new[] { 1 }, 1, 16, 12).ClosesIn == 0, "harvest on Summer 28");
            Check(AlmanacRules.ShopsClose(true, 1800) && !AlmanacRules.ShopsClose(true, 1900)
                && !AlmanacRules.ShopsClose(false, 900), "only local daytime festivals");
        });

        yield return ("almanac: a shown planting warning for tomorrow leaves the last-day warning available", () =>
        {
            var tomorrow = AlmanacRules.PlantingWarning("479", 43, 1, "Last day tomorrow");
            var today = AlmanacRules.PlantingWarning("479", 44, 0, "Last day today");
            var shown = new Dictionary<string, int> { [tomorrow.Key] = 43 };
            Check(AlmanacRules.Select(new[] { tomorrow }, shown, 43).Single() == tomorrow, "repeat the same day's warning");
            Check(AlmanacRules.Select(new[] { today }, shown, 44).Single() == today, "show the second stage for the same deadline");
        });

        yield return ("event answers: campaign actor exception, stale question and timeout", () =>
        {
            var campaigns = new[] { ("marriage", "Leah"), ("friendship", "Sam"), ("mines", "Robin") };
            Check(EventAnswerRules.ProtectsEvent(new[] { "leah" }, campaigns), "marriage actor");
            Check(EventAnswerRules.ProtectsEvent(new[] { "Robin", "Sam" }, campaigns), "friendship actor");
            Check(!EventAnswerRules.ProtectsEvent(new[] { "Robin", "Penny" }, campaigns), "unrelated actors");
            var opened = DateTimeOffset.UnixEpoch;
            var question = new EventQuestion("cave", "What should go in the cave?", null, new[] { "Bats", "Mushrooms" }, opened);
            Check(question.AnswerIndex("cave", 2) == 1 && question.AnswerIndex("old", 1) == null
                && question.AnswerIndex("cave", 0) == null && question.AnswerIndex("cave", 3) == null, "one-based current choices");
            Check(!question.TimedOut(opened.AddSeconds(59.99)) && question.TimedOut(opened.AddSeconds(60)), "60 real seconds");
            Check(EventAnswerRules.QuestionText("", "Do you like it?") == "Do you like it?"
                && EventAnswerRules.QuestionText("Which one?", "earlier") == "Which one?", "empty question takes the line before it");
        });

        yield return ("trust: fifth-largest counted approval, caps, ten-answer history and timeouts", () =>
        {
            SpendDecision[] approvals = new[] { 1439, 1280, 1410, 5010, 1450, 1980 }.Select(gold => Buy(gold)).ToArray();
            Check(TrustRules.Offer(approvals.Take(4), 500) == null, "need five approvals");
            Check(TrustRules.Offer(approvals, 500) == 1400, "fifth largest rounded down");
            Check(TrustRules.Offer(approvals.Append(Buy(1000, SpendAnswer.NoAnswer)), 500) == 1400, "timeout does not veto");
            Check(TrustRules.Offer(approvals.Append(Buy(1000, SpendAnswer.No)), 500) == null, "recent no vetoes");
            Check(TrustRules.Offer(Enumerable.Repeat(Buy(9000), 5), 500) == 5000, "hard ceiling");
            Check(TrustRules.Offer(new[] { Buy(1000, SpendAnswer.No) }.Concat(Enumerable.Repeat(Buy(2300), 10)), 500) == 2300,
                "eleventh answer outside the qualifying window");
            Check(TrustRules.Append(Enumerable.Repeat(Buy(9000), 61), Buy(501)).Length == 60, "retention");
        });

        yield return ("trust: vaults, backpacks, the Mariner, campaign purchases and player orders never count", () =>
        {
            var orders = new[] { Buy(1500) with { Autonomous = false }, Buy(1500) with { SelfPlay = false },
                Buy(1500) with { Job = "buy_backpack" }, Buy(1500) with { Job = "donate_to_bundle" },
                Buy(1500) with { Job = "buy_mermaid_pendant" }, Buy(1500) with { Purpose = PurchasePurpose.Campaign },
                Buy(1500) with { Purpose = PurchasePurpose.PlayerOrder } };
            Check(orders.All(order => !order.Counted), "provenance and spend sites");
            Check(TrustRules.Offer(orders, 500) == null, "uncounted approvals");
            Check(JsonSerializer.Deserialize<SpendDecision>(JsonSerializer.Serialize(orders[^2]))?.Counted == false,
                "reloaded campaign purchase stays excluded");
            Check(JsonSerializer.Deserialize<SpendDecision>(
                """{"Day":10,"Amount":1500,"Job":"buy_items","SelfPlay":true,"Autonomous":true,"Answer":"Yes"}""")?.Counted == true,
                "existing general records still count");
        });

        yield return ("trust: daily cap and present-player permission boundaries", () =>
        {
            bool Allowed(int paid, int cost, bool unattended = false, bool holiday = false, bool farmhand = false, bool routine = false,
                bool autonomous = true, PurchasePurpose purpose = PurchasePurpose.General) =>
                TrustRules.CanUseLimit(2000, 500, paid, cost, autonomous, purpose, unattended, holiday, farmhand, routine);
            Check(Allowed(4500, 1500) && !Allowed(4500, 1501) && !Allowed(6000, 501), "three times the earned limit");
            Check(!Allowed(0, 500) && !Allowed(0, 2001), "only spend above the configured threshold and under the earned limit");
            Check(!Allowed(0, 1000, unattended: true) && !Allowed(0, 1000, holiday: true)
                && !Allowed(0, 1000, farmhand: true) && !Allowed(0, 1000, routine: true), "excluded contexts");
            Check(!Allowed(0, 1000, purpose: PurchasePurpose.Campaign)
                && !Allowed(0, 1000, purpose: PurchasePurpose.PlayerOrder)
                && !Allowed(0, 1000, autonomous: false), "campaign and player purchases keep the configured limit");
        });

        yield return ("trust: narrowing takes two counted nos in a seven-day window", () =>
        {
            var latest = Buy(900, SpendAnswer.No, 20);
            Check(TrustRules.ShouldNarrow(new[] { Buy(900, SpendAnswer.No, 14), latest }, latest), "seven days inclusive");
            Check(!TrustRules.ShouldNarrow(new[] { Buy(900, SpendAnswer.No, 13), latest }, latest), "prior week");
            Check(!TrustRules.ShouldNarrow(new[] { Buy(900, SpendAnswer.NoAnswer, 19), latest }, latest), "timeout");
            Check(!TrustRules.ShouldNarrow(new[] { Buy(900, SpendAnswer.No, 19) with { Autonomous = false }, latest }, latest), "chat order");
        });

        yield return ("holiday record: localized forecast and refusals can fill extra pages", () =>
        {
            foreach (string language in new[] { "default", "fr", "ru", "zh" })
            {
                var texts = I18nTests.Read(language);
                var previous = I18n.Lookup;
                try
                {
                    I18n.Lookup = (key, tokens) => I18nTests.Fill(texts[key], tokens);
                    string? forecast = ForecastRules.SeedLine(true, () => new ForecastRecord(3, 2, 0, 1200));
                    string terms = HolidayContractText.Terms(Holiday(), "11", item => item, forecast, 7);
                    Check(forecast != null && terms.Contains(forecast) && terms.Contains(texts["trust.record"])
                        && terms.Contains(I18nTests.Fill(texts["trust.holiday-refusals"], new { count = 7 })), language);
                    Check(HolidayContractText.Pages(terms, 72, 4, text => text.Length, text => text.Count(c => c == '^') + 1).Count > 1, "pager");
                }
                finally { I18n.Lookup = previous; }
            }
        });

        yield return ("expedition: elevator cap, contract bounds, and turn-back conditions", () =>
        {
            Check(ExpeditionRules.ElevatorFloor(130) == 120 && ExpeditionRules.ElevatorFloor(130, 82) == 80
                && ExpeditionRules.ElevatorFloor(4) == 1, "Valley elevator stops");
            Check(ExpeditionRules.Valid(120, 40, 2000) && !ExpeditionRules.Valid(121, 40, 2000)
                && !ExpeditionRules.Valid(80, 29, 2000) && !ExpeditionRules.Valid(80, 40, 2010)
                && !ExpeditionRules.Valid(80, 40, 1760), "contract validation");
            Check(ExpeditionRules.Stop(41, 60, 1550, 1600, 40, 100, 40, false) == ExpeditionStop.Health, "threshold is inclusive");
            Check(ExpeditionRules.Stop(41, 60, 1600, 1600, 80, 100, 40, false) == ExpeditionStop.Time, "leave-by time");
            Check(ExpeditionRules.Stop(60, 60, 1400, 1600, 80, 100, 40, false) == ExpeditionStop.Target, "goal");
            Check(ExpeditionRules.Stop(41, 60, 1400, 1600, 80, 100, 40, true) == ExpeditionStop.Backpack, "backpack");
            Check(ExpeditionRules.BlocksMining(ExpeditionStop.Food) && ExpeditionRules.BlocksMining(ExpeditionStop.Health)
                && ExpeditionRules.BlocksMining(ExpeditionStop.Time) && !ExpeditionRules.BlocksMining(ExpeditionStop.Target), "prevent unsafe reentry");
            Check(!HolidayRules.Allows(Holiday(), Permission.StartExpedition) && PermissionRules.AlwaysAsk(Permission.StartExpedition), "holiday and approval");
        });

        yield return ("expedition: choose the smallest adequate meal and compute the game's maximum gold loss", () =>
        {
            var snacks = new[] { new Food(4, 20), new Food(8, 14), new Food(20, 40), new Food(90, 120) };
            int heal = ExpeditionRules.HealthToRestore(50, 100, 40);
            Check(heal == 5 && ExpeditionRules.PickFood(snacks, x => x.Health, x => x.Energy, heal, 0) == snacks[1], "smallest adequate heal");
            Check(ExpeditionRules.PickFood(snacks, x => x.Health, x => x.Energy, heal, 20) == snacks[2], "meet both reserves");
            Check(ExpeditionRules.PickFood(Array.Empty<Food>(), x => x.Health, x => x.Energy, heal, 0) == null, "no meals left");
            Check(ExpeditionRules.MaximumGoldLoss(50000, 0) == 6200 && ExpeditionRules.MaximumGoldLoss(400000, 0) == 15000
                && ExpeditionRules.MaximumGoldLoss(400000, 5) == 14200 && ExpeditionRules.MaximumGoldLoss(2, 0) == 0, "cap, rounding and luck");
        });

        yield return ("death: waits for loss settlement, captures actual items and gold, clears stale penalty", () =>
        {
            var tracker = new DeathTracker<LostItem>();
            var previous = new LostItem("old item", 10);
            var lost = new LostItem("Steel Smallsword", 1);
            Check(tracker.Start(1000, 44, new[] { previous }) && tracker.Recovering
                && !tracker.Start(1000, 44, new[] { previous }), "one death despite multiple kill-screen ticks");
            tracker.SawPenalty();
            var result = tracker.Finish(900, new[] { lost }, item => item);
            Check(result is { Floor: 44, Gold: 100 } && result.Items.SequenceEqual(new[] { lost })
                && result.Line().Contains(lost.Name) && !tracker.Recovering, "post-loss line");
            Check(tracker.Finish(900, new[] { lost }, item => item) == null, "one report");
            tracker.Start(900, null, new[] { lost });
            Check(tracker.Finish(900, new[] { lost }, item => item) is { Items.Length: 0 }, "stale losses are not repeated");
        });

        yield return ("marriage: all stages come from relationship, house, and inventory state", () =>
        {
            var state = new MarriageState(true, false, 0, false, false, false, false, false, 3, null);
            var met = state with { Met = true };
            var bouquet = met with { Points = 2000 };
            var dating = bouquet with { Dating = true };
            var house = dating with { Points = 2500 };
            var pendant = house with { HouseReady = true, BuildingDays = 0 };
            var proposal = pendant with { HasPendant = true };
            var wedding = proposal with { Engaged = true, WeddingDay = 60, HasPendant = false };
            var married = wedding with { Engaged = false, Married = true };
            Check(new[] { state, met, bouquet, dating, house, pendant, proposal, wedding, married }
                .Select(MarriageRules.Stage).SequenceEqual(Enum.GetValues<MarriageStage>()), "all stage transitions");
            Check(MarriageRules.EarliestWedding(wedding, 30, _ => false) == 60, "actual game wedding date wins");
            Check(MarriageRules.EarliestWedding(met with { Points = 2250 }, 10, day => day != 23) == 24, "seven days for a heart, 3 build, 3 wedding, festival delay");
            Check(!MarriageRules.HasRainWindow(30, 32, _ => false) && MarriageRules.HasRainWindow(30, 32, day => day == 32), "rain deadline");
        });

        yield return ("proposal: Mariner's arrival window", () =>
        {
            Check(!MarriageRules.CanReachMariner(false, 1200, false, false)
                && MarriageRules.CanReachMariner(true, 1850, false, false)
                && !MarriageRules.CanReachMariner(true, 1900, false, false)
                && MarriageRules.CanReachMariner(true, 2000, true, true), "game spawns on arrival and does not remove while still on the beach");
        });

        yield return ("proposal: refusal leaves gold and inventory untouched at the Mariner checkout", () =>
        {
            var config = new ModConfig();
            config.Autopilot.ConfirmSpendAbove = 500;
            config.EarnedSpendLimit = 5000;
            int gold = 10000;
            var inventory = new List<string>();
            bool BuyPendant(bool playerApproved) => MarriageRules.TryBuyPendant(config, alwaysAsk: false, playerApproved, () =>
            {
                gold -= MarriageRules.PendantPrice;
                inventory.Add(MarriageRules.Pendant);
            });
            Check(!BuyPendant(playerApproved: false) && gold == 10000 && inventory.Count == 0,
                "over the configured limit without an affirmative answer");
            Check(BuyPendant(playerApproved: true) && gold == 5000 && inventory.Single() == MarriageRules.Pendant,
                "an explicit yes allows payment and delivery");

            var contract = Holiday();
            config.Holiday = new(new HolidayStatus(contract, HolidayCheckpoint.Start(contract.Id, Array.Empty<HolidayItem>()),
                "", false, 0, 0), null);
            config.Holiday.Paid("Seeds", 1001);
            Check(!BuyPendant(playerApproved: true) && gold == 5000 && inventory.Count == 1,
                "over the remaining holiday cap, even after an earlier yes");
            config.Holiday.Checkpoint = config.Holiday.Checkpoint with { Spent = 1000 };
            Check(BuyPendant(playerApproved: false) && gold == 0 && inventory.Count == 2,
                "exactly within the holiday cap");
        });

        yield return ("campaign file: a future kind with a new shape preserves present campaigns", () =>
        {
            var state = new CampaignState();
            state.Active.Add(new(new("marriage", "Leah", 0, 30), false, 3));
            state.Active.Add(new(new("mines", "", 40), false, 21));
            state.Gold.Add(new(23, 123));
            string json = state.Serialize().Replace("\"Active\":[",
                "\"Active\":[{\"Target\":{\"Kind\":\"future\",\"Amount\":{\"value\":50}}},");
            CampaignState read = CampaignState.Read(json);
            Check(read.Active.SequenceEqual(state.Active) && read.Gold.SequenceEqual(state.Gold), "unknown entry only is removed");
        });
    }

    private sealed record Food(int Health, int Energy);
}
