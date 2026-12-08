using System;
using System.Collections.Generic;
using System.Linq;

namespace StardewPilot.Memory;

internal static class HolidayContractText
{
    public static string Date(int day, Func<int, string> seasonName, bool shortFormat = false)
    {
        string[] parts = DayRecordRules.DateKey(day).Split('-');
        return I18n.Get(shortFormat ? "holiday.date-short" : "holiday.date", new
        {
            year = parts[0][1..],
            season = seasonName(Array.IndexOf(new[] { "spring", "summer", "fall", "winter" }, parts[1])),
            day = parts[2].TrimStart('0'),
        });
    }

    public static string Terms(HolidayContract contract, string last, Func<string, string> itemName, string? forecast = null, int? refusals = null)
    {
        static string YesNo(bool value) => I18n.Get(value ? "ask.yes" : "ask.no");
        int days = contract.LastDay - contract.FirstDay + 1;
        string protectedItems = contract.Protected.Length == 0 ? I18n.Get("holiday.none-items")
            : I18n.List(contract.Protected.Select(itemName));
        var lines = new List<string>
        {
            I18n.Get("holiday.question", new { last, days }),
            I18n.Get("holiday.goal", new { goal = contract.Goal }),
            I18n.Get("holiday.permissions", new { ship = YesNo(contract.Ship), gifts = YesNo(contract.Gifts), donate = YesNo(contract.Donate), gold = contract.GoldCap.ToString("N0") }),
            I18n.Get(contract.KeepFloor ? "holiday.floor-on" : "holiday.floor-off"),
            I18n.Get("holiday.protected", new { items = protectedItems }),
            I18n.Get("holiday.limits", new { tokens = contract.TokenCap.ToString("N0"), min = days * 17, max = days * 29,
                low = Math.Round(days * 0.9, 1), high = days * 3 }),
            I18n.Get("holiday.instructions"),
        };
        if (forecast != null || refusals != null)
        {
            lines.Add(I18n.Get("trust.record"));
            if (forecast != null)
                lines.Add(forecast);
            if (refusals is { } count)
                lines.Add(I18n.Get("trust.holiday-refusals", new { count }));
        }
        return string.Join("\n", lines);
    }

    public static string StartQuestion(HolidayContract contract, string last) =>
        I18n.Get("holiday.confirm-start", new { last, gold = contract.GoldCap.ToString("N0") });

    public static List<string> Pages(string terms, int maxWidth, int maxHeight, Func<string, int> width, Func<string, int> height)
    {
        var pages = new List<string>();
        var lines = new List<string>();
        foreach (string paragraph in terms.Split('\n'))
        {
            int start = 0;
            while (start < paragraph.Length)
            {
                int end = start + 1;
                int space = -1;
                while (end < paragraph.Length && width(paragraph[start..(end + 1)]) <= maxWidth)
                {
                    if (paragraph[end] == ' ')
                        space = end;
                    end++;
                }
                if (end < paragraph.Length && space > start && paragraph[end] != ' ')
                    end = space;
                string line = paragraph[start..end];
                if (lines.Count > 0 && height(string.Join("^", lines) + "^" + line) > maxHeight)
                {
                    pages.Add(string.Join("^", lines));
                    lines.Clear();
                }
                lines.Add(line);
                start = end < paragraph.Length && paragraph[end] == ' ' ? end + 1 : end;
            }
        }
        if (lines.Count > 0)
            pages.Add(string.Join("^", lines));
        return pages;
    }
}
