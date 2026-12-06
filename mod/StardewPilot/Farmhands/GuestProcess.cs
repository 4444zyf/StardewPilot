using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace StardewPilot.Farmhands;

internal static class GuestCommand
{
    public const string SessionVariable = "STARDEWPILOT_FARMHAND_SESSION";
    public const string ParentVariable = "STARDEWPILOT_FARMHAND_PARENT";

    public static ProcessStartInfo Build(string gameDir, string configDir, string? display,
        Guid session, int parentPid, IEnumerable<KeyValuePair<string, string?>> environment)
    {
        var info = new ProcessStartInfo(Path.Combine(gameDir, "StardewModdingAPI"))
        {
            WorkingDirectory = gameDir,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        info.Environment.Clear();
        foreach (var (key, value) in environment)
            if (!key.StartsWith("STEAM", StringComparison.OrdinalIgnoreCase)
                && !key.Equals("LD_PRELOAD", StringComparison.OrdinalIgnoreCase)
                && key is not ("STARDEWPILOT_URL" or "STARDEWPILOT_TOKEN"))
                info.Environment[key] = value;
        info.Environment["XDG_CONFIG_HOME"] = configDir;
        if (!string.IsNullOrWhiteSpace(display))
            info.Environment["DISPLAY"] = display.Trim();
        info.Environment["SDL_AUDIODRIVER"] = "dummy";
        info.Environment["ALSOFT_DRIVERS"] = "null";
        info.Environment[SessionVariable] = session.ToString("D");
        info.Environment[ParentVariable] = parentPid.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return info;
    }
}

internal sealed class GuestProcess : IDisposable
{
    private Process? child;
    public bool Running => this.child is { HasExited: false };

    public void Start(ProcessStartInfo info)
    {
        this.child = Process.Start(info) ?? throw new InvalidOperationException();
        this.child.OutputDataReceived += (_, _) => { };
        this.child.ErrorDataReceived += (_, _) => { };
        this.child.BeginOutputReadLine();
        this.child.BeginErrorReadLine();
    }

    public void Dispose()
    {
        if (this.child is not { } process)
            return;
        this.child = null;
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) when (process.HasExited) { }
        finally { process.Dispose(); }
    }
}
