using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewPilot.Apprentice;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Menus;
using static StardewPilot.Memory.DayRecordRules;

using StardewPilot.Planner;
using StardewPilot.Tools;

namespace StardewPilot.Memory;

internal sealed class MorningLetter(IModHelper helper, MemoryStore memory, IMonitor monitor, RoutineService routines)
{
    internal const string MailAsset = "Data/mail";
    private Farmer? recipient;
    private string? recipientFolder;
    private ShippingMenu? observedMenu;
    private List<ShippedItem>? nightTally;
    private TodaysFinds? finds;
    private bool findsOnly;

    public void EditMail(AssetRequestedEventArgs e)
    {
        if (!e.NameWithoutLocale.IsEquivalentTo(MailAsset)
            || this.recipient is not { } player || this.recipientFolder is not { } folder)
            return;
        e.Edit(asset =>
        {
            IDictionary<string, string> mail = asset.AsDictionary<string, string>().Data;
            foreach (var (date, text) in memory.Letters(folder))
                mail[MorningLetterKey(player.UniqueMultiplayerID, date)] = text;
        });
    }

    public void Invalidate() => helper.GameContent.InvalidateCache(asset => asset.NameWithoutLocale.IsEquivalentTo(MailAsset));

    public string? ReadLearnedOfferName()
    {
        int yesterday = SortKey(MemoryStore.DateKey()) - 1;
        return routines.LearnedOffer is { } offer && yesterday > 0 && memory.HasLetterReceipt(DateKey(yesterday))
            ? offer.Routine.Name : null;
    }

