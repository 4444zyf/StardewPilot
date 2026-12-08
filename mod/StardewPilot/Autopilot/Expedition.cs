using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using StardewModdingAPI;
using StardewPilot.Memory;
using StardewPilot.Tools;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Tools;
using SObject = StardewValley.Object;

namespace StardewPilot.Autopilot;

internal static partial class Mining
{
    private const string ExpeditionDay = "StardewPilot/ExpeditionDay";
    private const string MiningBlockedDay = "StardewPilot/MiningBlockedDay";

    private static bool MarkedToday(string key) => Game1.player.modData.TryGetValue(key, out string day)
        && int.TryParse(day, out int number) && number == Campaigns.Today;

    public static void BlockMiningToday() => Game1.player.modData[MiningBlockedDay] = Campaigns.Today.ToString();

    public static IEnumerable StartExpedition(JobContext ctx, ModConfig cfg, IModHelper helper, int target, int turnBack, int departure, JArray food)
    {
        HolidayChecks.Require(cfg, Permission.StartExpedition);
        if (MarkedToday(ExpeditionDay) || MarkedToday(MiningBlockedDay))
            throw JobContext.Fail(I18n.Get("expedition.already"));
        if (!ExpeditionRules.Valid(target, turnBack, departure))
            throw JobContext.Fail(I18n.Get("expedition.invalid"));
        if (Game1.currentLocation is MineShaft { mineLevel: > ExpeditionRules.MaximumFloor })
            throw JobContext.Fail(I18n.Get("expedition.valley-only"));
        if (Game1.timeOfDay >= departure)
            throw JobContext.Fail(I18n.Get("expedition.too-late"));
        if (Actions.FindTool<Pickaxe>() == null)
            throw JobContext.Fail(I18n.Get("fail.no-pickaxe"));

        Farmer farmer = Game1.player;
        var allowance = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (JToken entry in food)
        {
            if (entry is not JObject item || item["item"]?.Type != JTokenType.String || item["count"]?.Type != JTokenType.Integer
                || item.Str("item") is not { Length: > 0 } query || item.Int("count") is not int count || count <= 0
                || StateTools.FindItemId(query) is not { } id || allowance.ContainsKey(id)
                || farmer.Items.OfType<SObject>().Where(value => value.QualifiedItemId == id && Edible(value)).Sum(value => value.Stack) < count)
                throw JobContext.Fail(I18n.Get("expedition.food-invalid"));
            allowance.Add(id, count);
        }

        // A full backpack is one of the reasons to leave, so an expedition that starts with one would end at the door.
        if (farmer.isInventoryFull())
            throw JobContext.Fail(I18n.Get("expedition.backpack-full"));

        string foods = allowance.Count == 0 ? I18n.Get("expedition.no-food") : BagText(allowance);
        string terms = I18n.Get("expedition.contract", new { target, health = turnBack, time = StateTools.FormatTime(departure), foods });
        string weapon = Mining.BestWeapon()?.DisplayName
            ?? I18n.Get("expedition.no-weapon");
        int gold = ExpeditionRules.MaximumGoldLoss(farmer.Money, farmer.LuckLevel);
        string stakes = I18n.Get("expedition.stakes", new { weapon, gold = gold.ToString("N0") });
        bool approved = false;
        foreach (object? step in Confirm.AskPlayer(ctx, cfg, helper, Permission.StartExpedition, terms + "\n" + stakes,
            yes => approved = yes, allowAlways: false, fitToViewport: true))
            yield return step;
        if (!approved)
            throw JobContext.Fail(I18n.Get("expedition.declined"));

        // The day's expedition is used once the farmer reaches the mines: a cutscene on the way does not spend it.
        bool marked = false;
        var run = new ExpeditionRun(target, turnBack, departure, allowance, cfg);
        var bag = Backpack();
        int deepest = Game1.currentLocation is MineShaft mine ? mine.mineLevel : 0;
        IEnumerator descent = Descend(ctx, cfg, 0, run).GetEnumerator();
        while (true)
        {
            bool more;
            try { more = descent.MoveNext(); }
            catch (JobStop stop) when (!stop.UnexpectedWarp)
            {
                run.Stopped ??= ExpeditionStop.Route;
                ctx.Problems.Add(stop.Message);
                break;
            }
            if (!more)
                break;
            if (Game1.currentLocation is MineShaft floor)
            {
                deepest = Math.Max(deepest, floor.mineLevel);
                if (!marked)
                {
                    Game1.player.modData[ExpeditionDay] = Campaigns.Today.ToString();
                    marked = true;
                }
            }
            yield return descent.Current;
        }
        if (Game1.currentLocation is MineShaft shaft)
            deepest = Math.Max(deepest, shaft.mineLevel);
        ExpeditionStop reason = run.Stopped ?? ExpeditionStop.Route;
        if (ExpeditionRules.BlocksMining(reason))
            BlockMiningToday();
        ctx.Report["floor"] = deepest;
        ctx.Report["stopReason"] = reason.ToString().ToLowerInvariant();
        ctx.Report["foodEaten"] = run.Eaten;
        int? leftAt = null;
        if (Game1.currentLocation is MineShaft exit)
        {
            foreach (object? step in Navigation.LeaveMine(ctx, exit))
                yield return step;
            leftAt = Game1.timeOfDay;
        }
        ctx.Report["leftAt"] = leftAt;
        // Health after the walk out, which can cost more than the floor where the run stopped.
        ctx.Report["health"] = $"{Game1.player.health}/{Game1.player.maxHealth}";
        var after = Backpack();
        var loot = after.Keys.Union(run.Eaten.Keys)
            .Select(id => (Id: id, Count: after.GetValueOrDefault(id) + run.Eaten.GetValueOrDefault(id) - bag.GetValueOrDefault(id)))
            .Where(item => item.Count > 0).ToDictionary(item => item.Id, item => item.Count);
        ctx.Report["loot"] = loot;
        ctx.ReportSummary = I18n.Get(deepest > 0 ? "expedition.result" : "expedition.result-before-entry", new
        {
            floor = deepest,
            reason = I18n.Get("expedition.reason." + reason.ToString().ToLowerInvariant()),
            time = StateTools.FormatTime(leftAt ?? Game1.timeOfDay),
            food = BagText(run.Eaten),
            loot = BagText(loot),
        });
        if (reason != ExpeditionStop.Target)
            throw JobContext.Partial(ctx.ReportSummary);
    }

