namespace TestKit;

internal static class ReplayCommand
{
    internal static string Parse(string text, string replayId, string saveId, string loadedSaveId)
    {
        string[] lines = text.TrimEnd('\r', '\n').Split('\n', 3);
        if (lines.Length != 3 || replayId.Length == 0 || saveId.Length == 0
            || lines[0] != replayId || lines[1] != saveId || loadedSaveId != saveId
            || string.IsNullOrWhiteSpace(lines[2]) || lines[2].Contains('\n'))
            throw new System.InvalidOperationException("stale command or wrong loaded save");
        return lines[2];
    }
}
