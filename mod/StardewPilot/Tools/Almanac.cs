using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using StardewPilot.Memory;
using StardewValley;
using StardewValley.TerrainFeatures;

namespace StardewPilot.Tools;

internal static class Almanac
{
    private const string Key = "StardewPilot/Almanac";

    public static string[] Lines(ModConfig config)
    {
        var shown = Read();
        var selected = AlmanacRules.Select(Warnings(config), shown, Campaigns.Today);
        if (selected.Length > 0)
            Mark(shown, selected);
        return selected.Select(warning => warning.Line).ToArray();
    }

    public static AlmanacWarning? LetterWarning(ModConfig config) =>
        AlmanacRules.Select(Warnings(config), Read(), Campaigns.Today).FirstOrDefault();

    public static void MarkLetter(AlmanacWarning warning) => Mark(Read(), new[] { warning });

    private static Dictionary<string, int> Read()
    {
        if (Game1.player.modData.TryGetValue(Key, out string value))
        {
            try { return JsonSerializer.Deserialize<Dictionary<string, int>>(value) ?? new(); }
            catch (JsonException) { }
        }
        return new();
    }

    private static void Mark(Dictionary<string, int> shown, IEnumerable<AlmanacWarning> warnings)
    {
        foreach (var warning in warnings)
        {
            shown[warning.Key] = Campaigns.Today;
            warning.MarkSubjects?.Invoke(Campaigns.Today);
        }
        Game1.player.modData[Key] = JsonSerializer.Serialize(shown.Where(entry => entry.Value >= Campaigns.Today - 112)
            .ToDictionary(entry => entry.Key, entry => entry.Value));
    }

    private static List<AlmanacWarning> Warnings(ModConfig config)
    {
        var warnings = new List<AlmanacWarning>();
        int today = Campaigns.Today;
        int day = Game1.dayOfMonth;
        Season season = Game1.GetSeasonForLocation(Game1.getFarm());
        var owned = ItemFinder.Scan().Where(found => (found.Fetchable || found.Place == "backpack") && found.Item is StardewValley.Object)
            .GroupBy(found => found.Item.ItemId)
            .ToDictionary(group => group.Key, group => group.Sum(found => found.Item.Stack));
        foreach (var (seed, count) in owned)
        {
            if (!Game1.cropData.TryGetValue(seed, out var crop))
                continue;
            int growth = crop.DaysInPhase.Sum();
            var (closes, _) = CampaignRules.SeasonalWindow(crop.Seasons.Select(s => (int)s).ToArray(), (int)season, day, growth);
            if (closes is not (0 or 1))
                continue;
            string item = ItemRegistry.GetDataOrErrorItem("(O)" + seed).DisplayName;
            warnings.Add(AlmanacRules.PlantingWarning(seed, today, closes.Value,
                I18n.Get(closes == 0 ? "almanac.plant-today" : "almanac.plant-tomorrow", new { item, growth, count })));
        }

        var failing = new Dictionary<string, List<Crop>>();
        Utility.ForEachLocation(location =>
        {
            if (location.SeedsIgnoreSeasonsHere())
                return true;
            int localSeason = (int)Game1.GetSeasonForLocation(location);
            foreach (var feature in location.terrainFeatures.Values)
            {
                if (feature is not HoeDirt { crop: { } crop } || crop.dead.Value || crop.GetData() is not { } data)
                    continue;
                if (crop.modData.TryGetValue(Key, out string stamp) && int.TryParse(stamp, out int shown) && shown < today)
                    continue;
                int growth = AlmanacRules.RemainingGrowth(crop.phaseDays.ToArray(), crop.currentPhase.Value,
                    crop.dayOfCurrentPhase.Value, crop.fullyGrown.Value);
                if (growth == 0)
                    continue;
                int[] seasons = data.Seasons.Select(s => (int)s).ToArray();
                if (CampaignRules.SeasonalWindow(seasons, localSeason, day, growth).ClosesIn != null || seasons.Length == 4)
                    continue;
                string cropId = "(O)" + data.HarvestItemId;
                if (!failing.TryGetValue(cropId, out var plants))
                    failing[cropId] = plants = new();
                plants.Add(crop);
            }
            return true;
        });
        foreach (var (cropId, plants) in failing)
        {
            string item = ItemRegistry.GetDataOrErrorItem(cropId).DisplayName;
            warnings.Add(new($"crops:{cropId}:{today}", 2, I18n.Get("almanac.crops", new { item, count = plants.Count }), shown =>
            {
                foreach (Crop plant in plants)
                    plant.modData[Key] = shown.ToString();
            }));
        }

        var tomorrow = new WorldDate(Game1.Date) { TotalDays = Game1.Date.TotalDays + 1 };
        string festival = Utility.getSeasonKey(tomorrow.Season) + tomorrow.DayOfMonth;
        if (DataLoader.Festivals_FestivalDates(Game1.content).TryGetValue(festival, out string? name)
            && Event.tryToLoadFestivalData(festival, out _, out _, out string map, out int start, out _)
            && AlmanacRules.ShopsClose(Game1.getLocationFromName(map)?.InValleyContext() == true, start))
            warnings.Add(new("festival:" + today, 3, I18n.Get("almanac.shops", new { festival = name })));

        if (config.TellMeEverything && day >= 26 && FishKnowledge.LeavingThisSeason(Game1.season) is { } fish)
            warnings.Add(new("fish:" + (today - day), 4, I18n.Get("almanac.fish", new { fish })));
        return warnings;
    }
}