    public void OnLocaleChanged(ModConfig config)
    {
        if (this.recipient is not { } player)
            return;

        string prefix = MorningLetterPrefix + player.UniqueMultiplayerID + ".";
        foreach (string key in player.mailbox.Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
        {
            string date = key[prefix.Length..];
            if (SortKey(date) > 0 && !player.mailReceived.Contains(key) && !player.mailReceived.Contains(MorningLetterPrefix + date)
                && !memory.HasLetterReceipt(date)
                && !this.Write(date, memory.ReadSelfPlayRecord(date) ?? new JObject(), player, config, routines.LearnedOffer))
                player.mailbox.Remove(key);
        }
        this.Invalidate();
    }

    public void WatchRecipient(Farmer player)
    {
        if (ReferenceEquals(this.recipient, player))
            return;
        this.ClearRecipient();
        this.recipient = player;
        this.recipientFolder = memory.FarmFolder;
        player.mailReceived.OnValueAdded += this.OnMailReceived;

        // Preserve old letters in this farmer's collections tab under their new scoped keys.
        foreach (string old in player.mailReceived.Where(key => key.StartsWith(MorningLetterPrefix, StringComparison.Ordinal)).ToArray())
        {
            string date = old[MorningLetterPrefix.Length..];
            if (SortKey(date) > 0)
                player.mailReceived.Add(MorningLetterKey(player.UniqueMultiplayerID, date));
        }
    }

    public void ClearRecipient()
    {
        if (this.recipient is { } player)
            player.mailReceived.OnValueAdded -= this.OnMailReceived;
        this.recipient = null;
        this.recipientFolder = null;
        routines.LearnedOffer = null;
        this.finds = null;
        this.findsOnly = false;
        this.Reset();
    }

    private void OnMailReceived(string key)
    {
        if (this.recipient is not { } player || this.recipientFolder is not { } folder
            || !key.StartsWith(MorningLetterPrefix, StringComparison.Ordinal))
            return;
        string date = key[(key.LastIndexOf('.') + 1)..];
        if (SortKey(date) > 0 && (key == MorningLetterKey(player.UniqueMultiplayerID, date) || key == MorningLetterPrefix + date))
            memory.MarkLetterRead(folder, date);
    }

    public IReadOnlyList<ShippedItem>? ObserveShipping()
    {
        // The game clears displayedShippedItems as soon as it creates the menu.
        var menu = Game1.activeClickableMenu as ShippingMenu ?? Game1.endOfNightMenus?.OfType<ShippingMenu>().FirstOrDefault();
        if (menu == null || ReferenceEquals(this.observedMenu, menu))
            return this.nightTally;
        this.observedMenu = menu;
        var values = helper.Reflection.GetField<Dictionary<Item, int>>(menu, "itemValues").GetValue();
        return this.nightTally = ShippedItem.Totals(values.Select(pair => ShippedItem.Capture(pair.Key, pair.Key.Stack, pair.Value)));
    }

    private void Reset()
    {
        this.observedMenu = null;
        this.nightTally = null;
    }

    public void FinalizeNight(SelfPlay selfPlay)
    {
        if (selfPlay.RecordedDate is not { } date || memory.ReadSelfPlayRecord(date) is not { } record
            || record["overnightChoices"] != null)
            return;

        this.ObserveShipping();
        var choices = JArray.FromObject(selfPlay.NightChoices);
        record["overnightChoices"] = choices;
        if (record["choices"] is JArray all)
            foreach (JToken choice in choices)
                all.Add(choice.DeepClone());
        if (this.nightTally != null)
            record["shippingTally"] = JArray.FromObject(this.nightTally);
        memory.FinalizeSelfPlayRecord(date, record);
    }

    public void Deliver(ModConfig config, SelfPlay selfPlay)
    {
        Farmer player = Game1.player;
        this.WatchRecipient(player);
        int today = DayNumber(Game1.year, Game1.seasonIndex, Game1.dayOfMonth);
        if (today > 112 && memory.PruneLetters(today - 112))
            this.Invalidate();
        this.FinalizeNight(selfPlay);
        this.Reset();
        routines.LearnedOffer = null;

        this.finds = null;
        this.findsOnly = false;
        string? date = today > 1 ? DateKey(today - 1) : null;
        string? key = date != null ? MorningLetterKey(player.UniqueMultiplayerID, date) : null;
        player.mailbox.RemoveWhere(old => old.StartsWith(MorningLetterPrefix, StringComparison.Ordinal) && old != key);
        if (date == null || key == null)
            return;

        JObject? record = memory.ReadSelfPlayRecord(date);
        bool received = player.mailReceived.Contains(key) || player.mailReceived.Contains(MorningLetterPrefix + date);
        if (received)
            this.OnMailReceived(key);
        CampaignState campaigns = memory.ReadCampaigns();
        bool campaignNews = campaigns.Milestones.TryGetValue(today - 1, out var milestones) && milestones.Count > 0;
        bool hasReceipt = memory.HasLetterReceipt(date);
        int jobs = record?.Value<int?>("selfPlayJobs") ?? 0;
        if (config.SelfPlay.MorningLetter && config.TodaysFinds && !received && !hasReceipt)
            this.finds = TodaysFinds.Capture(memory, monitor);

        bool planNews = FarmPlanner.PlanNews(memory) != null || TrustDay.NarrowedYesterday;
        bool deathNews = record?.Value<int?>("deaths") > 0;
        bool eventNews = record?["choices"] is JArray choices
            && choices.OfType<JObject>().Any(choice => choice.Value<string>("kind") == "event-answer");
        bool forecastNews = config.Forecast && memory.ReadForecast(date)?.Score != null;
        bool hasNews = campaignNews || planNews || forecastNews || deathNews || eventNews;
        if (!ShouldDeliverMorningLetter(config.SelfPlay.MorningLetter, jobs, received, hasReceipt,
            hasNews, this.finds?.HasRelevantCartOffer == true))
        {
            player.mailbox.Remove(key);
            return;
        }

        this.findsOnly = jobs <= 0 && !hasNews;
        // A copied letter can predate the current run's record for this same in-game day.
        LearnedRoutine? offer = jobs <= 0 && !campaignNews ? null : routines.FindLearnedOffer();
        if (!this.Write(date, record ?? new JObject(), player, config, offer))
        {
            player.mailbox.Remove(key);
            return;
        }
        this.Invalidate();
        // The mailbox removes the entry before looking it up. Verify the same localized asset it will read.
        if (!DataLoader.Mail(Game1.content).TryGetValue(key, out string? text) || string.IsNullOrEmpty(text))
        {
            player.mailbox.Remove(key);
            monitor.Log($"Morning letter {key} is missing from the active mail asset.", LogLevel.Warn);
            return;
        }
        if (!player.mailbox.Contains(key))
            player.mailbox.Add(key);
        routines.LearnedOffer = offer;
    }

    private bool Write(string date, JObject record, Farmer player, ModConfig config, LearnedRoutine? offer)
    {
        if (this.findsOnly)
        {
            if (!config.TodaysFinds || this.finds == null)
                return false;
            var findsLines = this.finds.Lines(forLetter: true).Select(Drawable).ToList();
            if (Almanac.LetterWarning(config) is { } warning && ForecastRules.FitsLetter(warning.Line, findsLines))
            {
                findsLines.Add(warning.Line);
                Almanac.MarkLetter(warning);
            }
            return memory.WriteLetter(date, MailText(string.Join("\n", findsLines), I18n.Get("finds.heading")));
        }

        string? note = record.Value<string>("letter");
        if (!string.IsNullOrWhiteSpace(note) && !CanDraw(note))
        {
            monitor.Log($"Morning letter {date}: omitted the model note because the {LocalizedContentManager.CurrentLanguageCode} mail font is missing glyphs.", LogLevel.Info);
            note = null;
        }
        int? suggestedPrice = BackpackAdvice.SuggestInLetter(config) ? BackpackAdvice.UpgradePrice(memory) : null;
        CampaignState campaigns = memory.ReadCampaigns();
        var campaignLines = new List<string>();
        if (Campaigns.LeadSummary(campaigns) is { } lead)
            campaignLines.Add(lead);
        if (campaigns.Milestones.TryGetValue(SortKey(date), out var milestones))
            campaignLines.AddRange(milestones.Select(Campaigns.MilestoneText));
        if (FarmPlanner.SummaryLine(memory) is { } plan)
            campaignLines.Add(Drawable(plan));
        string? forecast = ForecastRules.MorningLine(config.Forecast, () => memory.ReadForecast(date), () => memory.ForecastRecord());
        return memory.WriteLetter(date, Build(record, player.Name, suggestedPrice, note, campaignLines, offer, config.TodaysFinds ? this.finds : null, forecast, Almanac.LetterWarning(config)));
    }

    private static string Build(JObject record, string farmer, int? suggestedPrice, string? note, List<string> campaignLines, LearnedRoutine? offer, TodaysFinds? finds, string? forecast, AlmanacWarning? almanac)
    {
        var lines = new List<string> { Readable(farmer) is { } name ? I18n.Get("letter.greeting", new { farmer = name }) : I18n.Get("letter.greeting-short"), "" };
        List<JObject> all = record["choices"]?.OfType<JObject>().ToList() ?? new();
        int nights = (record["overnightChoices"] as JArray)?.Count ?? 0;
        string[] night = all.Skip(all.Count - nights).Select(ChoiceText).OfType<string>().ToArray();
        string[] day = all.Take(all.Count - nights).Select(ChoiceText).OfType<string>().ToArray();
        lines.AddRange(night);

        var sold = record["shippingTally"]?.ToObject<List<ShippedItem>>() ?? new();
        if (sold.Count > 0)
        {
            string items = I18n.List(sold.Take(3).Select(item =>
                Quantity(item.LocalizedName(), item.Count)));
            if (sold.Count > 3)
                items = I18n.Get("letter.more-items", new { items, more = sold.Count - 3 });
            lines.Add(I18n.Get("letter.sold", new { items, gold = sold.Sum(item => item.Value) }));
        }
        var bought = record["bought"]?.ToObject<List<BoughtItem>>() ?? new();
        if (bought.Count > 0)
        {
            string items = I18n.List(bought.Select(item => Quantity(item.BackpackSlots is { } slots
                ? I18n.Get("backpack.name", new { slots })
                : (item.ItemId == null ? null : ItemRegistry.GetData(item.ItemId)?.DisplayName) ?? item.Name, item.Count)));
            lines.Add(I18n.Get("letter.bought", new { items, gold = bought.Sum(item => item.Price) }));
        }
        lines.AddRange(day);
        lines.AddRange(campaignLines.Select(Readable).OfType<string>());

        if (TrustDay.NarrowedYesterday)
            lines.Add(I18n.Get("trust.narrowed"));

        if (suggestedPrice is { } price)
            lines.Add(I18n.Get("backpack.player-suggestion", new { price }));

        if (record["routineRuns"] is JArray runs
            && LearnedRoutines.SavingsLine(runs.ToObject<List<DayRoutineRun>>() ?? new()) is { } savings)
            lines.Add(savings);
        if (offer != null)
            lines.Add(LearnedRoutines.LetterLine(offer));

        if (!string.IsNullOrWhiteSpace(note))
        {
            int room = 640 - lines.Sum(line => line.Length + 1);
            if (room >= 40)
            {
                lines.Add("");
                lines.Add(ShortenForMail(note, room));
            }
        }
        else if (lines.Count == 2)
            lines.Add(I18n.Get("letter.jobs", new { count = record.Value<int>("selfPlayJobs") }));

        int beforeSignature = lines.Count;
        lines.Add("");
        lines.Add(I18n.Get("letter.signature"));
        if (finds != null)
        {
            lines.Add("");
            lines.AddRange(finds.Lines(forLetter: true).Select(Drawable));
        }
        bool forecastFits = forecast != null && ForecastRules.FitsLetter(forecast, lines);
        if (forecastFits)
            lines.Insert(beforeSignature++, forecast!);
        if ((forecast == null || forecastFits) && almanac is { } warning && ForecastRules.FitsLetter(warning.Line, lines))
        {
            lines.Insert(beforeSignature, warning.Line);
            Almanac.MarkLetter(warning);
        }
        return DayRecordRules.MailText(string.Join("\n", lines), I18n.Get("letter.title"));
    }

    private static string Quantity(string name, int count)
    {
        string? item = Readable(name);
        return item == null ? I18n.Get("letter.quantity-unnamed", new { count }) :
            I18n.Get("letter.quantity", new { count, item });
    }

    private static string? ChoiceText(JObject choice)
    {
        switch (choice.Value<string>("kind"))
        {
            case "profession":
                string? skill = Readable(choice.Value<int?>("skillId") is { } skillId
                    ? Farmer.getSkillDisplayNameFromIndex(skillId) : choice.Value<string>("skill"));
                string? profession = Readable(choice.Value<string>("professionKey") is { } key
                    ? Game1.content.LoadString("Strings\\UI:LevelUp_ProfessionName_" + key) : choice.Value<string>("profession"));
                int level = choice.Value<int>("level");
                return skill != null && profession != null
                    ? I18n.Get("letter.profession", new { skill, level, profession }) : I18n.Get("letter.profession-unnamed", new { level });
            case "event-answer":
                if (Readable(choice.Value<string>("answer")) is not { } answer)
                    return I18n.Get("letter.event-answer-unnamed");
                answer = ShortenForMail(answer, 80);
                string? chosenBy = choice.Value<string>("chosenBy");
                string? speaker = Readable(choice.Value<string>("speaker")), prompt = Readable(choice.Value<string>("question"));
                if (chosenBy is "copilot" or "fallback" && speaker != null && prompt != null)
                    return I18n.Get(chosenBy == "fallback" ? "letter.event-fallback-speaker" : "letter.event-copilot-speaker",
                        new { speaker, question = ShortenForMail(prompt, 100), answer });
                if (chosenBy != "copilot")
                    return I18n.Get(chosenBy == "fallback" ? "letter.event-fallback" : "letter.event-answer", new { answer });
                return I18n.Get("letter.event-copilot", new { answer });
            case "death":
                return choice["loss"]?.ToObject<DeathLoss>() is { } loss ? Drawable(loss.Line()) : null;
            case "question-closed":
                return Readable(choice.Value<string>("question")) is { } question
                    ? I18n.Get("letter.question-closed", new { question = ShortenForMail(question, 80) }) : I18n.Get("letter.question-closed-unnamed");
            default:
                return null;
        }
    }

    private static string ShortenForMail(string text, int limit) =>
        DayRecordRules.Shorten(text, limit).Replace("…", "...");

    private static string? Readable(string? text) => text != null && CanDraw(text) ? text : null;

    internal static string Drawable(string text) => CanDraw(text)
        ? text
        : string.Concat(text.Select(c => CanDraw(c.ToString()) ? c : '?'));

    internal static bool CanDraw(string text)
    {
        bool russian = LocalizedContentManager.CurrentLanguageCode == LocalizedContentManager.LanguageCode.ru;
        if (!LocalizedContentManager.CurrentLanguageLatin && (!russian || Game1.options.useAlternateFont))
            return !SpriteText.IsMissingCharacters(text.Replace("\r", "").Replace("\n", ""));

        // SpriteText's sheet maps Latin-1 directly and has separate slots for these extra letters and punctuation.
        return text.All(c => c is '\r' or '\n' or >= ' ' and <= '~' or >= '\u00A0' and <= '\u00FF'
            || "ŒœĞğİıŞş’ŐőŰű–—ĄąĆćĘęŁłŃńŹźŻżŚś".Contains(c)
            || (russian && (c is >= 'А' and <= 'я' || "ЁёґєіїўҐЄІЇЎ№".Contains(c))));
    }
}
