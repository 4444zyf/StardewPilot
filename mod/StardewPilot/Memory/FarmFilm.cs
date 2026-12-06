using System;
using System.Diagnostics;
using System.IO;
using StardewModdingAPI;
using StardewValley;

namespace StardewPilot.Memory;

internal sealed class FarmFilm(IMonitor monitor)
{
    private FarmFilmRules visits = new();
    private (GameLocation Location, string Date, string Save)? pending;
    public bool Capturing { get; private set; }

    public void OnWarp(bool enabled, GameLocation location)
    {
        if (enabled && location is Farm && Constants.SaveFolderName is { } save)
        {
            string date = MemoryStore.DateKey();
            if (this.visits.Visit(enabled, farm: true, date, Game1.timeOfDay))
                this.pending = (location, date, save);
        }
    }

    public void Reset()
    {
        this.visits = new();
        this.pending = null;
    }

    public void Tick()
    {
        if (this.pending is not { } frame)
            return;
        this.pending = null;
        if (Game1.currentLocation != frame.Location || MemoryStore.DateKey() != frame.Date || Game1.timeOfDay >= 900)
            return;

        string name = FarmFilmRules.FileStem(frame.Save, frame.Date);
        this.Capturing = true;
        try
        {
            string path = Path.Combine(Game1.game1.GetScreenshotFolder(), name + ".png");
            File.Delete(path);
            var draw = Stopwatch.StartNew();
            if (Game1.game1.takeMapScreenshot(0.25f, name, null) == null)
                monitor.Log($"Farm film could not capture {frame.Date}.", LogLevel.Warn);
            else
                monitor.Log($"Farm film captured {path} in {draw.ElapsedMilliseconds} ms ({new FileInfo(path).Length} bytes currently on disk).", LogLevel.Trace);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            monitor.Log($"Could not save the farm film frame: {ex.Message}", LogLevel.Warn);
        }
        finally
        {
            this.Capturing = false;
        }
    }
}
