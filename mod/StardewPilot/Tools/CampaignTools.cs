using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using StardewModdingAPI;
using StardewPilot.Autopilot;
using StardewPilot.Memory;

namespace StardewPilot.Tools;

internal static class CampaignTools
{
    public static void Register(ToolRegistry registry, MemoryStore memory, JobRunner runner, IModHelper helper,
        Func<ModConfig> config, Func<bool> unattended)
    {
        registry.Add(new ToolDef
        {
            Name = "set_campaign",
            Description = I18n.Get("tool.set-campaign"),
            InputSchema = Schema.Object(
                ("kind", Schema.Enum("Campaign kind.", "bundles", "friendship", "money", "skill", "mines", "marriage"), true),
                ("subject", Schema.String("Community Center room or all, villager name, or skill name."), false),
                ("amount", Schema.Integer("Target hearts, gold, skill level, or Mines floor."), false),
                ("by", Schema.String("Deadline as Y1-fall-28. Required for money, optional for friendship and marriage."), false)),
            ReadOnly = false,
            AsyncHandler = async (args, _) => (await runner.Start("set_campaign", ctx => Set(ctx, args), args)).ToJson(),
        });

        registry.Add(new ToolDef
        {
            Name = "clear_campaign",
            Description = I18n.Get("tool.clear-campaign"),
            InputSchema = Schema.Object(("position", Schema.Integer("Position from list_campaigns (1–3)."), true)),
            ReadOnly = false,
            Handler = args =>
            {
                var state = memory.ReadCampaigns();
                if (args.Int("position") is not int position || position < 1 || position > state.Active.Count)
                    throw new ToolError(I18n.Get("campaign.invalid-position"));
                var removed = state.Active[position - 1];
                state.Active.RemoveAt(position - 1);
                memory.WriteCampaigns(state);
                return new { cleared = removed.Target };
            },
        });

        registry.Add(new ToolDef
        {
            Name = "list_campaigns",
            Description = I18n.Get("tool.list-campaigns"),
            Handler = _ => new { campaigns = Campaigns.Build(memory, config()) },
        });

        IEnumerable Set(JobContext ctx, JObject args)
        {
            CampaignTarget target = Campaigns.Parse(args);
            CampaignState state = memory.ReadCampaigns();
            int index = state.Active.FindIndex(e => e.Target.Kind == target.Kind && e.Target.Subject == target.Subject);
            if (index < 0 && state.Active.Count >= CampaignRules.Maximum)
                throw JobContext.Fail(I18n.Get("campaign.full"));
            CampaignEntry? existing = index >= 0 ? state.Active[index] : null;
            bool? playerAnswer = null;
            if (target.Kind == "marriage" && existing?.Target != target)
            {
                bool approved = false;
                foreach (object? tick in Confirm.AskPlayer(ctx, config(), helper, Permission.MarriageCampaign,
                    I18n.Get("marriage.ask-campaign", new { title = Campaigns.Title(target) }), yes => approved = yes))
                    yield return tick;
                if (!approved)
                    throw JobContext.Fail(I18n.Get("marriage.declined"));
                target = Campaigns.Parse(args);
                state = memory.ReadCampaigns();
                index = state.Active.FindIndex(entry => entry.Target.Kind == target.Kind && entry.Target.Subject == target.Subject);
                existing = index >= 0 ? state.Active[index] : null;
                if (index < 0 && state.Active.Count >= CampaignRules.Maximum)
                    throw JobContext.Fail(I18n.Get("campaign.full"));
            }
            if (target.Kind == "bundles" && (existing == null || existing.Id == Guid.Empty))
            {
                ModConfig cfg = config();
                if (!unattended() && (ctx.AlwaysAsk || !Confirm.HasStanding(cfg, Permission.Gift)))
                    foreach (object? tick in Confirm.AskPlayer(ctx, cfg, helper, Permission.Gift,
                                 I18n.Get("campaign.ask-standing", new { room = Campaigns.Title(target) }),
                                 yes => playerAnswer = yes, allowAlways: false))
                        yield return tick;

                state = memory.ReadCampaigns();
                index = state.Active.FindIndex(e => e.Target.Kind == target.Kind && e.Target.Subject == target.Subject);
                CampaignEntry? current = index >= 0 ? state.Active[index] : null;
                if (!CampaignRules.SameDonationCampaign(existing, current))
                    throw JobContext.Fail(I18n.Get("campaign.permission-denied"));
                if (index < 0 && state.Active.Count >= CampaignRules.Maximum)
                    throw JobContext.Fail(I18n.Get("campaign.full"));
            }

            bool allowed = CampaignRules.StoreDonationApproval(existing?.DonateAllowed == true, playerAnswer);
            if (existing == null || existing.Target != target || playerAnswer.HasValue)
            {
                Guid id = existing is { Id: var previous } && previous != Guid.Empty ? previous : Guid.NewGuid();
                CampaignEntry entry = Campaigns.Start(target, allowed, id);
                if (index < 0)
                    state.Active.Add(entry);
                else
                    state.Active[index] = entry;
                memory.WriteCampaigns(state);
            }

            ctx.Report["campaign"] = target;
            ctx.Report["position"] = index < 0 ? state.Active.Count : index + 1;
            if (target.Kind == "bundles")
                ctx.Report["donationAllowed"] = allowed;
            Campaigns.Observe(memory);
        }
    }
}
