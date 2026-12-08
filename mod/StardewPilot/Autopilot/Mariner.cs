using System.Collections;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewPilot.Memory;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Menus;

namespace StardewPilot.Autopilot;

internal sealed partial class Macros
{
    public IEnumerable BuyMermaidPendant(JobContext ctx)
    {
        const int price = MarriageRules.PendantPrice;
        HolidayChecks.Spend(this.Cfg, HolidaySpendSite.Mariner, price);
        var beach = Game1.RequireLocation<Beach>("Beach");
        Farmer farmer = Game1.player;
        NPC? Mariner() => this.helper.Reflection.GetField<NPC?>(beach, "oldMariner").GetValue();
        Item pendant = ItemRegistry.Create(MarriageRules.Pendant);
        void RequireBuyer()
        {
            if (farmer.isMarriedOrRoommates() || farmer.isEngaged() || farmer.HouseUpgradeLevel == 0
                || !farmer.hasAFriendWithHeartLevel(10, datablesOnly: true))
                throw JobContext.Fail(I18n.Get("marriage.pendant-ineligible"));
            if (farmer.Items.OfType<Item>().Any(item => item.QualifiedItemId == MarriageRules.Pendant)
                || (farmer.specialItems.Contains("460") && Utility.doesItemExistAnywhere(MarriageRules.Pendant)))
                throw JobContext.Fail(I18n.Get("marriage.pendant-owned"));
            if (!farmer.couldInventoryAcceptThisItem(pendant))
                throw JobContext.Fail(I18n.Get("expedition.reason.backpack"));
            if (farmer.Money < price)
                throw JobContext.Fail(I18n.Get("fail.too-dear", new { count = 1, item = pendant.DisplayName, total = price, money = farmer.Money }));
        }
        if (!MarriageRules.CanReachMariner(beach.IsRainingHere(), Game1.timeOfDay, Game1.currentLocation == beach, Mariner() != null))
            throw JobContext.Fail(I18n.Get("marriage.mariner-absent"));
        RequireBuyer();
        bool standing = Confirm.CanSpendWithoutAsking(this.Cfg, price, ctx.AlwaysAsk);
        bool playerApproved = false;
        foreach (object? step in this.ConfirmSpend(ctx, price, I18n.Get("marriage.ask-pendant", new { gold = price.ToString("N0") }),
            I18n.Get("fail.said-no-buy"), onPlayerApproval: () => playerApproved = true))
            yield return step;

        foreach (object? step in Navigation.WalkTo(ctx, beach.NameOrUniqueName, null))
            yield return step;
        if (Mariner() is not { } mariner)
            throw JobContext.Fail(I18n.Get("marriage.mariner-absent"));
        foreach (object? step in Navigation.WalkWithinMap(ctx, beach, mariner.TilePoint, adjacent: true))
            yield return step;
        RequireBuyer();
        ctx.ExpectingMenu = true;
        Actions.Face(mariner.TilePoint);
        Point tile = mariner.TilePoint;
        Actions.WithoutRelationshipItem(() => beach.checkAction(new xTile.Dimensions.Location(tile.X, tile.Y), Game1.viewport, farmer));
        if (Game1.activeClickableMenu is not DialogueBox { isQuestion: true } box
            || beach.lastQuestionKey != "mariner" || box.responses.FirstOrDefault(answer => answer.responseKey == "Buy") is not { } buy)
            throw JobContext.Fail(I18n.Get("marriage.mariner-refused"));
        Confirm.RequireFarmhandPermission(this.Cfg, Permission.Spend);
        int before = farmer.Money;
        if (!MarriageRules.TryBuyPendant(this.Cfg, ctx.AlwaysAsk, playerApproved, () =>
        {
            box.closeDialogue();
            beach.answerDialogue(buy);
        }))
        {
            HolidayChecks.Spend(this.Cfg, HolidaySpendSite.Mariner, price);
            throw JobContext.Fail(I18n.Get("fail.said-no-buy"));
        }
        int paid = before - farmer.Money;
        HolidayChecks.Active(this.Cfg)?.Paid(pendant.DisplayName, paid);
        if (paid != price || !farmer.Items.OfType<Item>().Any(item => item.QualifiedItemId == MarriageRules.Pendant))
            throw JobContext.Fail(I18n.Get("marriage.mariner-refused"));
        ctx.Report["purchase"] = new BoughtItem(pendant.DisplayName, 1, paid, ItemId: MarriageRules.Pendant);
        if (standing && this.UnattendedSelfPlay)
            ctx.Report["unattendedPurchase"] = true;
        ctx.ReportSummary = I18n.Get("job.bought", new { item = pendant.DisplayName, count = 1, value = paid.ToString("N0") });
        foreach (object? step in Actions.Settle(ctx))
            yield return step;
        foreach (object? step in Actions.ReadAndCloseDialogue(ctx, _ => { }))
            yield return step;
        ctx.ExpectingMenu = false;
    }
}
