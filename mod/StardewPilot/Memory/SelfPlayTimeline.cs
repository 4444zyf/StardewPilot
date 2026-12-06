using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StardewPilot.Memory;

/// <summary>Streams events for this day's self-play, including days the game never finishes saving.</summary>
internal sealed class SelfPlayTimeline(Func<int> gameTime, Action<string> warn)
{
    private static readonly JsonSerializerOptions EventJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private StreamWriter? writer;
    private bool attempted;
    private bool thinking;

    public void Start(string path)
    {
        if (this.attempted)
            return;
        this.attempted = true;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            this.writer = new StreamWriter(path) { AutoFlush = true };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warn($"Could not open the self-play timeline: {ex.Message}");
        }
    }

    public bool IsRecording => this.writer != null;

    public static bool HoldsClock(bool enabled, bool multiplayer, bool busy, bool waiting, bool selfPlay, bool jobRunning) =>
        enabled && !multiplayer && (busy || (waiting && selfPlay)) && !jobRunning;

    public void Think(bool thinking, DateTime? real = null)
    {
        if (!this.IsRecording || this.thinking == thinking)
            return;
        this.thinking = thinking;
        this.Record(thinking ? "think-start" : "think-end", real: real);
    }

    public void Record(string kind, string? job = null, string? outcome = null, string? summary = null,
        string? map = null, string? menu = null, DateTime? real = null, int? game = null, string? label = null)
    {
        if (this.writer == null)
            return;
        try
        {
            this.writer.WriteLine(JsonSerializer.Serialize(
                new { real = real ?? DateTime.UtcNow, game = game ?? gameTime(), kind, job, label, outcome, summary, map, menu }, EventJson));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warn($"Could not write the self-play timeline: {ex.Message}");
            this.Close();
        }
    }

    public void EndDay()
    {
        this.Think(false);
        this.Record("day-end");
        this.Close();
    }

    public void Reset()
    {
        this.Close();
        this.attempted = false;
    }

    private void Close()
    {
        StreamWriter? stream = this.writer;
        this.writer = null;
        this.thinking = false;
        try { stream?.Dispose(); }
        catch (IOException ex) { warn($"Could not close the self-play timeline: {ex.Message}"); }
    }
}
