using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace StardewPilot.Memory;

internal sealed partial class MemoryStore
{
    private string ForecastFolder => Path.Combine(this.FarmFolder, "forecasts");
    private string ForecastPath(string date) => Path.Combine(this.ForecastFolder, date + ".json");

    public DayForecast? ReadForecast(string date) => this.ReadJson<DayForecast>(this.ForecastPath(date));
    public void WriteForecast(DayForecast forecast) =>
        this.pending[this.ForecastPath(forecast.Date)] = JsonSerializer.Serialize(forecast, DailyFacts.Json);

    public ForecastRecord? ForecastRecord(int first = 1, int last = int.MaxValue) =>
        ForecastRules.Record(this.JsonDates(this.ForecastFolder).Where(date => DayRecordRules.SortKey(date) >= first
            && DayRecordRules.SortKey(date) <= last && DayRecordRules.IsPriorDate(date, DateKey()))
            .Select(this.ReadForecast).OfType<DayForecast>());

    private IEnumerable<string> JsonDates(string folder, string suffix = ".json") =>
        (Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*" + suffix) : Enumerable.Empty<string>())
            .Concat(this.pending.Keys.Where(path => Path.GetDirectoryName(path) == folder && path.EndsWith(suffix, System.StringComparison.Ordinal)))
            .Select(path => Path.GetFileName(path)[..^suffix.Length]).Distinct();

    private T? ReadJson<T>(string path)
    {
        try
        {
            string json = this.Read(path);
            return json.Length > 0 ? JsonSerializer.Deserialize<T>(json, DailyFacts.Json) : default;
        }
        catch (JsonException) { return default; }
    }
}
