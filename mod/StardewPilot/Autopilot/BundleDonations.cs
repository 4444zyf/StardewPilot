using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewPilot.Guide;
using StardewPilot.Memory;
using StardewPilot.Tools;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Menus;

namespace StardewPilot.Autopilot;

internal sealed partial class Macros
{
    private readonly MemoryStore? campaignMemory;

    // CommunityCenter.getNotePosition is private. These are the six positions on the indoor map.
    private static readonly Point[] NotePositions =
    {
        new(14, 5), new(14, 23), new(40, 10), new(63, 14), new(55, 6), new(46, 11),
    };

    public IEnumerable DonateToBundle(JobContext ctx, int index, string? query)
    {
        if (!BundleHelper.BundlesVisible() || Game1.MasterPlayer.mailReceived.Contains("JojaMember"))
            throw JobContext.Fail(I18n.Get("campaign.donation-unavailable"));
        if (BundleHelper.Status().FirstOrDefault(b => b.Index == index && !b.Complete) is not { } bundle)
            throw JobContext.Fail(I18n.Get("campaign.bundle-inactive"));
        var center = Game1.RequireLocation<CommunityCenter>("CommunityCenter");
        void RequireNote()
        {
            if (!center.shouldNoteAppearInArea(bundle.Area) || !center.isJunimoNoteAtArea(bundle.Area))
                throw JobContext.Fail(I18n.Get("campaign.note-locked"));
        }
        if (!center.shouldNoteAppearInArea(bundle.Area))
            throw JobContext.Fail(I18n.Get("campaign.note-locked"));

        bool vault = bundle.Area == 4 && bundle.Gold > 0;
        HolidayChecks.Require(this.Cfg, Permission.Donate);
        bool playerApproved = false;
        CampaignEntry? DonationCampaign() =>
            Campaigns.DonationCampaign(this.campaignMemory?.ReadCampaigns().Active, bundle.Room);
        CampaignEntry? covering = vault ? null : DonationCampaign();
        string? qid = null;
        BundleHelper.Need? need = null;
        if (vault)
        {
            if (query != null || Game1.player.Money < bundle.Gold)
                throw JobContext.Fail(I18n.Get("campaign.vault-input", new { gold = bundle.Gold }));
            string question = I18n.Get("campaign.ask-vault", new { gold = bundle.Gold, bundle = bundle.Name });
            HolidayChecks.Spend(this.Cfg, HolidaySpendSite.VaultApproval, bundle.Gold);
            if (this.UnattendedSelfPlay && !Confirm.CanSpendWithoutAsking(this.Cfg, bundle.Gold, ctx.AlwaysAsk))
                throw JobContext.Fail(I18n.Get("fail.would-ask", new { question }));
            foreach (object? tick in this.ConfirmSpend(ctx, bundle.Gold, question, I18n.Get("campaign.permission-denied"),
                         () => playerApproved = true))
                yield return tick;
        }
        else
        {
            if (string.IsNullOrWhiteSpace(query) || StateTools.FindItemId(query) is not { } found)
                throw JobContext.Fail(I18n.Get("campaign.donation-item"));
            qid = found;
            var candidates = Game1.player.Items.Where(i => StateTools.SameItem(i, found, query))
                .GroupBy(i => bundle.Needs.FirstOrDefault(n => n.Matches(i)));
            need = candidates.FirstOrDefault(group => group.Key != null && group.Sum(item => item.Stack) >= group.Key.Quantity)?.Key;
            if (need == null)
                throw JobContext.Fail(I18n.Get("campaign.donation-count"));

            CheckDonation(Game1.player.Items.Where(i => StateTools.SameItem(i, found, query) && need.Matches(i)), need.Quantity);
            if (HolidayChecks.Active(this.Cfg) == null && (ctx.AlwaysAsk || !Campaigns.HasDonationPermission(covering, this.Cfg)))
            {
                if (covering != null && !ctx.AlwaysAsk)
                    throw JobContext.Fail(I18n.Get("campaign.permission-denied"));
                string question = I18n.Get("campaign.ask-item", new { item = need.DisplayName, count = need.Quantity, bundle = bundle.Name });
                if (this.UnattendedSelfPlay)
                    throw JobContext.Fail(I18n.Get("fail.would-ask", new { question }));
                foreach (object? tick in Confirm.AskPlayer(ctx, this.Cfg, this.helper, Permission.Gift, question,
                             answer => playerApproved = answer))
                    yield return tick;
                if (!playerApproved)
                    throw JobContext.Fail(I18n.Get("campaign.permission-denied"));
            }
        }

        Point note = NotePositions[bundle.Area];
        foreach (object? tick in Navigation.WalkTo(ctx, center.NameOrUniqueName, note, adjacent: true))
            yield return tick;
        RequireNote();
        Actions.Face(note);

        var mutex = center.bundleMutexes[bundle.Area];
        if (mutex.IsLocked())
            throw JobContext.Fail(I18n.Get("campaign.note-busy"));
        JunimoNoteMenu? menu = null;
        bool locked = false;
        bool refused = false;
        void ReleaseLock()
        {
            if (!locked)
                return;
            locked = false;
            if (mutex.IsLockHeld())
                mutex.ReleaseLock();
        }
        ctx.ReleasePendingLock = () =>
        {
            if (menu == null || Game1.activeClickableMenu != menu || Game1.currentLocation != center)
                ReleaseLock();
        };
        mutex.RequestLock(() =>
        {
            locked = true;
            if (ctx.Ended || Game1.currentLocation != center || Game1.activeClickableMenu != null
                || !center.shouldNoteAppearInArea(bundle.Area) || !center.isJunimoNoteAtArea(bundle.Area))
            {
                refused = true;
                ReleaseLock();
                return;
            }
            try
            {
                menu = new JunimoNoteMenu(bundle.Area, center.bundlesDict());
                menu.behaviorBeforeCleanup += _ =>
                {
                    JobContext.ReturnBundleItems(menu);
                    ReleaseLock();
                };
                ctx.OwnedMenu = menu;
                ctx.ExpectingMenu = true;
                Game1.activeClickableMenu = menu;
            }
            catch (Exception ex)
            {
                ctx.Log(ex.ToString());
                refused = true;
                ReleaseLock();
            }
        }, () => refused = true);
        for (int i = 0; i < 180 && !locked && !refused; i++)
        {
            ctx.Touch();
            yield return null;
        }
        if (!locked || !mutex.IsLockHeld())
            throw JobContext.Fail(I18n.Get("campaign.note-busy"));

        RequireNote();
        if (menu == null || Game1.activeClickableMenu != menu)
            throw JobContext.Fail(I18n.Get("campaign.note-busy"));
        Bundle? page = menu.bundles.FirstOrDefault(b => b.bundleIndex == index && !b.complete && b.depositsAllowed);
        if (page == null || menu.scrambledText)
            throw JobContext.Fail(I18n.Get("campaign.bundle-inactive"));
        menu.receiveLeftClick(page.bounds.Center.X, page.bounds.Center.Y);
        if (menu.currentPageBundle != page || !menu.specificBundlePage)
            throw JobContext.Fail(I18n.Get("campaign.bundle-inactive"));

        bool deposited;
        if (vault)
        {
            if (menu.purchaseButton is not { } button || page.ingredients.Last().stack != bundle.Gold || Game1.player.Money < bundle.Gold)
                throw JobContext.Fail(I18n.Get("campaign.vault-input", new { gold = bundle.Gold }));
            HolidayChecks.Spend(this.Cfg, HolidaySpendSite.VaultPayment, bundle.Gold);
            if (!playerApproved && !Confirm.CanSpendWithoutAsking(this.Cfg, bundle.Gold, ctx.AlwaysAsk))
                throw JobContext.Fail(I18n.Get("campaign.permission-denied"));
            int moneyBefore = Game1.player.Money;
            menu.receiveLeftClick(button.bounds.Center.X, button.bounds.Center.Y);
            HolidayChecks.Active(this.Cfg)?.Paid(bundle.Name, moneyBefore - Game1.player.Money);
            deposited = page.complete;
            ctx.Report["goldPaid"] = deposited ? bundle.Gold : 0;
        }
        else
        {
            CampaignEntry? current = DonationCampaign();
            HolidayChecks.Require(this.Cfg, Permission.Donate);
            if (HolidayChecks.Active(this.Cfg) == null && (!CampaignRules.SameDonationCampaign(covering, current)
                || (!playerApproved && (ctx.AlwaysAsk || !Campaigns.HasDonationPermission(current, this.Cfg)))))
                throw JobContext.Fail(I18n.Get("campaign.permission-denied"));
            deposited = DepositIngredient(menu, page, need!, qid!, query!);
            ctx.Report["itemsDonated"] = deposited ? need!.Quantity : 0;
        }

        ctx.Report["bundleIndex"] = index;
        ctx.Report["bundle"] = bundle.Name;
        ctx.Report["bundleCompleted"] = page.complete || page.completionTimer > 0;
        if (!deposited)
            throw JobContext.Fail(I18n.Get("campaign.no-deposit"));

        // Let the game update the swipe and bundle animation before closing the menu.
        ctx.Progress(I18n.Get("campaign.finishing-donation"));
        while (Game1.activeClickableMenu == menu && (!JunimoNoteMenu.canClick || page.completionTimer > 0))
            yield return null;
        if (page.complete)
        {
            // The completion timer ends when the sprite animation starts.
            TimeSpan animationEnd = Game1.currentGameTime.TotalGameTime + TimeSpan.FromMilliseconds(750);
            while (Game1.activeClickableMenu == menu && Game1.currentGameTime.TotalGameTime < animationEnd)
                yield return null;
        }
        ctx.CloseBundleDonationMenu();
        ctx.ReleasePendingLock?.Invoke();
        ctx.ReleasePendingLock = null;
    }

