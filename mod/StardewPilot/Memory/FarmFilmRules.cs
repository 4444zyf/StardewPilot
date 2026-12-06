using System.Text.RegularExpressions;

namespace StardewPilot.Memory;

internal sealed class FarmFilmRules
{
    private string? lastVisit;

    public bool Visit(bool enabled, bool farm, string date, int time)
    {
        if (!enabled || !farm || this.lastVisit == date)
            return false;
        this.lastVisit = date;
        return time < 900;
    }

    public static string FileStem(string save, string date) =>
        $"StardewPilot-FarmFilm-{Regex.Replace(save, @"[^\w-]", "_")}--{date}";
}
