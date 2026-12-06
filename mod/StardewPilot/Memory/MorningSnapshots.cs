using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace StardewPilot.Memory;

/// <summary>Stores a matched save and memory pair in the mod's data folder.</summary>
internal static class MorningSnapshots
{
    public static void Copy(string mornings, string save, string memory, string date, string farmerId, int money)
    {
        string saveFolderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(save));
        string parent = Path.Combine(mornings, saveFolderName);
        string target = Path.Combine(parent, date);
        if (Directory.Exists(target))
            return; // reloading this morning must preserve its original memory

        Directory.CreateDirectory(parent);
        string staging = Path.Combine(parent, $".{date}.{Guid.NewGuid():N}.tmp");
        try
        {
            CopyFolder(new DirectoryInfo(save), Path.Combine(staging, "save"));
            string memoryCopy = Path.Combine(staging, "memory");
            if (Directory.Exists(memory))
                CopyFolder(new DirectoryInfo(memory), memoryCopy);
            else
                Directory.CreateDirectory(memoryCopy);
            File.WriteAllText(Path.Combine(staging, "morning.json"),
                JsonSerializer.Serialize(new { date, saveFolderName, farmerId, money, copiedAt = DateTime.UtcNow }));
            Directory.Move(staging, target);
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    public static string CopyHoliday(string mornings, string save, string memory, string date, string farmerId, int money, Guid id)
    {
        // Keep holiday backups outside the per-save directory that Finish prunes.
        string holiday = Path.Combine(mornings, ".holiday", id.ToString("N"));
        Copy(holiday, save, memory, date, farmerId, money);
        return Path.Combine(holiday, Path.GetFileName(Path.TrimEndingDirectorySeparator(save)), date);
    }

    public static void Finish(string mornings, string saveFolderName, string memory, bool otherYouEnabled = true)
    {
        string parent = Path.Combine(mornings, saveFolderName);
        if (!Directory.Exists(parent))
            return;
        var dates = Directory.EnumerateDirectories(parent)
            .Where(path => File.Exists(Path.Combine(path, "morning.json")))
            .Select(path => Path.GetFileName(path))
            .Where(key => DayRecordRules.SortKey(key) > 0)
            .ToArray();
        string? pending = WhatIfQuestion.PendingDate(memory);
        var completed = dates.Where(key =>
            File.Exists(Path.Combine(memory, OtherYouRules.FolderName, key + ".json"))
            || !otherYouEnabled && File.Exists(Path.Combine(memory, WhatIfQuestion.FolderName, key + ".json"))).ToHashSet();
        var facts = dates.Except(completed).Select(key => (Key: key, Facts: ReadFacts(memory, key))).ToArray();
        var qualifying = facts.Where(entry => entry.Facts is { Committed: true, PlayerDay: true, Multiplayer: false })
            .Select(entry => entry.Key).ToArray();
        int latest = qualifying.Select(DayRecordRules.SortKey).DefaultIfEmpty(0).Max();
        var unneeded = facts.Where(entry => entry.Facts is { Committed: true } && !qualifying.Contains(entry.Key)
                && (latest == 0 || DayRecordRules.SortKey(entry.Key) != latest + 1))
            .Select(entry => entry.Key);
        foreach (string old in completed.Concat(unneeded).Concat(OtherYouRules.ExcessMornings(qualifying)))
            if (old != pending)
                Directory.Delete(Path.Combine(parent, old), recursive: true);
    }

    private static DailyFacts? ReadFacts(string memory, string date)
    {
        string path = Path.Combine(memory, "days", date + ".facts.json");
        if (!File.Exists(path))
            return null;
        try
        {
            var facts = JsonSerializer.Deserialize<DailyFacts>(File.ReadAllText(path), DailyFacts.Json);
            return facts?.Date == date ? facts : null;
        }
        catch (JsonException) { return null; }
    }

    private static void CopyFolder(DirectoryInfo source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (FileSystemInfo entry in source.EnumerateFileSystemInfos())
        {
            string path = Path.Combine(target, entry.Name);
            if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                continue;
            if (entry is DirectoryInfo dir)
                CopyFolder(dir, path);
            else
                File.Copy(entry.FullName, path);
        }
    }
}
