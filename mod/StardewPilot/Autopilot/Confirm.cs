using System;
using System.Collections;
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
        Action<bool> answer, bool allowAlways = true, bool fitToViewport = false)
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
        var responses = PermissionRules.AlwaysAsk(kind) || ctx.AlwaysAsk || !allowAlways
            ? new[] { new Response("yes", I18n.Get("ask.yes")), new Response("no", I18n.Get("ask.no")) }
            : new[] { new Response("yes", I18n.Get("ask.yes")), new Response("always", I18n.Get("ask.always")), new Response("no", I18n.Get("ask.no")) };
        GameLocation location = Game1.currentLocation;
        GameLocation.afterQuestionBehavior onAnswer = (_, key) => choice = key;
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

        // Up to two minutes; closing the box counts as no.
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
        if (fitToViewport && location.afterQuestion == onAnswer)
            location.afterQuestion = null;
        ctx.OwnedMenu = null;
        ctx.ExpectingMenu = false;
        bool grantStanding = choice == "always" && responses.Length == 3;
        if (grantStanding)
        {
            Grant(cfg, kind);
            helper.WriteConfig(cfg);
        }
        answer(choice == "yes" || grantStanding);
    }
}