    private static bool Edible(SObject item) => item.Edibility > 0 && item.QualifiedItemId != "(O)434";

    private static Dictionary<string, int> Backpack() => Game1.player.Items.OfType<Item>()
        .GroupBy(item => item.QualifiedItemId).ToDictionary(group => group.Key, group => group.Sum(item => item.Stack));

    private static string BagText(Dictionary<string, int> items) => items.Count == 0 ? I18n.Get("expedition.none")
        : I18n.List(items.Select(pair => I18n.Get("expedition.quantity",
            new { item = ItemRegistry.GetDataOrErrorItem(pair.Key).DisplayName, count = pair.Value })));

    private sealed class ExpeditionRun(int target, int turnBack, int departure, Dictionary<string, int> allowance, ModConfig cfg)
    {
        public int Target => target;
        public ExpeditionStop? Stopped { get; set; }
        public Dictionary<string, int> Eaten { get; } = new(StringComparer.Ordinal);
        public bool PastDeparture => Game1.timeOfDay >= departure;
        private int HealthNeeded => ExpeditionRules.HealthToRestore(Game1.player.health, Game1.player.maxHealth, turnBack);
        private float EnergyNeeded => Math.Max(0, Actions.EnergyReserve(cfg) + 4 - Game1.player.Stamina);
        public bool NeedsFood => this.HealthNeeded > 0 || this.EnergyNeeded > 0;

        public bool ShouldLeave()
        {
            Farmer player = Game1.player;
            this.Stopped ??= ExpeditionRules.Stop((Game1.currentLocation as MineShaft)?.mineLevel ?? 0, target,
                Game1.timeOfDay, departure, player.health, player.maxHealth, turnBack, player.isInventoryFull());
            return this.Stopped != null;
        }

        public bool PauseWork() => this.ShouldLeave() || this.NeedsFood;

        public IEnumerable Eat(JobContext ctx)
        {
            Farmer player = Game1.player;
            var allowed = player.Items.OfType<SObject>().Where(item => Edible(item) && allowance.GetValueOrDefault(item.QualifiedItemId) > 0);
            SObject? food = ExpeditionRules.PickFood(allowed, item => item.QualifiedItemId == "(O)773" ? player.maxHealth : item.healthRecoveredOnConsumption(),
                item => item.QualifiedItemId == "(O)349" ? (int)player.MaxStamina : item.staminaRecoveredOnConsumption(), this.HealthNeeded, this.EnergyNeeded);
            if (food == null)
            {
                this.Stopped = ExpeditionStop.Food;
                yield break;
            }
            string id = food.QualifiedItemId;
            player.eatObject((SObject)food.getOne());
            if (!player.isEating)
            {
                allowance.Remove(id);
                yield break;
            }
            if (food.Stack > 1)
                food.Stack--;
            else
                player.Items[player.Items.IndexOf(food)] = null;
            allowance[id]--;
            this.Eaten[id] = this.Eaten.GetValueOrDefault(id) + 1;
            ctx.Progress($"eating {food.DisplayName}");
            while (player.isEating)
            {
                ctx.Touch();
                yield return null;
            }
        }
    }

    private static IEnumerable GuardWalk(IEnumerable walk, Func<bool> stop)
    {
        IEnumerator steps = walk.GetEnumerator();
        while (!stop())
        {
            if (!steps.MoveNext())
                yield break;
            if (steps.Current is WaitTicks wait)
            {
                for (int i = 0; i < wait.Ticks && !stop(); i++)
                    yield return null;
            }
            else
                yield return steps.Current;
        }
        Game1.player.controller = null;
        Game1.player.Halt();
    }
}