    private List<Item> CheckDonation(IEnumerable<Item> items, int required)
    {
        List<Item> ordered = items.OrderByDescending(item => item.Stack).ToList();
        if (HolidayChecks.Active(this.Cfg) is not { } holiday)
            return ordered;
        var safe = new List<Item>();
        var used = new Dictionary<(string, int), int>();
        int remaining = required;
        foreach (Item item in ordered)
        {
            var key = (item.QualifiedItemId, item.Quality);
            int count = Math.Min(item.Stack, remaining);
            int already = used.GetValueOrDefault(key);
            if (count + already > HolidayChecks.Available(holiday, item))
                continue;
            used[key] = already + count;
            safe.Add(item);
            remaining -= count;
            if (remaining == 0)
            {
                foreach (var group in safe.GroupBy(stack => (stack.QualifiedItemId, stack.Quality)))
                    HolidayChecks.Removal(this.Cfg, HolidayItemSite.Bundle, group.First(), used[group.Key]);
                return safe;
            }
        }
        holiday.Refused("Donate");
        throw JobContext.Fail(I18n.Get("holiday.bundle-floor"));
    }

    private bool DepositIngredient(JunimoNoteMenu menu, Bundle page, BundleHelper.Need need, string qid, string query)
    {
        var stacks = Game1.player.Items.Select((item, slot) => (item, slot))
            .Where(s => s.slot < menu.inventory.inventory.Count && StateTools.SameItem(s.item, qid, query)
                && need.Matches(s.item))
            .Select(s => (s.item, s.slot, ingredient: page.GetBundleIngredientDescriptionIndexForItem(s.item)))
            .Where(s => s.ingredient >= 0).GroupBy(s => s.ingredient)
            .FirstOrDefault(g => page.ingredients[g.Key].Equals(need.Ingredient) && g.Sum(s => s.item.Stack) >= need.Quantity);
        var empty = menu.ingredientSlots.FirstOrDefault(s => s.item == null);
        if (stacks == null || empty == null)
            return false;

        var safe = CheckDonation(stacks.Select(stack => stack.item), need.Quantity);
        try
        {
            // Keep this synchronous. The job runner can stop between ticks, so no item should be left on the cursor.
            foreach (Item item in safe)
            {
                var stack = stacks.First(s => ReferenceEquals(s.item, item));
                Point from = menu.inventory.inventory[stack.slot].bounds.Center;
                menu.heldItem = menu.inventory.leftClick(from.X, from.Y, menu.heldItem);
                if (menu.heldItem == null)
                    break;
                if (menu.partialDonationItem != null || menu.heldItem.Stack < need.Quantity)
                    menu.HandlePartialDonation(menu.heldItem, empty);
                else
                    menu.receiveLeftClick(empty.bounds.Center.X, empty.bounds.Center.Y);
                if (page.ingredients[stacks.Key].completed)
                    return true;
                if (menu.heldItem != null)
                    break;
            }
            return false;
        }
        finally
        {
            JobContext.ReturnBundleItems(menu);
        }
    }
}
