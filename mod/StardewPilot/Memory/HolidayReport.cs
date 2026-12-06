using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using StardewValley;

namespace StardewPilot.Memory;

internal static class HolidayReport
{
    public static (string Report, HolidayHomecoming Mail) Build(MemoryStore memory, HolidaySession holiday,
        DailyFacts? partial, bool playedPartialDay, SelfPlay? selfPlay, CampaignProgressFact[] campaigns, string? plan, bool forecast)
    {
        HolidayStatus status = holiday.Status;
        HolidayCheckpoint checkpoint = holiday.Checkpoint;
        int last = status.EndDay - 1;
        var savedDates = Enumerable.Range(status.Contract.FirstDay, Math.Max(0, last - status.Contract.FirstDay + 1))
            .Select(DayRecordRules.DateKey).ToArray();
        var facts = savedDates.Select(memory.ReadDayFacts).OfType<DailyFacts>().Where(day => day.Committed).ToList();
        if (partial != null)
            facts.Add(partial);
        var records = savedDates.Select(memory.ReadSelfPlayRecord).OfType<JObject>().ToArray();
        DailyFacts? first = facts.FirstOrDefault(), final = facts.LastOrDefault();
        long goldEnd = final == null ? Game1.player.Money : (long)final.MoneyAtBed + final.ShippedValue;
        long holdingsEnd = final?.HoldingsAtBed ?? DayFactsRecorder.Holdings();
        int days = checkpoint.Days + (playedPartialDay ? 1 : 0);
        var mail = new HolidayHomecoming(days, status.Tokens, goldEnd - status.GoldStart, status.Reason!.Value);
        var lines = new List<string>
        {
            "# " + I18n.Get("holiday.title"),
            I18n.Get("holiday.report-summary", new { days, reason = HolidayRules.Reason(mail.Reason), tokens = status.Tokens,
                minutes = Math.Round(status.Seconds / 60d, 1) }),
            I18n.Get("holiday.assets", new { goldStart = status.GoldStart, goldEnd, holdingsStart = status.HoldingsStart, holdingsEnd }),
            I18n.Get("holiday.spent", new { spent = checkpoint.Spent, cap = status.Contract.GoldCap }),
        };
        Add(null, checkpoint.Purchases.GroupBy(item => item.Item).OrderByDescending(group => group.Sum(purchase => purchase.Gold))
            .Select(group => I18n.Get("holiday.purchase", new { item = group.Key, gold = group.Sum(purchase => (long)purchase.Gold) })));
        Add("holiday.shipments", facts.SelectMany(day => day.Shipped).GroupBy(item => item.Item)
            .Select(group => new { item = group.Key, count = group.Sum(item => (long)item.Count), gold = group.Sum(item => (long)item.Value) })
            .OrderByDescending(item => item.gold).ThenBy(item => item.item, StringComparer.Ordinal).Take(5)
            .Select(item => I18n.Get("holiday.shipment", item)));
        var skills = first == null || final == null ? Array.Empty<string>() : first.SkillsStart.InOrder()
            .Zip(final.SkillsAtBed.InOrder(), (start, end) => (start.Skill, Xp: end.Xp - start.Xp)).Where(skill => skill.Xp != 0)
            .Select(skill => I18n.Get("holiday.skill", new { skill = I18n.Get("holiday.skill." + skill.Skill), xp = skill.Xp })).ToArray();
        Add("holiday.progress", skills.Concat(facts.SelectMany(day => day.Friendship)
                .GroupBy(pair => pair.Key).Select(group => (Name: group.Key, Delta: group.Sum(pair => pair.Value.End - pair.Value.Start)))
                .Where(change => change.Delta != 0).Select(change => I18n.Get("holiday.friend", new
                {
                    name = Game1.getCharacterFromName(change.Name)?.displayName ?? change.Name, points = change.Delta,
                })))
            .Concat(facts.SelectMany(day => day.Campaigns ?? Array.Empty<CampaignProgressFact>()).Concat(campaigns)
                .GroupBy(campaign => (campaign.Kind, campaign.Subject)).Select(group =>
                {
                    var start = group.First();
                    var end = group.Last();
                    return I18n.Get("holiday.campaign", new { title = end.Title, start = start.Current, current = end.Current, required = end.Required });
                }))
            .Concat(plan == null ? Array.Empty<string>() : new[] { plan }));
        Add("holiday.choices", records.SelectMany(record => (record["actedForPlayer"] as JArray)?.Values<string>().OfType<string>()
            ?? Enumerable.Empty<string>()).Concat(selfPlay?.ActedForPlayer.AsEnumerable() ?? Enumerable.Empty<string>()));
        if (partial == null)
            Add(null, (records.LastOrDefault()?["overnightChoices"] as JArray ?? new JArray()).OfType<JObject>().Select(choice => choice.Value<string>("kind") switch
            {
                "profession" => I18n.Get("holiday.profession", new { profession = choice.Value<string>("profession") }),
                "event-answer" => I18n.Get("holiday.event-answer", new { answer = choice.Value<string>("answer") }),
                "question-closed" => I18n.Get("holiday.question-closed", new { question = choice.Value<string>("question") }),
                _ => null,
            }).OfType<string>());
        Add("holiday.refusals", checkpoint.Refusals.OrderByDescending(pair => pair.Value)
            .Select(pair => I18n.Get("holiday.refusal", new { kind = I18n.Get("holiday.permission." + pair.Key), count = pair.Value })));
        Add("holiday.trouble", records.SelectMany(MemoryStore.ReadTroubles)
            .Concat(selfPlay?.Troubles.AsEnumerable() ?? Enumerable.Empty<TroubleEntry>())
            .SelectMany(entry => Trouble.Causes(entry).Distinct()).GroupBy(cause => cause)
            .OrderByDescending(group => group.Count()).ThenBy(group => group.Key, StringComparer.Ordinal).Take(3)
            .Select(group => I18n.Get("holiday.trouble-cause", new { cause = group.Key, count = group.Count() })));
        if (forecast)
        {
            lines.Add("");
            lines.Add(memory.ForecastRecord(status.Contract.FirstDay, last) is { } score
                ? ForecastRules.RecordLine(score) : I18n.Get("holiday.no-forecasts"));
        }
        lines.Add("");
        lines.Add(I18n.Get("holiday.copy", new { path = status.Copy }));
        return (string.Join("\n", lines), mail);

        void Add(string? heading, IEnumerable<string> entries)
        {
            if (heading != null)
            {
                lines.Add("");
                lines.Add("## " + I18n.Get(heading));
            }
            string[] items = entries.ToArray();
            lines.AddRange(items.Select(entry => "- " + entry));
            if (items.Length == 0 && heading != null)
                lines.Add(I18n.Get("holiday.none"));
        }
    }
}
