using System;
using System.Collections;
using System.Collections.Generic;
using StardewPilot.Memory;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;

namespace StardewPilot.Autopilot;

/// <summary>Asks the player in an in-game question box before irreversible actions.</summary>
internal static partial class Confirm
{
    public static void RequireFarmhandPermission(ModConfig cfg, Permission kind)
    {
        HolidayChecks.Require(cfg, kind);
        if (cfg.InvitedFarmhandPermissions != null && !HasStanding(cfg, kind))
            throw JobContext.Fail(I18n.Get("farmhand.host-denied"));
    }

    private static void Grant(ModConfig cfg, Permission kind)
    {
        switch (kind)
        {
            case Permission.Ship: cfg.Autopilot.AlwaysAllow.Ship = true; break;
            case Permission.Sell: cfg.Autopilot.AlwaysAllow.Sell = true; break;
            case Permission.Spend: cfg.Autopilot.AlwaysAllow.Spend = true; break;
            case Permission.Gift: cfg.Autopilot.AlwaysAllow.Gift = true; break;
            case Permission.Trash: cfg.Autopilot.AlwaysAllow.Trash = true; break;
        }
    }

    /// <summary>Ask the player. Calls <paramref name="answer"/> with true for yes.</summary>
    public static IEnumerable Ask(JobContext ctx, ModConfig cfg, IModHelper helper, Permission kind, string question, Action<bool> answer)
    {
        // Inside a routine (which runs unwatched and again and again) the question is always asked.
        if (!ctx.AlwaysAsk && HasStanding(cfg, kind))
        {
            answer(true);
            yield break;
        }

        foreach (object? tick in AskPlayer(ctx, cfg, helper, kind, question, answer))
            yield return tick;
    }

    /// <summary>Require an answer from the player even when a global permission would allow the action.</summary>
    public static IEnumerable AskPlayer(JobContext ctx, ModConfig cfg, IModHelper helper, Permission kind, string question,
        Action<bool> answer, bool allowAlways = true, bool fitToViewport = false,
        int? earnedOffer = null, Action<SpendAnswer>? recordSpend = null)
    {
        if (HolidayChecks.Active(cfg) != null)
        {
            HolidayChecks.Require(cfg, kind);
            answer(true);
            yield break;
        }
        if (cfg.InvitedFarmhandPermissions != null && kind is Permission.Spend or Permission.Ship or Permission.Gift)
            throw JobContext.Fail(I18n.Get(HasStanding(cfg, kind) ? "farmhand.host-confirmation" : "farmhand.host-denied"));
        // A routine that started by itself never opens a question: nobody asked for it just then.
        if (ctx.NoQuestions)
            throw JobContext.Fail(I18n.Get("fail.would-ask", new { question }));

        string? choice = null;
        ctx.ExpectingMenu = true;
        ctx.Progress("waiting for the player to confirm");
        bool showAlways = !PermissionRules.AlwaysAsk(kind) && !ctx.AlwaysAsk && allowAlways;
        var options = new List<Response> { new("yes", I18n.Get("ask.yes")) };
        if (showAlways && earnedOffer is { } limit)
            options.Add(new Response("earned", I18n.Get("trust.offer", new { limit = limit.ToString("N0") })));
        if (showAlways)
            options.Add(new Response("always", I18n.Get("ask.always")));
        options.Add(new Response("no", I18n.Get("ask.no")));
        Response[] responses = options.ToArray();
        GameLocation location = Game1.currentLocation;
        GameLocation.afterQuestionBehavior onAnswer = (_, key) => choice = key;
        SpendAnswer Answer() => choice switch
        {
            "yes" => SpendAnswer.Yes,
            "always" when showAlways => SpendAnswer.Always,
            "earned" when showAlways && earnedOffer != null => SpendAnswer.EarnedLimit,
            "no" => SpendAnswer.No,
            _ => SpendAnswer.NoAnswer,
        };
        void Cleanup()
        {
            if (location.afterQuestion == onAnswer)
                location.afterQuestion = null;
            recordSpend?.Invoke(Answer());
        }
        DialogueBox? ShowQuestion(int width)
        {
            if (fitToViewport)
            {
                // Mirror createQuestionDialogue's callback setup for the width-aware game overload.
                location.lastQuestionKey = null;
                location.afterQuestion = onAnswer;
                Game1.drawObjectQuestionDialogue(question.Replace('\n', '^'), responses, Math.Min(1200, width - 32));
            }
            else
                location.createQuestionDialogue($"StardewPilot: {question}", responses, onAnswer);
            return Game1.activeClickableMenu as DialogueBox;
        }
        var size = (Game1.uiViewport.Width, Game1.uiViewport.Height);
        var box = ShowQuestion(size.Width);
        ctx.OwnedMenu = box;
        ctx.PendingQuestionCleanup = Cleanup;

        // Closing or timing out declines the purchase and is recorded separately.
        for (int i = 0; i < 60 * 120 && choice == null; i++)
        {
            ctx.Touch();
            if (i > 5 && Game1.activeClickableMenu != box)
                break;
            var currentSize = (Game1.uiViewport.Width, Game1.uiViewport.Height);
            if (fitToViewport && Game1.activeClickableMenu == box && currentSize != size)
            {
                size = currentSize;
                ctx.OwnedMenu = box = ShowQuestion(size.Width);
            }
            yield return null;
        }
        SpendAnswer spendAnswer = Answer();
        Cleanup();
        ctx.PendingQuestionCleanup = null;
        // The question box takes a moment to close after the answer.
        for (int i = 0; i < 120 && box != null && Game1.activeClickableMenu == box; i++)
        {
            ctx.Touch();
            yield return null;
        }
        if (box != null && Game1.activeClickableMenu == box)
        {
            if (fitToViewport)
                box.closeDialogue();
            else
                Game1.exitActiveMenu();
        }
        ctx.OwnedMenu = null;
        ctx.ExpectingMenu = false;
        // The box froze the farmer when it opened. However it closed (a click, a timeout, another mod or a test tool),
        // give the movement back, or the clock stands still while the next job walks.
        Actions.ReleaseFarmer();
        bool grantStanding = spendAnswer == SpendAnswer.Always;
        if (grantStanding)
        {
            Grant(cfg, kind);
            helper.WriteConfig(cfg);
        }
        answer(spendAnswer is SpendAnswer.Yes or SpendAnswer.Always or SpendAnswer.EarnedLimit);
    }
}
